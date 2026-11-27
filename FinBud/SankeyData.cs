// Adapted for FinBud from Pulsar4X.Client/Interface/Windows/LedgerTree.cs (year/month statements).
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

using System.Globalization;

namespace FinBud;

/// <summary>One transaction as the Sankey sees it: its date, its FinBud category, and its signed amount.</summary>
public readonly record struct SankeyRow(DateTime Date, string Category, decimal Amount);

/// <summary>
/// One category's total on one side (income or expense) of a period. Credits (amount &gt;= 0) are
/// income and debits are expense, so a category with refunds can appear on both sides.
/// <see cref="Total"/> is signed (expense totals are negative); the layout uses absolute values.
/// </summary>
public sealed record CategoryTotal(string Category, string Label, decimal Total, bool Income, int Count);

/// <summary>Income and expense totals for a span of time, with totals per category.</summary>
public sealed record PeriodTotals(
    decimal IncomeTotal,
    decimal ExpenseTotal,
    IReadOnlyList<CategoryTotal> IncomeCategories,
    IReadOnlyList<CategoryTotal> ExpenseCategories);

/// <summary>One month's totals.</summary>
public sealed record MonthStatement(
    int Year,
    int Month,
    DateTime MonthStart,
    decimal IncomeTotal,
    decimal ExpenseTotal,
    IReadOnlyList<CategoryTotal> IncomeCategories,
    IReadOnlyList<CategoryTotal> ExpenseCategories);

/// <summary>One year's totals, and its months newest first.</summary>
public sealed record YearStatement(
    int Year,
    decimal IncomeTotal,
    decimal ExpenseTotal,
    IReadOnlyList<CategoryTotal> IncomeCategories,
    IReadOnlyList<CategoryTotal> ExpenseCategories,
    IReadOnlyList<MonthStatement> Months);

/// <summary>
/// Groups FinBud transactions into yearly then monthly totals per category, for <see cref="SankeyLayout"/>.
/// No ImGui. Categories are listed largest first (by absolute total), then by name.
/// </summary>
public static class SankeyData
{
    /// <summary>
    /// Every loaded transaction with the category it is shown under (from <see cref="DatabaseClass.KeyMap"/>,
    /// rolled up the category tree by <see cref="SankeyCategory"/>).
    /// </summary>
    public static List<SankeyRow> FromDatabase(string? breakDown = null)
    {
        var rows = new List<SankeyRow>(DatabaseClass.RawTransactions.Count);
        foreach (var tx in DatabaseClass.RawTransactions.Values)
        {
            string category = DatabaseClass.KeyMap.TryGetValue(tx.UniqueID, out var cat)
                ? cat
                : (tx.Amount > 0 ? DatabaseClass.OtherIncome : DatabaseClass.OtherDebit);
            rows.Add(new SankeyRow(tx.DateTime, SankeyCategory(category, breakDown), tx.Amount));
        }
        return rows;
    }

    /// <summary>
    /// The node a category is drawn as. By default every category rolls up to its top-level category.
    /// With <paramref name="breakDown"/> set, categories inside it are drawn as its direct child they sit
    /// under (rows assigned to the parent itself stay as the parent); everything else stays top-level.
    /// </summary>
    public static string SankeyCategory(string category, string? breakDown)
    {
        var path = DatabaseClass.CategoryPath(category);
        if (!string.IsNullOrEmpty(breakDown))
        {
            int at = path.IndexOf(breakDown);
            if (at >= 0)
                return at + 1 < path.Count ? path[at + 1] : path[at];
        }
        return path[0];
    }

    /// <summary>Years newest first, each with its months newest first. Empty for no rows.</summary>
    public static IReadOnlyList<YearStatement> Build(IEnumerable<SankeyRow>? rows)
    {
        if (rows == null)
            return Array.Empty<YearStatement>();
        var result = new List<YearStatement>();
        foreach (var year in rows.GroupBy(r => r.Date.Year).OrderByDescending(g => g.Key))
        {
            var months = year
                .GroupBy(r => r.Date.Month)
                .OrderByDescending(g => g.Key)
                .Select(m =>
                {
                    var t = Totals(m);
                    return new MonthStatement(year.Key, m.Key, new DateTime(year.Key, m.Key, 1),
                        t.IncomeTotal, t.ExpenseTotal, t.IncomeCategories, t.ExpenseCategories);
                })
                .ToList();
            var yt = Totals(year);
            result.Add(new YearStatement(year.Key, yt.IncomeTotal, yt.ExpenseTotal, yt.IncomeCategories, yt.ExpenseCategories, months));
        }
        return result;
    }

    /// <summary>Income/expense totals and per-category totals for a set of rows.</summary>
    public static PeriodTotals Totals(IEnumerable<SankeyRow> rows)
    {
        var income = new Dictionary<string, (decimal Total, int Count)>(StringComparer.Ordinal);
        var expense = new Dictionary<string, (decimal Total, int Count)>(StringComparer.Ordinal);
        decimal incomeTotal = 0, expenseTotal = 0;
        foreach (var row in rows)
        {
            bool isIncome = row.Amount >= 0;
            var bag = isIncome ? income : expense;
            bag.TryGetValue(row.Category ?? "", out var cur);
            bag[row.Category ?? ""] = (cur.Total + row.Amount, cur.Count + 1);
            if (isIncome)
                incomeTotal += row.Amount;
            else
                expenseTotal += row.Amount;
        }
        return new PeriodTotals(incomeTotal, expenseTotal, Ordered(income, true), Ordered(expense, false));
    }

    /// <summary>All years combined (the "All" period): totals summed, categories merged by name per side.</summary>
    public static PeriodTotals Combine(IEnumerable<YearStatement> years)
    {
        var income = new Dictionary<string, (decimal Total, int Count)>(StringComparer.Ordinal);
        var expense = new Dictionary<string, (decimal Total, int Count)>(StringComparer.Ordinal);
        decimal incomeTotal = 0, expenseTotal = 0;
        foreach (var year in years)
        {
            incomeTotal += year.IncomeTotal;
            expenseTotal += year.ExpenseTotal;
            Merge(income, year.IncomeCategories);
            Merge(expense, year.ExpenseCategories);
        }
        return new PeriodTotals(incomeTotal, expenseTotal, Ordered(income, true), Ordered(expense, false));
    }

    static void Merge(Dictionary<string, (decimal Total, int Count)> bag, IEnumerable<CategoryTotal> categories)
    {
        foreach (var c in categories)
        {
            bag.TryGetValue(c.Category, out var cur);
            bag[c.Category] = (cur.Total + c.Total, cur.Count + c.Count);
        }
    }

    static IReadOnlyList<CategoryTotal> Ordered(Dictionary<string, (decimal Total, int Count)> bag, bool income)
        => bag
            .OrderByDescending(kv => Math.Abs(kv.Value.Total))
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new CategoryTotal(kv.Key, kv.Key, kv.Value.Total, income, kv.Value.Count))
            .ToList();

    public static string YearLabel(int year) => year.ToString(CultureInfo.InvariantCulture);

    public static string MonthLabel(DateTime monthStart) => monthStart.ToString("MMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>Amounts as elsewhere in FinBud: two decimals, invariant culture (here with thousands separators).</summary>
    public static string Money(decimal amount) => amount.ToString("#,##0.00", CultureInfo.InvariantCulture);
}
