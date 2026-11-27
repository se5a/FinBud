using System.Globalization;
using System.Text.RegularExpressions;

namespace FinBud;

/// <summary>What could be read from a receipt's OCR text; any field may be null (the user can fix it).</summary>
public sealed record ParsedReceipt(string? Store, DateTime? Date, decimal? Total);

/// <summary>Picks store, date and total out of OCR text. No ImGui.</summary>
public static class ReceiptParser
{
    // Money needs two decimals: "$1,234.56", "12.50". ("12,50" is not supported.)
    private static readonly Regex Money = new(@"(?<![\d.,])\$?\s?(\d{1,3}(?:,\d{3})+|\d+)\.(\d{2})(?![\d])", RegexOptions.Compiled);
    private static readonly Regex TotalWords = new(@"\b(TOTAL|AMOUNT\s+DUE|EFTPOS|BALANCE\s+DUE)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    // Lines that are never the total: SUBTOTAL, GST, CHANGE, TAX INVOICE, CASH/AMOUNT TENDERED, or just "CASH <amount>".
    private static readonly Regex NoiseWords = new(
        @"SUB\s*-?\s*TOTAL|\bGST\b|\bCHANGE\b|TAX\s+INVOICE|\b(CASH|AMOUNT)\s+TENDERED\b|^\s*CASH\s*:?\s*\$?\s?[\d,]+\.\d{2}\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static ParsedReceipt Parse(string? text, DateTime today)
    {
        var lines = (text ?? "").Replace("\r", "").Split('\n').Select(l => l.Trim()).ToList();
        return new ParsedReceipt(FindStore(lines), FindDate(lines, today), FindTotal(lines));
    }

    /// <summary>Money values on a line, in order.</summary>
    public static List<decimal> MoneyValues(string line)
    {
        var values = new List<decimal>();
        foreach (Match m in Money.Matches(line))
        {
            string s = m.Groups[1].Value.Replace(",", "") + "." + m.Groups[2].Value;
            if (decimal.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v))
                values.Add(v);
        }
        return values;
    }

    /// <summary>
    /// The first TOTAL / AMOUNT DUE / EFTPOS / BALANCE DUE line with an amount (its last amount). If such a line has no
    /// amount, the next non-empty line is used when it has no letters (an amount OCR put on its own line), and a split
    /// amount like "TOTAL $11." + "49" is joined. Noise lines (SUBTOTAL, GST, CHANGE, TAX INVOICE, CASH/AMOUNT
    /// TENDERED, "CASH 50.00") are ignored. Otherwise the largest amount on any other line.
    /// </summary>
    public static decimal? FindTotal(IReadOnlyList<string> lines)
    {
        for (int i = 0; i < lines.Count; i++)
        {
            string line = lines[i];
            if (NoiseWords.IsMatch(line) || !TotalWords.IsMatch(line))
                continue;
            var values = MoneyValues(line);
            if (values.Count > 0)
                return values[^1];
            int next = i + 1;
            while (next < lines.Count && lines[next].Trim() == "")
                next++;
            if (next >= lines.Count || lines[next].Any(char.IsLetter) || NoiseWords.IsMatch(lines[next]))
                continue;
            // "TOTAL" + "$11.49" -> "TOTAL $11.49"; "TOTAL $11." + "49" -> "TOTAL $11.49"
            string trimmed = line.TrimEnd();
            string joined = trimmed + (trimmed.EndsWith('.') ? "" : " ") + lines[next].Trim();
            values = MoneyValues(joined);
            if (values.Count > 0)
                return values[^1];
        }
        decimal? largest = null;
        foreach (var line in lines)
        {
            if (NoiseWords.IsMatch(line))
                continue;
            foreach (var v in MoneyValues(line))
                if (largest == null || v > largest)
                    largest = v;
        }
        return largest;
    }

    private static readonly (Regex Pattern, string Kind)[] DatePatterns =
    {
        (new Regex(@"(?<!\d)(\d{1,2})/(\d{1,2})/(\d{4})(?!\d)", RegexOptions.Compiled), "dmy"),    // dd/MM/yyyy
        (new Regex(@"(?<!\d)(\d{1,2})/(\d{1,2})/(\d{2})(?!\d)", RegexOptions.Compiled), "dmy2"),   // dd/MM/yy
        (new Regex(@"(?<!\d)(\d{1,2})-(\d{1,2})-(\d{4})(?!\d)", RegexOptions.Compiled), "dmy"),    // dd-MM-yyyy
        (new Regex(@"(?<!\d)(\d{1,2})\s+(Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)[a-z]*\.?,?\s+(\d{4})(?!\d)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled), "dMMMy"),                          // d MMM yyyy
        (new Regex(@"(?<!\d)(\d{4})-(\d{1,2})-(\d{1,2})(?!\d)", RegexOptions.Compiled), "ymd"),    // yyyy-MM-dd
    };

    private static readonly string[] Months = { "JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JUL", "AUG", "SEP", "OCT", "NOV", "DEC" };

    /// <summary>The first valid, not-in-the-future date, trying NZ formats in order.</summary>
    public static DateTime? FindDate(IReadOnlyList<string> lines, DateTime today)
    {
        string text = string.Join("\n", lines);
        foreach (var (pattern, kind) in DatePatterns)
        {
            foreach (Match m in pattern.Matches(text))
            {
                string g1 = m.Groups[1].Value, g2 = m.Groups[2].Value, g3 = m.Groups[3].Value;
                int day, month, year;
                switch (kind)
                {
                    case "dmy": day = int.Parse(g1); month = int.Parse(g2); year = int.Parse(g3); break;
                    case "dmy2": day = int.Parse(g1); month = int.Parse(g2); year = 2000 + int.Parse(g3); break;
                    case "dMMMy": day = int.Parse(g1); month = Array.IndexOf(Months, g2.ToUpperInvariant()[..3]) + 1; year = int.Parse(g3); break;
                    default: year = int.Parse(g1); month = int.Parse(g2); day = int.Parse(g3); break;
                }
                if (month < 1 || month > 12 || year < 1900 || day < 1 || day > DateTime.DaysInMonth(year, month))
                    continue;
                var date = new DateTime(year, month, day);
                if (date > today.Date)
                    continue;   // a future date is a misread
                return date;
            }
        }
        return null;
    }

    private static readonly Regex Phone = new(@"(\bPH|\bPHONE|\bTEL|^\(?0\d)[\s:.\d()-]*\d{3}", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Address = new(@"^\d+[A-Za-z]?\s+\S", RegexOptions.Compiled);
    private static readonly Regex GstNumber = new(@"\bGST\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>The first non-empty line that is mostly letters, skipping number, address, phone, GST-number and TAX INVOICE lines.</summary>
    public static string? FindStore(IReadOnlyList<string> lines)
    {
        foreach (var line in lines)
        {
            if (line == "" || Phone.IsMatch(line) || Address.IsMatch(line) || GstNumber.IsMatch(line) || NoiseWords.IsMatch(line))
                continue;
            int letters = line.Count(char.IsLetter);
            int visible = line.Count(ch => !char.IsWhiteSpace(ch));
            if (letters >= 3 && letters * 10 >= visible * 7)
                return line;
        }
        return null;
    }
}
