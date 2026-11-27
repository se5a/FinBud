using Newtonsoft.Json;

/// <summary>
/// Nested categories: <see cref="CategoryParents"/> maps child -> parent, <see cref="DefinedCategories"/> lists
/// categories the user added (so they exist even with no rows). Saved to categories.json in the working
/// directory (next to configs.json). A category with no parent entry is top-level. Filters and overrides still
/// point at a single category name; the tree only affects how totals roll up and are shown.
/// </summary>
public static partial class DatabaseClass
{
    /// <summary>child -> parent.</summary>
    public static Dictionary<string, string> CategoryParents = new();

    /// <summary>Categories the user added in the Categories window (in the order added).</summary>
    public static List<string> DefinedCategories = new();

    public static string CategoriesPath = "categories.json";

    private static bool _categoriesLoaded;

    private sealed class CategoriesFile
    {
        public List<string>? Categories { get; set; }
        public Dictionary<string, string>? Parents { get; set; }
    }

    public static void ResetCategories()
    {
        CategoryParents.Clear();
        DefinedCategories.Clear();
        _categoriesLoaded = false;
    }

    public static void EnsureCategoriesLoaded()
    {
        if (!_categoriesLoaded)
            LoadCategories();
    }

    /// <summary>
    /// Load categories.json. A missing file gives no tree; a corrupt or unreadable one is copied aside
    /// (path.corrupt-&lt;timestamp&gt;) with a warning, then treated as empty (never throws). Parent links that would make
    /// a cycle or point at themselves are dropped on load.
    /// </summary>
    public static void LoadCategories()
    {
        _categoriesLoaded = true;
        CategoryParents = new Dictionary<string, string>();
        DefinedCategories = new List<string>();
        try
        {
            if (!File.Exists(CategoriesPath))
                return;
            var file = JsonConvert.DeserializeObject<CategoriesFile>(File.ReadAllText(CategoriesPath));
            if (file == null)
                return;
            foreach (var name in file.Categories ?? new List<string>())
            {
                if (!string.IsNullOrWhiteSpace(name) && !DefinedCategories.Contains(name.Trim()))
                    DefinedCategories.Add(name.Trim());
            }
            foreach (var (child, parent) in file.Parents ?? new Dictionary<string, string>())
            {
                if (string.IsNullOrWhiteSpace(child) || string.IsNullOrWhiteSpace(parent))
                    continue;
                if (ParentError(child.Trim(), parent.Trim()) == "")
                    CategoryParents[child.Trim()] = parent.Trim();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // Keep the unreadable file aside so the next save can't wipe it, and tell the user.
            SafeFile.PreserveCorrupt(CategoriesPath, e.Message);
            CategoryParents = new Dictionary<string, string>();
            DefinedCategories = new List<string>();
        }
    }

    /// <summary>Write categories.json safely. Returns false (with a warning) if it couldn't be saved.</summary>
    public static bool SaveCategories()
    {
        var file = new CategoriesFile
        {
            Categories = DefinedCategories.ToList(),
            Parents = new SortedDictionary<string, string>(CategoryParents).ToDictionary(p => p.Key, p => p.Value),
        };
        return SafeFile.Save(CategoriesPath, JsonConvert.SerializeObject(file, Formatting.Indented));
    }

    /// <summary>"" if <paramref name="child"/> may be put under <paramref name="parent"/>, else why not.</summary>
    private static string ParentError(string child, string parent)
    {
        if (string.Equals(child, parent, StringComparison.Ordinal))
            return "A category can't be its own parent.";
        // Walk up from the parent: if we reach the child, the link would make a cycle.
        var seen = new HashSet<string>();
        for (string? p = parent; p != null && seen.Add(p); p = CategoryParents.TryGetValue(p, out var up) ? up : null)
        {
            if (p == child)
                return $"\"{parent}\" is inside \"{child}\", so that would make a loop.";
        }
        return "";
    }

    /// <summary>
    /// Put <paramref name="child"/> under <paramref name="parent"/>, or make it top-level when parent is null/empty.
    /// Returns "" on success, else an error (self-parenting or a cycle) and nothing changes. Saves on success.
    /// </summary>
    public static string SetParent(string child, string? parent)
    {
        EnsureCategoriesLoaded();
        child = child?.Trim() ?? "";
        if (child == "")
            return "Pick a category.";
        if (string.IsNullOrWhiteSpace(parent))
        {
            if (CategoryParents.Remove(child))
                SaveCategories();
            return "";
        }
        parent = parent.Trim();
        string error = ParentError(child, parent);
        if (error != "")
            return error;
        CategoryParents[child] = parent;
        SaveCategories();
        return "";
    }

    /// <summary>
    /// Add a category (optionally under a parent) so it shows up even before any rows are in it.
    /// Returns "" on success, else an error. Saves on success.
    /// </summary>
    public static string AddCategory(string name, string? parent = null)
    {
        EnsureCategoriesLoaded();
        name = name?.Trim() ?? "";
        if (name == "")
            return "Enter a name.";
        if (DefinedCategories.Contains(name))
            return $"\"{name}\" already exists.";
        if (!string.IsNullOrWhiteSpace(parent))
        {
            string error = ParentError(name, parent.Trim());
            if (error != "")
                return error;
        }
        DefinedCategories.Add(name);
        if (!string.IsNullOrWhiteSpace(parent))
            CategoryParents[name] = parent.Trim();
        SaveCategories();
        return "";
    }

    public static string? ParentOf(string category)
    {
        EnsureCategoriesLoaded();
        return CategoryParents.TryGetValue(category, out var parent) ? parent : null;
    }

    /// <summary>Path from the top-level category down to <paramref name="category"/> (inclusive).</summary>
    public static List<string> CategoryPath(string category)
    {
        EnsureCategoriesLoaded();
        var path = new List<string> { category };
        var seen = new HashSet<string> { category };
        while (CategoryParents.TryGetValue(path[0], out var parent) && seen.Add(parent))
            path.Insert(0, parent);
        return path;
    }

    /// <summary>The top-level category <paramref name="category"/> rolls up to (itself if it has no parent).</summary>
    public static string RootOf(string category) => CategoryPath(category)[0];

    /// <summary>
    /// Every category name: ones with rows, every filter's, the two Other buckets, ones added in the Categories
    /// window and any named as a parent. Base order is the same as before (rows, then filters, then Other).
    /// </summary>
    public static List<string> AllCategoryNames()
    {
        EnsureCategoriesLoaded();
        var names = new List<string>();
        void Add(string? n)
        {
            if (!string.IsNullOrEmpty(n) && !names.Contains(n))
                names.Add(n);
        }
        foreach (var n in DatabaseItems.Keys) Add(n);
        foreach (var config in FilterConfigList) Add(config.EntityName);
        Add(OtherDebit);
        Add(OtherIncome);
        foreach (var n in DefinedCategories) Add(n);
        foreach (var p in CategoryParents.Values) Add(p);
        foreach (var c in CategoryParents.Keys) Add(c);
        return names;
    }

    /// <summary>Direct children of <paramref name="parent"/>, in <see cref="AllCategoryNames"/> order.</summary>
    public static List<string> ChildrenOf(string parent)
    {
        EnsureCategoriesLoaded();
        return AllCategoryNames().Where(n => CategoryParents.TryGetValue(n, out var p) && p == parent).ToList();
    }

    /// <summary>Categories that have at least one child (what the Sankey can break down).</summary>
    public static List<string> ParentsWithChildren()
    {
        EnsureCategoriesLoaded();
        return AllCategoryNames().Where(n => CategoryParents.ContainsValue(n)).ToList();
    }

    /// <summary>Every category in tree order (each parent followed by its subtree) with its depth (0 = top-level).</summary>
    public static List<(string Name, int Depth)> CategoryTree()
    {
        var all = AllCategoryNames();
        var result = new List<(string, int)>();
        var visited = new HashSet<string>();
        void Walk(string name, int depth)
        {
            if (!visited.Add(name))
                return;
            result.Add((name, depth));
            foreach (var child in all.Where(n => CategoryParents.TryGetValue(n, out var p) && p == name))
                Walk(child, depth + 1);
        }
        foreach (var name in all.Where(n => !CategoryParents.ContainsKey(n)))
            Walk(name, 0);
        // Anything unreachable (shouldn't happen: cycles are rejected) is shown top-level rather than lost.
        foreach (var name in all)
            Walk(name, 0);
        return result;
    }

    /// <summary>
    /// Totals for <paramref name="category"/> plus its whole subtree: count, total, date range and week average.
    /// <see cref="DatabaseItem.IDArray"/> holds only the rows assigned to the category itself.
    /// </summary>
    public static DatabaseItem Rollup(string category)
    {
        EnsureCategoriesLoaded();
        var result = new DatabaseItem { EntityName = category, IDArray = Array.Empty<int>() };
        bool any = false;
        foreach (var (name, item) in DatabaseItems)
        {
            if (!CategoryPath(name).Contains(category))
                continue;
            if (name == category)
                result.IDArray = item.IDArray;
            if (item.TotalCount == 0)
                continue;
            result.TotalCount += item.TotalCount;
            result.TotalAmount += item.TotalAmount;
            result.FirstDateTime = !any || item.FirstDateTime < result.FirstDateTime ? item.FirstDateTime : result.FirstDateTime;
            result.LastDateTime = !any || item.LastDateTime > result.LastDateTime ? item.LastDateTime : result.LastDateTime;
            any = true;
        }
        result.WeekAverage = any ? WeekAverage(result) : 0m;
        return result;
    }
}
