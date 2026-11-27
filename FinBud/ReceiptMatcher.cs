using System.Text.RegularExpressions;

namespace FinBud;

/// <summary>Suggests bank transactions for a receipt. No ImGui.</summary>
public static class ReceiptMatcher
{
    public const int DaysBefore = 1;
    public const int DaysAfter = 5;

    /// <summary>
    /// Debits of exactly -<paramref name="total"/> dated from 1 day before to 5 days after the receipt, best first:
    /// smallest date gap, then most payee words shared with the store, then UniqueID. Transactions in
    /// <paramref name="alreadyLinked"/> are left out. No total (or no date) gives no suggestions.
    /// </summary>
    public static List<RawTransactions> Candidates(DateTime? date, decimal? total, string? store,
        IEnumerable<RawTransactions> transactions, ICollection<int> alreadyLinked)
    {
        if (total is not { } t || t <= 0 || date is not { } d)
            return new List<RawTransactions>();
        var storeTokens = Tokens(store);
        return transactions
            .Where(tx => tx.Amount == -t && !alreadyLinked.Contains(tx.UniqueID))
            .Select(tx => (tx, gap: (tx.DateTime.Date - d.Date).Days))
            .Where(x => x.gap >= -DaysBefore && x.gap <= DaysAfter)
            .OrderBy(x => Math.Abs(x.gap))
            .ThenByDescending(x => Similarity(storeTokens, x.tx.Payee))
            .ThenBy(x => x.tx.UniqueID)
            .Select(x => x.tx)
            .ToList();
    }

    /// <summary>Number of (case-insensitive) words the payee shares with the store.</summary>
    public static int Similarity(string? store, string? payee) => Similarity(Tokens(store), payee);

    private static int Similarity(HashSet<string> storeTokens, string? payee) =>
        storeTokens.Count == 0 ? 0 : Tokens(payee).Count(storeTokens.Contains);

    private static HashSet<string> Tokens(string? text) =>
        Regex.Split((text ?? "").ToUpperInvariant(), "[^A-Z0-9]+").Where(w => w.Length >= 2).ToHashSet();

    /// <summary>"Search all" fallback: debits whose amount text contains <paramref name="amountText"/> (e.g. "12.5"), newest first.</summary>
    public static List<RawTransactions> SearchByAmount(string amountText, IEnumerable<RawTransactions> transactions,
        ICollection<int> alreadyLinked, int max = 200)
    {
        string needle = amountText.Trim().TrimStart('$', '-').Replace(",", "");
        return transactions
            .Where(tx => tx.Amount < 0 && !alreadyLinked.Contains(tx.UniqueID))
            .Where(tx => needle == "" || (-tx.Amount).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture).Contains(needle))
            .OrderByDescending(tx => tx.DateTime)
            .ThenBy(tx => tx.UniqueID)
            .Take(max)
            .ToList();
    }
}
