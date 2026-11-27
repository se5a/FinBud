using Xunit;

namespace FinBud.Tests;

/// <summary>Manual overrides (hand moves saved by UniqueID). Synthetic data only.</summary>
public class OverrideTests : DatabaseTestBase
{
    private static void Load() => DatabaseClass.CreateDatabase(DatabaseClass.RawTransactions.Values.ToArray());

    /// <summary>Put an override in place as if it had been loaded from overrides.json.</summary>
    private static void Preset(int id, string category)
    {
        DatabaseClass.EnsureOverridesLoaded();
        DatabaseClass.ManualOverrides[id] = category;
    }

    private static void ReimportSameRows()
    {
        var rows = DatabaseClass.RawTransactions.Values.ToList();
        DatabaseClass.Clear(); // keeps filters and overrides, like a restart that reads the same CSV again
        foreach (var r in rows)
            DatabaseClass.RawTransactions[r.UniqueID] = r;
        Load();
    }

    [Fact]
    public void MoveByHand_RecordsOverride_AndSavesImmediately()
    {
        var a = Tx(1, "2023-06-01", -10m, payee: "MYSTERY SHOP");
        Load();
        DatabaseClass.MoveByHand(a, DatabaseClass.OtherDebit, "Treats");

        Assert.Equal("Treats", DatabaseClass.KeyMap[1]);
        Assert.Equal("Treats", DatabaseClass.ManualOverrides[1]);
        Assert.True(File.Exists(OverridesFile));
        Assert.True(DatabaseClass.HasOverride(1));
        AssertConsistent();
    }

    [Fact]
    public void Override_SurvivesClearAndReimport()
    {
        var a = Tx(1, "2023-06-01", -10m, payee: "MYSTERY SHOP");
        Tx(2, "2023-06-02", -20m, payee: "MYSTERY SHOP");
        Load();
        DatabaseClass.MoveByHand(a, DatabaseClass.OtherDebit, "Treats");

        ReimportSameRows();

        Assert.Equal("Treats", DatabaseClass.KeyMap[1]);
        Assert.Equal(DatabaseClass.OtherDebit, DatabaseClass.KeyMap[2]);
        AssertConsistent();
    }

    [Fact]
    public void Override_SurvivesRestart_ViaFile()
    {
        var a = Tx(1, "2023-06-01", -10m, payee: "FRESHMART");
        Load();
        DatabaseClass.MoveByHand(a, "Groceries", "Treats");

        DatabaseClass.ResetOverrides(); // forget memory; next use reloads overrides.json
        ReimportSameRows();

        Assert.Equal("Treats", DatabaseClass.KeyMap[1]);
    }

    [Fact]
    public void Override_BeatsAMatchingFilter()
    {
        Preset(1, "Treats");
        Tx(1, "2023-06-01", -10m, payee: "FRESHMART"); // the Groceries filter matches
        Load();
        Assert.Equal("Treats", DatabaseClass.KeyMap[1]);
        Assert.Equal("Groceries", DatabaseClass.FilterCategoryFor(DatabaseClass.RawTransactions[1]));
        Assert.Equal("Treats", DatabaseClass.CategoryFor(DatabaseClass.RawTransactions[1]));
    }

    [Fact]
    public void Overrides_ForRowsNotLoaded_AreKept()
    {
        Preset(999, "Elsewhere");
        var a = Tx(1, "2023-06-01", -10m);
        Load();
        DatabaseClass.MoveByHand(a, DatabaseClass.OtherDebit, "Treats");
        DatabaseClass.ResetOverrides();
        DatabaseClass.LoadOverrides();
        Assert.Equal("Elsewhere", DatabaseClass.ManualOverrides[999]);
        Assert.Equal("Treats", DatabaseClass.ManualOverrides[1]);
    }

    [Fact]
    public void MovingBackToTheFilterCategory_DropsTheOverride()
    {
        var a = Tx(1, "2023-06-01", -10m, payee: "FRESHMART");
        Load();
        DatabaseClass.MoveByHand(a, "Groceries", "Treats");
        Assert.True(DatabaseClass.HasOverride(1));

        DatabaseClass.MoveByHand(a, "Treats", "Groceries");

        Assert.False(DatabaseClass.HasOverride(1));
        Assert.Equal("Groceries", DatabaseClass.KeyMap[1]);
        DatabaseClass.ResetOverrides();
        DatabaseClass.LoadOverrides();
        Assert.Empty(DatabaseClass.ManualOverrides); // and the file no longer has it
    }

    [Fact]
    public void ResetToFilter_MovesBackAndDropsTheOverride()
    {
        var a = Tx(1, "2023-06-01", -10m, payee: "FRESHMART");
        Load();
        DatabaseClass.MoveByHand(a, "Groceries", "Treats");

        Assert.Equal("Groceries", DatabaseClass.ResetToFilter(1));
        Assert.Equal("Groceries", DatabaseClass.KeyMap[1]);
        Assert.False(DatabaseClass.HasOverride(1));
        AssertConsistent();
    }

    [Fact]
    public void ApplyToSimilar_RecordsOverrides()
    {
        Tx(1, "2023-06-01", -10m, payee: "SAMPLEMART NZ/1 NORTH");
        Tx(2, "2023-06-02", -20m, payee: "SAMPLEMART NZ/2 SOUTH");
        Load();

        Assert.Equal(2, DatabaseClass.ApplyToSimilar(new[] { 1, 2 }, "Shopping"));

        Assert.Equal("Shopping", DatabaseClass.ManualOverrides[1]);
        Assert.Equal("Shopping", DatabaseClass.ManualOverrides[2]);
        ReimportSameRows();
        Assert.Equal("Shopping", DatabaseClass.KeyMap[1]);
        Assert.Equal("Shopping", DatabaseClass.KeyMap[2]);
    }

    [Fact]
    public void ApplyToSimilar_ToFilterCategory_StoresNoOverride()
    {
        Preset(1, "Treats");
        Tx(1, "2023-06-01", -10m, payee: "FRESHMART");
        Load();
        DatabaseClass.ApplyToSimilar(new[] { 1 }, "Groceries");
        Assert.False(DatabaseClass.HasOverride(1));
    }

    [Fact]
    public void AddFilterAndReapply_LeavesOverriddenRows()
    {
        var a = Tx(1, "2023-06-01", -10m, payee: "COFFEE CART");
        var b = Tx(2, "2023-06-02", -10m, payee: "COFFEE CART");
        Tx(3, "2023-06-03", -10m, payee: "COFFEE CART");
        Load();
        DatabaseClass.MoveByHand(a, DatabaseClass.OtherDebit, "Treats");
        // An override *to* Other must stick too: move b away and back by hand while a filter would take it.
        DatabaseClass.FilterConfigList.Add(new ItemConfig { EntityName = "Coffee", PayeeRegexString = "COFFEE", MemoRegexString = "" });
        DatabaseClass.MoveByHand(b, DatabaseClass.OtherDebit, "Coffee"); // = filter result -> no override
        DatabaseClass.MoveByHand(b, "Coffee", DatabaseClass.OtherDebit);  // differs from filter -> override to Other
        DatabaseClass.FilterConfigList.RemoveAt(DatabaseClass.FilterConfigList.Count - 1);
        Assert.Equal(DatabaseClass.OtherDebit, DatabaseClass.ManualOverrides[2]);

        DatabaseClass.AddFilterAndReapply(new ItemConfig { EntityName = "Coffee", PayeeRegexString = "COFFEE", MemoRegexString = "" });

        Assert.Equal("Treats", DatabaseClass.KeyMap[1]);
        Assert.Equal(DatabaseClass.OtherDebit, DatabaseClass.KeyMap[2]); // override to Other sticks
        Assert.Equal("Coffee", DatabaseClass.KeyMap[3]);
        AssertConsistent();
    }

    [Fact]
    public void SaveLoad_RoundTrip()
    {
        Preset(10, "Treats");
        Preset(2023061501, "Eat out");
        Assert.True(DatabaseClass.SaveOverrides());
        DatabaseClass.ResetOverrides();
        DatabaseClass.LoadOverrides();
        Assert.Equal(2, DatabaseClass.ManualOverrides.Count);
        Assert.Equal("Treats", DatabaseClass.ManualOverrides[10]);
        Assert.Equal("Eat out", DatabaseClass.ManualOverrides[2023061501]);
    }

    [Fact]
    public void MissingFile_IsEmpty()
    {
        Assert.False(File.Exists(OverridesFile));
        DatabaseClass.LoadOverrides();
        Assert.Empty(DatabaseClass.ManualOverrides);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("[1, 2, 3]")]
    [InlineData("{\"abc\": \"Treats\"}")]
    [InlineData("")]
    public void BadFile_IsEmpty_AndDoesNotThrow(string content)
    {
        File.WriteAllText(OverridesFile, content);
        DatabaseClass.LoadOverrides();
        Assert.Empty(DatabaseClass.ManualOverrides);
        Tx(1, "2023-06-01", -10m, payee: "FRESHMART");
        Load();
        Assert.Equal("Groceries", DatabaseClass.KeyMap[1]);
    }
}
