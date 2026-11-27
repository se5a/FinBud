using FinBud;
using Xunit;

namespace FinBud.Tests;

public class ReceiptParserTests
{
    private static readonly DateTime Today = new(2026, 11, 27);

    [Fact]
    public void Supermarket_WithSubtotalGstAndChangeNoise()
    {
        const string text = @"
SAMPLEMART PAKURANGA
12 Example Road, Pakuranga
Ph 09 555 0101
GST No: 123-456-789
TAX INVOICE 0045821

Bananas 1kg           3.49
Milk 2L               4.20
Bread                 3.80
SUBTOTAL             11.49
TOTAL               $11.49
GST INCLUDED          1.50
CASH                 20.00
CHANGE                8.51
14/11/2026 10:42";
        var r = ReceiptParser.Parse(text, Today);
        Assert.Equal("SAMPLEMART PAKURANGA", r.Store);
        Assert.Equal(new DateTime(2026, 11, 14), r.Date);
        Assert.Equal(11.49m, r.Total);
    }

    [Fact]
    public void Fuel_EftposLine_AndThousandsSeparator()
    {
        const string text = @"ACME FUEL STATION
0800 555 222
Pump 4 Unleaded 91
45.20 L @ 2.899
Eftpos      $1,131.04
Date: 3 Nov 2026";
        var r = ReceiptParser.Parse(text, Today);
        Assert.Equal("ACME FUEL STATION", r.Store);
        Assert.Equal(new DateTime(2026, 11, 3), r.Date);
        Assert.Equal(1131.04m, r.Total);
    }

    [Fact]
    public void Cafe_AmountDue_ShortYear()
    {
        const string text = @"

The Little Bean Cafe
Flat white            5.50
Muffin                6.00
Amount Due           11.50
Thank you! 21/10/26";
        var r = ReceiptParser.Parse(text, Today);
        Assert.Equal("The Little Bean Cafe", r.Store);
        Assert.Equal(new DateTime(2026, 10, 21), r.Date);
        Assert.Equal(11.50m, r.Total);
    }

    [Fact]
    public void MissingDate_GivesNullDate()
    {
        var r = ReceiptParser.Parse("CORNER DAIRY\nTOTAL 7.80", Today);
        Assert.Equal("CORNER DAIRY", r.Store);
        Assert.Null(r.Date);
        Assert.Equal(7.80m, r.Total);
    }

    [Fact]
    public void MissingTotalWord_FallsBackToLargestAmount_IgnoringChange()
    {
        var r = ReceiptParser.Parse("HARDWARE BARN\nScrews 4.50\nPaint 39.90\nCHANGE 55.60\n2026-11-02", Today);
        Assert.Equal(39.90m, r.Total);
        Assert.Equal(new DateTime(2026, 11, 2), r.Date);
    }

    [Fact]
    public void NoAmountsAtAll_GivesNullTotal_AndNoStoreWhenNoLetterLine()
    {
        var r = ReceiptParser.Parse("0045821\n09 555 0101\n\n", Today);
        Assert.Null(r.Total);
        Assert.Null(r.Store);
        Assert.Null(r.Date);
        Assert.Equal(new ParsedReceipt(null, null, null), ReceiptParser.Parse(null, Today));
    }

    [Fact]
    public void FutureDate_IsRejected_InFavourOfALaterValidOne()
    {
        var r = ReceiptParser.Parse("SHOP\nBest before 01/01/2027\nSold 20-11-2026\nTOTAL 2.00", Today);
        Assert.Equal(new DateTime(2026, 11, 20), r.Date);
    }

    [Fact]
    public void ImpossibleDate_IsSkipped_AndNzDayFirstIsUsed()
    {
        var r = ReceiptParser.Parse("SHOP\n31/02/2026\n05/11/2026\nTOTAL 2.00", Today);
        Assert.Equal(new DateTime(2026, 11, 5), r.Date);   // 5 November, not May 11
    }

    [Fact]
    public void SubtotalAndGstLines_AreNeverTheTotal()
    {
        var r = ReceiptParser.Parse("SHOP\nSUB-TOTAL 80.00\nGST TOTAL 10.43\nBALANCE DUE 79.95", Today);
        Assert.Equal(79.95m, r.Total);
    }

    [Theory]
    [InlineData("SHOP\nCoffee 4.50\nCASH TENDERED 50.00\nCHANGE 45.50")]
    [InlineData("SHOP\nCoffee 4.50\nAmount Tendered $50.00\nCHANGE 45.50")]
    [InlineData("SHOP\nCoffee 4.50\nCASH 50.00\nCHANGE 45.50")]
    [InlineData("SHOP\nCoffee 4.50\nCash: $50.00\nCHANGE 45.50")]
    public void CashTendered_IsNoise_InTheFallback(string text)
    {
        Assert.Equal(4.50m, ReceiptParser.Parse(text, Today).Total);
    }

    [Fact]
    public void CashWithMoreWords_IsStillAnAmountLine()
    {
        // only "CASH <amount>" on its own is noise; an item that mentions cash is not
        Assert.Equal(12.00m, ReceiptParser.Parse("SHOP\nCash bag deposit 12.00\nCASH 50.00", Today).Total);
    }

    [Theory]
    [InlineData("SHOP\nCoffee 4.50\nMuffin 6.99\nTOTAL\n\n$11.49\nCASH TENDERED 50.00", 11.49)]   // amount on the next line
    [InlineData("SHOP\nTOTAL $11.\n49\nCASH 20.00", 11.49)]                                       // amount split by OCR
    [InlineData("SHOP\nAmount Due $1,2.\n49\nItem 3.00", 3.00)]                                   // not a valid split: fallback
    [InlineData("SHOP\nItem 3.00\nTOTAL\nGST INCLUDED 0.39\nPaid 3.00", 3.00)]                     // next line has words: not used
    [InlineData("SHOP\nItem 2.00\nTOTAL\nEFTPOS\n2.00", 2.00)]                                     // second keyword line takes the amount
    public void TotalKeyword_WithoutAmount_LooksAtTheNextLine(string text, double expected)
    {
        Assert.Equal((decimal)expected, ReceiptParser.Parse(text, Today).Total);
    }

    [Theory]
    [InlineData("TOTAL $1,234.56", 1234.56)]
    [InlineData("TOTAL 12.50", 12.50)]
    [InlineData("Total: $ 3.00", 3.00)]
    public void MoneyFormats(string line, decimal expected)
    {
        Assert.Equal(expected, ReceiptParser.FindTotal(new[] { line }));
    }
}
