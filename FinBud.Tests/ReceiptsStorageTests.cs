using FinBud;
using Xunit;

namespace FinBud.Tests;

public class ReceiptsStorageTests : DatabaseTestBase, IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "finbud-test-receiptdir-" + Guid.NewGuid().ToString("N"));

    public ReceiptsStorageTests() => Directory.CreateDirectory(_folder);

    // Re-implemented so xUnit's Dispose also removes the temp image folder.
    void IDisposable.Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
        base.Dispose();
    }

    private string Image(string name)
    {
        string p = Path.Combine(_folder, name);
        File.WriteAllBytes(p, new byte[] { 0x89, 0x50, 0x4E, 0x47 });
        return p;
    }

    private static ReceiptRecord Sample(string? image) => new()
    {
        ImagePath = image,
        Store = "SAMPLEMART",
        Date = new DateTime(2026, 11, 14),
        Total = 11.49m,
        OcrText = "SAMPLEMART\nTOTAL 11.49",
        Notes = "Weekly shop",
        AddedAt = new DateTime(2026, 11, 15, 9, 30, 0),
    };

    [Fact]
    public void RoundTrip_KeepsEveryField_AndTheFolderSetting()
    {
        string img = Image("a.png");
        Assert.True(Receipts.Link(42, Sample(img)));
        Assert.True(Receipts.SetWatchedFolder(_folder));
        Assert.True(Receipts.MarkSkipped(Image("b.jpg")));

        Receipts.Reset();
        var r = Receipts.Get(42)!;
        Assert.Equal(img, r.ImagePath);
        Assert.Equal("SAMPLEMART", r.Store);
        Assert.Equal(new DateTime(2026, 11, 14), r.Date);
        Assert.Equal(11.49m, r.Total);
        Assert.Equal("SAMPLEMART\nTOTAL 11.49", r.OcrText);
        Assert.Equal("Weekly shop", r.Notes);
        Assert.Equal(new DateTime(2026, 11, 15, 9, 30, 0), r.AddedAt);
        Assert.Equal(Path.GetFullPath(_folder), Receipts.WatchedFolder);
        Assert.Empty(Receipts.NewImagesInWatchedFolder(out _));   // a.png linked, b.jpg skipped
    }

    [Fact]
    public void Corrupt_File_IsKeptAside_Warned_AndNotLostOnTheNextSave()
    {
        File.WriteAllText(ReceiptsFile, "{ \"Receipts\": { \"1\": ");   // truncated
        Assert.False(Receipts.Has(1));
        Assert.Contains(Path.GetFileName(ReceiptsFile), SafeFile.Warning);
        var copies = Directory.GetFiles(Path.GetDirectoryName(ReceiptsFile)!, Path.GetFileName(ReceiptsFile) + ".corrupt-*");
        var copy = Assert.Single(copies);
        Assert.True(Receipts.Link(7, Sample(null)));
        Assert.Equal("{ \"Receipts\": { \"1\": ", File.ReadAllText(copy));
    }

    [Fact]
    public void NotesOnly_And_MissingImage_AreTolerated()
    {
        Assert.True(Receipts.Link(1, new ReceiptRecord { Notes = "Paper receipt in the drawer" }));
        Assert.True(Receipts.Link(2, Sample(Path.Combine(_folder, "gone.png"))));   // never existed
        Receipts.Reset();
        Assert.Null(Receipts.Get(1)!.ImagePath);
        Assert.Equal("Paper receipt in the drawer", Receipts.Get(1)!.Notes);
        Assert.NotEqual(default, Receipts.Get(1)!.AddedAt);
        Assert.EndsWith("gone.png", Receipts.Get(2)!.ImagePath);
    }

    [Fact]
    public void Remove_DropsTheLink_ButNeverTheImage()
    {
        string img = Image("keep.png");
        Receipts.Link(5, Sample(img));
        Assert.True(Receipts.Remove(5));
        Receipts.Reset();
        Assert.False(Receipts.Has(5));
        Assert.True(File.Exists(img));
    }

    [Fact]
    public void WatchedFolder_OffersOnlyNewImages()
    {
        string linked = Image("1-linked.png");
        string skipped = Image("2-skipped.jpeg");
        string fresh = Image("3-new.JPG");
        Image("4-new.png");
        File.WriteAllText(Path.Combine(_folder, "notes.txt"), "not an image");
        Directory.CreateDirectory(Path.Combine(_folder, "sub"));
        File.WriteAllBytes(Path.Combine(_folder, "sub", "deeper.png"), new byte[] { 1 });

        Assert.Empty(Receipts.NewImagesInWatchedFolder(out var none));   // no folder set yet
        Assert.Equal("", none);
        Receipts.SetWatchedFolder(_folder);
        Receipts.Link(1, Sample(linked));
        Receipts.MarkSkipped(skipped);

        var found = Receipts.NewImagesInWatchedFolder(out var error);
        Assert.Equal("", error);
        Assert.Equal(new[] { fresh, Path.Combine(_folder, "4-new.png") }, found);

        Receipts.Link(2, Sample(skipped));   // linking a skipped image un-skips it
        Receipts.Reset();
        Assert.DoesNotContain(skipped, Receipts.NewImagesInWatchedFolder(out _));
    }

    [Fact]
    public void WatchedFolder_Missing_GivesAMessage()
    {
        Receipts.SetWatchedFolder(Path.Combine(_folder, "nope"));
        Assert.Empty(Receipts.NewImagesInWatchedFolder(out var error));
        Assert.Contains("doesn't exist", error);
    }

    [Fact]
    public void ReImport_KeepsLinks_ByUniqueId()
    {
        DatabaseClass.CreateDefultConfig();
        Tx(3, "2026-11-14", -11.49m, payee: "SAMPLEMART");
        DatabaseClass.CreateDatabase(DatabaseClass.RawTransactions.Values.ToArray());
        Receipts.Link(3, Sample(null));

        DatabaseClass.Clear(clearFilters: false, clearOverrides: false, clearCategories: false);
        Tx(3, "2026-11-14", -11.49m, payee: "SAMPLEMART");
        DatabaseClass.CreateDatabase(DatabaseClass.RawTransactions.Values.ToArray());
        Receipts.Reset();
        Assert.True(Receipts.Has(3));
        Assert.Contains(3, Receipts.LinkedIds());
    }
}
