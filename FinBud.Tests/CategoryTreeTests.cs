using FinBud;
using Xunit;

namespace FinBud.Tests;

/// <summary>Nested categories: tree, rollups, cycles, save/load and the Sankey views. Synthetic data only.</summary>
public class CategoryTreeTests : DatabaseTestBase
{
    private static void Load() => DatabaseClass.CreateDatabase(DatabaseClass.RawTransactions.Values.ToArray());

    /// <summary>Living > Food > Groceries (FRESHMART filter) / Eat out; Living > Food also has rows of its own.</summary>
    private void BuildThreeLevels()
    {
        DatabaseClass.FilterConfigList.Add(new ItemConfig { EntityName = "Eat out", PayeeRegexString = "CAFE", MemoRegexString = "" });
        DatabaseClass.FilterConfigList.Add(new ItemConfig { EntityName = "Food", PayeeRegexString = "MARKET STALL", MemoRegexString = "" });
        DatabaseClass.FilterConfigList.Add(new ItemConfig { EntityName = "Living", PayeeRegexString = "LANDLORD", MemoRegexString = "" });
        Assert.Equal("", DatabaseClass.AddCategory("Living"));
        Assert.Equal("", DatabaseClass.AddCategory("Food", "Living"));
        Assert.Equal("", DatabaseClass.SetParent("Groceries", "Food"));
        Assert.Equal("", DatabaseClass.SetParent("Eat out", "Food"));

        Tx(1, "2023-06-01", -100m, payee: "FRESHMART");
        Tx(2, "2023-06-08", -50m, payee: "FRESHMART");
        Tx(3, "2023-06-03", -30m, payee: "CAFE ONE");
        Tx(4, "2023-06-05", -20m, payee: "MARKET STALL");   // assigned to the parent itself
        Tx(5, "2023-06-01", -500m, payee: "LANDLORD");      // assigned to the root itself
        Tx(6, "2023-06-21", -40m, payee: "ACME FUEL");      // Vehicle, not in the tree
        Tx(7, "2023-06-01", 1000m, memo: "Wages");
        Load();
    }

    [Fact]
    public void Rollup_ThreeLevels_SumsSubtreePlusOwnRows()
    {
        BuildThreeLevels();

        var food = DatabaseClass.Rollup("Food");
        Assert.Equal(4, food.TotalCount);
        Assert.Equal(-200m, food.TotalAmount);
        Assert.Equal(new DateTime(2023, 6, 1), food.FirstDateTime);
        Assert.Equal(new DateTime(2023, 6, 8), food.LastDateTime);
        Assert.Equal(new[] { 4 }, food.IDArray);             // only its own rows are listed under it
        Assert.Equal(-175.00m, Math.Round(food.WeekAverage, 2));   // 8 days counted = 8/7 weeks

        var living = DatabaseClass.Rollup("Living");
        Assert.Equal(5, living.TotalCount);
        Assert.Equal(-700m, living.TotalAmount);

        var groceries = DatabaseClass.Rollup("Groceries");
        Assert.Equal(2, groceries.TotalCount);
        Assert.Equal(-150m, groceries.TotalAmount);

        Assert.Equal(1, DatabaseClass.Rollup("Vehicle").TotalCount);
        Assert.Equal(0, DatabaseClass.Rollup("Nothing here").TotalCount);
    }

    [Fact]
    public void Tree_OrdersParentsBeforeChildren_WithDepth()
    {
        BuildThreeLevels();
        var tree = DatabaseClass.CategoryTree();
        int Index(string n) => tree.FindIndex(t => t.Name == n);
        Assert.Equal(0, tree[Index("Living")].Depth);
        Assert.Equal(1, tree[Index("Food")].Depth);
        Assert.Equal(2, tree[Index("Groceries")].Depth);
        Assert.Equal(2, tree[Index("Eat out")].Depth);
        Assert.True(Index("Living") < Index("Food") && Index("Food") < Index("Groceries"));
        Assert.Equal(0, tree[Index("Vehicle")].Depth);  // unknown to the tree = top-level
        Assert.Equal(tree.Count, tree.Select(t => t.Name).Distinct().Count());
        Assert.Equal("Living", DatabaseClass.RootOf("Groceries"));
        Assert.Equal(new[] { "Food", "Living" }, DatabaseClass.ParentsWithChildren().OrderBy(n => n));
    }

    [Fact]
    public void DefinedButEmpty_IsListed()
    {
        Assert.Equal("", DatabaseClass.AddCategory("Holidays"));
        Assert.Contains("Holidays", DatabaseClass.AllCategoryNames());
        Assert.Contains(("Holidays", 0), DatabaseClass.CategoryTree());
    }

    [Fact]
    public void SelfParent_IsRejected()
    {
        Assert.NotEqual("", DatabaseClass.SetParent("Food", "Food"));
        Assert.NotEqual("", DatabaseClass.AddCategory("Food", "Food"));
        Assert.Empty(DatabaseClass.CategoryParents);
    }

    [Fact]
    public void Cycles_AreRejected_AndNothingChanges()
    {
        Assert.Equal("", DatabaseClass.SetParent("B", "A"));
        Assert.Equal("", DatabaseClass.SetParent("C", "B"));
        Assert.NotEqual("", DatabaseClass.SetParent("A", "C")); // A > B > C > A
        Assert.NotEqual("", DatabaseClass.SetParent("A", "B"));
        Assert.Null(DatabaseClass.ParentOf("A"));
        Assert.Equal("B", DatabaseClass.ParentOf("C"));
        Assert.Equal(2, DatabaseClass.CategoryParents.Count);
    }

    [Fact]
    public void ClearingAParent_MakesItTopLevel()
    {
        DatabaseClass.SetParent("B", "A");
        Assert.Equal("", DatabaseClass.SetParent("B", null));
        Assert.Null(DatabaseClass.ParentOf("B"));
        Assert.Equal("B", DatabaseClass.RootOf("B"));
    }

    [Fact]
    public void AddCategory_RejectsBlankAndDuplicates()
    {
        Assert.NotEqual("", DatabaseClass.AddCategory("  "));
        Assert.Equal("", DatabaseClass.AddCategory("Fun"));
        Assert.NotEqual("", DatabaseClass.AddCategory("Fun"));
        Assert.Single(DatabaseClass.DefinedCategories);
    }

    [Fact]
    public void SaveLoad_RoundTrip()
    {
        DatabaseClass.AddCategory("Living");
        DatabaseClass.AddCategory("Food", "Living");
        DatabaseClass.SetParent("Groceries", "Food");
        Assert.True(File.Exists(CategoriesFile));   // saved on each change

        DatabaseClass.ResetCategories();
        DatabaseClass.LoadCategories();

        Assert.Equal(new[] { "Living", "Food" }, DatabaseClass.DefinedCategories);
        Assert.Equal("Food", DatabaseClass.ParentOf("Groceries"));
        Assert.Equal("Living", DatabaseClass.ParentOf("Food"));
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("[]")]
    [InlineData("")]
    public void MissingOrBadFile_IsEmpty(string content)
    {
        DatabaseClass.LoadCategories();
        Assert.Empty(DatabaseClass.CategoryParents);
        File.WriteAllText(CategoriesFile, content);
        DatabaseClass.LoadCategories();
        Assert.Empty(DatabaseClass.CategoryParents);
        Assert.Empty(DatabaseClass.DefinedCategories);
    }

    [Fact]
    public void Load_DropsCyclicLinksFromAHandEditedFile()
    {
        File.WriteAllText(CategoriesFile, "{\"Categories\":[\"A\"],\"Parents\":{\"A\":\"B\",\"B\":\"A\",\"C\":\"C\"}}");
        DatabaseClass.LoadCategories();
        Assert.Single(DatabaseClass.CategoryParents);
        Assert.Equal(DatabaseClass.CategoryParents.Count, DatabaseClass.CategoryTree().Count(t => t.Depth > 0));
    }

    [Fact]
    public void Sankey_DefaultsToTopLevel()
    {
        BuildThreeLevels();
        var all = SankeyData.Totals(SankeyData.FromDatabase());
        Assert.Equal(new[] { ("Living", -700m), ("Vehicle", -40m) },
            all.ExpenseCategories.Select(c => (c.Category, c.Total)));
        Assert.Equal(new[] { "Income" }, all.IncomeCategories.Select(c => c.Category));
    }

    [Fact]
    public void Sankey_BreakDown_ReplacesTheNodeWithItsDirectChildren()
    {
        BuildThreeLevels();
        var living = SankeyData.Totals(SankeyData.FromDatabase("Living"));
        // Living's own rows stay as Living; Food's whole subtree shows as Food (one level at a time).
        Assert.Equal(new[] { ("Living", -500m), ("Food", -200m), ("Vehicle", -40m) },
            living.ExpenseCategories.Select(c => (c.Category, c.Total)));

        var food = SankeyData.Totals(SankeyData.FromDatabase("Food"));
        Assert.Equal(new[] { ("Living", -500m), ("Groceries", -150m), ("Vehicle", -40m), ("Eat out", -30m), ("Food", -20m) },
            food.ExpenseCategories.Select(c => (c.Category, c.Total)));
        Assert.Equal(-740m, food.ExpenseTotal);
    }

    [Fact]
    public void Sankey_BreakDown_StillRollsSmallSlicesIntoOther()
    {
        BuildThreeLevels();
        var food = SankeyData.Totals(SankeyData.FromDatabase("Food"));
        var slices = SankeyLayout.Group(food.ExpenseCategories, food.ExpenseTotal);
        // 3% of 740 = 22.2: Food's own 20 is rolled into Other; Eat out's 30 is kept.
        Assert.Equal(new[] { "Living", "Groceries", "Vehicle", "Eat out", SankeyLayout.OtherLabel }, slices.Select(s => s.Label));
    }
}
