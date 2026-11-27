using System.ComponentModel;
using System.Diagnostics;

namespace FinBud;

/// <summary>OCR text for one receipt image, or a user-facing error ("" when it worked).</summary>
public sealed record OcrResult(string Text, string Error)
{
    public bool Ok => Error == "";
    public static OcrResult Fail(string error) => new("", error);
}

/// <summary>Reads the text on a receipt image. The app uses <see cref="TesseractOcr"/>; tests use a fake.</summary>
public interface IReceiptOcr
{
    /// <summary>Never throws: problems come back in <see cref="OcrResult.Error"/>.</summary>
    OcrResult Read(string imagePath);
}

/// <summary>How a child process ended.</summary>
public sealed record ProcessOutcome(bool NotFound, bool TimedOut, int ExitCode, string StdOut, string StdErr);

/// <summary>Runs a child process with a timeout (killing it on timeout). Behind an interface so tests can fake it.</summary>
public interface IProcessRunner
{
    ProcessOutcome Run(string fileName, IReadOnlyList<string> args, TimeSpan timeout);
}

public sealed class SystemProcessRunner : IProcessRunner
{
    public ProcessOutcome Run(string fileName, IReadOnlyList<string> args, TimeSpan timeout)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in args)
            psi.ArgumentList.Add(a);
        Process? process;
        try
        {
            process = Process.Start(psi);
        }
        catch (Win32Exception)
        {
            return new ProcessOutcome(true, false, -1, "", "");   // not installed / not on PATH
        }
        if (process == null)
            return new ProcessOutcome(true, false, -1, "", "");
        using (process)
        {
            // Read both streams asynchronously so a full pipe can't stall the child.
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeout))
            {
                try { process.Kill(entireProcessTree: true); }
                catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
                process.WaitForExit(2000);
                return new ProcessOutcome(false, true, -1, "", "");
            }
            process.WaitForExit();   // flush the async readers
            return new ProcessOutcome(false, false, process.ExitCode, stdout.Result, stderr.Result);
        }
    }
}

/// <summary>OCR with the tesseract CLI: <c>tesseract &lt;image&gt; stdout --psm 4</c> (Mint/Ubuntu package tesseract-ocr).</summary>
public sealed class TesseractOcr : IReceiptOcr
{
    public const string NotInstalledError = "Install tesseract-ocr to read receipts";
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    private readonly IProcessRunner _runner;
    private readonly string _exe;
    private readonly TimeSpan _timeout;

    public TesseractOcr(IProcessRunner? runner = null, string exe = "tesseract", TimeSpan? timeout = null)
    {
        _runner = runner ?? new SystemProcessRunner();
        _exe = exe;
        _timeout = timeout ?? DefaultTimeout;
    }

    public OcrResult Read(string imagePath)
    {
        if (!File.Exists(imagePath))
            return OcrResult.Fail("Image not found: " + imagePath);
        ProcessOutcome outcome;
        try
        {
            // --psm 4: one column of variable-size text, which keeps item names and amounts on the same line.
            outcome = _runner.Run(_exe, new[] { imagePath, "stdout", "--psm", "4" }, _timeout);
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or Win32Exception)
        {
            return OcrResult.Fail("Could not run tesseract: " + e.Message);
        }
        if (outcome.NotFound)
            return OcrResult.Fail(NotInstalledError);
        if (outcome.TimedOut)
            return OcrResult.Fail($"tesseract took longer than {_timeout.TotalSeconds:0} s and was stopped.");
        if (outcome.ExitCode != 0)
        {
            string detail = outcome.StdErr.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l != "") ?? "";
            return OcrResult.Fail($"tesseract couldn't read the image (exit {outcome.ExitCode})" + (detail == "" ? "." : ": " + detail));
        }
        return new OcrResult(outcome.StdOut, "");
    }
}
