using System.Text;

/// <summary>
/// Safe saving and loading for FinBud's own files (configs.json, overrides.json, categories.json).
/// Saves go to path.tmp, are flushed to disk, then replace the target, keeping the previous version as
/// path.bak. A corrupt or unreadable file is copied aside to path.corrupt-&lt;timestamp&gt; before it is
/// treated as empty. Problems are reported through <see cref="Warning"/>, which the app shows as a
/// non-blocking banner.
/// </summary>
public static class SafeFile
{
    /// <summary>The latest problem saving or loading a file; "" when there is nothing to show.</summary>
    public static string Warning { get; private set; } = "";

    /// <summary>The underlying error text for <see cref="Warning"/> (shown as a tooltip); may be "".</summary>
    public static string WarningDetail { get; private set; } = "";

    public static void Warn(string message, string detail = "")
    {
        Warning = message;
        WarningDetail = detail;
    }

    public static void ClearWarning() => Warn("");

    /// <summary>
    /// Write <paramref name="contents"/> to <paramref name="path"/> safely. Returns false (and sets
    /// <see cref="Warning"/>) if it couldn't be saved; the existing file is then left as it was.
    /// </summary>
    public static bool Save(string path, string contents)
    {
        string full = Path.GetFullPath(path);
        string tmp = full + ".tmp";
        string bak = full + ".bak";
        try
        {
            using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var bytes = new UTF8Encoding(false).GetBytes(contents);
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(flushToDisk: true);
            }
            if (File.Exists(full))
                File.Replace(tmp, full, bak);
            else
                File.Move(tmp, full);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            try
            {
                if (File.Exists(tmp))
                    File.Delete(tmp);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
                // nothing more we can do; the warning below still tells the user the save failed
            }
            Warn($"Could not save {Path.GetFileName(full)}; your changes are not saved.", e.Message);
            return false;
        }
    }

    /// <summary>
    /// A file couldn't be read or parsed: copy it aside to path.corrupt-&lt;timestamp&gt; (so the next save
    /// can't lose it) and set <see cref="Warning"/>. Returns the copy's path, or null if it couldn't be copied.
    /// </summary>
    public static string? PreserveCorrupt(string path, string reason)
    {
        string full = Path.GetFullPath(path);
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        string? copy = null;
        try
        {
            if (File.Exists(full))
            {
                string candidate = $"{full}.corrupt-{stamp}";
                for (int n = 2; File.Exists(candidate); n++)
                    candidate = $"{full}.corrupt-{stamp}-{n}";
                File.Copy(full, candidate, overwrite: false);
                copy = candidate;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            copy = null;
        }
        string name = Path.GetFileName(full);
        Warn(copy != null
            ? $"{name} could not be read; kept a copy as {Path.GetFileName(copy)} and started empty."
            : $"{name} could not be read or copied aside; started empty.", reason);
        return copy;
    }
}
