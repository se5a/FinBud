using Xunit;

namespace FinBud.Tests;

public class DatabaseTests : DatabaseTestBase
{
    [Fact]
    public void CreateDatabase_UnmatchedGoToOtherDebitOrIncome()
    {
        Tx(1, "2023-06-01", -10m, payee: "FRESHMART");
        Tx(2, "2023-06-02", -5m, payee: "NOBODY");
        Tx(3, "2023-06-03", 7m, payee: "NOBODY");
        DatabaseClass.CreateDatabase(DatabaseClass.RawTransactions.Values.ToArray());

        Assert.Equal("Groceries", DatabaseClass.KeyMap[1]);
        Assert.Equal(DatabaseClass.OtherDebit, DatabaseClass.KeyMap[2]);
        Assert.Equal(DatabaseClass.OtherIncome, DatabaseClass.KeyMap[3]);
        AssertConsistent();
    }

    [Fact]
    public void FirstAndLastDates_AreMinAndMax_NotInsertionOrder()
    {
        DatabaseClass.AddItemToDatabase(Tx(1, "2023-06-15", -1m), "Cat");
        DatabaseClass.AddItemToDatabase(Tx(2, "2023-06-01", -1m), "Cat");
        DatabaseClass.AddItemToDatabase(Tx(3, "2023-06-30", -1m), "Cat");
        DatabaseClass.AddItemToDatabase(Tx(4, "2023-06-10", -1m), "Cat");

        var cat = DatabaseClass.DatabaseItems["Cat"];
        Assert.Equal(new DateTime(2023, 6, 1), cat.FirstDateTime);
        Assert.Equal(new DateTime(2023, 6, 30), cat.LastDateTime);
        AssertConsistent();
    }

    [Fact]
    public void Move_TakesFromSource_AddsToTarget_AndUpdatesKeyMap()
    {
        var a = Tx(1, "2023-06-01", -10m);
        var b = Tx(2, "2023-06-20", -20m);
        var c = Tx(3, "2023-06-10", -30m);
        DatabaseClass.AddItemToDatabase(a, "From");
        DatabaseClass.AddItemToDatabase(b, "From");
        DatabaseClass.AddItemToDatabase(c, "To");

        DatabaseClass.MoveItemInDatabase(b, "From", "To");

        Assert.Equal("To", DatabaseClass.KeyMap[2]);
        var from = DatabaseClass.DatabaseItems["From"];
        var to = DatabaseClass.DatabaseItems["To"];
        Assert.Equal(new[] { 1 }, from.IDArray);
        Assert.Equal(-10m, from.TotalAmount);
        Assert.Equal(new DateTime(2023, 6, 1), from.LastDateTime); // recomputed after removing the latest
        Assert.Equal(2, to.TotalCount);
        Assert.Equal(-50m, to.TotalAmount);
        Assert.Equal(new DateTime(2023, 6, 20), to.LastDateTime);
        AssertConsistent();
    }

    [Fact]
    public void Move_ToBrandNewCategory_AndBack_DoesNotLoseRows()
    {
        var a = Tx(1, "2023-06-01", -10m);
        var b = Tx(2, "2023-06-02", -20m);
        DatabaseClass.AddItemToDatabase(a, "Cat");
        DatabaseClass.AddItemToDatabase(b, "Cat");

        DatabaseClass.MoveItemInDatabase(a, "Cat", "New");
        AssertConsistent();
        DatabaseClass.MoveItemInDatabase(a, "New", "Cat");
        AssertConsistent();

        Assert.Equal(2, DatabaseClass.DatabaseItems["Cat"].TotalCount);
        Assert.False(DatabaseClass.DatabaseItems.ContainsKey("New")); // emptied category is dropped
    }

    [Fact]
    public void Move_LastItemOut_RemovesEmptyCategory()
    {
        var a = Tx(1, "2023-06-01", -10m);
        DatabaseClass.AddItemToDatabase(a, "Solo");
        DatabaseClass.MoveItemInDatabase(a, "Solo", "Other");
        Assert.False(DatabaseClass.DatabaseItems.ContainsKey("Solo"));
        Assert.Equal("Other", DatabaseClass.KeyMap[1]);
        AssertConsistent();
    }

    [Fact]
    public void Move_ToSameCategory_IsNoOp()
    {
        var a = Tx(1, "2023-06-01", -10m);
        DatabaseClass.AddItemToDatabase(a, "Cat");
        DatabaseClass.MoveItemInDatabase(a, "Cat", "Cat");
        Assert.Equal(1, DatabaseClass.DatabaseItems["Cat"].TotalCount);
        AssertConsistent();
    }

    [Fact]
    public void Move_FromWrongCategory_DoesNotDuplicate()
    {
        var a = Tx(1, "2023-06-01", -10m);
        DatabaseClass.AddItemToDatabase(a, "Cat");
        DatabaseClass.AddItemToDatabase(Tx(2, "2023-06-01", -1m), "Elsewhere");
        DatabaseClass.MoveItemInDatabase(a, "Elsewhere", "Third"); // a isn't in Elsewhere
        Assert.Equal("Cat", DatabaseClass.KeyMap[1]);
        Assert.False(DatabaseClass.DatabaseItems.ContainsKey("Third"));
        AssertConsistent();
    }

    [Fact]
    public void AddFilterAndReapply_MovesMatchingOtherRows_KeepsTheRest()
    {
        Tx(1, "2023-06-01", -10m, payee: "COFFEE CART");
        Tx(2, "2023-06-02", -20m, payee: "COFFEE CART");
        Tx(3, "2023-06-03", -30m, payee: "MYSTERY SHOP");
        Tx(4, "2023-06-04", 40m, payee: "A FRIEND");
        Tx(5, "2023-06-05", -50m, payee: "FRESHMART");
        DatabaseClass.CreateDatabase(DatabaseClass.RawTransactions.Values.ToArray());

        DatabaseClass.AddFilterAndReapply(new ItemConfig { EntityName = "Coffee", PayeeRegexString = "COFFEE", MemoRegexString = "" });

        Assert.Equal(2, DatabaseClass.DatabaseItems["Coffee"].TotalCount);
        Assert.Equal(DatabaseClass.OtherDebit, DatabaseClass.KeyMap[3]);   // didn't vanish
        Assert.Equal(DatabaseClass.OtherIncome, DatabaseClass.KeyMap[4]);  // didn't vanish
        Assert.Equal("Groceries", DatabaseClass.KeyMap[5]);                 // untouched
        AssertConsistent();
    }

    [Fact]
    public void WeekAverage_SingleDay_IsTotal_NoDivideByZero()
    {
        DatabaseClass.AddItemToDatabase(Tx(1, "2023-06-01", -10m), "Cat");
        DatabaseClass.AddItemToDatabase(Tx(2, "2023-06-01", -5m), "Cat");
        var cat = DatabaseClass.DatabaseItems["Cat"];
        Assert.Equal(-15m, DatabaseClass.WeekAverage(cat));
        Assert.Equal(-15m, cat.WeekAverage);
    }

    [Fact]
    public void WeekAverage_TwoWeekRange_HalvesTotal()
    {
        DatabaseClass.AddItemToDatabase(Tx(1, "2023-06-01", -100m), "Cat");
        DatabaseClass.AddItemToDatabase(Tx(2, "2023-06-14", -100m), "Cat"); // 14 days inclusive
        Assert.Equal(-100m, DatabaseClass.WeekAverage(DatabaseClass.DatabaseItems["Cat"]));
    }

    [Fact]
    public void AddingSameIdTwice_IsIgnored()
    {
        var a = Tx(1, "2023-06-01", -10m);
        DatabaseClass.AddItemToDatabase(a, "Cat");
        DatabaseClass.AddItemToDatabase(a, "Other");
        Assert.Equal("Cat", DatabaseClass.KeyMap[1]);
        Assert.False(DatabaseClass.DatabaseItems.ContainsKey("Other"));
        AssertConsistent();
    }
}
