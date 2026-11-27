using Xunit;

namespace FinBud.Tests;

/// <summary>Safe saving (tmp + replace + .bak) and keeping corrupt files aside. Synthetic data only.</summary>
public class SafeFileTests : DatabaseTestBase, IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "finbud-safefile-" + Guid.NewGuid().ToString("N"));

    public SafeFileTests()
    {
        Directory.CreateDirectory(_dir);
        DatabaseClass.OverridesPath = Path.Combine(_dir, "overrides.json");
        DatabaseClass.CategoriesPath = Path.Combine(_dir, "categories.json");
    }

    void IDisposable.Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
        Dispose();
    }

    private string[] CorruptCopies(string name) => Directory.GetFiles(_dir, name + ".corrupt-*");

    [Fact]
    public void Save_NewFile_WritesIt_AndLeavesNoTmp()
    {
        string path = Path.Combine(_dir, "a.json");
        Assert.True(SafeFile.Save(path, "{\"x\":1}"));
        Assert.Equal("{\"x\":1}", File.ReadAllText(path));
        Assert.False(File.Exists(path + ".tmp"));
        Assert.False(File.Exists(path + ".bak"));   // nothing to back up the first time
        Assert.Equal("", SafeFile.Warning);
    }

    [Fact]
    public void Save_ExistingFile_KeepsPreviousVersionAsBak()
    {
        string path = Path.Combine(_dir, "a.json");
        SafeFile.Save(path, "first");
        Assert.True(SafeFile.Save(path, "second"));
        Assert.Equal("second", File.ReadAllText(path));
        Assert.Equal("first", File.ReadAllText(path + ".bak"));
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void Save_Failure_ReturnsFalse_Warns_CleansUpTmp_AndLeavesTargetAlone()
    {
        // The target is a directory, so the tmp file is written but can't be moved into place.
        string path = Path.Combine(_dir, "blocked.json");
        Directory.CreateDirectory(path);

        Assert.False(SafeFile.Save(path, "data"));

        Assert.False(File.Exists(path + ".tmp"));
        Assert.True(Directory.Exists(path));
        Assert.Contains("blocked.json", SafeFile.Warning);
        Assert.Contains("not saved", SafeFile.Warning);
        Assert.NotEqual("", SafeFile.WarningDetail);
    }

    [Fact]
    public void Save_IntoMissingFolder_ReturnsFalse_AndWarns()
    {
        string path = Path.Combine(_dir, "no-such-folder", "a.json");
        Assert.False(SafeFile.Save(path, "data"));
        Assert.NotEqual("", SafeFile.Warning);
    }

    [Fact]
    public void SaveOverrides_Failure_IsReported()
    {
        Directory.CreateDirectory(DatabaseClass.OverridesPath);
        DatabaseClass.LoadOverrides();
        DatabaseClass.ManualOverrides[1] = "Treats";
        Assert.False(DatabaseClass.SaveOverrides());
        Assert.Contains("overrides.json", SafeFile.Warning);
    }

    [Fact]
    public void SaveCategories_Failure_IsReported_ButTheChangeStaysInMemory()
    {
        Directory.CreateDirectory(DatabaseClass.CategoriesPath);
        DatabaseClass.LoadCategories();
        Assert.Equal("", DatabaseClass.AddCategory("Holidays"));
        Assert.Contains("categories.json", SafeFile.Warning);
        Assert.Contains("Holidays", DatabaseClass.DefinedCategories);
    }

    [Fact]
    public void CorruptOverrides_AreKeptAside_AndNotLostOnTheNextSave()
    {
        const string corrupt = "{ \"1001\": \"Treats\", oops";
        File.WriteAllText(DatabaseClass.OverridesPath, corrupt);

        DatabaseClass.LoadOverrides();
        Assert.Empty(DatabaseClass.ManualOverrides);
        Assert.Contains("overrides.json", SafeFile.Warning);
        var copies = CorruptCopies("overrides.json");
        Assert.Single(copies);
        Assert.Equal(corrupt, File.ReadAllText(copies[0]));

        // The next edit saves over the file, but the corrupt original is still there (twice over).
        var tx = Tx(1, "2023-06-01", -10m, payee: "MYSTERY SHOP");
        DatabaseClass.CreateDatabase(DatabaseClass.RawTransactions.Values.ToArray());
        DatabaseClass.MoveByHand(tx, DatabaseClass.OtherDebit, "Fun");

        Assert.Equal(corrupt, File.ReadAllText(copies[0]));
        Assert.Equal(corrupt, File.ReadAllText(DatabaseClass.OverridesPath + ".bak"));
        Assert.Contains("Fun", File.ReadAllText(DatabaseClass.OverridesPath));
    }

    [Fact]
    public void CorruptCategories_AreKeptAside_AndNotLostOnTheNextSave()
    {
        const string corrupt = "{\"Categories\": [\"Living\", ";
        File.WriteAllText(DatabaseClass.CategoriesPath, corrupt);

        DatabaseClass.LoadCategories();
        Assert.Empty(DatabaseClass.DefinedCategories);
        Assert.Contains("categories.json", SafeFile.Warning);
        var copies = CorruptCopies("categories.json");
        Assert.Single(copies);

        Assert.Equal("", DatabaseClass.AddCategory("Holidays"));

        Assert.Equal(corrupt, File.ReadAllText(copies[0]));
        Assert.Equal(corrupt, File.ReadAllText(DatabaseClass.CategoriesPath + ".bak"));
    }

    [Fact]
    public void PreserveCorrupt_TwiceInOneSecond_KeepsBothCopies()
    {
        string path = Path.Combine(_dir, "x.json");
        File.WriteAllText(path, "one");
        var first = SafeFile.PreserveCorrupt(path, "test");
        File.WriteAllText(path, "two");
        var second = SafeFile.PreserveCorrupt(path, "test");
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotEqual(first, second);
        Assert.Equal("one", File.ReadAllText(first!));
        Assert.Equal("two", File.ReadAllText(second!));
    }

    [Fact]
    public void MissingFile_IsNotTreatedAsCorrupt()
    {
        DatabaseClass.LoadOverrides();
        DatabaseClass.LoadCategories();
        Assert.Equal("", SafeFile.Warning);
        Assert.Empty(Directory.GetFiles(_dir));
    }
}
