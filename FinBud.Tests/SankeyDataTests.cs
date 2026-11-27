using FinBud;
using Xunit;

namespace FinBud.Tests;

/// <summary>FinBud data for the Sankey: periods and category totals from transactions. Synthetic data only.</summary>
public class SankeyDataTests : DatabaseTestBase
{
    private static SankeyRow Row(string date, string category, decimal amount) =>
        new(DateTime.ParseExact(date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), category, amount);

    private static readonly SankeyRow[] Sample =
    {
        Row("2023-05-03", "Pay", 1000m),
        Row("2023-05-10", "Food", -120m),
        Row("2023-05-20", "Food", 20m),      // a refund: a credit, so income
        Row("2023-06-01", "Pay", 1000m),
        Row("2023-06-02", "Rent", -600m),
        Row("2023-06-15", "Food", -80m),
        Row("2024-01-05", "Pay", 1100m),
        Row("2024-01-09", "Rent", -650m),
    };

    [Fact]
    public void Build_GroupsByYearThenMonth_NewestFirst()
    {
        var years = SankeyData.Build(Sample);
        Assert.Equal(new[] { 2024, 2023 }, years.Select(y => y.Year));
        Assert.Equal(new[] { 6, 5 }, years[1].Months.Select(m => m.Month));
        Assert.Equal(new DateTime(2023, 6, 1), years[1].Months[0].MonthStart);
    }

    [Fact]
    public void Totals_CreditsAreIncome_DebitsAreExpense_PerCategory()
    {
        var may = SankeyData.Build(Sample)[1].Months[1];
        Assert.Equal(1020m, may.IncomeTotal);
        Assert.Equal(-120m, may.ExpenseTotal);
        Assert.Equal(new[] { ("Pay", 1000m), ("Food", 20m) }, may.IncomeCategories.Select(c => (c.Category, c.Total)));
        Assert.Equal(new[] { ("Food", -120m) }, may.ExpenseCategories.Select(c => (c.Category, c.Total)));
        Assert.All(may.IncomeCategories, c => Assert.True(c.Income));
        Assert.All(may.ExpenseCategories, c => Assert.False(c.Income));
    }

    [Fact]
    public void Totals_CategoriesAreLargestFirst_ThenByName()
    {
        var t = SankeyData.Totals(new[]
        {
            Row("2023-01-01", "Bills", -50m), Row("2023-01-02", "Fun", -200m),
            Row("2023-01-03", "Apps", -50m), Row("2023-01-04", "Bills", -10m),
        });
        Assert.Equal(new[] { "Fun", "Bills", "Apps" }, t.ExpenseCategories.Select(c => c.Category));
        Assert.Equal(2, t.ExpenseCategories[1].Count);
    }

    [Fact]
    public void Combine_IsTheAllPeriod_AcrossYears()
    {
        var all = SankeyData.Combine(SankeyData.Build(Sample));
        Assert.Equal(3120m, all.IncomeTotal);
        Assert.Equal(-1450m, all.ExpenseTotal);
        Assert.Equal(new[] { ("Pay", 3100m), ("Food", 20m) }, all.IncomeCategories.Select(c => (c.Category, c.Total)));
        Assert.Equal(new[] { ("Rent", -1250m), ("Food", -200m) }, all.ExpenseCategories.Select(c => (c.Category, c.Total)));
        Assert.Equal(3, all.IncomeCategories[0].Count);
    }

    [Fact]
    public void Build_NoRows_NoPeriods()
    {
        Assert.Empty(SankeyData.Build(Array.Empty<SankeyRow>()));
        Assert.Empty(SankeyData.Build(null));
        Assert.Empty(SankeyLayout.Periods(SankeyData.Build(Array.Empty<SankeyRow>())));
        Assert.Null(SankeyLayout.Resolve(SankeyLayout.Periods(SankeyData.Build(null)), null));
    }

    [Fact]
    public void FromDatabase_UsesEachRowsCurrentCategory()
    {
        Tx(1, "2023-06-01", -10m, payee: "FRESHMART");
        Tx(2, "2023-06-02", 1500m, payee: "EMPLOYER", memo: "Wages");
        Tx(3, "2023-06-03", -5m, payee: "NOBODY");
        DatabaseClass.CreateDatabase(DatabaseClass.RawTransactions.Values.ToArray());
        DatabaseClass.MoveItemInDatabase(DatabaseClass.RawTransactions[3], DatabaseClass.OtherDebit, "Treats");

        var rows = SankeyData.FromDatabase().OrderBy(r => r.Date).ToList();
        Assert.Equal(new[] { "Groceries", "Income", "Treats" }, rows.Select(r => r.Category));
        Assert.Equal(new[] { -10m, 1500m, -5m }, rows.Select(r => r.Amount));
    }

    [Fact]
    public void Diagram_FromFinBudPeriod_HasAccountAndSavedNodes()
    {
        var june = SankeyLayout.Resolve(SankeyLayout.Periods(SankeyData.Build(Sample)), SankeyLayout.MonthId(2023, 6))!;
        var d = SankeyLayout.Build(june.IncomeCategories, june.ExpenseCategories, june.IncomeTotal, june.ExpenseTotal, 0, 0, 800, 400);

        Assert.False(d.IsEmpty);
        Assert.Contains(d.Nodes, n => n.Label == SankeyLayout.AccountLabel && n.Kind == SankeyNodeKind.Account && n.Amount == 1000m);
        Assert.Contains(d.Nodes, n => n.Label == "Rent" && n.Kind == SankeyNodeKind.Expense && n.Amount == 600m); // absolute value
        var saved = Assert.Single(d.Nodes, n => n.Kind == SankeyNodeKind.Saved);
        Assert.Equal(SankeyLayout.SavedLabel, saved.Label);
        Assert.Equal(320m, saved.Amount);
        Assert.DoesNotContain(d.Nodes, n => n.Kind == SankeyNodeKind.Shortfall);
    }

    [Fact]
    public void Diagram_SpendOverIncome_HasShortfallNode()
    {
        var t = SankeyData.Totals(new[] { Row("2023-01-01", "Pay", 500m), Row("2023-01-02", "Rent", -800m) });
        var d = SankeyLayout.Build(t.IncomeCategories, t.ExpenseCategories, t.IncomeTotal, t.ExpenseTotal, 0, 0, 800, 400);
        var shortfall = Assert.Single(d.Nodes, n => n.Kind == SankeyNodeKind.Shortfall);
        Assert.Equal(SankeyLayout.ShortfallLabel, shortfall.Label);
        Assert.Equal(300m, shortfall.Amount);
        Assert.Equal(800m, d.Nodes.Single(n => n.Kind == SankeyNodeKind.Account).Amount);
    }

    [Fact]
    public void Diagram_NoIncome_ShowsFriendlyMessage()
    {
        var t = SankeyData.Totals(new[] { Row("2023-01-02", "Rent", -800m) });
        var d = SankeyLayout.Build(t.IncomeCategories, t.ExpenseCategories, t.IncomeTotal, t.ExpenseTotal, 0, 0, 800, 400);
        Assert.True(d.IsEmpty);
        Assert.Equal(SankeyLayout.NoIncomeMessage, d.EmptyMessage);
        Assert.Empty(d.Nodes);
        Assert.Empty(d.Bands);
    }

    [Fact]
    public void Diagram_SmallCategories_RollUpIntoOther()
    {
        var t = SankeyData.Totals(new[]
        {
            Row("2023-01-01", "Pay", 1000m),
            Row("2023-01-02", "Rent", -900m),
            Row("2023-01-03", "Apps", -20m),   // 2% of spend: rolled up
            Row("2023-01-04", "Parking", -10m), // 1%: rolled up
            Row("2023-01-05", "Phone", -70m),  // 7%: kept
        });
        var d = SankeyLayout.Build(t.IncomeCategories, t.ExpenseCategories, t.IncomeTotal, t.ExpenseTotal, 0, 0, 800, 400);
        var other = d.Bands.Single(b => b.Label == SankeyLayout.OtherLabel);
        Assert.Equal(30m, other.Amount);
        Assert.Equal(new[] { ("Apps", 20m), ("Parking", 10m) }, other.Parts);
        Assert.Equal(new[] { "Rent", "Phone", SankeyLayout.OtherLabel },
            d.Nodes.Where(n => n.Kind == SankeyNodeKind.Expense).Select(n => n.Label));
    }

    [Fact]
    public void Labels_AreCultureInvariant()
    {
        Assert.Equal("2023", SankeyData.YearLabel(2023));
        Assert.Equal("Jun 2023", SankeyData.MonthLabel(new DateTime(2023, 6, 1)));
        Assert.Equal("1,234.50", SankeyData.Money(1234.5m));
        Assert.Equal("-12.00", SankeyData.Money(-12m));
    }
}
