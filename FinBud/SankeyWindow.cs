// Adapted for FinBud from Pulsar4X.Client/Interface/Windows/LedgerWindow.cs (DrawFlow, DrawSankey, Colour).
// Source: Pulsar4X team repository, branch bundle/combo10-20261125,
// commits 7a432728 and e0e8fc58 (Ada Soren). Licensed under the MIT licence below.
//
// ---- Pulsar4X LICENSE ----
// Copyright (c) 2020 Pulsar4xDevs
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
// THE SOFTWARE.
//
// Aurora is Copyright Steve Walmsley
//
// The names of the above copyright holders shall not be used in advertising or otherwise to promote the sale, use or other dealings in this Software without prior written authorization.
// ---- end of Pulsar4X LICENSE ----

using System.Numerics;
using ImGuiNET;

namespace FinBud;

/// <summary>
/// The Sankey window (View &gt; Sankey): income categories flow into the account, then out to expense
/// categories, plus a Saved or Shortfall band. Geometry comes from <see cref="SankeyLayout"/>; this only draws.
/// </summary>
public static class SankeyWindow
{
    public static bool IsActive;
    static string? _periodId;
    /// <summary>Parent category whose direct children are shown instead of it; null = top level only.</summary>
    static string? _breakDown;

    static SankeyWindow() => DatabaseClass.CategoryEdited += OnCategoryEdited;

    /// <summary>Follow a renamed break-down selection; a deleted one goes back to Top level.</summary>
    static void OnCategoryEdited(string oldName, string? newName)
    {
        if (_breakDown == oldName)
            _breakDown = newName;
    }

    public static void Display()
    {
        if (!IsActive)
            return;

        ImGui.SetNextWindowSize(new Vector2(820, 520), ImGuiCond.FirstUseEver);
        if (ImGui.Begin("Sankey", ref IsActive))
        {
            if (DatabaseClass.RawTransactions.Count == 0)
                ImGui.TextWrapped("No transactions loaded yet. Use File > Open to import an ASB CSV export.");
            else
            {
                // A parent that lost its children (or was renamed in the file) falls back to top level.
                var parents = DatabaseClass.ParentsWithChildren();
                if (_breakDown != null && !parents.Contains(_breakDown))
                    _breakDown = null;
                DrawFlow(SankeyData.Build(SankeyData.FromDatabase(_breakDown)), parents);
            }
        }
        ImGui.End();
    }

    static void DrawFlow(IReadOnlyList<YearStatement> years, List<string> parents)
    {
        var periods = SankeyLayout.Periods(years);
        var period = SankeyLayout.Resolve(periods, _periodId);
        if (period != null)
            _periodId = period.Id;

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Period");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(160);
        if (ImGui.BeginCombo("##sankey-period", period?.Label ?? "No periods"))
        {
            foreach (var option in periods)
            {
                bool selected = period != null && option.Id == period.Id;
                // indent months under their year
                string label = option.IsYear || option.Id == SankeyLayout.AllPeriodId ? option.Label : "    " + option.Label;
                if (ImGui.Selectable(label + "###" + option.Id, selected))
                    _periodId = option.Id;
                if (selected)
                    ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Break down");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(160);
        ImGui.BeginDisabled(parents.Count == 0);
        if (ImGui.BeginCombo("##sankey-breakdown", _breakDown ?? "Top level"))
        {
            if (ImGui.Selectable("Top level", _breakDown == null))
                _breakDown = null;
            foreach (var parent in parents)
            {
                bool selected = parent == _breakDown;
                if (ImGui.Selectable(parent + "###bd-" + parent, selected))
                    _breakDown = parent;
                if (selected)
                    ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }
        ImGui.EndDisabled();
        if (period != null)
        {
            ImGui.SameLine();
            ImGui.TextDisabled("Income " + SankeyData.Money(Math.Abs(period.IncomeTotal))
                + "    Spending " + SankeyData.Money(Math.Abs(period.ExpenseTotal)));
        }

        if (ImGui.BeginChild("SankeyFlow", new Vector2(0, ImGui.GetContentRegionAvail().Y), ImGuiChildFlags.None))
        {
            if (period == null)
                ImGui.TextUnformatted(SankeyLayout.EmptyMessage);
            else
                DrawSankey(period);
        }
        ImGui.EndChild();
    }

    static void DrawSankey(SankeyPeriod period)
    {
        var origin = ImGui.GetCursorScreenPos();
        var avail = ImGui.GetContentRegionAvail();
        if (avail.X < 1f)
            avail.X = 1f;
        if (avail.Y < 1f)
            avail.Y = 1f;
        ImGui.Dummy(avail);

        var diagram = SankeyLayout.Build(
            period.IncomeCategories,
            period.ExpenseCategories,
            period.IncomeTotal,
            period.ExpenseTotal,
            origin.X,
            origin.Y,
            avail.X,
            avail.Y,
            text => ImGui.CalcTextSize(text),
            SankeyData.Money);

        if (diagram.IsEmpty)
        {
            ImGui.SetCursorScreenPos(origin);
            ImGui.TextWrapped(diagram.EmptyMessage ?? SankeyLayout.EmptyMessage);
            return;
        }

        var draw = ImGui.GetWindowDrawList();
        foreach (var band in diagram.Bands)
        {
            uint colour = Colour(band.Kind, node: false);
            var poly = SankeyLayout.BandPolygon(band);
            for (int i = 0; i < poly.Length; i++)
                draw.PathLineTo(poly[i]);
            draw.PathFillConcave(colour);
        }

        foreach (var node in diagram.Nodes)
        {
            draw.AddRectFilled(
                new Vector2(node.X, node.Y),
                new Vector2(node.X + node.Width, node.Y + node.Height),
                Colour(node.Kind, node: true),
                3f);
        }

        foreach (var node in diagram.Nodes)
        {
            DrawNodeLabel(node);
        }

        if (ImGui.IsWindowHovered())
        {
            var mouse = ImGui.GetMousePos();
            var hit = diagram.HitTest(mouse.X, mouse.Y);
            if (hit != null)
            {
                ImGui.BeginTooltip();
                foreach (var tip in SankeyLayout.TooltipLines(hit, SankeyData.Money))
                    ImGui.TextUnformatted(tip);
                ImGui.EndTooltip();
            }
        }
    }

    static uint Colour(SankeyBandKind kind, bool node)
        => Colour(kind switch
        {
            SankeyBandKind.Income => SankeyNodeKind.Income,
            SankeyBandKind.Expense => SankeyNodeKind.Expense,
            SankeyBandKind.Saved => SankeyNodeKind.Saved,
            _ => SankeyNodeKind.Shortfall,
        }, node);

    static void DrawNodeLabel(SankeyNode node)
    {
        float line = node.LabelLineHeight > 1f ? node.LabelLineHeight : ImGui.GetTextLineHeight();
        DrawAlignedLabel(node, node.FittedLabel, node.LabelY);
        DrawAlignedLabel(node, node.FittedAmount, node.LabelY + line);
    }

    static void DrawAlignedLabel(SankeyNode node, string text, float y)
    {
        if (string.IsNullOrEmpty(text))
            return;
        float x = node.LabelX;
        if (node.LabelAlignRight)
        {
            float w = ImGui.CalcTextSize(text).X;
            x = node.LabelX + Math.Max(0f, node.LabelMaxWidth - w);
        }
        ImGui.SetCursorScreenPos(new Vector2(x, y));
        ImGui.TextUnformatted(text);
    }

    // Pulsar's default colours.
    static uint Colour(SankeyNodeKind kind, bool node)
    {
        Vector4 rgb = kind switch
        {
            SankeyNodeKind.Income => new Vector4(0.22f, 0.62f, 0.35f, 1f),
            SankeyNodeKind.Expense => new Vector4(0.78f, 0.28f, 0.26f, 1f),
            SankeyNodeKind.Saved => new Vector4(0.18f, 0.55f, 0.52f, 1f),
            SankeyNodeKind.Shortfall => new Vector4(0.78f, 0.52f, 0.20f, 1f),
            _ => new Vector4(0.32f, 0.40f, 0.52f, 1f),
        };
        if (node)
            return ImGui.ColorConvertFloat4ToU32(rgb);
        const float lift = 0.40f;
        var band = new Vector4(
            rgb.X + (1f - rgb.X) * lift,
            rgb.Y + (1f - rgb.Y) * lift,
            rgb.Z + (1f - rgb.Z) * lift,
            0.50f);
        return ImGui.ColorConvertFloat4ToU32(band);
    }
}
