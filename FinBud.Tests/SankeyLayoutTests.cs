// Adapted for FinBud from Pulsar4X.Tests/LedgerSankeyLayoutTests.cs (NUnit -> xUnit, synthetic categories).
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

using FinBud;
using Xunit;

namespace FinBud.Tests;

/// <summary>Pure layout for the FinBud Sankey. No ImGui. Synthetic categories and amounts only.</summary>
public class SankeyLayoutTests
{
    const float X = 0f;
    const float Y = 0f;
    const float W = 800f;
    const float H = 400f;

    static CategoryTotal Cat(string category, decimal total, bool income)
        => new(category, category, total, income, 1);

    static SankeyDiagram Diagram(
        (string Category, decimal Total)[] income,
        (string Category, decimal Total)[] expense,
        float width = W,
        float height = H)
    {
        var inc = income.Select(c => Cat(c.Category, c.Total, true)).ToArray();
        var exp = expense.Select(c => Cat(c.Category, c.Total, false)).ToArray();
        decimal incomeTotal = inc.Sum(c => c.Total);
        decimal expenseTotal = exp.Sum(c => c.Total);
        return SankeyLayout.Build(inc, exp, incomeTotal, expenseTotal, X, Y, width, height);
    }

    SankeyNode Node(SankeyDiagram d, string label)
        => d.Nodes.Single(n => n.Label == label);

    SankeyBand Band(SankeyDiagram d, string label)
        => d.Bands.Single(b => b.Label == label);

    [Fact]
    public void NodeHeights_AreProportionalToAmount()
    {
        var d = Diagram(
            new[] { ("Salary", 100m), ("Side job", 50m) },
            new[] { ("Rent", -150m) });

        var salary = Node(d, "Salary");
        var sideJob = Node(d, "Side job");
        var rent = Node(d, "Rent");
        var account = Node(d, SankeyLayout.AccountLabel);

        Assert.Equal(2f, salary.Height / sideJob.Height, 1e-4f);
        Assert.Equal(rent.Height, salary.Height + sideJob.Height, 1e-3f);
        Assert.Equal(rent.Height, account.Height, 1e-3f);
        Assert.Equal(SankeyNodeKind.Income, salary.Kind);
        Assert.Equal(SankeyNodeKind.Expense, rent.Kind);
        Assert.Equal(SankeyNodeKind.Account, account.Kind);
        Assert.True(salary.X < account.X);
        Assert.True(rent.X > account.X);
        Assert.False(d.IsEmpty);
        Assert.Null(d.EmptyMessage);
    }

    [Fact]
    public void OtherGrouping_RollsUpSlicesUnderThreePercent_AndListsWhatIsInside()
    {
        // Side total 1000: 20 is 2% (grouped), 30 is 3% (kept), 950 is kept.
        var income = new[]
        {
            Cat("Salary", 950m, true),
            Cat("Side job", 30m, true),
            Cat("Interest", 20m, true),
        };
        var slices = SankeyLayout.Group(income, 1000m);
        Assert.Equal(new[] { "Salary", "Side job", SankeyLayout.OtherLabel }, slices.Select(s => s.Label));
        var other = slices.Single(s => s.Label == SankeyLayout.OtherLabel);
        Assert.Equal(20m, other.Amount);
        Assert.Equal(new[] { ("Interest", 20m) }, other.Parts);

        var d = SankeyLayout.Build(income, Array.Empty<CategoryTotal>(), 1000m, 0m, X, Y, W, H);
        var band = Band(d, SankeyLayout.OtherLabel);
        Assert.Equal(20m, band.Amount);
        Assert.Equal(new[] { ("Interest", 20m) }, band.Parts.Select(p => (p.Label, p.Amount)));
        var tip = SankeyLayout.TooltipLines(band);
        Assert.Contains(SankeyLayout.OtherLabel, tip[0]);
        Assert.Contains("20.00", tip[0]);
        Assert.Contains("%", tip[0]);
        Assert.Contains("2%", tip[0]);
        Assert.Contains(tip, line => line.Contains("Interest") && line.Contains("20.00"));
        Assert.Contains(tip, line => line.Contains("%"));
    }

    [Fact]
    public void SavedBand_AppearsOnTheRight_WhenIncomeExceedsExpenses()
    {
        var d = Diagram(
            new[] { ("Salary", 100m) },
            new[] { ("Rent", -40m) });

        Assert.DoesNotContain(d.Nodes, n => n.Kind == SankeyNodeKind.Shortfall);
        var net = Node(d, SankeyLayout.SavedLabel);
        var salary = Node(d, "Salary");
        var rent = Node(d, "Rent");
        Assert.Equal(SankeyNodeKind.Saved, net.Kind);
        Assert.Equal(60m, net.Amount);
        Assert.Equal(rent.X, net.X);
        Assert.True(net.Y >= rent.Y + rent.Height - 1e-3f);
        Assert.Equal(1.5f, net.Height / rent.Height, 1e-4f);
        Assert.Equal(rent.Height + net.Height, salary.Height, 1e-3f);

        var band = Band(d, SankeyLayout.SavedLabel);
        Assert.Equal(SankeyBandKind.Saved, band.Kind);
        Assert.Equal(60m, band.Amount);
        Assert.Equal(0.6m, band.Share);
        Assert.Equal("60%", SankeyLayout.PercentLabel(band.Share));
    }

    [Fact]
    public void ShortfallBand_AppearsOnTheLeft_WhenExpensesExceedIncome()
    {
        var d = Diagram(
            new[] { ("Salary", 40m) },
            new[] { ("Rent", -100m) });

        Assert.DoesNotContain(d.Nodes, n => n.Kind == SankeyNodeKind.Saved);
        var shortfall = Node(d, SankeyLayout.ShortfallLabel);
        var salary = Node(d, "Salary");
        var rent = Node(d, "Rent");
        Assert.Equal(SankeyNodeKind.Shortfall, shortfall.Kind);
        Assert.Equal(60m, shortfall.Amount);
        Assert.Equal(salary.X, shortfall.X);
        Assert.True(shortfall.Y >= salary.Y + salary.Height - 1e-3f);
        Assert.Equal(1.5f, shortfall.Height / salary.Height, 1e-4f);
        Assert.Equal(salary.Height + shortfall.Height, rent.Height, 1e-3f);

        var band = Band(d, SankeyLayout.ShortfallLabel);
        Assert.Equal(SankeyBandKind.Shortfall, band.Kind);
        Assert.Equal(0.6m, band.Share);
    }

    [Fact]
    public void EqualIncomeAndExpenses_HasNeitherNetNorShortfall()
    {
        var d = Diagram(
            new[] { ("Salary", 80m) },
            new[] { ("Rent", -80m) });

        Assert.Equal(new[] { SankeyNodeKind.Income, SankeyNodeKind.Expense, SankeyNodeKind.Account }.OrderBy(k => k), d.Nodes.Select(n => n.Kind).OrderBy(k => k));
        Assert.Equal(new[] { SankeyBandKind.Income, SankeyBandKind.Expense }.OrderBy(k => k), d.Bands.Select(b => b.Kind).OrderBy(k => k));
        Assert.Equal(Node(d, "Rent").Height, Node(d, "Salary").Height, 1e-3f);
        Assert.Equal(Node(d, SankeyLayout.AccountLabel).Height, Node(d, "Salary").Height, 1e-3f);
        Assert.False(d.IsEmpty);
    }

    [Fact]
    public void EmptyPeriod_ReturnsTheEmptyMessage_AndNoGeometry()
    {
        var d = SankeyLayout.Build(
            Array.Empty<CategoryTotal>(),
            Array.Empty<CategoryTotal>(),
            0m, 0m, X, Y, W, H);
        Assert.True(d.IsEmpty);
        Assert.Equal(SankeyLayout.EmptyMessage, d.EmptyMessage);
        Assert.Equal("No transactions in this period.", d.EmptyMessage);
        Assert.Empty(d.Nodes);
        Assert.Empty(d.Bands);
        Assert.Null(d.HitTest(400, 200));

        var tiny = SankeyLayout.Build(
            Array.Empty<CategoryTotal>(),
            Array.Empty<CategoryTotal>(),
            0m, 0m, X, Y, 20f, 10f);
        Assert.True(tiny.IsEmpty);
        var ex = Record.Exception(() => Diagram(new[] { ("Salary", 10m) }, new[] { ("Rent", -4m) }, 40f, 20f));
        Assert.Null(ex); // a tiny non-empty region still produces a layout
    }

    [Fact]
    public void Periods_StartWithAll_ThenEachYearAndMonth_AndDefaultToAll()
    {
        // FinBud change: an "All" period comes first and is the default (Pulsar defaulted to the latest month).
        var rows = new[]
        {
            new SankeyRow(new DateTime(2050, 2, 1), "Rent", -200m),
            new SankeyRow(new DateTime(2050, 1, 15), "Salary", 80m),
            new SankeyRow(new DateTime(2049, 12, 1), "Interest", 1000m),
        };
        var years = SankeyData.Build(rows);
        var periods = SankeyLayout.Periods(years);
        Assert.Equal(new[]
        {
            (false, 0, 0, "All"),
            (true, 2050, 0, "2050"),
            (false, 2050, 2, SankeyData.MonthLabel(new DateTime(2050, 2, 1))),
            (false, 2050, 1, SankeyData.MonthLabel(new DateTime(2050, 1, 1))),
            (true, 2049, 0, "2049"),
            (false, 2049, 12, SankeyData.MonthLabel(new DateTime(2049, 12, 1))),
        }, periods.Select(p => (p.IsYear, p.Year, p.Month, p.Label)));

        var all = SankeyLayout.Resolve(periods, null);
        Assert.NotNull(all);
        Assert.Equal(SankeyLayout.AllPeriodId, all!.Id);
        Assert.Equal(1080m, all.IncomeTotal);
        Assert.Equal(-200m, all.ExpenseTotal);

        var latest = SankeyLayout.Resolve(periods, SankeyLayout.MonthId(2050, 2));
        Assert.False(latest!.IsYear);
        Assert.Equal(2050, latest.Year);
        Assert.Equal(2, latest.Month);
        Assert.Equal(-200m, latest.ExpenseTotal);
        Assert.Equal(0m, latest.IncomeTotal);

        var year = SankeyLayout.Resolve(periods, "Y:2049");
        Assert.True(year!.IsYear);
        Assert.Equal(1000m, year.IncomeTotal);
        Assert.Equal(SankeyLayout.AllPeriodId, SankeyLayout.Resolve(periods, "missing")!.Id); // unknown selection falls back to All
        Assert.Null(SankeyLayout.Resolve(Array.Empty<SankeyPeriod>(), null));
        Assert.Empty(SankeyLayout.Periods(Array.Empty<YearStatement>()));
    }

    [Fact]
    public void HitTest_FindsTheBandUnderAPoint_OnTheSampledBezierStrip()
    {
        var d = Diagram(
            new[] { ("Salary", 100m) },
            new[] { ("Rent", -40m) });
        var salary = Band(d, "Salary");
        float midX = (salary.LeftX + salary.RightX) * 0.5f;
        float midY = (salary.LeftY0 + salary.LeftY1 + salary.RightY0 + salary.RightY1) * 0.25f;
        Assert.True(SankeyLayout.BandContains(salary, midX, midY));
        Assert.Equal("Salary", d.HitTest(midX, midY)!.Label);
        Assert.Null(d.HitTest(salary.LeftX - 20f, midY));
        Assert.Null(d.HitTest(midX, salary.LeftY0 - 30f));

        var net = Band(d, SankeyLayout.SavedLabel);
        float netX = (net.LeftX + net.RightX) * 0.5f;
        float netY = (net.LeftY0 + net.LeftY1) * 0.5f;
        Assert.Equal(SankeyLayout.SavedLabel, d.HitTest(netX, netY)!.Label);
    }

    [Fact]
    public void PercentLabel_AndTooltip_UseAPercentSign()
    {
        Assert.Equal("0%", SankeyLayout.PercentLabel(0));
        Assert.Equal("100%", SankeyLayout.PercentLabel(1));
        Assert.Equal("12.5%", SankeyLayout.PercentLabel(0.125m));
        Assert.Equal("3%", SankeyLayout.PercentLabel(0.03m));
    }

    [Fact]
    public void Nodes_AreNarrowBars_WithGapsAndReservedLabelMargins()
    {
        var d = Diagram(
            new[] { ("Salary", 100m), ("Side job", 50m) },
            new[] { ("Rent", -90m), ("Childcare and schooling", -60m) });

        var salary = Node(d, "Salary");
        var sideJob = Node(d, "Side job");
        var rent = Node(d, "Rent");
        var childcare = Node(d, "Childcare and schooling");
        var account = Node(d, SankeyLayout.AccountLabel);

        foreach (var node in d.Nodes)
        {
            Assert.InRange(node.Width, SankeyLayout.NodeWidthMin, SankeyLayout.NodeWidthMax);
            Assert.Equal(SankeyLayout.NodeWidth, node.Width, 1e-3f);
        }

        Assert.Equal(salary.Y + salary.Height + SankeyLayout.NodeGap, sideJob.Y, 1e-3f);
        Assert.Equal(rent.Y + rent.Height + SankeyLayout.NodeGap, childcare.Y, 1e-3f);

        var salaryBand = Band(d, "Salary");
        Assert.Equal(salary.Y, salaryBand.LeftY0, 1e-3f);
        Assert.Equal(salary.Y + salary.Height, salaryBand.LeftY1, 1e-3f);
        Assert.True(salaryBand.LeftY1 <= sideJob.Y + 1e-3f);
        var sideJobBand = Band(d, "Side job");
        Assert.Equal(sideJob.Y, sideJobBand.LeftY0, 1e-3f);
        Assert.Equal(salaryBand.RightY1, sideJobBand.RightY0, 1e-3f);
        Assert.Equal(sideJob.Height, sideJobBand.RightY1 - sideJobBand.RightY0, 1e-3f);

        Assert.Equal(SankeyLabelSide.Left, salary.LabelSide);
        Assert.True(salary.LabelAlignRight);
        Assert.True(salary.LabelX + salary.LabelMaxWidth <= salary.X - SankeyLayout.LabelGap + 1e-3f);
        Assert.True(salary.LabelX >= X + SankeyLayout.Padding - 1e-3f);
        Assert.Equal("Salary", salary.FittedLabel);

        Assert.Equal(SankeyLabelSide.Right, childcare.LabelSide);
        Assert.False(childcare.LabelAlignRight);
        Assert.True(childcare.LabelX >= childcare.X + childcare.Width + SankeyLayout.LabelGap - 1e-3f);
        Assert.True(childcare.LabelX + childcare.LabelMaxWidth <= X + W - SankeyLayout.Padding + 1e-3f);
        Assert.Equal("Childcare and schooling", childcare.FittedLabel);
        Assert.True(childcare.LabelMaxWidth >= SankeyLayout.EstimateTextSize("Childcare and schooling").X - 1e-3f);

        Assert.Equal(SankeyLabelSide.Above, account.LabelSide);
        Assert.True(account.LabelY + account.LabelLineHeight * 2f <= account.Y - SankeyLayout.LabelGap + 1e-3f);
        Assert.Equal(SankeyLayout.AccountLabel, account.FittedLabel);
    }

    [Fact]
    public void NetAndShortfall_KeepTheGapBetweenStackedNodes()
    {
        var net = Diagram(
            new[] { ("Salary", 100m) },
            new[] { ("Rent", -40m) });
        var rent = Node(net, "Rent");
        var saved = Node(net, SankeyLayout.SavedLabel);
        Assert.Equal(rent.Y + rent.Height + SankeyLayout.NodeGap, saved.Y, 1e-3f);
        var netBand = Band(net, SankeyLayout.SavedLabel);
        Assert.Equal(saved.Y, netBand.RightY0, 1e-3f);
        Assert.Equal(saved.Y + saved.Height, netBand.RightY1, 1e-3f);

        var deficit = Diagram(
            new[] { ("Salary", 40m) },
            new[] { ("Rent", -100m) });
        var salary = Node(deficit, "Salary");
        var shortfall = Node(deficit, SankeyLayout.ShortfallLabel);
        Assert.Equal(salary.Y + salary.Height + SankeyLayout.NodeGap, shortfall.Y, 1e-3f);
    }

    [Fact]
    public void FitText_EllipsizesOnlyWhenTheWindowIsTooNarrow()
    {
        Assert.Equal("Childcare and schooling", SankeyLayout.FitText("Childcare and schooling", 1000f));
        string fitted = SankeyLayout.FitText("Childcare and schooling", 10 * SankeyLayout.EstimatedCharWidth);
        Assert.NotEqual("Childcare and schooling", fitted);
        Assert.EndsWith("...", fitted);
        Assert.True(SankeyLayout.EstimateTextSize(fitted).X <= 10 * SankeyLayout.EstimatedCharWidth + 1e-3f);

        var tiny = Diagram(
            new[] { ("Salary", 40m) },
            new[] { ("Childcare and schooling", -100m) },
            80f, 80f);
        var childcare = Node(tiny, "Childcare and schooling");
        Assert.NotEqual("Childcare and schooling", childcare.FittedLabel);
        Assert.True(childcare.LabelX + childcare.LabelMaxWidth <= X + 80f - SankeyLayout.Padding + 1e-3f);
        Assert.True(childcare.X + childcare.Width <= childcare.LabelX + 1e-3f);
    }
}
