using FinBud;
using Xunit;

namespace FinBud.Tests;

/// <summary>NZ pay and tax calculator. Made-up pay figures; brackets are the plan's public defaults.</summary>
public class PayCalculatorTests : DatabaseTestBase
{
    private static decimal Tax(decimal gross) =>
        PayCalculator.TaxByBracket(gross, PayCalculator.DefaultBrackets()).Sum(b => b.Tax);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(15600, 1638)]          // 15,600 x 10.5%
    [InlineData(15601, 1638.175)]      // first dollar in the 17.5% bracket
    [InlineData(53500, 8270.5)]        // + 37,900 x 17.5%
    [InlineData(78100, 15650.5)]       // + 24,600 x 30%
    [InlineData(180000, 49277.5)]      // + 101,900 x 33%
    public void Tax_AtBracketEdges(double gross, double expected)
    {
        Assert.Equal((decimal)expected, Tax((decimal)gross));
    }

    [Fact]
    public void Tax_TopBracket()
    {
        Assert.Equal(49277.5m + 20000m * 0.39m, Tax(200000m));
        var top = PayCalculator.TaxByBracket(200000m, PayCalculator.DefaultBrackets())[^1];
        Assert.Equal(180000m, top.From);
        Assert.Equal(20000m, top.Taxable);
        Assert.Equal(39m, top.RatePercent);
    }

    [Fact]
    public void Gross_IncludesOvertime_AndIsAnnualised()
    {
        var s = new PaySettings { HourlyRate = 30m, BaseHoursPerWeek = 40m, OvertimeHoursPerWeek = 4m };
        Assert.Equal(1.5m, s.OvertimeMultiplier);
        Assert.Equal(52m, s.WeeksPerYear);
        Assert.Equal(1200m + 180m, PayCalculator.GrossWeekly(s));

        var r = PayCalculator.Calculate(s);
        Assert.Equal(1380m * 52m, r.GrossYear);       // 71,760
        Assert.Equal(1380m, r.GrossWeek);
        decimal tax = 1638m + 6632.5m + (71760m - 53500m) * 0.30m;
        Assert.Equal(tax, r.TaxYear);
        Assert.Equal(71760m * 0.0175m, r.AccYear);                // 1,255.80 (2026/27 default 1.75%)
        Assert.Equal(71760m - tax - 71760m * 0.0175m, r.NetYear);
        Assert.Equal(56755.70m, r.NetYear);
        Assert.Equal(1091.46m, Math.Round(r.NetWeek, 2));
        Assert.Equal(r.NetYear / 52m, r.NetWeek);
    }

    [Fact]
    public void Overtime_UsesTheMultiplier()
    {
        var s = new PaySettings { HourlyRate = 20m, BaseHoursPerWeek = 0m, OvertimeHoursPerWeek = 10m, OvertimeMultiplier = 2m };
        Assert.Equal(400m, PayCalculator.GrossWeekly(s));
    }

    [Fact]
    public void Acc_IsCappedAtMaximumLiableEarnings()
    {
        Assert.Equal(100000m * 0.0175m, PayCalculator.AccLevy(100000m, 1.75m, 156641m));
        Assert.Equal(156641m * 0.0175m, PayCalculator.AccLevy(156641m, 1.75m, 156641m));
        Assert.Equal(156641m * 0.0175m, PayCalculator.AccLevy(250000m, 1.75m, 156641m));
        var r = PayCalculator.Calculate(new PaySettings { HourlyRate = 100m, BaseHoursPerWeek = 50m });   // 260,000
        Assert.Equal(2741.2175m, r.AccYear);   // capped: 156,641 x 1.75%
    }

    [Fact]
    public void EditedBracketTable_IsUsed()
    {
        var s = new PaySettings
        {
            HourlyRate = 25m, BaseHoursPerWeek = 40m, WeeksPerYear = 50m,     // 50,000 a year
            Brackets = new List<TaxBracket>
            {
                new() { UpTo = 20000m, RatePercent = 0m },
                new() { UpTo = 40000m, RatePercent = 10m },
                new() { UpTo = null, RatePercent = 20m },
            },
            AccRatePercent = 0m,
        };
        var r = PayCalculator.Calculate(s);
        Assert.Equal(50000m, r.GrossYear);
        Assert.Equal(new[] { 0m, 2000m, 2000m }, r.Brackets.Select(b => b.Tax));
        Assert.Equal(4000m, r.TaxYear);
        Assert.Equal(46000m, r.NetYear);
        Assert.Equal(920m, r.NetWeek);                // per week uses weeks per year
        Assert.Equal("", PayCalculator.Validate(s));
    }

    [Fact]
    public void Validate_FlagsBadTables()
    {
        var s = new PaySettings();
        Assert.Equal("", PayCalculator.Validate(s));
        s.Brackets[1].UpTo = 10000m;                  // below the previous limit
        Assert.NotEqual("", PayCalculator.Validate(s));
        s = new PaySettings { WeeksPerYear = 0m };
        Assert.NotEqual("", PayCalculator.Validate(s));
        Assert.Equal(0m, PayCalculator.Calculate(s).NetWeek);   // no divide by zero
        s = new PaySettings();
        s.Brackets[^1].UpTo = 200000m;                // income above it is still taxed at the last rate
        Assert.NotEqual("", PayCalculator.Validate(s));
        Assert.Equal(49277.5m + 50000m * 0.39m, PayCalculator.TaxByBracket(230000m, s.Brackets).Sum(b => b.Tax));
    }

    [Fact]
    public void Defaults_AreZeroApartFromPublicFigures()
    {
        var s = new PaySettings();
        Assert.Equal(0m, s.HourlyRate);
        Assert.Equal(0m, s.BaseHoursPerWeek);
        Assert.Equal(0m, s.OvertimeHoursPerWeek);
        Assert.False(s.UseNetAsExpectedIncome);
        Assert.Equal(1.75m, s.AccRatePercent);    // IRD 2026/27
        Assert.Equal(156641m, s.AccMaxEarnings);
        Assert.Equal(5, s.Brackets.Count);
        Assert.Equal(0m, PayCalculator.Calculate(s).NetYear);
    }

    [Fact]
    public void PaySettings_RoundTripThroughBudgetJson_WithoutDuplicatingBrackets()
    {
        Budget.Load();
        Budget.Pay.HourlyRate = 31.5m;
        Budget.Pay.OvertimeHoursPerWeek = 3m;
        Budget.Pay.Brackets[0].RatePercent = 11m;
        Budget.Pay.Brackets.RemoveAt(4);
        Budget.Pay.UseNetAsExpectedIncome = true;
        Assert.True(Budget.Save());

        Budget.Reset();
        Budget.Load();
        Assert.Equal(31.5m, Budget.Pay.HourlyRate);
        Assert.Equal(3m, Budget.Pay.OvertimeHoursPerWeek);
        Assert.Equal(4, Budget.Pay.Brackets.Count);
        Assert.Equal(11m, Budget.Pay.Brackets[0].RatePercent);
        Assert.True(Budget.Pay.UseNetAsExpectedIncome);
    }

    [Fact]
    public void UseNetWeeklyPay_FeedsTheBudget()
    {
        Budget.Load();
        Budget.SetExpectedWeeklyIncome(500m);
        Budget.Pay.HourlyRate = 30m;
        Budget.Pay.BaseHoursPerWeek = 40m;
        Assert.Equal(500m, Budget.PlannedWeeklyIncome());

        Budget.Pay.UseNetAsExpectedIncome = true;
        decimal net = PayCalculator.Calculate(Budget.Pay).NetWeek;
        Assert.Equal(net, Budget.PlannedWeeklyIncome());
        Assert.Equal(net, Budget.Summary(null, Budget.PlannedWeeklyIncome()).ExpectedIncome);
        Assert.InRange(net, 900m, 1100m);   // 1,200 gross a week less PAYE and ACC
    }
}
