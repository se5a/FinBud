using FinBud;
using Xunit;

namespace FinBud.Tests;

public class ReceiptOcrTests : IDisposable
{
    private readonly string _image = Path.Combine(Path.GetTempPath(), "finbud-test-receipt-" + Guid.NewGuid().ToString("N") + ".png");

    public ReceiptOcrTests() => File.WriteAllBytes(_image, new byte[] { 1, 2, 3 });   // never actually read
    public void Dispose() { try { File.Delete(_image); } catch (IOException) { } }

    private sealed class FakeRunner : IProcessRunner
    {
        public ProcessOutcome Outcome = new(false, false, 0, "", "");
        public string? File;
        public IReadOnlyList<string>? Args;
        public TimeSpan Timeout;
        public ProcessOutcome Run(string fileName, IReadOnlyList<string> args, TimeSpan timeout)
        {
            File = fileName; Args = args; Timeout = timeout;
            return Outcome;
        }
    }

    [Fact]
    public void RunsTesseractToStdout_Psm4_WithA30SecondTimeout()
    {
        var fake = new FakeRunner { Outcome = new(false, false, 0, "SHOP\nTOTAL 1.00\n", "") };
        var r = new TesseractOcr(fake).Read(_image);
        Assert.True(r.Ok);
        Assert.Equal("SHOP\nTOTAL 1.00\n", r.Text);
        Assert.Equal("tesseract", fake.File);
        Assert.Equal(new[] { _image, "stdout", "--psm", "4" }, fake.Args);
        Assert.Equal(TimeSpan.FromSeconds(30), fake.Timeout);
    }

    [Fact]
    public void TesseractMissing_GivesFriendlyError()
    {
        var r = new TesseractOcr(new FakeRunner { Outcome = new(true, false, -1, "", "") }).Read(_image);
        Assert.False(r.Ok);
        Assert.Equal("Install tesseract-ocr to read receipts", r.Error);
    }

    [Fact]
    public void TesseractMissing_RealRunner_DoesNotThrow()
    {
        var r = new TesseractOcr(exe: "finbud-no-such-tesseract-" + Guid.NewGuid().ToString("N")).Read(_image);
        Assert.Equal(TesseractOcr.NotInstalledError, r.Error);
    }

    [Fact]
    public void Timeout_IsReported()
    {
        var r = new TesseractOcr(new FakeRunner { Outcome = new(false, true, -1, "", "") }).Read(_image);
        Assert.False(r.Ok);
        Assert.Contains("took longer than 30 s", r.Error);
    }

    [Fact]
    public void SystemRunner_KillsAProcessThatRunsPastTheTimeout()
    {
        if (!File.Exists("/bin/sleep"))
            return;   // the fake-runner test above covers the message; this checks the real kill on Linux
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var outcome = new SystemProcessRunner().Run("/bin/sleep", new[] { "10" }, TimeSpan.FromMilliseconds(300));
        Assert.True(outcome.TimedOut);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void NonZeroExit_ReportsStderr()
    {
        var r = new TesseractOcr(new FakeRunner { Outcome = new(false, false, 1, "", "\nError: image format not supported\nmore") }).Read(_image);
        Assert.Contains("image format not supported", r.Error);
    }

    [Fact]
    public void MissingImage_IsReported_WithoutRunning()
    {
        var fake = new FakeRunner();
        var r = new TesseractOcr(fake).Read(_image + ".missing");
        Assert.StartsWith("Image not found", r.Error);
        Assert.Null(fake.File);
    }
}
