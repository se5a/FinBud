using FinBud;
using Xunit;

namespace FinBud.Tests;

/// <summary>Weekly view: bucketing by start day, empty weeks, running total. Synthetic data only.</summary>
public class WeeklyTests : DatabaseTestBase
{
    private static DateTime D(string s) => DateTime.ParseExact(s, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    public static IEnumerable<object[]> EveryStartDay() =>
        Enum.GetValues<DayOfWeek>().Select(d => new object[] { d });

    [Theory]
    [MemberData(nameof(EveryStartDay))]
    public void WeekStart_IsOnTheStartDay_AndWithinTheLastSevenDays(DayOfWeek startDay)
    {
        // 2023-06-01 is a Thursday; check a full fortnight of dates.
        for (var date = D("2023-06-01"); date < D("2023-06-15"); date = date.AddDays(1))
        {
            var start = Budget.WeekStart(date, startDay);
            Assert.Equal(startDay, start.DayOfWeek);
            Assert.InRange((date - start).TotalDays, 0, 6);
        }
    }

    [Theory]
    [InlineData(DayOfWeek.Saturday, "2023-06-03", "2023-06-10")]   // Sat 3rd .. Fri 9th, Sat 10th starts a new week
    [InlineData(DayOfWeek.Monday, "2023-05-29", "2023-06-05")]
    [InlineData(DayOfWeek.Sunday, "2023-05-28", "2023-06-11")]    // Sat 3rd falls in the week from Sun 28 May
    public void Weeks_BucketsByStartDay(DayOfWeek startDay, string firstWeek, string secondWeek)
    {
        // Sat 3rd, Fri 9th, Sat 10th and Sun 11th June 2023
        var tx = new[]
        {
            Tx(1, "2023-06-03", -10m), Tx(2, "2023-06-09", -20m), Tx(3, "2023-06-10", -40m), Tx(4, "2023-06-11", 100m),
        };
        var weeks = Budget.Weeks(tx, startDay);
        Assert.Equal(D(firstWeek), weeks[0].Start);
        Assert.Contains(weeks, w => w.Start == D(secondWeek));
        Assert.Equal(4, weeks.Sum(w => w.Count));
        Assert.All(weeks, w => Assert.Equal(startDay, w.Start.DayOfWeek));
    }

    [Fact]
    public void Weeks_SaturdayStart_SplitsFridayFromSaturday()
    {
        var tx = new[] { Tx(1, "2023-06-09", -20m), Tx(2, "2023-06-10", -40m) };   // Fri, Sat
        var weeks = Budget.Weeks(tx, DayOfWeek.Saturday);
        Assert.Equal(2, weeks.Count);
        Assert.Equal(20m, weeks[0].Spending);
        Assert.Equal(40m, weeks[1].Spending);
    }

    [Fact]
    public void Weeks_EmptyWeeksInsideTheRange_AreZeroRows()
    {
        var tx = new[] { Tx(1, "2023-06-03", 100m), Tx(2, "2023-06-24", -30m) };     // three Saturdays apart
        var weeks = Budget.Weeks(tx, DayOfWeek.Saturday);
        Assert.Equal(new[] { D("2023-06-03"), D("2023-06-10"), D("2023-06-17"), D("2023-06-24") }, weeks.Select(w => w.Start));
        Assert.Equal(0, weeks[1].Count);
        Assert.Equal(0m, weeks[1].Income);
        Assert.Equal(0m, weeks[1].Spending);
        Assert.Equal(0m, weeks[2].Leftover);
    }

    [Fact]
    public void Weeks_RunningTotal_AddsLeftovers()
    {
        var tx = new[]
        {
            Tx(1, "2023-06-03", 500m), Tx(2, "2023-06-05", -120m),   // week 1: +380
            Tx(3, "2023-06-12", -450m),                              // week 2: -450
            Tx(4, "2023-06-17", 300m), Tx(5, "2023-06-18", -50.5m),  // week 3: +249.5
        };
        var weeks = Budget.Weeks(tx, DayOfWeek.Saturday);
        Assert.Equal(new[] { 380m, -450m, 249.5m }, weeks.Select(w => w.Leftover));
        Assert.Equal(new[] { 380m, -70m, 179.5m }, weeks.Select(w => w.RunningTotal));
        Assert.Equal(500m, weeks[0].Income);
        Assert.Equal(120m, weeks[0].Spending);
    }

    [Fact]
    public void Weeks_NoTransactions_IsEmpty()
    {
        Assert.Empty(Budget.Weeks(Array.Empty<RawTransactions>(), DayOfWeek.Saturday));
    }

    [Fact]
    public void WeekStartDay_DefaultsToSaturday_AndIsSaved()
    {
        Budget.Load();
        Assert.Equal(DayOfWeek.Saturday, Budget.WeekStartDay);
        Budget.SetWeekStartDay(DayOfWeek.Monday);
        Budget.Reset();
        Budget.Load();
        Assert.Equal(DayOfWeek.Monday, Budget.WeekStartDay);
        Assert.Contains("\"Monday\"", File.ReadAllText(BudgetFile));
    }

    [Fact]
    public void OlderBudgetJson_WithoutAStartDay_StillLoads()
    {
        File.WriteAllText(BudgetFile, "{\"Targets\":{},\"ExpectedWeeklyIncome\":12.5}");
        Budget.Load();
        Assert.Equal(DayOfWeek.Saturday, Budget.WeekStartDay);
        Assert.Equal(12.5m, Budget.ExpectedWeeklyIncome);
        Assert.Equal("", SafeFile.Warning);
    }
}
