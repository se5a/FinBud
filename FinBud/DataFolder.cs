using Newtonsoft.Json;

namespace FinBud;

/// <summary>
/// FinBud's per-user data folder: Linux ~/.local/share/FinBud (or $XDG_DATA_HOME/FinBud), Windows %APPDATA%\FinBud.
/// Every runtime file lives there: configs.json, overrides.json, categories.json, budget.json, receipts.json,
/// imgui.ini, backups/ and receipts/. On first use, files from an older FinBud that wrote to the working directory
/// (or next to the executable) are copied in once; the originals are never changed or deleted. No ImGui.
/// </summary>
public static class DataFolder
{
    public const string AppFolderName = "FinBud";

    /// <summary>The JSON settings files; migration copies everything when the data folder has none of these.</summary>
    public static readonly string[] SettingsFiles = { "configs.json", "overrides.json", "categories.json", "budget.json", "receipts.json" };

    /// <summary>Everything copied by the migration: the settings files, imgui.ini, and the backups/ and receipts/ folders.</summary>
    public static readonly string[] MigratedFiles = SettingsFiles.Append("imgui.ini").ToArray();
    public static readonly string[] MigratedFolders = { "backups", "receipts" };

    /// <summary>The folder in use (set by <see cref="Use"/>); "" before that.</summary>
    public static string Root { get; private set; } = "";

    /// <summary>Where ImGui keeps window positions.</summary>
    public static string ImGuiIniPath => Path.Combine(Root, "imgui.ini");

    /// <summary>
    /// The data folder for this OS. Windows: ApplicationData (%APPDATA%)\FinBud. Elsewhere: $XDG_DATA_HOME/FinBud when
    /// XDG_DATA_HOME is set to an absolute path, otherwise ~/.local/share/FinBud. The lookups are passed in for tests.
    /// </summary>
    public static string DefaultRoot(bool isWindows, Func<string, string?> getEnv, Func<Environment.SpecialFolder, string> getFolder)
    {
        if (isWindows)
            return Path.Combine(getFolder(Environment.SpecialFolder.ApplicationData), AppFolderName);
        string? xdg = getEnv("XDG_DATA_HOME");
        if (!string.IsNullOrWhiteSpace(xdg) && Path.IsPathRooted(xdg))
            return Path.Combine(xdg, AppFolderName);
        string home = getEnv("HOME") is { Length: > 0 } h ? h : getFolder(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".local", "share", AppFolderName);
    }

    public static string DefaultRoot() =>
        DefaultRoot(OperatingSystem.IsWindows(), Environment.GetEnvironmentVariable, Environment.GetFolderPath);

    /// <summary>Point every FinBud file path at <paramref name="root"/> (the folder is not created here).</summary>
    public static void Use(string root)
    {
        Root = Path.GetFullPath(root);
        DatabaseClass.ConfigsPath = Path.Combine(Root, "configs.json");
        DatabaseClass.OverridesPath = Path.Combine(Root, "overrides.json");
        DatabaseClass.CategoriesPath = Path.Combine(Root, "categories.json");
        Budget.BudgetPath = Path.Combine(Root, "budget.json");
        Receipts.ReceiptsPath = Path.Combine(Root, "receipts.json");
        // backups/ (CategoryEdit) and receipts/ (Receipts.ImagesFolder) sit next to configs.json and receipts.json.
    }

    /// <summary>
    /// App startup: create the data folder, migrate old files once, and point every path at it. Problems are shown
    /// with the non-blocking warning banner; nothing outside the data folder is ever changed.
    /// </summary>
    public static void Initialise(string root, IEnumerable<string> oldFolders, TextWriter log)
    {
        try
        {
            Directory.CreateDirectory(root);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            SafeFile.Warn($"Could not create the FinBud data folder {root}; changes may not be saved.", e.Message);
        }
        if (!Migrate(root, oldFolders, log, out var error))
        {
            // No seed here: the user has settings that will be copied next start.
            SafeFile.Warn("Could not copy your settings from an older FinBud folder, so this session uses the default filters "
                + "and no saved categories. FinBud will try again next start. Nothing was deleted.", error);
        }
        else
        {
            DefaultSeed.WriteIfFresh(root, log);   // a new user: nothing migrated and no settings files yet
            MarkDone(root);
        }
        Use(root);
    }

    /// <summary>Startup with the real folders: the per-user folder, migrating from the working directory then the app folder.</summary>
    public static void Initialise() =>
        Initialise(DefaultRoot(), new[] { Environment.CurrentDirectory, AppContext.BaseDirectory }, Console.Out);

    /// <summary>Written to the data folder once migration (or the first start of a new user) is settled; after that the
    /// old folders are never looked at again.</summary>
    public const string DoneMarker = ".migration-done";

    /// <summary>Written inside a staging folder once every copy is in it, so an interrupted move can be resumed.</summary>
    private const string CopiedMarker = ".copied";
    private const string StagingPrefix = ".migrating-";

    /// <summary>
    /// Copy an older FinBud's files into <paramref name="root"/>, until <see cref="DoneMarker"/> is there. For each file
    /// and folder the first old folder that has it wins, and nothing already in root is ever overwritten:
    /// - root has none of the <see cref="SettingsFiles"/>: everything is copied (the one-time migration).
    /// - root has some, and an old folder has settings files missing here: the missing items are copied and existing
    ///   folders get only their missing files (an unfinished migration). A settings file that exists in both but differs
    ///   is kept as it is and named in the warning banner.
    /// - a leftover staging folder whose copy had finished is moved in the same way; one whose copy hadn't is removed.
    /// Copies go to a staging folder inside root first and are moved into place only when all of them copied; a failure
    /// removes only our own copies. receipts.json ImagePath values inside the old receipts/ folder are rewritten to the
    /// new one. Returns false with <paramref name="error"/> on failure.
    /// </summary>
    public static bool Migrate(string root, IEnumerable<string> oldFolders, TextWriter log, out string error)
    {
        error = "";
        root = Path.GetFullPath(root);
        if (File.Exists(Path.Combine(root, DoneMarker)))
            return true;
        try
        {
            ResumeStaging(root, log);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            error = e.Message;
            log.WriteLine($"FinBud: could not finish an earlier migration into {root}: {e.Message}");
            return false;
        }
        bool fresh = !SettingsFiles.Any(f => Exists(Path.Combine(root, f)));

        var sources = oldFolders.Where(f => !string.IsNullOrWhiteSpace(f))
            .Select(f => Path.TrimEndingDirectorySeparator(Path.GetFullPath(f)))
            .Where(f => !SamePath(f, root))
            .Distinct(PathComparer).ToList();

        // name -> the old folder it comes from (first found wins); only files missing here
        var files = new List<(string Name, string From)>();
        var conflicts = new List<string>();
        foreach (var name in MigratedFiles)
        {
            if (sources.FirstOrDefault(s => File.Exists(Path.Combine(s, name))) is not { } from)
                continue;
            string target = Path.Combine(root, name);
            if (!Exists(target))
                files.Add((name, from));
            else if (SettingsFiles.Contains(name) && File.Exists(target)
                     && !SameContent(target, Path.Combine(from, name)))
                conflicts.Add(Path.Combine(from, name));
        }
        if (!files.Any(f => SettingsFiles.Contains(f.Name)))
            return true;   // nothing from an older FinBud, or every settings file is already here
        var folders = new List<(string Name, string From)>();
        foreach (var name in MigratedFolders)
            if (sources.FirstOrDefault(s => Directory.Exists(Path.Combine(s, name))) is { } from)
                folders.Add((name, from));

        string staging = Path.Combine(root, StagingPrefix + Guid.NewGuid().ToString("N"));
        var moved = new List<string>();
        try
        {
            Directory.CreateDirectory(staging);
            foreach (var (name, from) in files)
                File.Copy(Path.Combine(from, name), Path.Combine(staging, name));
            foreach (var (name, from) in folders)
                CopyFolder(Path.Combine(from, name), Path.Combine(staging, name));

            var receiptsFrom = folders.FirstOrDefault(f => f.Name == "receipts").From;
            if (receiptsFrom != null && files.Any(f => f.Name == "receipts.json"))
                RewriteReceiptPaths(Path.Combine(staging, "receipts.json"), Path.Combine(receiptsFrom, "receipts"), Path.Combine(root, "receipts"), log);
            File.WriteAllText(Path.Combine(staging, CopiedMarker), "");

            MoveStaged(staging, root, moved);
            Directory.Delete(staging, recursive: true);   // only copies of things already here are left
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Only our own copies are removed: the staging folder and anything already moved out of it.
            foreach (var path in Enumerable.Reverse(moved))
                TryDelete(path);
            TryDelete(staging);
            error = e.Message;
            log.WriteLine($"FinBud: migration to {root} failed, nothing kept: {e.Message}");
            return false;
        }

        string kind = fresh ? "copied" : "copied (finishing an earlier migration)";
        foreach (var (name, from) in files)
            log.WriteLine($"FinBud: {kind} {Path.Combine(from, name)} -> {Path.Combine(root, name)}");
        foreach (var (name, from) in folders)
            log.WriteLine($"FinBud: {kind} missing files from {Path.Combine(from, name)}{Path.DirectorySeparatorChar} -> {Path.Combine(root, name)}{Path.DirectorySeparatorChar}");
        if (conflicts.Count > 0)
        {
            string names = string.Join(", ", conflicts.Select(Path.GetFileName));
            log.WriteLine($"FinBud: kept the data folder's own {names}; older copies not copied: {string.Join(", ", conflicts)}");
            SafeFile.Warn($"FinBud kept its own {names} and did not copy the older version from {Path.GetDirectoryName(conflicts[0])}. Nothing was overwritten or deleted.",
                string.Join("\n", conflicts));
        }
        return true;
    }

    /// <summary>Write <see cref="DoneMarker"/> so the old folders are not looked at again. A failure only means another look next start.</summary>
    public static void MarkDone(string root)
    {
        try
        {
            File.WriteAllText(Path.Combine(root, DoneMarker), "FinBud has finished copying settings from older folders.\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { }
    }

    /// <summary>A staging folder left by an interrupted start: finish moving it if its copy was complete, else remove it.</summary>
    private static void ResumeStaging(string root, TextWriter log)
    {
        if (!Directory.Exists(root))
            return;
        foreach (var staging in Directory.GetDirectories(root, StagingPrefix + "*").OrderBy(d => d, StringComparer.Ordinal))
        {
            if (File.Exists(Path.Combine(staging, CopiedMarker)))
            {
                var moved = new List<string>();
                MoveStaged(staging, root, moved);
                foreach (var path in moved)
                    log.WriteLine($"FinBud: finished an interrupted migration: {path}");
            }
            else
                log.WriteLine($"FinBud: removed an incomplete migration copy {staging}");
            Directory.Delete(staging, recursive: true);
        }
    }

    /// <summary>Move everything from staging into root without overwriting: a file or folder already here is skipped,
    /// an existing folder only gets its missing files. A file where a folder belongs (or the reverse) is an error.</summary>
    private static void MoveStaged(string staging, string root, List<string> moved)
    {
        foreach (var entry in Directory.GetFileSystemEntries(staging))
            if (Path.GetFileName(entry) != CopiedMarker)
                MoveInto(entry, Path.Combine(root, Path.GetFileName(entry)), moved);
    }

    private static void MoveInto(string source, string target, List<string> moved)
    {
        if (Directory.Exists(source))
        {
            if (File.Exists(target))
                throw new IOException($"{target} is a file, but the migration has a folder for it.");
            if (!Directory.Exists(target))
            {
                Directory.Move(source, target);
                moved.Add(target);
                return;
            }
            foreach (var entry in Directory.GetFileSystemEntries(source))
                MoveInto(entry, Path.Combine(target, Path.GetFileName(entry)), moved);
            return;
        }
        if (Directory.Exists(target))
            throw new IOException($"{target} is a folder, but the migration has a file for it.");
        if (File.Exists(target))
            return;   // never overwrite
        File.Move(source, target);
        moved.Add(target);
    }

    /// <summary>Same bytes? An unreadable file counts as the same (nothing to report; the copy would fail anyway).</summary>
    private static bool SameContent(string a, string b)
    {
        try
        {
            return File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return true;
        }
    }

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    /// <summary>Point ImagePath values inside <paramref name="oldFolder"/> at the same file in <paramref name="newFolder"/>.</summary>
    private static void RewriteReceiptPaths(string receiptsJson, string oldFolder, string newFolder, TextWriter log)
    {
        ReceiptsFile? data;
        try
        {
            data = JsonConvert.DeserializeObject<ReceiptsFile>(File.ReadAllText(receiptsJson));
        }
        catch (JsonException e)
        {
            // Copied as-is; loading it later sets it aside as corrupt with the usual warning.
            log.WriteLine($"FinBud: receipts.json could not be read, so its image paths were not updated: {e.Message}");
            return;
        }
        if (data?.Receipts == null)
            return;
        string prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(oldFolder)) + Path.DirectorySeparatorChar;
        int changed = 0;
        foreach (var r in data.Receipts.Values)
        {
            if (r?.ImagePath is not { Length: > 0 } path || !Path.IsPathRooted(path))
                continue;
            string full = Path.GetFullPath(path);
            if (full.StartsWith(prefix, PathComparison))
            {
                r.ImagePath = Path.Combine(newFolder, full[prefix.Length..]);
                changed++;
            }
        }
        if (changed > 0)
            File.WriteAllText(receiptsJson, JsonConvert.SerializeObject(data, Formatting.Indented));
    }

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(from))
            CopyFolder(dir, Path.Combine(to, Path.GetFileName(dir)));
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
            else if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static StringComparison PathComparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    private static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static bool SamePath(string a, string b) => PathComparer.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b));
}
