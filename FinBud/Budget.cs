using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace FinBud;

public enum TargetFrequency
{
    PerWeek,
    PerFortnight,
    PerMonth,
    PerYear,
}

/// <summary>A category's budget target: a positive amount per <see cref="Frequency"/>, as income or expense.</summary>
public sealed class BudgetTarget
{
    public decimal Amount { get; set; }

    [JsonConverter(typeof(StringEnumConverter))]
    public TargetFrequency Frequency { get; set; } = TargetFrequency.PerWeek;

    /// <summary>True for an income target; false (the default) for an expense target.</summary>
    public bool Income { get; set; }
}

/// <summary>A category's rolled-up target in weekly terms: its own target plus every sub-category's, kept as
/// separate income and expense parts (both positive). <see cref="SignedWeekly"/> is the net (income +, expense -)
/// shown on a row; <see cref="IncludesChildren"/> is true when any sub-category contributed.</summary>
public readonly record struct EffectiveTarget(decimal IncomeWeekly, decimal ExpenseWeekly, bool IncludesChildren)
{
    public decimal SignedWeekly => IncomeWeekly - ExpenseWeekly;
    public bool IsIncome => SignedWeekly > 0;
    public decimal Weekly => Math.Abs(SignedWeekly);
}

/// <summary>Totals for a span of data: credits are income, debits are spending (negative).</summary>
public sealed record BudgetActuals(
    decimal Weeks,
    decimal Income,
    decimal Spend,
    IReadOnlyDictionary<string, decimal> CategoryTotals,
    int Count);

public readonly record struct OverTarget(string Category, decimal TargetWeekly, decimal ActualWeekly)
{
    public decimal Over => ActualWeekly - TargetWeekly;
}

/// <summary>Planned versus actual weekly figures for the Budget window. All amounts are positive per-week values.</summary>
public sealed record BudgetSummary(
    decimal ExpectedIncome,
    decimal IncomeTargets,
    decimal ExpenseTargets,
    decimal PlannedSpare,
    decimal ActualIncome,
    decimal ActualSpend,
    decimal ActualLeftover,
    IReadOnlyList<OverTarget> MostOver);

/// <summary>
/// Budget targets and the figures built from them. Saved to budget.json in the working directory (next to
/// configs.json) through <see cref="SafeFile"/>. Built-in defaults are zero. No ImGui.
/// </summary>
public static partial class Budget
{
    public static string BudgetPath = "budget.json";

    /// <summary>Category name -> target.</summary>
    public static Dictionary<string, BudgetTarget> Targets = new();

    /// <summary>Expected weekly income entered by hand in the Budget window.</summary>
    public static decimal ExpectedWeeklyIncome;

    /// <summary>Pay calculator inputs (View &gt; Pay Calculator).</summary>
    public static PaySettings Pay = new();

    /// <summary>The weekly income the plan uses: net weekly pay when "Use net weekly pay" is ticked, else the hand-entered figure.</summary>
    public static decimal PlannedWeeklyIncome()
    {
        EnsureLoaded();
        return Pay.UseNetAsExpectedIncome ? PayCalculator.Calculate(Pay).NetWeek : ExpectedWeeklyIncome;
    }

    private static bool _loaded;

    /// <summary>What budget.json holds. Fields are added, never renamed, so older files still load.</summary>
    private sealed class BudgetFile
    {
        public Dictionary<string, BudgetTarget>? Targets { get; set; }
        public decimal ExpectedWeeklyIncome { get; set; }

        [JsonConverter(typeof(StringEnumConverter))]
        public DayOfWeek? WeekStartDay { get; set; }

        public PaySettings? Pay { get; set; }
    }

    public static void Reset()
    {
        Targets = new Dictionary<string, BudgetTarget>();
        ExpectedWeeklyIncome = 0m;
        WeekStartDay = DefaultWeekStartDay;
        Pay = new PaySettings();
        _loaded = false;
    }

    public static void EnsureLoaded()
    {
        if (!_loaded)
            Load();
    }

    /// <summary>Load budget.json. Missing = defaults; corrupt or unreadable = copied aside with a warning, then defaults.</summary>
    public static void Load()
    {
        Reset();
        _loaded = true;
        try
        {
            if (!File.Exists(BudgetPath))
                return;
            var file = JsonConvert.DeserializeObject<BudgetFile>(File.ReadAllText(BudgetPath));
            if (file == null)
                return;
            foreach (var (name, target) in file.Targets ?? new Dictionary<string, BudgetTarget>())
            {
                if (!string.IsNullOrWhiteSpace(name) && target != null && target.Amount >= 0)
                    Targets[name] = target;
            }
            ExpectedWeeklyIncome = file.ExpectedWeeklyIncome;
            if (file.WeekStartDay is { } day && Enum.IsDefined(day))
                WeekStartDay = day;
            if (file.Pay != null)
            {
                Pay = file.Pay;
                Pay.Brackets ??= PayCalculator.DefaultBrackets();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            SafeFile.PreserveCorrupt(BudgetPath, e.Message);
            Reset();
            _loaded = true;
        }
    }

    /// <summary>Save budget.json safely. Returns false (with the warning banner) if it couldn't be saved.</summary>
    public static bool Save()
    {
        var file = new BudgetFile
        {
            Targets = new SortedDictionary<string, BudgetTarget>(Targets).ToDictionary(p => p.Key, p => p.Value),
            ExpectedWeeklyIncome = ExpectedWeeklyIncome,
            WeekStartDay = WeekStartDay,
            Pay = Pay,
        };
        return SafeFile.Save(BudgetPath, JsonConvert.SerializeObject(file, Formatting.Indented));
    }

    public static readonly string[] FrequencyLabels = { "Per Week", "Per Fortnight", "Per Month", "Per Year" };

    /// <summary>Weekly equivalent of an amount, at full precision: week = a, fortnight = a/2, month = a*12/52, year = a/52.</summary>
    public static decimal Weekly(decimal amount, TargetFrequency frequency) => frequency switch
    {
        TargetFrequency.PerWeek => amount,
        TargetFrequency.PerFortnight => amount / 2m,
        TargetFrequency.PerMonth => amount * 12m / 52m,
        TargetFrequency.PerYear => amount / 52m,
        _ => amount,
    };

    public static BudgetTarget? TargetOf(string category)
    {
        EnsureLoaded();
        return Targets.TryGetValue(category, out var t) ? t : null;
    }

    /// <summary>True when the category's rows (whole subtree, all data) are mostly credits: the default for a new target.</summary>
    public static bool DefaultIncome(string category) => DatabaseClass.Rollup(category).TotalAmount > 0;

    /// <summary>
    /// Set a category's target and save. <paramref name="income"/> null keeps the current kind, or for a new target
    /// uses <see cref="DefaultIncome"/>. Returns "" or an error (nothing changes then).
    /// </summary>
    public static string SetTarget(string category, decimal amount, TargetFrequency frequency, bool? income = null)
    {
        EnsureLoaded();
        if (string.IsNullOrWhiteSpace(category))
            return "Pick a category.";
        if (amount < 0)
            return "Enter a positive amount; choose Income or Expense separately.";
        bool kind = income ?? (Targets.TryGetValue(category, out var old) ? old.Income : DefaultIncome(category));
        Targets[category] = new BudgetTarget { Amount = amount, Frequency = frequency, Income = kind };
        Save();
        return "";
    }

    public static void ClearTarget(string category)
    {
        EnsureLoaded();
        if (Targets.Remove(category))
            Save();
    }

    public static void SetExpectedWeeklyIncome(decimal amount)
    {
        EnsureLoaded();
        if (amount == ExpectedWeeklyIncome)
            return;
        ExpectedWeeklyIncome = amount;
        Save();
    }

    /// <summary>
    /// The category's rolled-up target: its own target (signed weekly) plus each child's rolled-up target,
    /// recursively. Null only when neither the category nor anything under it has a target.
    /// </summary>
    public static EffectiveTarget? TargetFor(string category) => TargetFor(category, new HashSet<string>());

    private static EffectiveTarget? TargetFor(string category, HashSet<string> seen)
    {
        EnsureLoaded();
        if (!seen.Add(category))
            return null;   // cycle guard (cycles are rejected, but never loop on a bad file)
        decimal income = 0m, expense = 0m;
        bool any = false, fromChildren = false;
        if (Targets.TryGetValue(category, out var own))
        {
            decimal w = Weekly(own.Amount, own.Frequency);
            if (own.Income) income += w; else expense += w;
            any = true;
        }
        foreach (var child in DatabaseClass.ChildrenOf(category))
        {
            if (TargetFor(child, seen) is { } t)
            {
                income += t.IncomeWeekly;
                expense += t.ExpenseWeekly;
                any = fromChildren = true;
            }
        }
        return any ? new EffectiveTarget(income, expense, fromChildren) : null;
    }

    /// <summary>Weeks in an inclusive date span: (days + 1) / 7, at least one week (same rule as the Week Avg column).</summary>
    public static decimal WeeksBetween(DateTime first, DateTime last)
    {
        decimal days = (decimal)(last.Date - first.Date).TotalDays + 1m;
        return Math.Max(1m, days / 7m);
    }

    /// <summary>True when <paramref name="date"/> is inside <paramref name="period"/> (null or All = everything).</summary>
    public static bool InPeriod(SankeyPeriod? period, DateTime date)
    {
        if (period == null || period.Id == SankeyLayout.AllPeriodId)
            return true;
        if (period.IsYear)
            return date.Year == period.Year;
        return date.Year == period.Year && date.Month == period.Month;
    }

    /// <summary>
    /// Totals for the loaded transactions inside <paramref name="period"/>. Weeks run from the first to the last
    /// transaction in the period across ALL categories, so a sparse category (a yearly bill) isn't inflated.
    /// </summary>
    public static BudgetActuals Actuals(SankeyPeriod? period = null)
    {
        var totals = new Dictionary<string, decimal>();
        decimal income = 0m, spend = 0m;
        DateTime first = DateTime.MaxValue, last = DateTime.MinValue;
        int count = 0;
        foreach (var tx in DatabaseClass.RawTransactions.Values)
        {
            if (!InPeriod(period, tx.DateTime))
                continue;
            count++;
            if (tx.DateTime < first) first = tx.DateTime;
            if (tx.DateTime > last) last = tx.DateTime;
            if (tx.Amount >= 0) income += tx.Amount; else spend += tx.Amount;
            string category = DatabaseClass.KeyMap.TryGetValue(tx.UniqueID, out var c)
                ? c
                : (tx.Amount > 0 ? DatabaseClass.OtherIncome : DatabaseClass.OtherDebit);
            totals[category] = totals.GetValueOrDefault(category) + tx.Amount;
        }
        decimal weeks = count == 0 ? 1m : WeeksBetween(first, last);
        return new BudgetActuals(weeks, income, spend, totals, count);
    }

    /// <summary>Signed actual weekly amount for a category's whole subtree (plus its own rows).</summary>
    public static decimal ActualWeekly(string category, BudgetActuals actuals)
    {
        decimal total = 0m;
        foreach (var (name, amount) in actuals.CategoryTotals)
        {
            if (DatabaseClass.CategoryPath(name).Contains(category))
                total += amount;
        }
        return total / actuals.Weeks;
    }

    /// <summary>
    /// Diff = target minus actual weekly, both as positive amounts on the target's side: for an expense target
    /// that's target minus spending (negative = over budget); for income, target minus income received.
    /// </summary>
    public static decimal Diff(EffectiveTarget target, decimal actualSignedWeekly) =>
        target.IsIncome ? target.Weekly - actualSignedWeekly : target.Weekly + actualSignedWeekly;

    /// <summary>Only expense targets are "over budget": spending more than the target.</summary>
    public static bool IsOverBudget(EffectiveTarget target, decimal actualSignedWeekly) =>
        !target.IsIncome && Diff(target, actualSignedWeekly) < 0m;

    /// <summary>Planned versus actual for a period. <paramref name="expectedIncome"/> is the weekly income to plan with.</summary>
    public static BudgetSummary Summary(SankeyPeriod? period, decimal expectedIncome, int mostOverCount = 5)
    {
        EnsureLoaded();
        var actuals = Actuals(period);
        // Totals add up the income and expense parts of each top-level category's rolled-up target separately, so
        // mixed children don't net to one side and a parent and its children aren't counted twice.
        decimal incomeTargets = 0m, expenseTargets = 0m;
        foreach (var (name, depth) in DatabaseClass.CategoryTree())
        {
            if (depth != 0 || TargetFor(name) is not { } t)
                continue;
            incomeTargets += t.IncomeWeekly;
            expenseTargets += t.ExpenseWeekly;
        }
        // Each category with its own expense target is compared against the expense part of its rolled-up target.
        var over = new List<OverTarget>();
        foreach (var (name, target) in Targets)
        {
            if (target.Income || TargetFor(name) is not { } rolled)
                continue;
            decimal spent = -ActualWeekly(name, actuals);
            if (spent > rolled.ExpenseWeekly)
                over.Add(new OverTarget(name, rolled.ExpenseWeekly, spent));
        }
        decimal actualIncome = actuals.Income / actuals.Weeks;
        decimal actualSpend = -actuals.Spend / actuals.Weeks;
        return new BudgetSummary(
            expectedIncome,
            incomeTargets,
            expenseTargets,
            expectedIncome - expenseTargets,
            actualIncome,
            actualSpend,
            actualIncome - actualSpend,
            over.OrderByDescending(o => o.Over).ThenBy(o => o.Category, StringComparer.Ordinal).Take(mostOverCount).ToList());
    }
}
