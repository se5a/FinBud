using System.Globalization;
using System.Numerics;
using ImGuiNET;

namespace FinBud;

/// <summary>
/// View &gt; Pay Calculator: NZ pay and tax from an hourly rate and hours. Inputs, the bracket table and the ACC
/// figures are editable and saved in budget.json; results are shown per year and per week.
/// </summary>
public static class PayCalculatorWindow
{
    public static bool IsActive;
    static readonly Dictionary<string, string> _text = new();
    static readonly Vector4 WarnColour = new(1f, 0.75f, 0.2f, 1f);

    public static void Display()
    {
        if (!IsActive)
            return;
        ImGui.SetNextWindowSize(new Vector2(660, 720), ImGuiCond.FirstUseEver);
        if (ImGui.Begin("Pay Calculator", ref IsActive))
            DrawContents();
        ImGui.End();
    }

    static void DrawContents()
    {
        Budget.EnsureLoaded();
        var pay = Budget.Pay;
        bool changed = false;

        ImGui.SeparatorText("Pay");
        changed |= DecimalInput("Hourly rate", "rate", pay.HourlyRate, v => pay.HourlyRate = v);
        changed |= DecimalInput("Base hours per week", "base", pay.BaseHoursPerWeek, v => pay.BaseHoursPerWeek = v);
        changed |= DecimalInput("Overtime hours per week", "ot", pay.OvertimeHoursPerWeek, v => pay.OvertimeHoursPerWeek = v);
        changed |= DecimalInput("Overtime multiplier", "otx", pay.OvertimeMultiplier, v => pay.OvertimeMultiplier = v);
        changed |= DecimalInput("Weeks per year", "weeks", pay.WeeksPerYear, v => pay.WeeksPerYear = v);

        ImGui.SeparatorText("PAYE tax brackets");
        if (ImGui.BeginTable("##brackets", 4, ImGuiTableFlags.Borders | ImGuiTableFlags.SizingFixedFit))
        {
            ImGui.TableSetupColumn("From", ImGuiTableColumnFlags.WidthFixed, 110);
            ImGui.TableSetupColumn("Up to (blank = no limit)", ImGuiTableColumnFlags.WidthFixed, 170);
            ImGui.TableSetupColumn("Rate %", ImGuiTableColumnFlags.WidthFixed, 90);
            ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 70);
            ImGui.TableHeadersRow();
            int remove = -1;
            decimal from = 0m;
            for (int i = 0; i < pay.Brackets.Count; i++)
            {
                var bracket = pay.Brackets[i];
                ImGui.TableNextRow();
                ImGui.TableSetColumnIndex(0);
                ImGui.TextDisabled(Money(from));
                ImGui.TableSetColumnIndex(1);
                changed |= OptionalDecimalCell("upto" + i, bracket.UpTo, v => bracket.UpTo = v);
                ImGui.TableSetColumnIndex(2);
                changed |= DecimalCell("rate" + i, bracket.RatePercent, v => bracket.RatePercent = v);
                ImGui.TableSetColumnIndex(3);
                if (pay.Brackets.Count > 1 && ImGui.SmallButton("Remove##b" + i))
                    remove = i;
                if (bracket.UpTo is { } upTo)
                    from = upTo;
            }
            ImGui.EndTable();
            if (remove >= 0)
            {
                pay.Brackets.RemoveAt(remove);
                _text.Clear();
                changed = true;
            }
        }
        if (ImGui.Button("Add bracket"))
        {
            pay.Brackets.Add(new TaxBracket { UpTo = null, RatePercent = pay.Brackets.Count > 0 ? pay.Brackets[^1].RatePercent : 0m });
            changed = true;
        }
        ImGui.SameLine();
        if (ImGui.Button("Reset to NZ defaults"))
        {
            pay.Brackets = PayCalculator.DefaultBrackets();
            pay.AccRatePercent = PayCalculator.DefaultAccRatePercent;
            pay.AccMaxEarnings = PayCalculator.DefaultAccMaxEarnings;
            _text.Clear();
            changed = true;
        }

        ImGui.SeparatorText("ACC earners' levy");
        changed |= DecimalInput("Levy rate %", "accrate", pay.AccRatePercent, v => pay.AccRatePercent = v);
        changed |= DecimalInput("Maximum liable earnings", "accmax", pay.AccMaxEarnings, v => pay.AccMaxEarnings = v);
        ImGui.TextColored(WarnColour, "Check the brackets and ACC figures against IRD each April.");

        string problem = PayCalculator.Validate(pay);
        if (problem != "")
            ImGui.TextColored(WarnColour, problem);

        var result = PayCalculator.Calculate(pay);
        ImGui.SeparatorText("Results");
        if (ImGui.BeginTable("##payresult", 3, ImGuiTableFlags.Borders | ImGuiTableFlags.SizingFixedFit))
        {
            ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 300);
            ImGui.TableSetupColumn("Per year", ImGuiTableColumnFlags.WidthFixed, 100);
            ImGui.TableSetupColumn("Per week", ImGuiTableColumnFlags.WidthFixed, 100);
            ImGui.TableHeadersRow();
            ResultRow("Gross", result.GrossYear, result);
            foreach (var b in result.Brackets)
            {
                string range = b.UpTo is { } upTo && b != result.Brackets[^1] ? $"{Money(b.From)} - {Money(upTo)}" : $"over {Money(b.From)}";
                ResultRow($"  Tax {b.RatePercent.ToString("0.##", CultureInfo.CurrentCulture)}% ({range})", b.Tax, result, dim: true);
            }
            ResultRow("Tax total", result.TaxYear, result);
            ResultRow("ACC levy", result.AccYear, result);
            ResultRow("Net", result.NetYear, result);
            ImGui.EndTable();
        }

        bool useNet = pay.UseNetAsExpectedIncome;
        if (ImGui.Checkbox("Use net weekly pay as expected income", ref useNet))
        {
            pay.UseNetAsExpectedIncome = useNet;
            changed = true;
        }
        ImGui.TextDisabled("Feeds the Budget window's expected weekly income.");

        if (changed)
            Budget.Save();
    }

    static void ResultRow(string label, decimal yearly, PayResult result, bool dim = false)
    {
        ImGui.TableNextRow();
        ImGui.TableSetColumnIndex(0);
        if (dim) ImGui.TextDisabled(label); else ImGui.TextUnformatted(label);
        ImGui.TableSetColumnIndex(1);
        ImGui.TextUnformatted(Money(yearly));
        ImGui.TableSetColumnIndex(2);
        ImGui.TextUnformatted(Money(result.PerWeek(yearly)));
    }

    static bool TryParse(string text, out decimal value) =>
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out value)
        || decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out value);

    static string Plain(decimal value) => value.ToString("0.####", CultureInfo.CurrentCulture);

    /// <summary>A labelled number box; the value is applied when the box loses focus after an edit.</summary>
    static bool DecimalInput(string label, string id, decimal value, Action<decimal> apply)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(label);
        ImGui.SameLine(220);
        return DecimalCell(id, value, apply, 140);
    }

    static bool DecimalCell(string id, decimal value, Action<decimal> apply, float width = -1)
    {
        ImGui.SetNextItemWidth(width);
        string text = _text.TryGetValue(id, out var pending) ? pending : Plain(value);
        if (ImGui.InputText("##" + id, ref text, 32))
            _text[id] = text;
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            _text.Remove(id);
            if (TryParse(text, out var parsed) && parsed != value)
            {
                apply(parsed);
                return true;
            }
        }
        else if (!ImGui.IsItemActive())
            _text.Remove(id);
        return false;
    }

    static bool OptionalDecimalCell(string id, decimal? value, Action<decimal?> apply)
    {
        ImGui.SetNextItemWidth(-1);
        string text = _text.TryGetValue(id, out var pending) ? pending : value is { } v ? Plain(v) : "";
        if (ImGui.InputText("##" + id, ref text, 32))
            _text[id] = text;
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            _text.Remove(id);
            if (string.IsNullOrWhiteSpace(text))
            {
                if (value != null) { apply(null); return true; }
            }
            else if (TryParse(text, out var parsed) && parsed != value)
            {
                apply(parsed);
                return true;
            }
        }
        else if (!ImGui.IsItemActive())
            _text.Remove(id);
        return false;
    }

    static string Money(decimal amount) => amount.ToString("#,0.00", CultureInfo.CurrentCulture);
}
