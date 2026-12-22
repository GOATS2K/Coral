using Coral.Desktop.Services;

namespace Coral.Desktop.EmbeddedTests;

/// <summary>
/// The package check CI runs on each packaged app (Coral.Desktop --check-package), in process on the test folder. This
/// box has no libmpv and no bundled ffmpeg, and the tests download no model, so those steps are off here; CI runs them.
/// </summary>
[Collection(nameof(OnThisComputer))]
public class PackageCheckTests(FirstStart first)
{
    [Fact]
    public async Task ScansReadsATrackItsArtworkAndTranscodes()
    {
        Assert.True(first.SignedInOnThisComputer);
        await using var local = Library.NewLocal();
        var output = new StringWriter();
        var passed = await PackageCheck.Run(local, new PackageCheckOptions(TestFolders.Music)
        {
            BundledPrograms = false,
            Playback = false,
            SoundAnalysis = false,
        }, output);

        var lines = output.ToString();
        Assert.True(passed, lines);
        Assert.Contains("Server started", lines);
        Assert.Matches(@"Scanned \d+ albums", lines);
        Assert.Contains("Read artwork", lines);
        Assert.Contains("ffmpeg: ", lines);
        Assert.Contains("Transcoded to AAC", lines);
        Assert.EndsWith("Check passed" + Environment.NewLine, lines);
    }

    [Fact]
    public async Task NamesTheFailedStep()
    {
        await using var local = Library.NewLocal();
        var output = new StringWriter();
        var missing = Path.Combine(TestFolders.New("missing"), "nothing-here");
        var passed = await PackageCheck.Run(local, new PackageCheckOptions(missing)
        {
            ScanTimeout = TimeSpan.FromSeconds(5),
            BundledPrograms = false,
            Playback = false,
            SoundAnalysis = false,
        }, output);

        Assert.False(passed);
        Assert.Contains("Check failed: Scan the folder.", output.ToString());
    }

    [Fact]
    public void NoFolderPrintsHowToRunIt()
    {
        var output = new StringWriter();
        Assert.Equal(2, PackageCheck.FromArguments([PackageCheck.Argument], output));
        Assert.Contains("--check-package <music folder>", output.ToString());
    }
}
