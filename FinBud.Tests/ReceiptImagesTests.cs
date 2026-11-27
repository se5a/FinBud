using FinBud;
using StbImageSharp;
using StbImageWriteSharp;
using Xunit;

namespace FinBud.Tests;

public class ReceiptImagesTests : DatabaseTestBase, IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "finbud-test-receiptimg-" + Guid.NewGuid().ToString("N"));
    private string Out => Path.Combine(_dir, "receipts");

    public ReceiptImagesTests() => Directory.CreateDirectory(Path.Combine(_dir, "src"));

    void IDisposable.Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
        base.Dispose();
    }

    /// <summary>A synthetic w x h RGBA test pattern.</summary>
    private static byte[] Pattern(int w, int h, int seed = 0)
    {
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int o = (y * w + x) * 4;
                px[o] = (byte)(x * 3 + seed); px[o + 1] = (byte)(y * 5); px[o + 2] = (byte)((x + y) * 2); px[o + 3] = 255;
            }
        return px;
    }

    private string Write(string name, int w, int h, int seed = 0)
    {
        string path = Path.Combine(_dir, "src", name);
        using var s = File.Create(path);
        var writer = new ImageWriter();
        var px = Pattern(w, h, seed);
        switch (Path.GetExtension(name).ToLowerInvariant())
        {
            case ".jpg": case ".jpeg": writer.WriteJpg(px, w, h, StbImageWriteSharp.ColorComponents.RedGreenBlueAlpha, s, 90); break;
            case ".bmp": writer.WriteBmp(px, w, h, StbImageWriteSharp.ColorComponents.RedGreenBlueAlpha, s); break;
            default: writer.WritePng(px, w, h, StbImageWriteSharp.ColorComponents.RedGreenBlueAlpha, s); break;
        }
        return path;
    }

    private static (int W, int H) Size(string png)
    {
        var img = ImageResult.FromMemory(File.ReadAllBytes(png), StbImageSharp.ColorComponents.RedGreenBlueAlpha);
        return (img.Width, img.Height);
    }

    [Theory]
    [InlineData("shop receipt.jpg", 120, 80)]
    [InlineData("fuel.JPEG", 33, 57)]
    [InlineData("cafe.bmp", 64, 40)]
    public void JpegAndBmp_ConvertToPng_SameSize_OriginalUnchanged(string name, int w, int h)
    {
        string src = Write(name, w, h);
        byte[] before = File.ReadAllBytes(src);
        DateTime mtime = File.GetLastWriteTimeUtc(src);

        var r = ReceiptImages.Prepare(src, Out);

        Assert.Equal("", r.Error);
        Assert.Equal(Path.GetFullPath(src), r.OriginalPath);
        Assert.Equal(Out, Path.GetDirectoryName(r.ImagePath));
        Assert.EndsWith(".png", r.ImagePath);
        Assert.StartsWith(Path.GetFileNameWithoutExtension(name).Replace(' ', '_') + "-", Path.GetFileName(r.ImagePath));
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, File.ReadAllBytes(r.ImagePath)[..4]);
        Assert.Equal((w, h), Size(r.ImagePath));
        Assert.Equal(before, File.ReadAllBytes(src));
        Assert.Equal(mtime, File.GetLastWriteTimeUtc(src));
        Assert.Empty(Directory.GetFiles(Out, "*.tmp"));   // tmp was moved, nothing left over
    }

    [Fact]
    public void Png_IsUsedAsIs_NotCopied()
    {
        string src = Write("already.png", 10, 10);
        var r = ReceiptImages.Prepare(src, Out);
        Assert.Equal("", r.Error);
        Assert.Equal(Path.GetFullPath(src), r.ImagePath);
        Assert.Equal(Path.GetFullPath(src), r.OriginalPath);
        Assert.False(Directory.Exists(Out));
    }

    [Fact]
    public void SameName_NeverCollides_OrOverwrites()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "src", "other"));
        string a = Write("receipt.jpg", 20, 20, seed: 1);
        string b = Path.Combine(_dir, "src", "other", "receipt.jpg");
        File.Copy(Write("tmp.jpg", 20, 20, seed: 99), b);   // same file name, different picture

        var ra = ReceiptImages.Prepare(a, Out);
        var rb = ReceiptImages.Prepare(b, Out);
        var ra2 = ReceiptImages.Prepare(a, Out);   // the same picture again
        byte[] firstBytes = File.ReadAllBytes(ra.ImagePath);

        Assert.Equal(3, new[] { ra.ImagePath, rb.ImagePath, ra2.ImagePath }.Distinct().Count());
        Assert.EndsWith("-2.png", ra2.ImagePath);
        Assert.Equal(firstBytes, File.ReadAllBytes(ra.ImagePath));
        Assert.Equal(3, Directory.GetFiles(Out, "*.png").Length);
    }

    [Fact]
    public void Corrupt_Image_FallsBackToTheOriginal_WithAMessage()
    {
        string src = Path.Combine(_dir, "src", "broken.jpg");
        File.WriteAllBytes(src, new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 5 });   // a JPEG header, then junk
        var r = ReceiptImages.Prepare(src, Out);
        Assert.Equal(Path.GetFullPath(src), r.ImagePath);
        Assert.Equal(Path.GetFullPath(src), r.OriginalPath);
        Assert.Contains("Could not convert broken.jpg to PNG", r.Error);
        Assert.True(!Directory.Exists(Out) || Directory.GetFiles(Out).Length == 0);
        Assert.Equal(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 5 }, File.ReadAllBytes(src));
    }

    [Theory]
    [InlineData(15)]
    [InlineData(17)]
    [InlineData(40)]
    public async Task Jpeg_CutOffInAHeader_FallsBack_WithoutHanging(int keep)
    {
        // StbImageSharp loops forever on some of these, so they must be rejected before decoding.
        string full = Write("whole.jpg", 40, 30);
        string src = Path.Combine(_dir, "src", "cut.jpg");
        File.WriteAllBytes(src, File.ReadAllBytes(full)[..keep]);
        Assert.True(ReceiptImages.JpegSegmentsFit(File.ReadAllBytes(full)));

        var task = Task.Run(() => ReceiptImages.Prepare(src, Out));
        var r = await task.WaitAsync(TimeSpan.FromSeconds(10));   // throws TimeoutException if it hangs
        Assert.Equal(Path.GetFullPath(src), r.ImagePath);
        Assert.Contains("damaged or incomplete", r.Error);
        Assert.Null(ReceiptImages.LoadPreview(src, 100));
    }

    [Fact]
    public void FolderCheck_SkipsConvertedSources()
    {
        string folder = Path.Combine(_dir, "src");
        string jpg = Write("a-shop.jpg", 12, 12);
        string other = Write("b-new.jpg", 12, 12);
        var r = ReceiptImages.Prepare(jpg, Out);
        Receipts.SetWatchedFolder(folder);
        Receipts.Link(1, new ReceiptRecord { ImagePath = r.ImagePath, OriginalPath = r.OriginalPath });
        Receipts.Reset();

        Assert.Equal(new[] { Path.GetFullPath(other) }, Receipts.NewImagesInWatchedFolder(out var error));
        Assert.Equal("", error);
        Assert.Equal(r.OriginalPath, Receipts.Get(1)!.OriginalPath);
    }

    [Fact]
    public void Preview_IsShrunkToTheTextureLimit_SavedPngIsNot()
    {
        string src = Write("big.bmp", 300, 120);
        var r = ReceiptImages.Prepare(src, Out);
        var preview = ReceiptImages.LoadPreview(r.ImagePath, 100)!;
        Assert.True(preview.Width <= 100 && preview.Height <= 100);
        Assert.Equal((300, 120), (preview.FullWidth, preview.FullHeight));
        Assert.Equal(preview.Width * preview.Height * 4, preview.Rgba.Length);
        Assert.Equal((300, 120), Size(r.ImagePath));
        Assert.Null(ReceiptImages.LoadPreview(Path.Combine(_dir, "nope.png"), 100));
    }
}
