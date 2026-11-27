using System.Security.Cryptography;
using System.Text.RegularExpressions;
using StbImageSharp;
using StbImageWriteSharp;

namespace FinBud;

/// <summary>Where a receipt's image ended up: the file to link, the source it came from, and why conversion failed ("" if fine).</summary>
public sealed record PreparedImage(string ImagePath, string OriginalPath, string Error);

/// <summary>Decoded RGBA pixels for a preview texture (possibly shrunk), plus the image's real size.</summary>
public sealed record PreviewPixels(byte[] Rgba, int Width, int Height, int FullWidth, int FullHeight);

/// <summary>
/// Receipt images: JPEG and BMP sources are converted to PNG in a receipts/ folder next to receipts.json when a
/// receipt is saved; PNGs are used as they are. Originals are never modified or deleted. Pure managed
/// (StbImageSharp decodes, StbImageWriteSharp encodes); call off the frame loop. No ImGui.
/// </summary>
public static class ReceiptImages
{
    /// <summary>Largest side we will decode and convert; bigger is treated as a failed conversion.</summary>
    public const int MaxConvertSide = 16384;

    public static readonly string[] ConvertExtensions = { ".jpg", ".jpeg", ".bmp" };

    public static bool NeedsConversion(string path) =>
        ConvertExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public static bool IsPng(string path) => Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The image to link for <paramref name="source"/>: a PNG (or anything not JPEG/BMP) as it is; a JPEG/BMP converted
    /// to a new PNG in <paramref name="outputFolder"/>. On failure the original is linked and Error says why.
    /// </summary>
    public static PreparedImage Prepare(string source, string outputFolder)
    {
        source = Path.GetFullPath(source);
        if (!NeedsConversion(source))
            return new PreparedImage(source, source, "");
        try
        {
            byte[] bytes = File.ReadAllBytes(source);
            if (!JpegSegmentsFit(bytes))
                return Fail(source, "it is damaged or incomplete");
            var info = ImageInfo.FromStream(new MemoryStream(bytes));
            if (info is not { } i)
                return Fail(source, "it isn't a readable image");
            if (i.Width <= 0 || i.Height <= 0 || i.Width > MaxConvertSide || i.Height > MaxConvertSide)
                return Fail(source, $"it is too big ({i.Width}x{i.Height}; the limit is {MaxConvertSide} on a side)");
            var image = ImageResult.FromMemory(bytes, StbImageSharp.ColorComponents.RedGreenBlueAlpha);
            Directory.CreateDirectory(outputFolder);
            string target = WritePng(image, outputFolder, Path.GetFileNameWithoutExtension(source), ShortHash(bytes));
            return new PreparedImage(target, source, "");
        }
        catch (OutOfMemoryException)
        {
            return Fail(source, "there wasn't enough memory");
        }
        catch (Exception e)
        {
            // stb throws plain Exceptions for corrupt data; IO and permission problems land here too.
            return Fail(source, e.Message);
        }
    }

    /// <summary>
    /// For JPEG data (FF D8), check that every header segment up to the start of scan fits inside the file.
    /// StbImageSharp can loop forever on a JPEG cut off inside a header, so such files are rejected first.
    /// Non-JPEG data returns true (left to the decoder).
    /// </summary>
    public static bool JpegSegmentsFit(byte[] b)
    {
        if (b.Length < 2 || b[0] != 0xFF || b[1] != 0xD8)
            return true;
        int i = 2;
        while (true)
        {
            if (i + 1 >= b.Length || b[i] != 0xFF)
                return false;
            byte marker = b[i + 1];
            if (marker == 0xFF) { i++; continue; }   // fill byte
            i += 2;
            if (marker == 0xD8 || marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
                continue;                               // markers without a length
            if (marker == 0xD9 || i + 1 >= b.Length)
                return false;                           // end of image before any scan, or cut off
            int length = (b[i] << 8) | b[i + 1];
            if (length < 2 || i + length > b.Length)
                return false;
            if (marker == 0xDA)
                return true;                            // start of scan: entropy-coded data follows
            i += length;
        }
    }

    private static PreparedImage Fail(string source, string why) =>
        new(source, source, $"Could not convert {Path.GetFileName(source)} to PNG ({why}); the receipt links to the original.");

    /// <summary>First 8 hex characters of the SHA-256 of the file's bytes.</summary>
    public static string ShortHash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes))[..8].ToLowerInvariant();

    private static readonly Regex Unsafe = new(@"[^A-Za-z0-9._-]+", RegexOptions.Compiled);

    /// <summary>Encode to name-hash.png (then -2, -3 ... if taken) via a tmp file and a no-overwrite move.</summary>
    private static string WritePng(ImageResult image, string folder, string sourceName, string hash)
    {
        string stem = Unsafe.Replace(sourceName, "_").Trim('_', '.');
        if (stem == "")
            stem = "receipt";
        if (stem.Length > 60)
            stem = stem[..60];
        string tmp = Path.Combine(folder, $".{stem}-{hash}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                new ImageWriter().WritePng(image.Data, image.Width, image.Height, StbImageWriteSharp.ColorComponents.RedGreenBlueAlpha, stream);
                stream.Flush(flushToDisk: true);
            }
            for (int n = 1; ; n++)
            {
                string target = Path.Combine(folder, n == 1 ? $"{stem}-{hash}.png" : $"{stem}-{hash}-{n}.png");
                if (File.Exists(target))
                    continue;
                try
                {
                    File.Move(tmp, target, overwrite: false);
                    return target;
                }
                catch (IOException) when (File.Exists(target))
                {
                    // taken between the check and the move: try the next name
                }
            }
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// Decode an image for the preview, shrinking it (box average) so neither side exceeds <paramref name="maxSide"/>.
    /// Null if it can't be read. The file itself is never changed.
    /// </summary>
    public static PreviewPixels? LoadPreview(string path, int maxSide)
    {
        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            if (!JpegSegmentsFit(bytes))
                return null;
            var info = ImageInfo.FromStream(new MemoryStream(bytes));
            if (info is not { } i || i.Width <= 0 || i.Height <= 0 || i.Width > MaxConvertSide || i.Height > MaxConvertSide)
                return null;
            var image = ImageResult.FromMemory(bytes, StbImageSharp.ColorComponents.RedGreenBlueAlpha);
            var (rgba, w, h) = Shrink(image.Data, image.Width, image.Height, maxSide);
            return new PreviewPixels(rgba, w, h, image.Width, image.Height);
        }
        catch (OutOfMemoryException)
        {
            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Box-average RGBA pixels down by a whole factor until both sides fit in <paramref name="maxSide"/>.</summary>
    public static (byte[] Rgba, int Width, int Height) Shrink(byte[] rgba, int width, int height, int maxSide)
    {
        if (maxSide <= 0 || (width <= maxSide && height <= maxSide))
            return (rgba, width, height);
        int k = (int)Math.Ceiling(Math.Max(width, height) / (double)maxSide);
        int w = (width + k - 1) / k, h = (height + k - 1) / k;
        var result = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int r = 0, g = 0, b = 0, a = 0, count = 0;
                for (int sy = y * k; sy < Math.Min(height, (y + 1) * k); sy++)
                    for (int sx = x * k; sx < Math.Min(width, (x + 1) * k); sx++)
                    {
                        int p = (sy * width + sx) * 4;
                        r += rgba[p]; g += rgba[p + 1]; b += rgba[p + 2]; a += rgba[p + 3];
                        count++;
                    }
                int o = (y * w + x) * 4;
                result[o] = (byte)(r / count); result[o + 1] = (byte)(g / count);
                result[o + 2] = (byte)(b / count); result[o + 3] = (byte)(a / count);
            }
        return (result, w, h);
    }
}
