using System.Reflection;
using Newtonsoft.Json;

namespace FinBud;

/// <summary>
/// The default categories and filters for a new user, shipped as embedded resources (Seed/seed-categories.json in
/// the categories.json shape, Seed/seed-filters.json in the configs.json shape). Names, nesting and national-chain
/// filters only: no amounts, targets or overrides. No ImGui.
/// </summary>
public static class DefaultSeed
{
    public const string CategoriesResource = "FinBud.Seed.seed-categories.json";
    public const string FiltersResource = "FinBud.Seed.seed-filters.json";

    public static string CategoriesJson => Read(CategoriesResource);
    public static string FiltersJson => Read(FiltersResource);

    /// <summary>A fresh copy of the default filters (case-insensitive, payee-only then memo-only).</summary>
    public static List<ItemConfig> Filters() =>
        JsonConvert.DeserializeObject<List<ItemConfig>>(FiltersJson) ?? new List<ItemConfig>();

    /// <summary>The default category names and child -> parent links.</summary>
    public static (List<string> Categories, Dictionary<string, string> Parents) Categories()
    {
        var file = JsonConvert.DeserializeObject<SeedCategories>(CategoriesJson) ?? new SeedCategories();
        return (file.Categories ?? new(), file.Parents ?? new());
    }

    /// <summary>
    /// Write configs.json and categories.json from the seed into <paramref name="root"/>, but only when it has none of
    /// the <see cref="DataFolder.SettingsFiles"/> (a new user with nothing migrated). Never overwrites a file.
    /// Returns true if the seed was written.
    /// </summary>
    public static bool WriteIfFresh(string root, TextWriter log)
    {
        if (DataFolder.SettingsFiles.Any(f => File.Exists(Path.Combine(root, f)) || Directory.Exists(Path.Combine(root, f))))
            return false;
        bool ok = SafeFile.Save(Path.Combine(root, "configs.json"), FiltersJson)
            && SafeFile.Save(Path.Combine(root, "categories.json"), CategoriesJson);
        log.WriteLine(ok ? $"FinBud: wrote the default categories and filters to {root}" : $"FinBud: could not write the default categories and filters to {root}");
        return ok;
    }

    private static string Read(string resource)
    {
        using var stream = typeof(DefaultSeed).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Missing embedded resource {resource}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private sealed class SeedCategories
    {
        public List<string>? Categories { get; set; }
        public Dictionary<string, string>? Parents { get; set; }
    }
}
