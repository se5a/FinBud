using Newtonsoft.Json;

/// <summary>
/// Manual overrides: rows the user moved by hand (row combo or the hint bar's Apply), keyed by ASB
/// UniqueID. They win over the filters and are saved to overrides.json in the working directory
/// (next to configs.json), so they survive a restart or re-import.
/// </summary>
public static partial class DatabaseClass
{
    /// <summary>ASB UniqueID -> category the user moved it to.</summary>
    public static Dictionary<int, string> ManualOverrides = new();

    /// <summary>Where overrides are saved; same working-directory convention as configs.json.</summary>
    public static string OverridesPath = "overrides.json";

    private static bool _overridesLoaded;

    /// <summary>Forget all overrides in memory and load them again from <see cref="OverridesPath"/> on next use.</summary>
    public static void ResetOverrides()
    {
        ManualOverrides.Clear();
        _overridesLoaded = false;
    }

    public static void EnsureOverridesLoaded()
    {
        if (_overridesLoaded)
            return;
        LoadOverrides();
    }

    /// <summary>
    /// Load overrides; a missing file gives an empty set. An unreadable or corrupt file is copied aside
    /// (path.corrupt-&lt;timestamp&gt;) with a warning, then treated as empty (never throws).
    /// </summary>
    public static void LoadOverrides()
    {
        _overridesLoaded = true;
        ManualOverrides = new Dictionary<int, string>();
        try
        {
            if (!File.Exists(OverridesPath))
                return;
            var loaded = JsonConvert.DeserializeObject<Dictionary<int, string>>(File.ReadAllText(OverridesPath));
            if (loaded == null)
                return;
            foreach (var (id, category) in loaded)
            {
                if (!string.IsNullOrWhiteSpace(category))
                    ManualOverrides[id] = category;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // Keep the unreadable file aside so the next save can't wipe it, and tell the user.
            SafeFile.PreserveCorrupt(OverridesPath, e.Message);
            ManualOverrides = new Dictionary<int, string>();
        }
    }

    /// <summary>Write overrides to <see cref="OverridesPath"/> safely. Returns false (with a warning) if it couldn't be saved.</summary>
    public static bool SaveOverrides()
    {
        return SafeFile.Save(OverridesPath, JsonConvert.SerializeObject(
            new SortedDictionary<int, string>(ManualOverrides), Formatting.Indented));
    }

    public static bool HasOverride(int id)
    {
        EnsureOverridesLoaded();
        return ManualOverrides.ContainsKey(id);
    }

    /// <summary>
    /// Remember that <paramref name="tx"/> was moved by hand to <paramref name="category"/>; if that is what
    /// the filters would give anyway, drop the override instead. Doesn't save.
    /// </summary>
    public static void RecordOverride(RawTransactions tx, string category)
    {
        EnsureOverridesLoaded();
        if (FilterCategoryFor(tx) == category)
            ManualOverrides.Remove(tx.UniqueID);
        else
            ManualOverrides[tx.UniqueID] = category;
    }

    /// <summary>A user-initiated move (row combo): move the row, record the override, save immediately.</summary>
    public static void MoveByHand(RawTransactions tx, string from, string to)
    {
        if (from == to)
            return;
        MoveItemInDatabase(tx, from, to);
        if (KeyMap.TryGetValue(tx.UniqueID, out var now) && now == to)
        {
            RecordOverride(tx, to);
            SaveOverrides();
        }
    }

    /// <summary>"Reset to filter": drop the row's override, move it to what the filters give, save. Returns the category.</summary>
    public static string ResetToFilter(int id)
    {
        EnsureOverridesLoaded();
        if (!RawTransactions.TryGetValue(id, out var tx))
            return "";
        string target = FilterCategoryFor(tx);
        if (KeyMap.TryGetValue(id, out var from) && from != target)
            MoveItemInDatabase(tx, from, target);
        if (ManualOverrides.Remove(id))
            SaveOverrides();
        return target;
    }
}
