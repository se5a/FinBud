using Xunit;

namespace FinBud.Tests;

public class CsvParserTests
{
    [Fact]
    public void SplitsOnCommas_AndKeepsEmptyFields()
    {
        Assert.Equal(new[] { "a", "", "b", "" }, DatabaseClass.ParseCsvLine("a,,b,"));
    }

    [Fact]
    public void IgnoresCommasInsideQuotes_AndStripsQuotes()
    {
        var fields = DatabaseClass.ParseCsvLine("22/06/2023,1,DEBIT,,\"ACME FUEL\",\"EFTPOS ACME FUEL, MAIN ST\",-60.00");
        Assert.Equal(7, fields.Length);
        Assert.Equal("ACME FUEL", fields[4]);
        Assert.Equal("EFTPOS ACME FUEL, MAIN ST", fields[5]);
    }

    [Fact]
    public void DoubledQuotesInsideQuotedField_BecomeOneQuote()
    {
        var fields = DatabaseClass.ParseCsvLine("x,\"Card \"\"Flat White\"\"\",y");
        Assert.Equal(new[] { "x", "Card \"Flat White\"", "y" }, fields);
    }

    [Fact]
    public void QuoteStateResetsEachLine()
    {
        // First line has an unbalanced quote; the next line must still split normally.
        var rows = DatabaseClass.ReadCSV(new StringReader("a,\"broken\nc,d,e\n"));
        Assert.Equal(2, rows.Count);
        Assert.Equal(new[] { "c", "d", "e" }, rows[1]);
    }

    [Fact]
    public void LongFields_DoNotOverflow()
    {
        // The old parser used a fixed 512-char buffer and threw on longer lines.
        var longMemo = new string('M', 5000);
        var fields = DatabaseClass.ParseCsvLine($"01/06/2023,1,DEBIT,,P,\"{longMemo}\",-1.00");
        Assert.Equal(longMemo, fields[5]);
    }

    [Fact]
    public void ReadCsv_StripsBomFromFirstLine()
    {
        var rows = DatabaseClass.ReadCSV(new StringReader("\uFEFFDate,Unique Id\r\n01/06/2023,1\r\n"));
        Assert.Equal("Date", rows[0][0]);
        Assert.Equal(new[] { "01/06/2023", "1" }, rows[1]);
    }

    [Fact]
    public void ReadCsv_FromFile_WithBomAndCrLf()
    {
        var rows = DatabaseClass.ReadCSV(new FileInfo(Path.Combine(AppContext.BaseDirectory, "TestData", "sample-asb.csv")));
        Assert.Equal("Created date / time : 02 July 2023 / 09:15:00", rows[0][0]);
        Assert.Contains(rows, r => r.Length == 7 && r[0] == "Date" && r[6] == "Amount");
        Assert.DoesNotContain(rows, r => r.Any(f => f.EndsWith('\r')));
    }

    [Fact]
    public void ReadCsv_MissingFile_ReturnsEmpty()
    {
        Assert.Empty(DatabaseClass.ReadCSV(new FileInfo(Path.Combine(AppContext.BaseDirectory, "no-such-file.csv"))));
    }
}
