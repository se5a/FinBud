using FinBud;
using Xunit;

namespace FinBud.Tests;

public class ReceiptMatcherTests
{
    private static RawTransactions T(int id, string date, decimal amount, string payee) => new()
    {
        UniqueID = id,
        DateTime = DateTime.Parse(date, System.Globalization.CultureInfo.InvariantCulture),
        TranType = "DEBIT",
        Payee = payee,
        Memo = "Card",
        Amount = amount,
    };

    private static readonly DateTime Receipt = new(2026, 11, 10);

    [Fact]
    public void ExactAmount_WithinWindow_Only()
    {
        var txs = new[]
        {
            T(1, "2026-11-10", -11.49m, "SAMPLEMART"),
            T(2, "2026-11-10", -11.50m, "SAMPLEMART"),   // a cent out
            T(3, "2026-11-10", 11.49m, "SAMPLEMART"),    // a credit
            T(4, "2026-11-09", -11.49m, "SAMPLEMART"),   // 1 day before: allowed
            T(5, "2026-11-15", -11.49m, "SAMPLEMART"),   // 5 days after: allowed
            T(6, "2026-11-08", -11.49m, "SAMPLEMART"),   // 2 days before: no
            T(7, "2026-11-16", -11.49m, "SAMPLEMART"),   // 6 days after: no
        };
        var ids = ReceiptMatcher.Candidates(Receipt, 11.49m, "SAMPLEMART", txs, new HashSet<int>()).Select(t => t.UniqueID);
        Assert.Equal(new[] { 1, 4, 5 }, ids);
    }

    [Fact]
    public void Ties_RankByDateGap_ThenPayeeSimilarity()
    {
        var txs = new[]
        {
            T(1, "2026-11-12", -20m, "SAMPLEMART PAKURANGA"),
            T(2, "2026-11-11", -20m, "OTHER SHOP"),
            T(3, "2026-11-11", -20m, "Samplemart Pakuranga"),
            T(4, "2026-11-09", -20m, "SAMPLEMART"),
        };
        var ids = ReceiptMatcher.Candidates(Receipt, 20m, "SampleMart Pakuranga", txs, new HashSet<int>()).Select(t => t.UniqueID);
        // gap 1: #3 (2 words), #4 (1 word), #2 (0); then gap 2: #1
        Assert.Equal(new[] { 3, 4, 2, 1 }, ids);
    }

    [Fact]
    public void AlreadyLinked_IsExcluded()
    {
        var txs = new[] { T(1, "2026-11-10", -5m, "CAFE"), T(2, "2026-11-11", -5m, "CAFE") };
        var ids = ReceiptMatcher.Candidates(Receipt, 5m, "CAFE", txs, new HashSet<int> { 1 }).Select(t => t.UniqueID);
        Assert.Equal(new[] { 2 }, ids);
    }

    [Fact]
    public void NoTotal_OrNoDate_NoSuggestions()
    {
        var txs = new[] { T(1, "2026-11-10", -5m, "CAFE") };
        Assert.Empty(ReceiptMatcher.Candidates(Receipt, null, "CAFE", txs, new HashSet<int>()));
        Assert.Empty(ReceiptMatcher.Candidates(null, 5m, "CAFE", txs, new HashSet<int>()));
    }

    [Fact]
    public void Similarity_IsCaseInsensitiveTokenOverlap()
    {
        Assert.Equal(2, ReceiptMatcher.Similarity("The Little Bean", "LITTLE BEAN CAFE"));
        Assert.Equal(0, ReceiptMatcher.Similarity(null, "LITTLE BEAN"));
    }

    [Fact]
    public void SearchByAmount_FiltersDebitsByAmountText()
    {
        var txs = new[]
        {
            T(1, "2026-11-01", -12.50m, "A"),
            T(2, "2026-11-03", -112.50m, "B"),
            T(3, "2026-11-02", -7.00m, "C"),
            T(4, "2026-11-04", 12.50m, "D"),     // credit
        };
        Assert.Equal(new[] { 2, 1 }, ReceiptMatcher.SearchByAmount("12.5", txs, new HashSet<int>()).Select(t => t.UniqueID));
        Assert.Equal(new[] { 1 }, ReceiptMatcher.SearchByAmount("12.5", txs, new HashSet<int> { 2 }).Select(t => t.UniqueID));
        Assert.Equal(3, ReceiptMatcher.SearchByAmount("", txs, new HashSet<int>()).Count);
    }
}
