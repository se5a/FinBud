using FinBud;
using Xunit;

namespace FinBud.Tests;

/// <summary>Budget targets, weekly maths, planned versus actual, budget.json. Synthetic data only.</summary>
public class BudgetTests : DatabaseTestBase
{
    private static void Load() => DatabaseClass.CreateDatabase(DatabaseClass.RawTransactions.Values.ToArray());

    private static SankeyPeriod Month(int year, int month) =>
        new(SankeyLayout.MonthId(year, month), "m", false, year, month, 0m, 0m, Array.Empty<CategoryTotal>(), Array.Empty<CategoryTotal>());

    [Theory]
    [InlineData(TargetFrequency.PerWeek, 100, 100)]
    [InlineData(TargetFrequency.PerFortnight, 100, 50)]
    [InlineData(TargetFrequency.PerYear, 520, 10)]
    public void Weekly_Frequencies(TargetFrequency frequency, int amount, int expected)
    {
        Assert.Equal((decimal)expected, Budget.Weekly(amount, frequency));
    }

    [Fact]
    public void Weekly_Month_IsTimes12Over52_AtFullPrecision()
    {
        decimal w = Budget.Weekly(100m, TargetFrequency.PerMonth);
        Assert.Equal(1200m / 52m, w);
        Assert.NotEqual(23.08m, w);                 // not rounded internally
        Assert.Equal(23.08m, Math.Round(w, 2));     // only for display
    }

    private static void ThreeLevelTree()
    {
        DatabaseClass.SetParent("Groceries", "Food");
        DatabaseClass.SetParent("Eat out", "Food");
        DatabaseClass.SetParent("Food", "Living");
    }

    [Fact]
    public void RolledTarget_ChildrenOnly()
    {
        ThreeLevelTree();
        Budget.SetTarget("Groceries", 100m, TargetFrequency.PerWeek, income: false);
        Budget.SetTarget("Eat out", 104m, TargetFrequency.PerFortnight, income: false);

        var food = Budget.TargetFor("Food")!.Value;
        Assert.True(food.IncludesChildren);
        Assert.Equal(-152m, food.SignedWeekly);
        Assert.Null(Budget.TargetFor("Vehicle"));
    }

    [Fact]
    public void RolledTarget_OwnOnly()
    {
        ThreeLevelTree();
        Budget.SetTarget("Food", 120m, TargetFrequency.PerWeek, income: false);
        var food = Budget.TargetFor("Food")!.Value;
        Assert.False(food.IncludesChildren);
        Assert.Equal(-120m, food.SignedWeekly);
        var groceries = Budget.TargetFor("Groceries");
        Assert.Null(groceries);                 // nothing at or under a leaf without a target
    }

    [Fact]
    public void RolledTarget_OwnPlusChildren()
    {
        ThreeLevelTree();
        Budget.SetTarget("Groceries", 100m, TargetFrequency.PerWeek, income: false);
        Budget.SetTarget("Food", 20m, TargetFrequency.PerWeek, income: false);   // e.g. market stall rows on Food itself
        var food = Budget.TargetFor("Food")!.Value;
        Assert.True(food.IncludesChildren);
        Assert.Equal(-120m, food.SignedWeekly);
        Assert.Equal(-100m, Budget.TargetFor("Groceries")!.Value.SignedWeekly);
    }

    [Fact]
    public void RolledTarget_ThreeLevelsDeep()
    {
        ThreeLevelTree();
        Budget.SetTarget("Groceries", 100m, TargetFrequency.PerWeek, income: false);
        Budget.SetTarget("Eat out", 104m, TargetFrequency.PerFortnight, income: false);
        Budget.SetTarget("Food", 10m, TargetFrequency.PerWeek, income: false);
        Budget.SetTarget("Living", 520m, TargetFrequency.PerYear, income: false);
        var living = Budget.TargetFor("Living")!.Value;
        Assert.True(living.IncludesChildren);
        Assert.Equal(-(10m + 10m + 100m + 52m), living.SignedWeekly);   // own 10 + Food (10 + 100 + 52)
    }

    [Fact]
    public void RolledTarget_MixedIncomeAndExpense_NetsBySign()
    {
        DatabaseClass.SetParent("Wages", "Work");
        DatabaseClass.SetParent("Work costs", "Work");
        Budget.SetTarget("Wages", 1000m, TargetFrequency.PerWeek, income: true);
        Budget.SetTarget("Work costs", 80m, TargetFrequency.PerWeek, income: false);
        var work = Budget.TargetFor("Work")!.Value;
        Assert.Equal(920m, work.SignedWeekly);
        Assert.True(work.IsIncome);

        Budget.SetTarget("Work costs", 1200m, TargetFrequency.PerWeek, income: false);
        Assert.Equal(-200m, Budget.TargetFor("Work")!.Value.SignedWeekly);
        Assert.False(Budget.TargetFor("Work")!.Value.IsIncome);
    }

    [Fact]
    public void Totals_MixedSignChildren_CountOnTheirOwnSides()
    {
        DatabaseClass.SetParent("RentIn", "Property");
        DatabaseClass.SetParent("Repairs", "Property");
        Budget.SetTarget("RentIn", 500m, TargetFrequency.PerWeek, income: true);
        Budget.SetTarget("Repairs", 200m, TargetFrequency.PerWeek, income: false);
        Budget.SetTarget("Groceries", 50m, TargetFrequency.PerWeek, income: false);

        var property = Budget.TargetFor("Property")!.Value;
        Assert.Equal(300m, property.SignedWeekly);   // the row still shows the net
        Assert.Equal(500m, property.IncomeWeekly);
        Assert.Equal(200m, property.ExpenseWeekly);

        var s = Budget.Summary(null, 0m);
        Assert.Equal(500m, s.IncomeTargets);
        Assert.Equal(250m, s.ExpenseTargets);
        Assert.Equal(-250m, s.PlannedSpare);
    }

    [Fact]
    public void Totals_IncomeParentWithExpenseChild_SpareUsesTheExpense()
    {
        DatabaseClass.SetParent("Rent", "Board");
        Budget.SetTarget("Board", 300m, TargetFrequency.PerWeek, income: true);
        Budget.SetTarget("Rent", 400m, TargetFrequency.PerWeek, income: false);
        var s = Budget.Summary(null, 1000m);
        Assert.Equal(300m, s.IncomeTargets);
        Assert.Equal(400m, s.ExpenseTargets);
        Assert.Equal(600m, s.PlannedSpare);
    }

    [Fact]
    public void MostOver_ExpenseUnderIncome_UsesTheExpensePart()
    {
        DatabaseClass.SetParent("Work costs", "Wages");
        DatabaseClass.SetParent("Refunds", "Work costs");
        DatabaseClass.FilterConfigList.Add(new ItemConfig { EntityName = "Work costs", PayeeRegexString = "TOOLSHOP", MemoRegexString = "" });
        Budget.SetTarget("Wages", 1000m, TargetFrequency.PerWeek, income: true);
        Budget.SetTarget("Work costs", 80m, TargetFrequency.PerWeek, income: false);
        Budget.SetTarget("Refunds", 500m, TargetFrequency.PerWeek, income: true);   // nets Work costs to income
        Tx(1, "2023-06-01", -100m, payee: "TOOLSHOP");
        DatabaseClass.CreateDatabase(DatabaseClass.RawTransactions.Values.ToArray());

        Assert.True(Budget.TargetFor("Work costs")!.Value.IsIncome);
        var over = Assert.Single(Budget.Summary(null, 0m).MostOver);
        Assert.Equal("Work costs", over.Category);
        Assert.Equal(80m, over.TargetWeekly);
        Assert.Equal(20m, over.Over);
    }

    [Fact]
    public void Totals_SumTopLevelOnly_NoDoubleCounting()
    {
        ThreeLevelTree();
        Budget.SetTarget("Groceries", 100m, TargetFrequency.PerWeek, income: false);
        Budget.SetTarget("Food", 20m, TargetFrequency.PerWeek, income: false);
        Budget.SetTarget("Living", 30m, TargetFrequency.PerWeek, income: false);
        Budget.SetTarget("Vehicle", 40m, TargetFrequency.PerWeek, income: false);
        Budget.SetTarget("Income", 900m, TargetFrequency.PerWeek, income: true);
        var s = Budget.Summary(null, 1000m);
        Assert.Equal(190m, s.ExpenseTargets);   // Living 150 (30 + 20 + 100) + Vehicle 40, each counted once
        Assert.Equal(900m, s.IncomeTargets);
        Assert.Equal(810m, s.PlannedSpare);
    }

    [Fact]
    public void MostOver_UsesTheRolledUpTarget()
    {
        DatabaseClass.SetParent("Groceries", "Food");
        Budget.SetTarget("Food", 20m, TargetFrequency.PerWeek, income: false);
        Budget.SetTarget("Groceries", 50m, TargetFrequency.PerWeek, income: false);
        Tx(1, "2023-06-01", -60m, payee: "FRESHMART");   // 60/wk: over Groceries' 50
        Tx(2, "2023-06-07", -5m, payee: "FRESHMART");    // same week: 65/wk total
        DatabaseClass.CreateDatabase(DatabaseClass.RawTransactions.Values.ToArray());
        var s = Budget.Summary(null, 0m);
        // Food is compared against 70 (own 20 + Groceries 50), so 65 isn't over; Groceries is over its 50.
        var over = Assert.Single(s.MostOver);
        Assert.Equal("Groceries", over.Category);
        Assert.Equal(50m, over.TargetWeekly);
        Assert.Equal(15m, over.Over);
    }

    [Fact]
    public void NewTarget_DefaultsToExpense_ButIncomeForMostlyCreditCategories()
    {
        Tx(1, "2023-06-01", 1000m, memo: "Wages");
        Tx(2, "2023-06-02", -30m, payee: "FRESHMART");
        Load();
        Budget.SetTarget("Income", 900m, TargetFrequency.PerWeek);
        Budget.SetTarget("Groceries", 40m, TargetFrequency.PerWeek);
        Budget.SetTarget("Empty", 5m, TargetFrequency.PerWeek);
        Assert.True(Budget.TargetOf("Income")!.Income);
        Assert.False(Budget.TargetOf("Groceries")!.Income);
        Assert.False(Budget.TargetOf("Empty")!.Income);
        Assert.NotEqual("", Budget.SetTarget("Groceries", -1m, TargetFrequency.PerWeek));
    }

    [Fact]
    public void ActualWeekly_SparseCategory_UsesWeeksAcrossAllData()
    {
        // 52 weeks of data (364 days); one yearly rates bill of 520.
        Tx(1, "2023-01-01", -10m, payee: "FRESHMART");
        Tx(2, "2023-12-30", -10m, payee: "FRESHMART");
        Tx(3, "2023-07-01", -520m, payee: "CITY RATES");
        Load();
        DatabaseClass.FilterConfigList.Add(new ItemConfig { EntityName = "Rates", PayeeRegexString = "CITY RATES", MemoRegexString = "" });
        DatabaseClass.MoveByHand(DatabaseClass.RawTransactions[3], DatabaseClass.OtherDebit, "Rates");

        var actuals = Budget.Actuals();
        Assert.Equal(52m, actuals.Weeks);
        Assert.Equal(-10m, Budget.ActualWeekly("Rates", actuals));     // not 520 for its one-day span
        Assert.Equal(-20m / 52m, Budget.ActualWeekly("Groceries", actuals));
    }

    [Fact]
    public void ActualWeekly_RollsUpTheSubtree()
    {
        DatabaseClass.SetParent("Groceries", "Living");
        DatabaseClass.SetParent("Vehicle", "Living");
        Tx(1, "2023-06-01", -70m, payee: "FRESHMART");
        Tx(2, "2023-06-14", -70m, payee: "ACME FUEL");
        Load();
        var actuals = Budget.Actuals();
        Assert.Equal(2m, actuals.Weeks);
        Assert.Equal(-70m, Budget.ActualWeekly("Living", actuals));
    }

    [Fact]
    public void Diff_IsTargetMinusActual_AndOnlyExpensesGoOverBudget()
    {
        var expense = new EffectiveTarget(0m, 100m, false);
        Assert.Equal(-20m, Budget.Diff(expense, -120m));
        Assert.True(Budget.IsOverBudget(expense, -120m));
        Assert.Equal(30m, Budget.Diff(expense, -70m));
        Assert.False(Budget.IsOverBudget(expense, -70m));

        var income = new EffectiveTarget(500m, 0m, false);
        Assert.Equal(-50m, Budget.Diff(income, 550m));
        Assert.False(Budget.IsOverBudget(income, 550m));
    }

    [Fact]
    public void Summary_PlannedVersusActual_ForAPeriod()
    {
        DatabaseClass.SetParent("Groceries", "Living");
        DatabaseClass.SetParent("Vehicle", "Living");
        Budget.SetTarget("Groceries", 50m, TargetFrequency.PerWeek, income: false);
        Budget.SetTarget("Vehicle", 40m, TargetFrequency.PerFortnight, income: false);
        Budget.SetTarget("Income", 1000m, TargetFrequency.PerWeek, income: true);

        // June 2023: exactly 2 weeks of data (1st..14th).
        Tx(1, "2023-06-01", 1800m, memo: "Wages");
        Tx(2, "2023-06-03", -150m, payee: "FRESHMART");
        Tx(3, "2023-06-14", -30m, payee: "ACME FUEL");
        Tx(4, "2023-07-20", -999m, payee: "FRESHMART");   // outside the period
        Load();

        var s = Budget.Summary(Month(2023, 6), expectedIncome: 950m);
        Assert.Equal(950m, s.ExpectedIncome);
        Assert.Equal(70m, s.ExpenseTargets);       // Living = 50 + 20, counted once through the parent
        Assert.Equal(1000m, s.IncomeTargets);
        Assert.Equal(880m, s.PlannedSpare);
        Assert.Equal(900m, s.ActualIncome);
        Assert.Equal(90m, s.ActualSpend);
        Assert.Equal(810m, s.ActualLeftover);
        var over = Assert.Single(s.MostOver);      // groceries 75/wk vs 50; fuel 15/wk vs 20 is fine
        Assert.Equal("Groceries", over.Category);
        Assert.Equal(25m, over.Over);
    }

    [Fact]
    public void Summary_MostOver_IsSortedAndCapped()
    {
        Tx(1, "2023-06-01", -100m, payee: "FRESHMART");
        Tx(2, "2023-06-07", -300m, payee: "ACME FUEL");
        Load();
        Budget.SetTarget("Groceries", 10m, TargetFrequency.PerWeek, income: false);
        Budget.SetTarget("Vehicle", 10m, TargetFrequency.PerWeek, income: false);
        var s = Budget.Summary(null, 0m, mostOverCount: 1);
        Assert.Equal("Vehicle", Assert.Single(s.MostOver).Category);
    }

    [Fact]
    public void Summary_NoData_IsZeroActuals()
    {
        var s = Budget.Summary(null, 0m);
        Assert.Equal(0m, s.ActualIncome);
        Assert.Equal(0m, s.ActualSpend);
        Assert.Empty(s.MostOver);
    }

    [Fact]
    public void BudgetJson_RoundTrip()
    {
        Budget.SetTarget("Groceries", 123.45m, TargetFrequency.PerMonth, income: false);
        Budget.SetTarget("Income", 2000m, TargetFrequency.PerFortnight, income: true);
        Budget.SetExpectedWeeklyIncome(987.65m);
        Assert.True(File.Exists(BudgetFile));

        Budget.Reset();
        Budget.Load();

        Assert.Equal(123.45m, Budget.TargetOf("Groceries")!.Amount);
        Assert.Equal(TargetFrequency.PerMonth, Budget.TargetOf("Groceries")!.Frequency);
        Assert.True(Budget.TargetOf("Income")!.Income);
        Assert.Equal(987.65m, Budget.ExpectedWeeklyIncome);
        Assert.Contains("\"PerMonth\"", File.ReadAllText(BudgetFile));
    }

    [Fact]
    public void BudgetJson_Corrupt_IsKeptAside_WarnedAbout_AndNotLostOnSave()
    {
        const string corrupt = "{\"Targets\": {\"Groceries\": ";
        File.WriteAllText(BudgetFile, corrupt);

        Budget.Load();
        Assert.Empty(Budget.Targets);
        Assert.Equal(0m, Budget.ExpectedWeeklyIncome);
        Assert.Contains(Path.GetFileName(BudgetFile), SafeFile.Warning, StringComparison.Ordinal);
        var copies = Directory.GetFiles(Path.GetDirectoryName(BudgetFile)!, Path.GetFileName(BudgetFile) + ".corrupt-*");
        Assert.Single(copies);

        Budget.SetTarget("Groceries", 10m, TargetFrequency.PerWeek, income: false);
        Assert.Equal(corrupt, File.ReadAllText(copies[0]));
        Assert.Equal(corrupt, File.ReadAllText(BudgetFile + ".bak"));
    }

    [Fact]
    public void BudgetJson_Missing_IsDefaultsOfZero()
    {
        Budget.Load();
        Assert.Empty(Budget.Targets);
        Assert.Equal(0m, Budget.ExpectedWeeklyIncome);
        Assert.Equal("", SafeFile.Warning);
    }
}
