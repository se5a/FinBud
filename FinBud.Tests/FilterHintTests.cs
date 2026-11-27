using Xunit;

namespace FinBud.Tests;

/// <summary>Filter-from-selection data layer. Synthetic merchants only.</summary>
public class FilterHintTests : DatabaseTestBase
{
    // ---- NormalisePayee ----

    [Theory]
    [InlineData("SAMPLEMART NZ/12 NORTHSIDE TOWNVILLE", "SAMPLEMART")]
    [InlineData("SAMPLEMART NZ/7 SOUTHSIDE", "SAMPLEMART")]
    [InlineData("EXAMPLE SOFTWAREat 0.6123*", "EXAMPLE SOFTWARE")]
    [InlineData("EXAMPLE SOFTWARE at 0.5999*", "EXAMPLE SOFTWARE")]
    [InlineData("D/C FROM Example Widgets Ltd", "EXAMPLE WIDGETS LTD")]
    [InlineData("d/c from Example Widgets Ltd", "EXAMPLE WIDGETS LTD")]
    [InlineData("  Corner Dairy Townville  ", "CORNER DAIRY TOWNVILLE")]
    [InlineData("CORNER DAIRY Townville", "CORNER DAIRY TOWNVILLE")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    public void NormalisePayee_StripsKnownNoise(string payee, string expected)
    {
        Assert.Equal(expected, DatabaseClass.NormalisePayee(payee));
    }

    [Fact]
    public void NormalisePayee_Null_IsEmpty()
    {
        Assert.Equal("", DatabaseClass.NormalisePayee(null));
    }

    [Fact]
    public void NormalisePayee_BranchStores_Merge()
    {
        Assert.Equal(DatabaseClass.NormalisePayee("SAMPLEMART NZ/12 NORTHSIDE TOWNVILLE"),
                     DatabaseClass.NormalisePayee("SAMPLEMART NZ/99 WESTEND OTHERTOWN"));
    }

    [Fact]
    public void NormalisePayee_LocationFirstNames_DoNotMerge()
    {
        Assert.NotEqual(DatabaseClass.NormalisePayee("TOWNVILLE FOOD BAR TOWNVILLE"),
                        DatabaseClass.NormalisePayee("TOWNVILLE FUELSTOP TOWNVILLE"));
    }

    [Fact]
    public void NormalisePayee_BillPayAccounts_DoNotMerge()
    {
        Assert.NotEqual(DatabaseClass.NormalisePayee("PMT TO FC99-0000-0000001-00"),
                        DatabaseClass.NormalisePayee("PMT TO FC99-0000-0000002-00"));
    }

    [Fact]
    public void NormalisePayee_OnlyStripsFxSuffixAtTheEnd()
    {
        // "at" inside a name, or a rate with no trailing '*', is left alone
        Assert.Equal("CAT CAFE AT 0.5 STREET", DatabaseClass.NormalisePayee("Cat Cafe at 0.5 Street"));
        Assert.Equal("SHOP AT 0.5", DatabaseClass.NormalisePayee("SHOP at 0.5"));
    }

    // ---- FilterMatches ----

    [Fact]
    public void FilterMatches_NeedsPayeeAndMemo_EmptyMatchesAll()
    {
        var tx = Tx(1, "2023-06-01", -1m, payee: "SAMPLEMART", memo: "EFTPOS SAMPLEMART");
        Assert.True(DatabaseClass.FilterMatches(tx, new ItemConfig { PayeeRegexString = "SAMPLE", MemoRegexString = "EFTPOS" }));
        Assert.False(DatabaseClass.FilterMatches(tx, new ItemConfig { PayeeRegexString = "SAMPLE", MemoRegexString = "CARD" }));
        Assert.True(DatabaseClass.FilterMatches(tx, new ItemConfig { PayeeRegexString = "", MemoRegexString = "" }));
        Assert.True(DatabaseClass.FilterMatches(tx, new ItemConfig { PayeeRegexString = null!, MemoRegexString = null! }));
    }

    [Fact]
    public void FilterMatches_CaseSensitiveUnlessIgnoreCase()
    {
        var tx = Tx(1, "2023-06-01", -1m, payee: "Samplemart Townville");
        Assert.False(DatabaseClass.FilterMatches(tx, new ItemConfig { PayeeRegexString = "SAMPLEMART", MemoRegexString = "" }));
        Assert.True(DatabaseClass.FilterMatches(tx, new ItemConfig { PayeeRegexString = "SAMPLEMART", MemoRegexString = "", IgnoreCase = true }));
    }

    [Fact]
    public void CreateDatabase_UsesFilterMatches_FirstMatchWins()
    {
        DatabaseClass.FilterConfigList.Insert(0, new ItemConfig { EntityName = "Treats", PayeeRegexString = "freshmart", MemoRegexString = "", IgnoreCase = true });
        Tx(1, "2023-06-01", -1m, payee: "FRESHMART");
        DatabaseClass.CreateDatabase(DatabaseClass.RawTransactions.Values.ToArray());
        Assert.Equal("Treats", DatabaseClass.KeyMap[1]); // before Groceries, and case-insensitive
        AssertConsistent();
    }

    [Fact]
    public void FindFilterMatches_ReturnsAllMatchingRows_InDateOrder()
    {
        Tx(1, "2023-06-03", -1m, payee: "SAMPLEMART NZ/1 A");
        Tx(2, "2023-06-01", -1m, payee: "samplemart NZ/2 B");
        Tx(3, "2023-06-02", -1m, payee: "OTHER SHOP");
        var hits = DatabaseClass.FindFilterMatches(new ItemConfig { PayeeRegexString = "SAMPLEMART", MemoRegexString = "", IgnoreCase = true });
        Assert.Equal(new[] { 2, 1 }, hits.Select(h => h.UniqueID));
    }

    // ---- ValidateFilter / UpdateFilter ----

    [Fact]
    public void ValidateFilter_RequiresNameAndOnePattern_AndValidRegex()
    {
        Assert.NotEqual("", DatabaseClass.ValidateFilter(new ItemConfig { EntityName = "", PayeeRegexString = "X", MemoRegexString = "" }));
        Assert.NotEqual("", DatabaseClass.ValidateFilter(new ItemConfig { EntityName = "Cat", PayeeRegexString = "", MemoRegexString = "  " }));
        Assert.NotEqual("", DatabaseClass.ValidateFilter(new ItemConfig { EntityName = "Cat", PayeeRegexString = "(", MemoRegexString = "" }));
        Assert.Equal("", DatabaseClass.ValidateFilter(new ItemConfig { EntityName = "Cat", PayeeRegexString = "", MemoRegexString = "EFTPOS" }));
    }

    [Fact]
    public void UpdateFilter_WritesBack_AndMakesCaseInsensitive()
    {
        var edited = DatabaseClass.FilterConfigList[1];
        edited.PayeeRegexString = "acme";
        edited.MemoRegexString = "fuel";

        Assert.Equal("", DatabaseClass.UpdateFilter(1, edited));

        var stored = DatabaseClass.FilterConfigList[1];
        Assert.Equal("Vehicle", stored.EntityName);
        Assert.Equal("acme", stored.PayeeRegexString);
        Assert.Equal("fuel", stored.MemoRegexString);
        Assert.True(stored.IgnoreCase);
        Assert.False(DatabaseClass.FilterConfigList[0].IgnoreCase); // untouched filters keep old behaviour
    }

    [Fact]
    public void UpdateFilter_Invalid_LeavesFilterUnchanged()
    {
        var before = DatabaseClass.FilterConfigList[0];
        var edited = before;
        edited.PayeeRegexString = "";
        edited.MemoRegexString = "";
        Assert.NotEqual("", DatabaseClass.UpdateFilter(0, edited));
        Assert.Equal(before, DatabaseClass.FilterConfigList[0]);
        Assert.NotEqual("", DatabaseClass.UpdateFilter(99, before));
    }

    [Fact]
    public void AddFilterAndReapply_NewFilterIsCaseInsensitive()
    {
        Tx(1, "2023-06-01", -1m, payee: "Coffee Cart");
        DatabaseClass.CreateDatabase(DatabaseClass.RawTransactions.Values.ToArray());
        DatabaseClass.AddFilterAndReapply(new ItemConfig { EntityName = "Coffee", PayeeRegexString = "COFFEE CART", MemoRegexString = "" });
        Assert.Equal("Coffee", DatabaseClass.KeyMap[1]);
        Assert.True(DatabaseClass.FilterConfigList[^1].IgnoreCase);
        AssertConsistent();
    }

    [Fact]
    public void OldConfigJson_WithoutIgnoreCase_LoadsCaseSensitive()
    {
        var json = "[{\"EntityName\":\"Old\",\"PayeeRegexString\":\"SHOP\",\"MemoRegexString\":\"\"}]";
        var list = Newtonsoft.Json.JsonConvert.DeserializeObject<List<ItemConfig>>(json)!;
        Assert.False(list[0].IgnoreCase);
    }

    // ---- FindSimilar / ApplyToSimilar ----

    private void LoadBranchScenario()
    {
        Tx(1, "2023-06-01", -10m, payee: "SAMPLEMART NZ/12 NORTHSIDE");
        Tx(2, "2023-06-02", -20m, payee: "SAMPLEMART NZ/7 SOUTHSIDE");
        Tx(3, "2023-06-03", -30m, payee: "samplemart NZ/12 NORTHSIDE");
        Tx(4, "2023-06-04", -40m, payee: "TOWNVILLE FOOD BAR");
        Tx(5, "2023-06-05", -50m, payee: "TOWNVILLE FUELSTOP");
        Tx(6, "2023-06-06", -60m, payee: "SAMPLEMART NZ/3 EAST");
        DatabaseClass.CreateDatabase(DatabaseClass.RawTransactions.Values.ToArray()); // all OtherDebit
        DatabaseClass.MoveItemInDatabase(DatabaseClass.RawTransactions[6], DatabaseClass.OtherDebit, "Shopping");
    }

    [Fact]
    public void FindSimilar_SameNormalisedPayee_NotSelf_NotAlreadyInTarget()
    {
        LoadBranchScenario();
        var moved = DatabaseClass.RawTransactions[1];
        DatabaseClass.MoveItemInDatabase(moved, DatabaseClass.OtherDebit, "Shopping");

        var similar = DatabaseClass.FindSimilar(moved, "Shopping");

        Assert.Equal(new[] { 2, 3 }, similar.Select(s => s.UniqueID)); // 6 already in Shopping, 1 is itself
    }

    [Fact]
    public void FindSimilar_LocationFirstNames_AreNotSimilar()
    {
        LoadBranchScenario();
        var moved = DatabaseClass.RawTransactions[4];
        DatabaseClass.MoveItemInDatabase(moved, DatabaseClass.OtherDebit, "Takeaways");
        Assert.Empty(DatabaseClass.FindSimilar(moved, "Takeaways"));
    }

    [Fact]
    public void FindSimilar_EmptyPayee_FindsNothing()
    {
        var a = Tx(1, "2023-06-01", -1m, payee: "");
        Tx(2, "2023-06-02", -1m, payee: "");
        DatabaseClass.CreateDatabase(DatabaseClass.RawTransactions.Values.ToArray());
        Assert.Empty(DatabaseClass.FindSimilar(a, "Cat"));
    }

    [Fact]
    public void ApplyToSimilar_MovesOnlyGivenRows()
    {
        LoadBranchScenario();
        var moved = DatabaseClass.RawTransactions[1];
        DatabaseClass.MoveItemInDatabase(moved, DatabaseClass.OtherDebit, "Shopping");
        var shown = DatabaseClass.FindSimilar(moved, "Shopping").Select(s => s.UniqueID).Take(1).ToList(); // just row 2

        int n = DatabaseClass.ApplyToSimilar(shown, "Shopping");

        Assert.Equal(1, n);
        Assert.Equal("Shopping", DatabaseClass.KeyMap[2]);
        Assert.Equal(DatabaseClass.OtherDebit, DatabaseClass.KeyMap[3]); // not shown, not moved
        Assert.Equal(3, DatabaseClass.DatabaseItems["Shopping"].TotalCount);
        AssertConsistent();
    }

    [Fact]
    public void ApplyToSimilar_SkipsMissingAndAlreadyThere()
    {
        LoadBranchScenario();
        int n = DatabaseClass.ApplyToSimilar(new[] { 6, 999, 2, 2 }, "Shopping");
        Assert.Equal(1, n);
        Assert.Equal("Shopping", DatabaseClass.KeyMap[2]);
        AssertConsistent();
    }

    // ---- SuggestPayeePattern ----

    [Theory]
    [InlineData("SAMPLEMART NZ/12 NORTHSIDE", "SAMPLEMART")]
    [InlineData("EXAMPLE SOFTWAREat 0.6123*", "EXAMPLE SOFTWARE")]
    [InlineData("SHOP (TOWNVILLE) + CO.", @"SHOP \(TOWNVILLE\) \+ CO\.")]
    [InlineData("", "")]
    public void SuggestPayeePattern_IsEscapedNormalisedPayee(string payee, string expected)
    {
        Assert.Equal(expected, DatabaseClass.SuggestPayeePattern(payee));
    }

    [Fact]
    public void SuggestPayeePattern_AsCaseInsensitiveFilter_MatchesTheWholeGroup()
    {
        LoadBranchScenario();
        Tx(7, "2023-06-07", -1m, payee: "D/C FROM Sample (Mart) Ltd");
        Tx(8, "2023-06-08", -1m, payee: "sample (mart) ltd at 0.5123*");
        foreach (var (seed, group) in new[] { (1, new[] { 1, 2, 3, 6 }), (7, new[] { 7, 8 }) })
        {
            var config = new ItemConfig
            {
                EntityName = "X",
                PayeeRegexString = DatabaseClass.SuggestPayeePattern(DatabaseClass.RawTransactions[seed].Payee),
                MemoRegexString = "",
                IgnoreCase = true,
            };
            Assert.Equal("", DatabaseClass.ValidateFilter(config));
            Assert.Equal(group, DatabaseClass.FindFilterMatches(config).Select(t => t.UniqueID));
        }
    }
}
