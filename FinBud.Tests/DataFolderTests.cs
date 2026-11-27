using FinBud;
using Newtonsoft.Json;
using Xunit;

namespace FinBud.Tests;

/// <summary>The per-user data folder and the one-time migration. Temp folders only: never the real home.</summary>
public class DataFolderTests : DatabaseTestBase, IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "finbud-test-datafolder-" + Guid.NewGuid().ToString("N"));
    private readonly string _root, _cwd, _app;
    private readonly StringWriter _log = new();

    public DataFolderTests()
    {
        _root = Path.Combine(_temp, "data", "FinBud");
        _cwd = Path.Combine(_temp, "cwd");
        _app = Path.Combine(_temp, "app");
        Directory.CreateDirectory(_cwd);
        Directory.CreateDirectory(_app);
    }

    void IDisposable.Dispose()
    {
        try { Directory.Delete(_temp, recursive: true); } catch (IOException) { }
        base.Dispose();
    }

    private static string Write(string folder, string name, string text)
    {
        string p = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, text);
        return p;
    }

    private bool Migrate(out string error) => DataFolder.Migrate(_root, new[] { _cwd, _app }, _log, out error);

    /// <summary>Every file under a folder with its contents and timestamp, to show originals are untouched.</summary>
    private static Dictionary<string, (string Text, DateTime Time)> Snapshot(string folder) =>
        Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .Where(f => new FileInfo(f).LinkTarget == null)   // links are checked separately
            .ToDictionary(f => Path.GetRelativePath(folder, f), f => (File.ReadAllText(f), File.GetLastWriteTimeUtc(f)));

    private static Func<string, string?> Env(params (string Key, string Value)[] vars) =>
        key => vars.FirstOrDefault(v => v.Key == key).Value;

    private static string Folder(Environment.SpecialFolder f) => f switch
    {
        Environment.SpecialFolder.ApplicationData => @"C:\Users\sample\AppData\Roaming",
        Environment.SpecialFolder.UserProfile => "/home/sample-from-profile",
        _ => "/unexpected",
    };

    [Fact]
    public void Linux_UsesXdgDataHome_WhenSetToAnAbsolutePath()
    {
        Assert.Equal(Path.Combine("/tmp/xdg-sample", "FinBud"),
            DataFolder.DefaultRoot(false, Env(("XDG_DATA_HOME", "/tmp/xdg-sample"), ("HOME", "/home/sample")), Folder));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("relative/xdg")]   // the XDG spec says relative paths are ignored
    public void Linux_DefaultsToLocalShare_UnderHome(string? xdg)
    {
        Assert.Equal(Path.Combine("/home/sample", ".local", "share", "FinBud"),
            DataFolder.DefaultRoot(false, Env(("XDG_DATA_HOME", xdg!), ("HOME", "/home/sample")), Folder));
    }

    [Fact]
    public void Linux_WithoutHome_UsesTheUserProfile()
    {
        Assert.Equal(Path.Combine("/home/sample-from-profile", ".local", "share", "FinBud"), DataFolder.DefaultRoot(false, Env(), Folder));
    }

    [Fact]
    public void Windows_UsesAppData_AndIgnoresXdg()
    {
        Assert.Equal(Path.Combine(@"C:\Users\sample\AppData\Roaming", "FinBud"),
            DataFolder.DefaultRoot(true, Env(("XDG_DATA_HOME", "/tmp/xdg-sample")), Folder));
    }

    [Fact]
    public void Use_PointsEveryFileAtTheDataFolder()
    {
        DataFolder.Use(_root);
        Assert.Equal(Path.Combine(_root, "configs.json"), DatabaseClass.ConfigsPath);
        Assert.Equal(Path.Combine(_root, "overrides.json"), DatabaseClass.OverridesPath);
        Assert.Equal(Path.Combine(_root, "categories.json"), DatabaseClass.CategoriesPath);
        Assert.Equal(Path.Combine(_root, "budget.json"), Budget.BudgetPath);
        Assert.Equal(Path.Combine(_root, "receipts.json"), Receipts.ReceiptsPath);
        Assert.Equal(Path.Combine(_root, "receipts"), Receipts.ImagesFolder);
        Assert.Equal(Path.Combine(_root, "imgui.ini"), DataFolder.ImGuiIniPath);
    }

    [Fact]
    public void CategoryBackups_GoInTheDataFolder()
    {
        DataFolder.Use(_root);
        Directory.CreateDirectory(_root);
        Write(_root, "configs.json", "[]");
        string? backup = DatabaseClass.BackupCategoryFiles("rename", out var error);
        Assert.Equal("", error);
        Assert.Equal(Path.Combine(_root, "backups"), Path.GetDirectoryName(backup));
        Assert.True(File.Exists(Path.Combine(backup!, "configs.json")));
    }

    [Fact]
    public void Migration_CopiesEverything_AndLeavesTheOriginalsAlone()
    {
        Write(_cwd, "configs.json", "[{\"entityName\":\"Groceries\"}]");
        Write(_cwd, "overrides.json", "{\"101\":\"Groceries\"}");
        Write(_cwd, "categories.json", "{}");
        Write(_cwd, "budget.json", "{}");
        Write(_cwd, "receipts.json", "{}");
        Write(_cwd, "imgui.ini", "[Window][Debug##Default]");
        Write(_cwd, Path.Combine("backups", "20261101-120000-rename", "configs.json"), "[]");
        Write(_cwd, Path.Combine("receipts", "shop-ab12cd34.png"), "png");
        Write(_cwd, "statement.csv", "not copied");
        var before = Snapshot(_cwd);

        Assert.True(Migrate(out var error), error);

        Assert.Equal(before, Snapshot(_cwd));
        var copied = Snapshot(_root).Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        Assert.Equal(new[]
        {
            Path.Combine("backups", "20261101-120000-rename", "configs.json"),
            "budget.json", "categories.json", "configs.json", "imgui.ini", "overrides.json",
            Path.Combine("receipts", "shop-ab12cd34.png"), "receipts.json",
        }.OrderBy(k => k, StringComparer.Ordinal), copied);
        Assert.Equal("{\"101\":\"Groceries\"}", File.ReadAllText(Path.Combine(_root, "overrides.json")));
        Assert.Contains("copied " + Path.Combine(_cwd, "configs.json"), _log.ToString());
        Assert.Empty(Directory.GetDirectories(_root, ".migrating-*"));
    }

    [Fact]
    public void Migration_FirstFolderFoundWins_PerFile()
    {
        Write(_cwd, "configs.json", "from cwd");
        Write(_app, "configs.json", "from app");
        Write(_app, "budget.json", "budget from app");
        Write(_app, Path.Combine("receipts", "a.png"), "png");

        Assert.True(Migrate(out var error), error);

        Assert.Equal("from cwd", File.ReadAllText(Path.Combine(_root, "configs.json")));
        Assert.Equal("budget from app", File.ReadAllText(Path.Combine(_root, "budget.json")));
        Assert.True(File.Exists(Path.Combine(_root, "receipts", "a.png")));
    }

    [Fact]
    public void Migration_DoesNothing_WhenEveryOldSettingsFileIsAlreadyHere()
    {
        Write(_root, "configs.json", "edited since");
        Write(_root, "overrides.json", "old");
        Write(_cwd, "configs.json", "old");
        Write(_cwd, "overrides.json", "old");
        Write(_cwd, "imgui.ini", "layout");   // not a settings file: no reason to look again

        Assert.True(Migrate(out _));

        Assert.Equal(new[] { "configs.json", "overrides.json" }, Snapshot(_root).Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal("edited since", File.ReadAllText(Path.Combine(_root, "configs.json")));
        Assert.Equal("", _log.ToString());
        Assert.Equal("", SafeFile.Warning);
    }

    [Fact]
    public void Migration_DoesNothing_OnceMarkedDone()
    {
        Write(_root, DataFolder.DoneMarker, "");
        Write(_root, "configs.json", "here");
        Write(_cwd, "overrides.json", "old");
        Write(_root, ".migrating-0123", "");   // even a leftover is left alone once done

        Assert.True(Migrate(out _));

        Assert.False(File.Exists(Path.Combine(_root, "overrides.json")));
        Assert.Equal("", _log.ToString());
    }

    [Fact]
    public void PartialSet_IsFinished_WithoutOverwriting()
    {
        // as if a start stopped after moving configs.json and part of receipts/ in
        Write(_root, "configs.json", "migrated");
        Write(_root, Path.Combine("receipts", "a.png"), "migrated a");
        Write(_cwd, "configs.json", "migrated");
        Write(_cwd, "overrides.json", "{\"7\":\"Sample\"}");
        Write(_cwd, "budget.json", "{}");
        Write(_cwd, Path.Combine("receipts", "a.png"), "old a");
        Write(_cwd, Path.Combine("receipts", "b.png"), "old b");
        var before = Snapshot(_cwd);

        Assert.True(Migrate(out var error), error);

        Assert.Equal(before, Snapshot(_cwd));
        Assert.Equal("migrated", File.ReadAllText(Path.Combine(_root, "configs.json")));
        Assert.Equal("{\"7\":\"Sample\"}", File.ReadAllText(Path.Combine(_root, "overrides.json")));
        Assert.Equal("{}", File.ReadAllText(Path.Combine(_root, "budget.json")));
        Assert.Equal("migrated a", File.ReadAllText(Path.Combine(_root, "receipts", "a.png")));
        Assert.Equal("old b", File.ReadAllText(Path.Combine(_root, "receipts", "b.png")));
        Assert.Contains("finishing an earlier migration", _log.ToString());
        Assert.Equal("", SafeFile.Warning);   // configs.json is the same in both
        Assert.Empty(Directory.GetDirectories(_root, ".migrating-*"));
    }

    [Fact]
    public void PartialSet_WithADifferentSettingsFileHere_KeepsIt_AndSaysSo()
    {
        Write(_root, "configs.json", "saved by this FinBud");
        Write(_cwd, "configs.json", "older filters");
        Write(_cwd, "overrides.json", "{}");

        Assert.True(Migrate(out var error), error);

        Assert.Equal("saved by this FinBud", File.ReadAllText(Path.Combine(_root, "configs.json")));
        Assert.True(File.Exists(Path.Combine(_root, "overrides.json")));
        Assert.Contains("configs.json", SafeFile.Warning);
        Assert.Contains("Nothing was overwritten", SafeFile.Warning);
        Assert.Contains(Path.Combine(_cwd, "configs.json"), SafeFile.WarningDetail);
    }

    [Fact]
    public void LeftoverStaging_WithACompleteCopy_IsMovedIn_WithoutOverwriting()
    {
        // a start that stopped between moves: configs.json already moved, the rest still staged
        Write(_root, "configs.json", "moved");
        string staging = Path.Combine(_root, ".migrating-abc");
        Write(staging, ".copied", "");
        Write(staging, "overrides.json", "{\"7\":\"Sample\"}");
        Write(staging, Path.Combine("receipts", "a.png"), "png");
        Write(_cwd, "configs.json", "moved");   // old folder still there; nothing else missing

        Assert.True(Migrate(out var error), error);

        Assert.False(Directory.Exists(staging));
        Assert.Equal("moved", File.ReadAllText(Path.Combine(_root, "configs.json")));
        Assert.Equal("{\"7\":\"Sample\"}", File.ReadAllText(Path.Combine(_root, "overrides.json")));
        Assert.True(File.Exists(Path.Combine(_root, "receipts", "a.png")));
        Assert.Contains("finished an interrupted migration", _log.ToString());
    }

    [Fact]
    public void LeftoverStaging_FromAnUnfinishedCopy_IsRemoved_AndMigrationRunsAgain()
    {
        string staging = Path.Combine(_root, ".migrating-abc");
        Write(staging, "configs.json", "half");   // no .copied: the copy never finished
        Write(_cwd, "configs.json", "old filters");
        Write(_cwd, "overrides.json", "{}");

        Assert.True(Migrate(out var error), error);

        Assert.False(Directory.Exists(staging));
        Assert.Equal("old filters", File.ReadAllText(Path.Combine(_root, "configs.json")));
        Assert.True(File.Exists(Path.Combine(_root, "overrides.json")));
    }

    [Fact]
    public void AfterAFailedStart_TheAppsOwnSaves_DoNotBlockTheUsersSettings()
    {
        Write(_cwd, "configs.json", "older filters");
        Write(_cwd, "overrides.json", "{\"7\":\"Sample\"}");
        string broken = Path.Combine(_cwd, "backups", "broken.json");
        Directory.CreateDirectory(Path.GetDirectoryName(broken)!);
        File.CreateSymbolicLink(broken, Path.Combine(_temp, "nowhere.json"));

        DataFolder.Initialise(_root, new[] { _cwd }, _log);
        Assert.Contains("try again next start", SafeFile.Warning);
        Assert.False(File.Exists(Path.Combine(_root, DataFolder.DoneMarker)));
        File.WriteAllText(DatabaseClass.ConfigsPath, "defaults saved by this session");

        File.Delete(broken);   // the cause is fixed
        SafeFile.ClearWarning();
        DataFolder.Initialise(_root, new[] { _cwd }, _log);

        Assert.Equal("{\"7\":\"Sample\"}", File.ReadAllText(Path.Combine(_root, "overrides.json")));
        Assert.Equal("defaults saved by this session", File.ReadAllText(Path.Combine(_root, "configs.json")));
        Assert.Contains("configs.json", SafeFile.Warning);   // told where the older filters are
        Assert.Contains(Path.Combine(_cwd, "configs.json"), SafeFile.WarningDetail);
        Assert.True(File.Exists(Path.Combine(_root, DataFolder.DoneMarker)));
        Assert.Equal("older filters", File.ReadAllText(Path.Combine(_cwd, "configs.json")));
    }

    [Fact]
    public void Migration_DoesNothing_WithoutAnyOldSettingsFile()
    {
        Write(_cwd, "imgui.ini", "layout only");
        Write(_cwd, Path.Combine("receipts", "a.png"), "png");

        Assert.True(Migrate(out _));

        Assert.False(Directory.Exists(_root) && Directory.EnumerateFileSystemEntries(_root).Any());
    }

    [Fact]
    public void Migration_SkipsTheDataFolderItself_AsASource()
    {
        Directory.CreateDirectory(_root);
        Assert.True(DataFolder.Migrate(_root, new[] { _root, _root + Path.DirectorySeparatorChar }, _log, out _));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_root));
    }

    [Fact]
    public void Migration_RewritesImagePaths_InsideTheOldReceiptsFolder_Only()
    {
        string oldPng = Write(_cwd, Path.Combine("receipts", "cafe-0011aabb.png"), "png");
        string nested = Write(_cwd, Path.Combine("receipts", "2026", "shop-22ccdd33.png"), "png");
        string elsewhere = Write(_temp, Path.Combine("photos", "shop.png"), "png");
        string originalJpeg = Path.Combine(_temp, "photos", "cafe.jpg");
        var data = new ReceiptsFile();
        data.Receipts[1] = new ReceiptRecord { ImagePath = oldPng, OriginalPath = originalJpeg, Store = "SAMPLE CAFE" };
        data.Receipts[2] = new ReceiptRecord { ImagePath = nested };
        data.Receipts[3] = new ReceiptRecord { ImagePath = elsewhere };
        data.Receipts[4] = new ReceiptRecord { ImagePath = null, Notes = "notes only" };
        data.Receipts[5] = new ReceiptRecord { ImagePath = Path.Combine(_cwd, "receipts-old", "x.png") };   // similar prefix, different folder
        string json = JsonConvert.SerializeObject(data, Formatting.Indented);
        Write(_cwd, "receipts.json", json);

        Assert.True(Migrate(out var error), error);

        Assert.Equal(json, File.ReadAllText(Path.Combine(_cwd, "receipts.json")));   // original untouched
        var migrated = JsonConvert.DeserializeObject<ReceiptsFile>(File.ReadAllText(Path.Combine(_root, "receipts.json")))!;
        Assert.Equal(Path.Combine(_root, "receipts", "cafe-0011aabb.png"), migrated.Receipts[1].ImagePath);
        Assert.Equal(originalJpeg, migrated.Receipts[1].OriginalPath);
        Assert.Equal("SAMPLE CAFE", migrated.Receipts[1].Store);
        Assert.Equal(Path.Combine(_root, "receipts", "2026", "shop-22ccdd33.png"), migrated.Receipts[2].ImagePath);
        Assert.Equal(elsewhere, migrated.Receipts[3].ImagePath);
        Assert.Null(migrated.Receipts[4].ImagePath);
        Assert.Equal(Path.Combine(_cwd, "receipts-old", "x.png"), migrated.Receipts[5].ImagePath);
        Assert.True(File.Exists(migrated.Receipts[1].ImagePath));

        // and the app reads them from the new place
        DataFolder.Use(_root);
        Receipts.Reset();
        Assert.Equal(Path.Combine(_root, "receipts", "cafe-0011aabb.png"), Receipts.Get(1)!.ImagePath);
    }

    [Fact]
    public void Migration_CopiesACorruptReceiptsJsonAsIs()
    {
        Write(_cwd, "receipts.json", "{ not json");
        Write(_cwd, Path.Combine("receipts", "a.png"), "png");

        Assert.True(Migrate(out var error), error);

        Assert.Equal("{ not json", File.ReadAllText(Path.Combine(_root, "receipts.json")));
        Assert.Contains("could not be read", _log.ToString());
    }

    [Fact]
    public void Migration_CopyFailure_AbortsCleanly_AndDeletesNothing()
    {
        Write(_cwd, "configs.json", "[]");
        Write(_cwd, "overrides.json", "{}");
        Write(_cwd, Path.Combine("backups", "b1", "configs.json"), "[]");
        // a dangling link can't be copied, so the backups/ copy fails part-way
        File.CreateSymbolicLink(Path.Combine(_cwd, "backups", "b1", "zz-missing.json"), Path.Combine(_temp, "nowhere.json"));
        var before = Snapshot(_cwd);

        Assert.False(Migrate(out var error));

        Assert.NotEqual("", error);
        Assert.Equal(before, Snapshot(_cwd));
        Assert.NotNull(new FileInfo(Path.Combine(_cwd, "backups", "b1", "zz-missing.json")).LinkTarget);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_root));
        Assert.Contains("failed", _log.ToString());
    }

    [Fact]
    public void Migration_MoveFailure_RemovesOnlyItsOwnCopies()
    {
        Write(_cwd, "configs.json", "[]");
        Write(_cwd, Path.Combine("receipts", "a.png"), "png");
        Write(_root, "receipts", "a file where the receipts folder belongs");

        Assert.False(Migrate(out var error));

        Assert.Contains("is a file", error);
        Assert.Equal(new[] { "receipts" }, Snapshot(_root).Keys);
        Assert.Empty(Directory.GetDirectories(_root));
        Assert.True(File.Exists(Path.Combine(_cwd, "configs.json")));
        Assert.True(File.Exists(Path.Combine(_cwd, "receipts", "a.png")));
    }

    [Fact]
    public void Initialise_CreatesTheFolder_Migrates_AndUsesIt()
    {
        Write(_app, "configs.json", "[]");

        DataFolder.Initialise(_root, new[] { _cwd, _app }, _log);

        Assert.Equal(_root, DataFolder.Root);
        Assert.Equal(Path.Combine(_root, "configs.json"), DatabaseClass.ConfigsPath);
        Assert.True(File.Exists(DatabaseClass.ConfigsPath));
        Assert.Equal("", SafeFile.Warning);
    }

    [Fact]
    public void Initialise_FailedMigration_ShowsTheBanner_AndStartsWithDefaults()
    {
        Write(_cwd, "configs.json", "[]");
        Directory.CreateDirectory(Path.Combine(_cwd, "backups"));
        File.CreateSymbolicLink(Path.Combine(_cwd, "backups", "broken.json"), Path.Combine(_temp, "nowhere.json"));

        DataFolder.Initialise(_root, new[] { _cwd, _app }, _log);

        Assert.Contains("uses the default filters and no saved categories", SafeFile.Warning);
        Assert.False(File.Exists(Path.Combine(_root, DataFolder.DoneMarker)));
        Assert.False(File.Exists(Path.Combine(_root, "categories.json")));
        Assert.Equal(Path.Combine(_root, "configs.json"), DatabaseClass.ConfigsPath);
        Assert.False(File.Exists(DatabaseClass.ConfigsPath));
        Assert.True(File.Exists(Path.Combine(_cwd, "configs.json")));
    }
}
