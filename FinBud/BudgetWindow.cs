using System.Globalization;
using System.Numerics;
using ImGuiNET;

namespace FinBud;

/// <summary>
/// View &gt; Budget: planned versus actual weekly figures for a period (All / year / month, the same picker as
/// the Sankey). Planned figures come from the targets and the expected weekly income; actual figures from the
/// loaded transactions. Figures are shown per week, rounded to 2 dp.
/// </summary>
public static class BudgetWindow
{
    public static bool IsActive;
    static string? _periodId;
    static string? _incomeText;
    static readonly Vector4 OverColour = new(0.95f, 0.55f, 0.5f, 1f);
    static readonly Vector4 GoodColour = new(0.55f, 0.85f, 0.55f, 1f);

    /// <summary>The weekly income the plan uses (hand-entered, or net weekly pay from the Pay Calculator).</summary>
    public static decimal ExpectedIncome() => Budget.PlannedWeeklyIncome();

    public static void Display()
    {
        if (!IsActive)
            return;
        ImGui.SetNextWindowSize(new Vector2(560, 440), ImGuiCond.FirstUseEver);
        if (ImGui.Begin("Budget", ref IsActive))
            DrawContents();
        ImGui.End();
    }

    static void DrawContents()
    {
        var periods = SankeyLayout.Periods(SankeyData.Build(SankeyData.FromDatabase()));
        var period = SankeyLayout.Resolve(periods, _periodId);
        if (period != null)
            _periodId = period.Id;

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Period");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(160);
        if (ImGui.BeginCombo("##budget-period", period?.Label ?? "All"))
        {
            foreach (var option in periods)
            {
                bool selected = period != null && option.Id == period.Id;
                string label = option.IsYear || option.Id == SankeyLayout.AllPeriodId ? option.Label : "    " + option.Label;
                if (ImGui.Selectable(label + "###" + option.Id, selected))
                    _periodId = option.Id;
                if (selected)
                    ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }

        DrawExpectedIncome();

        var summary = Budget.Summary(period, ExpectedIncome());
        ImGui.Separator();
        if (ImGui.BeginTable("##budget-summary", 3, ImGuiTableFlags.Borders | ImGuiTableFlags.SizingFixedFit))
        {
            ImGui.TableSetupColumn("Per week");
            ImGui.TableSetupColumn("Planned", ImGuiTableColumnFlags.WidthFixed, 110);
            ImGui.TableSetupColumn("Actual", ImGuiTableColumnFlags.WidthFixed, 110);
            ImGui.TableHeadersRow();
            Row("Income", summary.ExpectedIncome, summary.ActualIncome, higherIsBetter: true);
            Row("Spending", summary.ExpenseTargets, summary.ActualSpend, higherIsBetter: false);
            Row("Spare change / leftover", summary.PlannedSpare, summary.ActualLeftover, higherIsBetter: true);
            ImGui.EndTable();
        }
        ImGui.TextDisabled($"Weekly targets total: expenses {Money(summary.ExpenseTargets)}, income {Money(summary.IncomeTargets)}");
        if (DatabaseClass.RawTransactions.Count == 0)
            ImGui.TextDisabled("No transactions loaded yet: actual figures are zero.");

        ImGui.Separator();
        ImGui.TextUnformatted("Most over target");
        if (summary.MostOver.Count == 0)
            ImGui.TextDisabled("Nothing is over its target in this period.");
        foreach (var over in summary.MostOver)
            ImGui.TextColored(OverColour, $"{over.Category}: {Money(over.ActualWeekly)}/wk vs target {Money(over.TargetWeekly)} (+{Money(over.Over)})");
    }

    static void DrawExpectedIncome()
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Expected weekly income");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(120);
        Budget.EnsureLoaded();
        if (Budget.Pay.UseNetAsExpectedIncome)
        {
            ImGui.BeginDisabled();
            string net = Money(Budget.PlannedWeeklyIncome());
            ImGui.InputText("##expected-income-pay", ref net, 32, ImGuiInputTextFlags.ReadOnly);
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.TextDisabled("net weekly pay from the Pay Calculator");
            return;
        }
        string text = _incomeText ?? Budget.ExpectedWeeklyIncome.ToString("0.##", CultureInfo.CurrentCulture);
        if (ImGui.InputText("##expected-income", ref text, 32))
            _incomeText = text;
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            if (decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out var amount)
                || decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out amount))
                Budget.SetExpectedWeeklyIncome(Math.Max(0m, amount));
            _incomeText = null;
        }
    }

    static void Row(string label, decimal planned, decimal actual, bool higherIsBetter)
    {
        ImGui.TableNextRow();
        ImGui.TableSetColumnIndex(0);
        ImGui.TextUnformatted(label);
        ImGui.TableSetColumnIndex(1);
        ImGui.TextUnformatted(Money(planned));
        ImGui.TableSetColumnIndex(2);
        bool worse = higherIsBetter ? actual < planned : actual > planned;
        ImGui.TextColored(worse ? OverColour : GoodColour, Money(actual));
    }

    static string Money(decimal amount) => amount.ToString("#,0.00", CultureInfo.CurrentCulture);
}
