using Newtonsoft.Json;

namespace FinBud;

/// <summary>One receipt linked to a bank transaction. ImagePath is the absolute path the user picked (the image is
/// never copied or deleted); it may be null for a notes-only receipt.</summary>
public sealed class ReceiptRecord
{
    /// <summary>The image shown: a PNG (converted into receipts/ from a JPEG/BMP), or the original if it was a PNG or conversion failed.</summary>
    public string? ImagePath { get; set; }
    /// <summary>The file the user picked (never changed); lets the folder check treat a converted source as linked.</summary>
    public string? OriginalPath { get; set; }
    public string? Store { get; set; }
    public DateTime? Date { get; set; }
    public decimal? Total { get; set; }
    public string OcrText { get; set; } = "";
    public string Notes { get; set; } = "";
    public DateTime AddedAt { get; set; }
}

/// <summary>What receipts.json holds.</summary>
public sealed class ReceiptsFile
{
    /// <summary>ASB UniqueID -> receipt (kept across re-imports, like overrides).</summary>
    public SortedDictionary<int, ReceiptRecord> Receipts { get; set; } = new();
    /// <summary>Optional folder checked on startup and by File > Check receipt folder ("" = none).</summary>
    public string WatchedFolder { get; set; } = "";
    /// <summary>Images the user skipped, so the folder check doesn't offer them again.</summary>
    public SortedSet<string> SkippedImages { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>
/// Receipts linked to transactions, saved to receipts.json in the data folder (next to configs.json)
/// through <see cref="SafeFile"/>: a corrupt file is copied aside with the usual warning banner. No ImGui.
/// </summary>
public static class Receipts
{
    public static string ReceiptsPath = "receipts.json";

    /// <summary>Converted PNGs go in a receipts/ folder next to receipts.json.</summary>
    public static string ImagesFolder => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(ReceiptsPath))!, "receipts");

    public static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff", ".gif", ".webp" };

    private static ReceiptsFile _data = new();
    private static bool _loaded;

    public static IReadOnlyDictionary<int, ReceiptRecord> All { get { EnsureLoaded(); return _data.Receipts; } }
    public static string WatchedFolder { get { EnsureLoaded(); return _data.WatchedFolder; } }

    /// <summary>Forget everything in memory; reload from <see cref="ReceiptsPath"/> on next use.</summary>
    public static void Reset()
    {
        _data = new ReceiptsFile();
        _loaded = false;
    }

    public static void EnsureLoaded()
    {
        if (!_loaded)
            Load();
    }

    /// <summary>Load receipts.json; missing = empty. Corrupt or unreadable: copied aside with a warning, then empty.</summary>
    public static void Load()
    {
        _loaded = true;
        _data = new ReceiptsFile();
        try
        {
            if (!File.Exists(ReceiptsPath))
                return;
            var loaded = JsonConvert.DeserializeObject<ReceiptsFile>(File.ReadAllText(ReceiptsPath));
            if (loaded == null)
                return;
            _data.WatchedFolder = loaded.WatchedFolder ?? "";
            foreach (var (id, r) in loaded.Receipts ?? new())
                if (r != null)
                    _data.Receipts[id] = r;
            foreach (var p in loaded.SkippedImages ?? new())
                if (!string.IsNullOrWhiteSpace(p))
                    _data.SkippedImages.Add(p);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            SafeFile.PreserveCorrupt(ReceiptsPath, e.Message);
            _data = new ReceiptsFile();
        }
    }

    /// <summary>Save safely; false (with the warning banner) if it couldn't be saved.</summary>
    public static bool Save()
    {
        EnsureLoaded();
        return SafeFile.Save(ReceiptsPath, JsonConvert.SerializeObject(_data, Formatting.Indented));
    }

    public static bool Has(int id) => All.ContainsKey(id);

    public static ReceiptRecord? Get(int id) => All.TryGetValue(id, out var r) ? r : null;

    public static HashSet<int> LinkedIds() => All.Keys.ToHashSet();

    /// <summary>Link (or replace) the receipt for a transaction and save. Its image is no longer "skipped".</summary>
    public static bool Link(int id, ReceiptRecord receipt)
    {
        EnsureLoaded();
        if (receipt.AddedAt == default)
            receipt.AddedAt = DateTime.Now;
        _data.Receipts[id] = receipt;
        if (receipt.ImagePath != null)
            _data.SkippedImages.Remove(receipt.ImagePath);
        if (receipt.OriginalPath != null)
            _data.SkippedImages.Remove(receipt.OriginalPath);
        return Save();
    }

    /// <summary>Remove a transaction's receipt link and save. Never touches the image file.</summary>
    public static bool Remove(int id)
    {
        EnsureLoaded();
        return _data.Receipts.Remove(id) && Save();
    }

    public static bool MarkSkipped(string imagePath)
    {
        EnsureLoaded();
        return _data.SkippedImages.Add(Path.GetFullPath(imagePath)) ? Save() : true;
    }

    public static bool SetWatchedFolder(string folder)
    {
        EnsureLoaded();
        folder = string.IsNullOrWhiteSpace(folder) ? "" : Path.GetFullPath(folder);
        if (folder == _data.WatchedFolder)
            return true;
        _data.WatchedFolder = folder;
        return Save();
    }

    public static bool IsImage(string path) =>
        ImageExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Images directly in the watched folder that aren't linked to a receipt or skipped, by name.
    /// Empty when no folder is set; <paramref name="error"/> says why when the folder can't be read.
    /// </summary>
    public static List<string> NewImagesInWatchedFolder(out string error)
    {
        EnsureLoaded();
        error = "";
        string folder = _data.WatchedFolder;
        if (folder == "")
            return new List<string>();
        try
        {
            if (!Directory.Exists(folder))
            {
                error = "The receipt folder doesn't exist: " + folder;
                return new List<string>();
            }
            var linked = _data.Receipts.Values.SelectMany(r => new[] { r.ImagePath, r.OriginalPath })
                .Where(p => p != null).ToHashSet(StringComparer.Ordinal);
            return Directory.EnumerateFiles(folder)
                .Select(Path.GetFullPath)
                .Where(p => IsImage(p) && !linked.Contains(p) && !_data.SkippedImages.Contains(p))
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            error = "Could not read the receipt folder: " + e.Message;
            return new List<string>();
        }
    }
}
