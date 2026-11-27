namespace FinBud;

/// <summary>One week in the Weekly view. Spending is a positive amount; Leftover = Income - Spending.</summary>
public readonly record struct WeekRow(DateTime Start, decimal Income, decimal Spending, decimal Leftover, decimal RunningTotal, int Count);

public static partial class Budget
{
    /// <summary>The old spreadsheet's weeks started on Saturday.</summary>
    public const DayOfWeek DefaultWeekStartDay = DayOfWeek.Saturday;

    /// <summary>Which day the Weekly view's weeks start on (saved in budget.json).</summary>
    public static DayOfWeek WeekStartDay = DefaultWeekStartDay;

    public static void SetWeekStartDay(DayOfWeek day)
    {
        EnsureLoaded();
        if (day == WeekStartDay)
            return;
        WeekStartDay = day;
        Save();
    }

    /// <summary>The start of the week (on <paramref name="startDay"/>) that contains <paramref name="date"/>.</summary>
    public static DateTime WeekStart(DateTime date, DayOfWeek startDay)
    {
        int back = ((int)date.DayOfWeek - (int)startDay + 7) % 7;
        return date.Date.AddDays(-back);
    }

    /// <summary>
    /// Transactions bucketed into weeks starting on <paramref name="startDay"/>, oldest first, from the week of the
    /// first transaction to the week of the last. Weeks with no transactions are zero rows. Credits are income,
    /// debits spending; the running total adds up each week's leftover.
    /// </summary>
    public static List<WeekRow> Weeks(IEnumerable<RawTransactions> transactions, DayOfWeek startDay)
    {
        var byWeek = new SortedDictionary<DateTime, (decimal Income, decimal Spending, int Count)>();
        foreach (var tx in transactions)
        {
            var start = WeekStart(tx.DateTime, startDay);
            var week = byWeek.GetValueOrDefault(start);
            if (tx.Amount >= 0) week.Income += tx.Amount; else week.Spending -= tx.Amount;
            week.Count++;
            byWeek[start] = week;
        }
        var rows = new List<WeekRow>();
        if (byWeek.Count == 0)
            return rows;
        decimal running = 0m;
        for (var start = byWeek.Keys.First(); start <= byWeek.Keys.Last(); start = start.AddDays(7))
        {
            var week = byWeek.GetValueOrDefault(start);
            decimal leftover = week.Income - week.Spending;
            running += leftover;
            rows.Add(new WeekRow(start, week.Income, week.Spending, leftover, running, week.Count));
        }
        return rows;
    }
}
