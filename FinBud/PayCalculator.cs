using Newtonsoft.Json;

namespace FinBud;

/// <summary>One PAYE bracket: income from the previous bracket's limit up to <see cref="UpTo"/> (null = no limit) is taxed at <see cref="RatePercent"/>.</summary>
public sealed class TaxBracket
{
    public decimal? UpTo { get; set; }
    public decimal RatePercent { get; set; }
}

/// <summary>Pay calculator inputs, saved in budget.json. Built-in defaults are zero apart from the public NZ figures.</summary>
public sealed class PaySettings
{
    public decimal HourlyRate { get; set; }
    public decimal BaseHoursPerWeek { get; set; }
    public decimal OvertimeHoursPerWeek { get; set; }
    public decimal OvertimeMultiplier { get; set; } = 1.5m;
    public decimal WeeksPerYear { get; set; } = 52m;
    // Replace, not append to, the default list when loading budget.json.
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<TaxBracket> Brackets { get; set; } = PayCalculator.DefaultBrackets();
    /// <summary>ACC earners' levy rate, percent.</summary>
    public decimal AccRatePercent { get; set; } = PayCalculator.DefaultAccRatePercent;
    /// <summary>ACC maximum liable earnings per year.</summary>
    public decimal AccMaxEarnings { get; set; } = PayCalculator.DefaultAccMaxEarnings;
    /// <summary>When ticked, the Budget window uses the net weekly pay as expected income.</summary>
    public bool UseNetAsExpectedIncome { get; set; }
}

/// <summary>Tax in one bracket for a year's gross.</summary>
public sealed record BracketTax(decimal From, decimal? UpTo, decimal RatePercent, decimal Taxable, decimal Tax);

/// <summary>Pay calculator results per year; per-week figures divide by <see cref="WeeksPerYear"/>.</summary>
public sealed record PayResult(
    decimal GrossYear,
    IReadOnlyList<BracketTax> Brackets,
    decimal TaxYear,
    decimal AccYear,
    decimal NetYear,
    decimal WeeksPerYear)
{
    public decimal PerWeek(decimal yearly) => WeeksPerYear > 0 ? yearly / WeeksPerYear : 0m;
    public decimal GrossWeek => PerWeek(GrossYear);
    public decimal TaxWeek => PerWeek(TaxYear);
    public decimal AccWeek => PerWeek(AccYear);
    public decimal NetWeek => PerWeek(NetYear);
}

/// <summary>
/// NZ pay and tax: gross from hours (with overtime), annualised, taxed through the bracket table, less the ACC
/// earners' levy (capped at maximum liable earnings). Full decimal precision; round only for display. No ImGui.
/// Out of scope: KiwiSaver, student loan and secondary tax codes.
/// </summary>
public static class PayCalculator
{
    // PAYE bracket defaults as specified in PLAN-budget.md (approved 27 Nov 2026).
    // ACC earners' levy defaults: 2026/27 tax year (1 April 2026 - 31 March 2027), rate 1.75% and maximum liable
    // earnings $156,641, per IRD https://www.ird.govt.nz/acclevy (checked by Grace, Nov 2026).
    // All are editable in the app; the UI says to check them against IRD each April.
    public const decimal DefaultAccRatePercent = 1.75m;
    public const decimal DefaultAccMaxEarnings = 156641m;

    public static List<TaxBracket> DefaultBrackets() => new()
    {
        new TaxBracket { UpTo = 15600m, RatePercent = 10.5m },
        new TaxBracket { UpTo = 53500m, RatePercent = 17.5m },
        new TaxBracket { UpTo = 78100m, RatePercent = 30m },
        new TaxBracket { UpTo = 180000m, RatePercent = 33m },
        new TaxBracket { UpTo = null, RatePercent = 39m },
    };

    /// <summary>Weekly gross: base hours at the hourly rate plus overtime hours at rate x multiplier.</summary>
    public static decimal GrossWeekly(PaySettings s) =>
        s.HourlyRate * s.BaseHoursPerWeek + s.HourlyRate * s.OvertimeMultiplier * s.OvertimeHoursPerWeek;

    /// <summary>"" if the inputs make sense, else what's wrong (the calculation still runs on its best reading).</summary>
    public static string Validate(PaySettings s)
    {
        if (s.WeeksPerYear <= 0)
            return "Weeks per year must be more than zero.";
        if (s.HourlyRate < 0 || s.BaseHoursPerWeek < 0 || s.OvertimeHoursPerWeek < 0 || s.OvertimeMultiplier < 0)
            return "Rates and hours can't be negative.";
        if (s.Brackets.Count == 0)
            return "Add at least one tax bracket.";
        decimal previous = 0m;
        for (int i = 0; i < s.Brackets.Count; i++)
        {
            var b = s.Brackets[i];
            if (b.RatePercent < 0 || b.RatePercent > 100)
                return $"Bracket {i + 1}: the rate must be between 0 and 100%.";
            if (b.UpTo == null && i != s.Brackets.Count - 1)
                return $"Bracket {i + 1}: only the last bracket can have no limit.";
            if (b.UpTo is { } upTo)
            {
                if (upTo <= previous)
                    return $"Bracket {i + 1}: limits must go up.";
                previous = upTo;
            }
        }
        if (s.Brackets[^1].UpTo != null)
            return "The last bracket has a limit; income above it is taxed at the last bracket's rate.";
        if (s.AccRatePercent < 0 || s.AccMaxEarnings < 0)
            return "ACC rate and maximum can't be negative.";
        return "";
    }

    /// <summary>
    /// Tax on <paramref name="grossYear"/> through the bracket table. Brackets are applied in order of their
    /// limit; the last bracket is treated as open-ended so all income is taxed.
    /// </summary>
    public static List<BracketTax> TaxByBracket(decimal grossYear, IReadOnlyList<TaxBracket> brackets)
    {
        var ordered = brackets.OrderBy(b => b.UpTo ?? decimal.MaxValue).ToList();
        var result = new List<BracketTax>();
        decimal from = 0m;
        for (int i = 0; i < ordered.Count; i++)
        {
            bool last = i == ordered.Count - 1;
            decimal? upTo = last ? null : ordered[i].UpTo;
            decimal taxable = Math.Max(0m, (upTo is { } limit ? Math.Min(grossYear, limit) : grossYear) - from);
            result.Add(new BracketTax(from, ordered[i].UpTo, ordered[i].RatePercent, taxable, taxable * ordered[i].RatePercent / 100m));
            if (upTo is { } next)
                from = Math.Max(from, next);
        }
        return result;
    }

    /// <summary>ACC earners' levy: rate x earnings, with earnings capped at the maximum liable earnings.</summary>
    public static decimal AccLevy(decimal grossYear, decimal ratePercent, decimal maxEarnings) =>
        Math.Min(Math.Max(0m, grossYear), Math.Max(0m, maxEarnings)) * ratePercent / 100m;

    public static PayResult Calculate(PaySettings s)
    {
        decimal grossYear = GrossWeekly(s) * Math.Max(0m, s.WeeksPerYear);
        var brackets = TaxByBracket(grossYear, s.Brackets);
        decimal tax = brackets.Sum(b => b.Tax);
        decimal acc = AccLevy(grossYear, s.AccRatePercent, s.AccMaxEarnings);
        return new PayResult(grossYear, brackets, tax, acc, grossYear - tax - acc, s.WeeksPerYear);
    }
}
