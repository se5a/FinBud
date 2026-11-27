using System.Globalization;
using Xunit;

namespace FinBud.Tests;

public class ImportTests : DatabaseTestBase
{
    private static DatabaseClass.ImportResult ImportSample()
    {
        var rows = DatabaseClass.ReadCSV(new FileInfo(SamplePath));
        return DatabaseClass.ProcessToRawTransactions(rows);
    }

    [Fact]
    public void Sample_ImportsGoodRows_SkipsBadRows_CountsDuplicates()
    {
        var result = ImportSample();
        Assert.Equal(8, result.Imported);
        Assert.Equal(1, result.Duplicates);
        Assert.Equal(3, result.Skipped); // bad date, bad amount, bad id
        Assert.Equal(3, result.Errors.Count);
        Assert.Equal(8, DatabaseClass.RawTransactions.Count);
    }

    [Theory]
    [InlineData("en-US")] // MM/dd/yyyy locale: 05/06/2023 must still be 5 June
    [InlineData("de-DE")] // comma decimal separator
    [InlineData("fr-FR")]
    [InlineData("en-NZ")]
    public void Parse_IsCultureIndependent(string culture)
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(culture);
            ImportSample();
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }

        var wages = DatabaseClass.RawTransactions[2023060501];
        Assert.Equal(new DateTime(2023, 6, 5), wages.DateTime);
        Assert.Equal(1500.00m, wages.Amount);

        var fuel = DatabaseClass.RawTransactions[2023062201];
        Assert.Equal(-60.00m, fuel.Amount);
        Assert.Equal("EFTPOS ACME FUEL, MAIN ST", fuel.Memo);

        // yyyy/MM/dd fallback and thousands separator
        var iso = DatabaseClass.RawTransactions[2023061301];
        Assert.Equal(new DateTime(2023, 6, 13), iso.DateTime);
        Assert.Equal(-1001.25m, iso.Amount);

        Assert.Equal("Card 1234 \"Flat White\"", DatabaseClass.RawTransactions[2023063001].Memo);
    }

    [Fact]
    public void HeaderWithBom_IsTreatedAsHeader_NotABadRow()
    {
        var rows = new List<string[]>
        {
            new[] { "\uFEFFDate", "Unique Id", "Tran Type", "Cheque Number", "Payee", "Memo", "Amount" },
            new[] { "01/06/2023", "1", "DEBIT", "", "P", "M", "-1.00" },
        };
        var result = DatabaseClass.ProcessToRawTransactions(rows);
        Assert.Equal(1, result.Imported);
        Assert.Equal(0, result.Skipped);
    }

    [Fact]
    public void ShortRows_AreIgnored()
    {
        var rows = new List<string[]> { new[] { "" }, new[] { "From date 20230601" }, new[] { "a", "b", "c" } };
        var result = DatabaseClass.ProcessToRawTransactions(rows);
        Assert.Equal(0, result.Imported);
        Assert.Equal(0, result.Skipped);
    }

    [Fact]
    public void Sample_EndToEnd_Categorises()
    {
        ImportSample();
        DatabaseClass.CreateDatabase(DatabaseClass.RawTransactions.Values.ToArray());

        var db = DatabaseClass.DatabaseItems;
        Assert.Equal(2, db["Groceries"].TotalCount);
        Assert.Equal(-127.50m, db["Groceries"].TotalAmount);
        Assert.Equal(1, db["Vehicle"].TotalCount);
        Assert.Equal(1500.00m, db["Income"].TotalAmount);
        Assert.Equal(3, db[DatabaseClass.OtherDebit].TotalCount); // coffee, mystery, iso-date shop
        Assert.Equal(1, db[DatabaseClass.OtherIncome].TotalCount); // refund
        AssertConsistent();
    }
}
