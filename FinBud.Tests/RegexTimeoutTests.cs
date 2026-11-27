using System.Diagnostics;
using System.Text.RegularExpressions;
using Xunit;

namespace FinBud.Tests;

/// <summary>Catastrophic (exponential-backtracking) filter patterns must time out, not hang. Synthetic data only.</summary>
public class RegexTimeoutTests : DatabaseTestBase
{
    private const string Catastrophic = "(a+)+$";
    private static readonly string SlowPayee = new string('a', 30) + "!";

    // Not caught by ValidateFilter's built-in probes (no 'x' runs there), only by the loaded data.
    private const string SlowOnDataOnly = "(x+x+)+y";
    private static readonly string XPayee = new string('x', 30);

    private static ItemConfig Filter(string payee, string name = "Slow", bool ignoreCase = false) =>
        new() { EntityName = name, PayeeRegexString = payee, MemoRegexString = "", IgnoreCase = ignoreCase };

    private static void AssertQuick(Stopwatch sw) =>
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"took {sw.Elapsed}");

    [Fact]
    public void FilterMatches_Timeout_IsNoMatch()
    {
        var tx = Tx(1, "2023-06-01", -1m, payee: SlowPayee);
        var sw = Stopwatch.StartNew();
        Assert.False(DatabaseClass.FilterMatches(tx, Filter(Catastrophic)));
        AssertQuick(sw);
    }

    [Fact]
    public void FilterMatchesOrThrow_Timeout_Throws()
    {
        var tx = Tx(1, "2023-06-01", -1m, payee: SlowPayee);
        Assert.Throws<RegexMatchTimeoutException>(() => DatabaseClass.FilterMatchesOrThrow(tx, Filter(Catastrophic)));
    }

    [Fact]
    public void FindFilterMatches_Timeout_Throws_ForPreviewError()
    {
        Tx(1, "2023-06-01", -1m, payee: SlowPayee);
        var sw = Stopwatch.StartNew();
        Assert.Throws<RegexMatchTimeoutException>(() => DatabaseClass.FindFilterMatches(Filter(Catastrophic, ignoreCase: true)));
        AssertQuick(sw);
    }

    [Fact]
    public void CreateDatabase_TimeoutFilter_FallsThroughToNextFilterOrOther()
    {
        DatabaseClass.FilterConfigList.Insert(0, Filter(Catastrophic));
        DatabaseClass.FilterConfigList.Add(Filter("^a{5}", name: "Fallback"));
        Tx(1, "2023-06-01", -1m, payee: SlowPayee);
        Tx(2, "2023-06-02", -1m, payee: XPayee);
        DatabaseClass.FilterConfigList.Insert(0, Filter(SlowOnDataOnly, name: "SlowX"));

        var sw = Stopwatch.StartNew();
        DatabaseClass.CreateDatabase(DatabaseClass.RawTransactions.Values.ToArray());
        AssertQuick(sw);

        Assert.Equal("Fallback", DatabaseClass.KeyMap[1]);
        Assert.Equal(DatabaseClass.OtherDebit, DatabaseClass.KeyMap[2]);
        AssertConsistent();
    }

    [Fact]
    public void Import_WithTimeoutFilter_DoesNotThrow()
    {
        DatabaseClass.FilterConfigList.Insert(0, Filter(Catastrophic));
        var csv = new List<string[]>
        {
            new[] { "Date", "Unique Id", "Tran Type", "Cheque Number", "Payee", "Memo", "Amount" },
            new[] { "01/06/2023", "1", "DEBIT", "", SlowPayee, "Card", "-1.00" },
            new[] { "02/06/2023", "2", "DEBIT", "", "FRESHMART", "Card", "-2.00" },
        };
        var result = DatabaseClass.ProcessRawItems(csv);
        DatabaseClass.CreateDatabase(DatabaseClass.RawTransactions.Values.ToArray());

        Assert.Equal(2, result.Imported);
        Assert.Equal(DatabaseClass.OtherDebit, DatabaseClass.KeyMap[1]);
        Assert.Equal("Groceries", DatabaseClass.KeyMap[2]);
        AssertConsistent();
    }

    [Fact]
    public void AddFilterAndReapply_TimeoutFilter_LeavesRowsInOther()
    {
        Tx(1, "2023-06-01", -1m, payee: SlowPayee);
        DatabaseClass.CreateDatabase(DatabaseClass.RawTransactions.Values.ToArray());
        DatabaseClass.AddFilterAndReapply(Filter(Catastrophic));
        Assert.Equal(DatabaseClass.OtherDebit, DatabaseClass.KeyMap[1]);
        AssertConsistent();
    }

    [Theory]
    [InlineData("(a+)+$")]
    [InlineData("(A+)+$")]
    [InlineData(@"(\d+)*x$")]
    [InlineData(@"(\w+\s?)*$")]
    public void ValidateFilter_CatastrophicPattern_IsError_EvenWithNoData(string pattern)
    {
        Assert.Empty(DatabaseClass.RawTransactions);
        var sw = Stopwatch.StartNew();
        Assert.Contains("timed out", DatabaseClass.ValidateFilter(Filter(pattern)));
        Assert.Contains("timed out", DatabaseClass.ValidateFilter(new ItemConfig { EntityName = "Slow", PayeeRegexString = "", MemoRegexString = pattern }));
        AssertQuick(sw);
    }

    [Fact]
    public void ValidateFilter_SlowOnLoadedData_IsError()
    {
        Assert.Equal("", DatabaseClass.ValidateFilter(Filter(SlowOnDataOnly))); // probes alone don't catch it
        Tx(1, "2023-06-01", -1m, payee: XPayee);
        Assert.Contains("timed out", DatabaseClass.ValidateFilter(Filter(SlowOnDataOnly)));
    }

    [Fact]
    public void UpdateFilter_CatastrophicPattern_IsRejected()
    {
        var before = DatabaseClass.FilterConfigList[0];
        var edited = before;
        edited.PayeeRegexString = Catastrophic;
        Assert.Contains("timed out", DatabaseClass.UpdateFilter(0, edited));
        Assert.Equal(before, DatabaseClass.FilterConfigList[0]);
    }

    [Fact]
    public void ValidateFilter_NormalPatterns_StillPass()
    {
        Tx(1, "2023-06-01", -1m, payee: SlowPayee);
        Assert.Equal("", DatabaseClass.ValidateFilter(Filter(@"\bSAMPLEMART|EXAMPLE SOFTWARE\b", ignoreCase: true)));
        Assert.Equal("", DatabaseClass.ValidateFilter(Filter("a+!$")));
    }
}
