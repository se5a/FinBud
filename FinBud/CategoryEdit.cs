using Newtonsoft.Json;

/// <summary>What would be affected by deleting (or renaming) a category; shown in the confirm dialog.</summary>
public readonly record struct CategoryUsageInfo(int Filters, int Overrides, int Rows, int Children, bool HasTarget);

/// <summary>
/// Renaming and deleting categories. A category name lives in the filters (configs.json), manual overrides
/// (overrides.json), the tree (categories.json) and budget targets (budget.json); these operations keep all of
/// them in step, back the four files up first, save them through <see cref="SafeFile"/> and recategorise the
/// loaded rows so every view updates without a restart.
/// </summary>
public static partial class DatabaseClass
{
    public const string AlreadyUsedMessage = "That name is already used. To merge, delete this category and move it into that one.";

    /// <summary>Raised after a successful rename (old, new) or delete (name, null) so windows can follow it.</summary>
    public static event Action<string, string?>? CategoryEdited;

    /// <summary>Name of the backup folder the last rename/delete made (e.g. "20261127-185501-rename"), or "".</summary>
    public static string LastBackupFolder { get; private set; } = "";

    public static bool IsBuiltInCategory(string name) =>
        string.Equals(name, OtherIncome, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, OtherDebit, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Copy whichever of configs.json, overrides.json, categories.json and budget.json exist into
    /// backups/&lt;yyyyMMdd-HHmmss&gt;-&lt;op&gt;/ next to configs.json. Returns the folder path, or null (with
    /// <paramref name="error"/>) if the backup failed.
    /// </summary>
    public static string? BackupCategoryFiles(string op, out string error)
    {
        error = "";
        try
        {
            string baseDir = Path.GetDirectoryName(Path.GetFullPath(ConfigsPath))!;
            string root = Path.Combine(baseDir, "backups");
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + op;
            string folder = Path.Combine(root, stamp);
            for (int n = 2; Directory.Exists(folder) || File.Exists(folder); n++)
                folder = Path.Combine(root, stamp + "-" + n);
            Directory.CreateDirectory(folder);
            foreach (var path in new[] { ConfigsPath, OverridesPath, CategoriesPath, FinBud.Budget.BudgetPath })
            {
                // A missing file has nothing to back up; anything else at the path that can't be copied aborts.
                if (Directory.Exists(path))
                    throw new IOException($"{Path.GetFileName(path)} is a folder, not a file.");
                if (File.Exists(path))
                    File.Copy(path, Path.Combine(folder, Path.GetFileName(path)), overwrite: false);
            }
            return folder;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            error = "Could not back up the category files, so nothing was changed: " + e.Message;
            return null;
        }
    }

    /// <summary>Make sure every file holding category names is loaded before we change it.</summary>
    private static void EnsureCategoryDataLoaded()
    {
        if (FilterConfigList.Count == 0)
            CreateDefultConfig();
        EnsureOverridesLoaded();
        EnsureCategoriesLoaded();
        FinBud.Budget.EnsureLoaded();
    }

    private static bool IsKnownCategory(string name) =>
        AllCategoryNames().Contains(name) || FinBud.Budget.Targets.ContainsKey(name);

    /// <summary>True when the filter list differs from what configs.json holds (it will be written by a rename/delete).</summary>
    public static bool FiltersHaveUnsavedEdits()
    {
        try
        {
            string current = JsonConvert.SerializeObject(FilterConfigList, Formatting.Indented);
            return !File.Exists(ConfigsPath) || File.ReadAllText(ConfigsPath) != current;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>Counts for the delete dialog: filters and overrides naming it, rows in it and under it, direct children, target.</summary>
    public static CategoryUsageInfo CategoryUsage(string name)
    {
        EnsureCategoryDataLoaded();
        return new CategoryUsageInfo(
            FilterConfigList.Count(f => f.EntityName == name),
            ManualOverrides.Values.Count(v => v == name),
            Rollup(name).TotalCount,
            ChildrenOf(name).Count,
            FinBud.Budget.Targets.ContainsKey(name));
    }

    /// <summary>
    /// Rename a category everywhere it is used (filters keep their order). Returns "" on success, else an error;
    /// on a validation or backup error nothing changes.
    /// </summary>
    public static string RenameCategory(string oldName, string newName)
    {
        EnsureCategoryDataLoaded();
        oldName ??= "";
        newName = newName?.Trim() ?? "";
        if (oldName == "" || newName == "")
            return "Enter a name.";
        if (newName == oldName)
            return "That's the same name.";
        if (IsBuiltInCategory(oldName))
            return $"{oldName} is a built-in fallback and can't be renamed.";
        if (IsBuiltInCategory(newName))
            return $"{newName} is reserved for the built-in fallback.";
        if (!IsKnownCategory(oldName))
            return $"There is no category called \"{oldName}\".";
        // A change of case only ("food" -> "Food") is allowed; anything else that matches is taken.
        var taken = AllCategoryNames().Concat(FinBud.Budget.Targets.Keys)
            .Where(n => n != oldName)
            .Any(n => string.Equals(n, newName, StringComparison.OrdinalIgnoreCase));
        if (taken)
            return AlreadyUsedMessage;

        string? backup = BackupCategoryFiles("rename", out var backupError);
        if (backup == null)
            return backupError;

        for (int i = 0; i < FilterConfigList.Count; i++)
        {
            if (FilterConfigList[i].EntityName == oldName)
            {
                var f = FilterConfigList[i];
                f.EntityName = newName;
                FilterConfigList[i] = f;
            }
        }
        foreach (var id in ManualOverrides.Where(p => p.Value == oldName).Select(p => p.Key).ToList())
            ManualOverrides[id] = newName;
        if (CategoryParents.Remove(oldName, out var parent))
            CategoryParents[newName] = parent;
        foreach (var child in CategoryParents.Where(p => p.Value == oldName).Select(p => p.Key).ToList())
            CategoryParents[child] = newName;
        int defined = DefinedCategories.IndexOf(oldName);
        if (defined >= 0)
            DefinedCategories[defined] = newName;
        if (FinBud.Budget.Targets.Remove(oldName, out var target))
            FinBud.Budget.Targets[newName] = target;

        return FinishEdit(oldName, newName, backup);
    }

    /// <summary>
    /// Delete a category. <paramref name="moveTo"/> = an existing category to merge into (filters and overrides are
    /// repointed, order kept), or null for "Uncategorised" (its filters and overrides are removed, so its rows fall
    /// through to the remaining filters, then OtherIncome/OtherDebit). Its children move up to its parent; its budget
    /// target is dropped. Returns "" on success, else an error; on a validation or backup error nothing changes.
    /// </summary>
    public static string DeleteCategory(string name, string? moveTo)
    {
        EnsureCategoryDataLoaded();
        name ??= "";
        if (moveTo != null && moveTo.Trim() == "")
            moveTo = null;
        if (IsBuiltInCategory(name))
            return $"{name} is a built-in fallback and can't be deleted.";
        if (!IsKnownCategory(name))
            return $"There is no category called \"{name}\".";
        if (moveTo != null)
        {
            if (moveTo == name)
                return "Pick a different category to move its transactions to.";
            if (!IsKnownCategory(moveTo))
                return $"There is no category called \"{moveTo}\".";
            if (CategoryPath(moveTo).Contains(name))
                return $"\"{moveTo}\" is inside \"{name}\"; pick a category outside it.";
        }

        string? backup = BackupCategoryFiles("delete", out var backupError);
        if (backup == null)
            return backupError;

        if (moveTo != null)
        {
            for (int i = 0; i < FilterConfigList.Count; i++)
            {
                if (FilterConfigList[i].EntityName == name)
                {
                    var f = FilterConfigList[i];
                    f.EntityName = moveTo;
                    FilterConfigList[i] = f;
                }
            }
            foreach (var id in ManualOverrides.Where(p => p.Value == name).Select(p => p.Key).ToList())
                ManualOverrides[id] = moveTo;
        }
        else
        {
            FilterConfigList.RemoveAll(f => f.EntityName == name);
            foreach (var id in ManualOverrides.Where(p => p.Value == name).Select(p => p.Key).ToList())
                ManualOverrides.Remove(id);
        }

        CategoryParents.TryGetValue(name, out var parent);
        foreach (var child in CategoryParents.Where(p => p.Value == name).Select(p => p.Key).ToList())
        {
            if (parent != null)
                CategoryParents[child] = parent;
            else
                CategoryParents.Remove(child);
        }
        CategoryParents.Remove(name);
        DefinedCategories.Remove(name);
        FinBud.Budget.Targets.Remove(name);

        return FinishEdit(name, null, backup);
    }

    /// <summary>Save the four files, recategorise loaded rows, tell the windows. Reports a save failure honestly.</summary>
    private static string FinishEdit(string oldName, string? newName, string backup)
    {
        LastBackupFolder = Path.GetFileName(backup);
        bool saved = SerialiseConfigs();
        saved &= SaveOverrides();
        saved &= SaveCategories();
        saved &= FinBud.Budget.Save();

        Recategorise();
        CategoryEdited?.Invoke(oldName, newName);

        if (saved)
            return "";
        string message = $"The change was made in FinBud but not every file could be saved. Your previous files are in backups/{LastBackupFolder}.";
        SafeFile.Warn(message, SafeFile.WarningDetail);
        return message;
    }

    /// <summary>Categories a deleted category's transactions can move to: every other category except its descendants.</summary>
    public static List<string> MoveToOptions(string name)
    {
        EnsureCategoryDataLoaded();
        return CategoryTree().Select(t => t.Name).Where(n => !CategoryPath(n).Contains(name)).ToList();
    }

    /// <summary>Re-run categorisation for every loaded row (overrides first, then filters, then Other*).</summary>
    public static void Recategorise()
    {
        var rows = RawTransactions.Values.ToArray();
        KeyMap.Clear();
        DatabaseItems.Clear();
        CreateDatabase(rows);
    }
}
