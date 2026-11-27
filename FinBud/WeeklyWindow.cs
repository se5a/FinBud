using System.Globalization;
using System.Numerics;
using ImGuiNET;

namespace FinBud;

/// <summary>
/// View &gt; Weekly: every loaded transaction bucketed into weeks (start day selectable, default Saturday),
/// with income, spending, leftover and a running total, plus a bar chart of leftover per week.
/// </summary>
public static class WeeklyWindow
{
    public static bool IsActive;
    static readonly DayOfWeek[] Days =
    {
        DayOfWeek.Saturday, DayOfWeek.Sunday, DayOfWeek.Monday, DayOfWeek.Tuesday,
        DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday,
    };
    static uint Green => ImGui.ColorConvertFloat4ToU32(new Vector4(0.35f, 0.75f, 0.4f, 1f));
    static uint Red => ImGui.ColorConvertFloat4ToU32(new Vector4(0.85f, 0.35f, 0.3f, 1f));
    static uint Axis => ImGui.ColorConvertFloat4ToU32(new Vector4(0.6f, 0.6f, 0.6f, 1f));
    static readonly Vector4 RedText = new(0.95f, 0.55f, 0.5f, 1f);

    public static void Display()
    {
        if (!IsActive)
            return;
        ImGui.SetNextWindowSize(new Vector2(640, 520), ImGuiCond.FirstUseEver);
        if (ImGui.Begin("Weekly", ref IsActive))
            DrawContents();
        ImGui.End();
    }

    static void DrawContents()
    {
        Budget.EnsureLoaded();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Weeks start on");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(130);
        if (ImGui.BeginCombo("##week-start", Budget.WeekStartDay.ToString()))
        {
            foreach (var day in Days)
            {
                bool selected = day == Budget.WeekStartDay;
                if (ImGui.Selectable(day.ToString(), selected))
                    Budget.SetWeekStartDay(day);
                if (selected)
                    ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }

        var weeks = Budget.Weeks(DatabaseClass.RawTransactions.Values, Budget.WeekStartDay);
        if (weeks.Count == 0)
        {
            ImGui.TextWrapped("No transactions loaded yet. Use File > Open to import an ASB CSV export.");
            return;
        }

        DrawChart(weeks);

        if (ImGui.BeginTable("##weekly", 5, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY
                | ImGuiTableFlags.SizingFixedFit, new Vector2(0, ImGui.GetContentRegionAvail().Y)))
        {
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableSetupColumn("Week starting", ImGuiTableColumnFlags.WidthFixed, 130);
            ImGui.TableSetupColumn("Income", ImGuiTableColumnFlags.WidthFixed, 100);
            ImGui.TableSetupColumn("Spending", ImGuiTableColumnFlags.WidthFixed, 100);
            ImGui.TableSetupColumn("Leftover", ImGuiTableColumnFlags.WidthFixed, 100);
            ImGui.TableSetupColumn("Running total", ImGuiTableColumnFlags.WidthFixed, 110);
            ImGui.TableHeadersRow();
            foreach (var week in weeks)
            {
                ImGui.TableNextRow();
                ImGui.TableSetColumnIndex(0);
                ImGui.TextUnformatted(week.Start.ToString("ddd d MMM yyyy", CultureInfo.CurrentCulture));
                ImGui.TableSetColumnIndex(1);
                ImGui.TextUnformatted(Money(week.Income));
                ImGui.TableSetColumnIndex(2);
                ImGui.TextUnformatted(Money(week.Spending));
                ImGui.TableSetColumnIndex(3);
                MoneyCell(week.Leftover);
                ImGui.TableSetColumnIndex(4);
                MoneyCell(week.RunningTotal);
            }
            ImGui.EndTable();
        }
    }

    /// <summary>Leftover per week as bars around a zero line: green for a surplus, red for a shortfall.</summary>
    static void DrawChart(List<WeekRow> weeks)
    {
        const float height = 140f;
        var origin = ImGui.GetCursorScreenPos();
        float width = Math.Max(50f, ImGui.GetContentRegionAvail().X);
        ImGui.Dummy(new Vector2(width, height));
        decimal max = Math.Max(1m, weeks.Max(w => Math.Abs(w.Leftover)));
        bool anyNegative = weeks.Any(w => w.Leftover < 0);
        bool anyPositive = weeks.Any(w => w.Leftover > 0);
        // Zero line in the middle when there are both signs, else at the edge.
        float zeroY = anyNegative && anyPositive ? origin.Y + height / 2f : anyNegative ? origin.Y + 2f : origin.Y + height - 2f;
        float scale = (anyNegative && anyPositive ? height / 2f - 4f : height - 6f) / (float)max;
        float slot = width / weeks.Count;
        float barWidth = Math.Max(1f, slot * 0.7f);
        var draw = ImGui.GetWindowDrawList();
        int hovered = -1;
        var mouse = ImGui.GetMousePos();
        for (int i = 0; i < weeks.Count; i++)
        {
            float x = origin.X + i * slot + (slot - barWidth) / 2f;
            float barHeight = (float)Math.Abs(weeks[i].Leftover) * scale;
            bool positive = weeks[i].Leftover >= 0;
            var a = new Vector2(x, positive ? zeroY - barHeight : zeroY);
            var b = new Vector2(x + barWidth, positive ? zeroY : zeroY + barHeight);
            draw.AddRectFilled(a, b, positive ? Green : Red);
            if (mouse.X >= origin.X + i * slot && mouse.X < origin.X + (i + 1) * slot && mouse.Y >= origin.Y && mouse.Y <= origin.Y + height)
                hovered = i;
        }
        draw.AddLine(new Vector2(origin.X, zeroY), new Vector2(origin.X + width, zeroY), Axis);
        if (hovered >= 0 && ImGui.IsWindowHovered())
            ImGui.SetTooltip($"Week starting {weeks[hovered].Start:ddd d MMM yyyy}\nLeftover {Money(weeks[hovered].Leftover)}");
    }

    static void MoneyCell(decimal amount)
    {
        if (amount < 0)
            ImGui.TextColored(RedText, Money(amount));
        else
            ImGui.TextUnformatted(Money(amount));
    }

    static string Money(decimal amount) => amount.ToString("#,0.00", CultureInfo.CurrentCulture);
}
