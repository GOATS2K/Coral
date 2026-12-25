using System.Net;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Coral.Desktop.Tests;

/// <summary>Fake GPU statuses for the GPU tests.</summary>
internal static class Gpus
{
    public static readonly IReadOnlyList<GpuFileDto> Files =
    [
        new() { Title = "cuDNN", Does = "Runs the analysis models on the GPU.", Owner = "NVIDIA", Source = "developer.download.nvidia.com", Bytes = 839_000_000 },
        new() { Title = "cuBLAS", Does = "Does the maths on the GPU.", Owner = "NVIDIA", Source = "developer.download.nvidia.com", Bytes = 620_000_000 },
        new() { Title = "CUDA runtime", Does = "Lets Coral talk to the GPU.", Owner = "NVIDIA", Source = "developer.download.nvidia.com", Bytes = 8_400_000 },
        new() { Title = "cuFFT", Does = "Turns sound into the models' input.", Owner = "NVIDIA", Source = "developer.download.nvidia.com", Bytes = 290_000_000 },
        new() { Title = "ONNX Runtime GPU", Does = "Loads the models.", Owner = "Microsoft", Source = "nuget.org", Bytes = 243_000_000 },
    ];

    public static GpuStatusDto Status(GpuStateDto state, int held = 0, GpuDownloadDto? download = null, GpuFailureDto? reason = null) => new()
    {
        State = state, Gpu = state == GpuStateDto.None ? null : "NVIDIA GeForce RTX 4070", MinDriver = "580", DownloadBytes = 2_000_000_000,
        Files = Files, Download = download, Reason = reason, HeldScans = held, BuiltIn = false,
    };

    /// <summary>A Mac's own GPU: no files to download or remove.</summary>
    public static GpuStatusDto BuiltIn(GpuStateDto state) => new()
    {
        State = state, Gpu = "Apple M1 Pro", MinDriver = "580", DownloadBytes = 0, Files = [], HeldScans = 0, BuiltIn = true,
    };

    public static GpuDownloadDto Download => new() { Item = "cuBLAS", Index = 3, Count = 5, DoneBytes = 352_000_000, TotalBytes = 839_000_000 };

    public static CoralApiException Unreachable() => CoralApiException.UnreachableServer(new HttpRequestException("down"));

    public static ICoralApi Api(GpuStatusDto status, bool admin = true)
    {
        var api = Make.Api(admin);
        api.Gpu(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(status));
        api.ProbeGpu(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult<GpuStatusDto?>(status));
        api.SoundAnalysis(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new SoundAnalysisStatusDto
        {
            TotalTracks = 640, AnalysedTracks = 640, FailedTracks = 0, RemainingTracks = 0, Analysing = false, MaxConcurrentInstances = 2, CpuCores = 8,
        }));
        api.MusicFolders(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<MusicFolderDto>>([]));
        return api;
    }

    /// <summary>Fast waits: 20ms polls, restart gives up after 300ms.</summary>
    public static readonly GpuOfferTimings Fast = new(TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(300));

    public static async Task Pump(Func<bool> until, TimeSpan? max = null)
    {
        var end = DateTime.UtcNow + (max ?? TimeSpan.FromSeconds(10));
        while (DateTime.UtcNow < end)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            if (until()) return;
            await Task.Delay(10);
        }
        Assert.True(until(), "timed out");
    }
}

/// <summary>Settings › Sound analysis › GPU and the GPU offer, on the fake API.</summary>
[Collection(nameof(Snapshots))]
public class GpuTests
{
    // MARK: Text

    [Fact]
    public void BytesAndTheDownloadLineReadAsOnWeb()
    {
        Assert.Equal("2 GB", GpuText.Bytes(2_000_000_000));
        Assert.Equal("1.8 GB", GpuText.Bytes(1_800_000_000));
        Assert.Equal("620 MB", GpuText.Bytes(620_000_000));
        Assert.Equal("8.4 MB", GpuText.Bytes(8_400_000));
        Assert.Equal("41% · 352 MB of 839 MB", GpuText.DownloadLine(Gpus.Download));
    }

    [Fact]
    public void BeforeTheFirstProgressTheFirstFileIsAtZero()
    {
        var d = GpuText.Current(Gpus.Status(GpuStateDto.Downloading))!;
        Assert.Equal(new GpuDownloadDto { Item = "cuDNN", Index = 1, Count = 5, DoneBytes = 0, TotalBytes = 839_000_000 }, d);
        Assert.Equal("0% · 0 MB of 839 MB · File 1 of 5", GpuText.Line(Gpus.Status(GpuStateDto.Downloading)));
    }

    [Theory]
    [InlineData(GpuStateDto.DriverTooOld, null, "Update the NVIDIA driver to version 580 or newer.", null, false)]
    [InlineData(GpuStateDto.Available, null, "Download 2 GB of files to use it.", "Download", true)]
    [InlineData(GpuStateDto.Downloading, null, "41% · 352 MB of 839 MB · File 3 of 5", "Cancel", true)]
    [InlineData(GpuStateDto.RestartNeeded, null, "Restart Coral to use it.", "Remove", false)]
    [InlineData(GpuStateDto.InUse, null, "Analysis runs on this GPU.", "Remove", false)]
    [InlineData(GpuStateDto.NotUsed, null, "Coral can’t use this GPU. Analysis runs on the CPU.", "Remove", false)]
    [InlineData(GpuStateDto.Failed, GpuFailureDto.Download, "The download stopped. Try again.", "Try again", true)]
    [InlineData(GpuStateDto.Failed, GpuFailureDto.Checksum, "The files were damaged. Try again.", "Try again", true)]
    [InlineData(GpuStateDto.Failed, GpuFailureDto.Space, "The server is out of space.", "Try again", true)]
    [InlineData(GpuStateDto.RemoveRestart, null, "Restart Coral to remove the files.", null, false)]
    public void EachStateHasItsLinePillAndFooter(GpuStateDto state, GpuFailureDto? reason, string line, string? pill, bool footer)
    {
        var s = Gpus.Status(state, download: state == GpuStateDto.Downloading ? Gpus.Download : null, reason: reason);
        Assert.Equal(line, GpuText.Line(s));
        Assert.Equal(pill, GpuText.Pill(state));
        Assert.Equal(footer, GpuText.HasFooter(state));
    }

    // MARK: The Sound analysis group

    private sealed record Opened(ViewShell Ui, SoundAnalysisPageViewModel Page);

    private static async Task<Opened> Open(ICoralApi api)
    {
        var ui = await ViewShell.Create(api, name: "gpu");
        var page = new SoundAnalysisPageViewModel(ui.Shell);
        ui.Shell.Navigate(page);
        await Gpus.Pump(() => !page.IsLoading && page.Status is not null);
        return new Opened(ui, page);
    }

    [AvaloniaFact]
    public async Task TheGroupIsHiddenWithoutAUsableGpu()
    {
        var (_, page) = await Open(Gpus.Api(Gpus.Status(GpuStateDto.None)));
        Assert.NotNull(page.Gpu.Status);
        Assert.False(page.Gpu.IsVisible);
    }

    [AvaloniaFact]
    public async Task ANonAdminNeverAsksForTheGpu()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.Available, held: 1), admin: false);
        var (ui, page) = await Open(api);
        await ui.Shell.CheckHeldScans();
        Assert.False(page.Gpu.IsVisible);
        Assert.Null(ui.Shell.Modal);
        await api.DidNotReceive().Gpu(Arg.Any<CancellationToken>());
    }

    [AvaloniaFact]
    public async Task AForbiddenAnswerHidesTheGroupQuietly()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.Available));
        api.Gpu(Arg.Any<CancellationToken>()).ThrowsAsync(new CoralApiException(new ApiError { Error = "Admins only." }, HttpStatusCode.Forbidden));
        var (ui, page) = await Open(api);
        Assert.False(page.Gpu.IsVisible);
        Assert.False(ui.Shell.Offline);
    }

    [AvaloniaFact]
    public async Task DownloadShowsTheFilesThenStarts()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.Available));
        var (ui, page) = await Open(api);
        Assert.Equal("Download", page.Gpu.PillLabel);
        Assert.True(page.Gpu.HasFooter);

        await page.Gpu.PillCommand.ExecuteAsync(null);
        var files = Assert.IsType<GpuFilesDialog>(ui.Shell.Modal);
        Assert.Equal(5, files.Files.Count);
        Assert.Equal(new GpuFileRow("cuDNN", "839 MB", "Runs the analysis models on the GPU.", "NVIDIA · developer.download.nvidia.com"), files.Files[0]);

        // From Settings, Esc and the scrim close it as Cancel.
        ui.Shell.CloseModalCommand.Execute(null);
        Assert.Null(ui.Shell.Modal);
        await api.DidNotReceive().StartGpuDownload(Arg.Any<CancellationToken>());

        await page.Gpu.PillCommand.ExecuteAsync(null);
        files = Assert.IsType<GpuFilesDialog>(ui.Shell.Modal);
        api.Gpu(Arg.Any<CancellationToken>()).Returns(Task.FromResult(Gpus.Status(GpuStateDto.Downloading, download: Gpus.Download)));
        await files.DownloadCommand.ExecuteAsync(null);
        await api.Received(1).StartGpuDownload(Arg.Any<CancellationToken>());
        Assert.Null(ui.Shell.Modal);
        Assert.True(page.Gpu.IsDownloading);
        Assert.Equal("Downloading: cuBLAS", page.Gpu.Progress!.Item);
        Assert.Equal("Cancel", page.Gpu.PillLabel);
    }

    [AvaloniaFact]
    public async Task TheDownloadIsReadEverySecondUntilItEnds()
    {
        GpuGroupViewModel.PollEvery = TimeSpan.FromMilliseconds(20);
        try
        {
            var api = Gpus.Api(Gpus.Status(GpuStateDto.Downloading, download: Gpus.Download));
            var (_, page) = await Open(api);
            Assert.Equal("41% · 352 MB of 839 MB · File 3 of 5", page.Gpu.Line);
            api.Gpu(Arg.Any<CancellationToken>()).Returns(Task.FromResult(Gpus.Status(GpuStateDto.RestartNeeded)));
            await Gpus.Pump(() => page.Gpu.Status?.State == GpuStateDto.RestartNeeded);
            Assert.Equal("Remove", page.Gpu.PillLabel);
            Assert.False(page.Gpu.HasFooter);
            api.ClearReceivedCalls();
            await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();
            await api.DidNotReceive().Gpu(Arg.Any<CancellationToken>());
        }
        finally
        {
            GpuGroupViewModel.PollEvery = TimeSpan.FromSeconds(1);
        }
    }

    [AvaloniaFact]
    public async Task CancelAndTryAgain()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.Downloading, download: Gpus.Download));
        var (_, page) = await Open(api);
        api.Gpu(Arg.Any<CancellationToken>()).Returns(Task.FromResult(Gpus.Status(GpuStateDto.Failed, reason: GpuFailureDto.Download)));
        await page.Gpu.PillCommand.ExecuteAsync(null);
        await api.Received(1).CancelGpuDownload(Arg.Any<CancellationToken>());
        Assert.True(page.Gpu.IsFailed);
        Assert.Equal("Try again", page.Gpu.PillLabel);

        api.Gpu(Arg.Any<CancellationToken>()).Returns(Task.FromResult(Gpus.Status(GpuStateDto.Downloading)));
        await page.Gpu.PillCommand.ExecuteAsync(null);
        await api.Received(1).StartGpuDownload(Arg.Any<CancellationToken>());
        Assert.True(page.Gpu.IsDownloading);
    }

    [AvaloniaFact]
    public async Task RemoveAsksFirst()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.InUse));
        var (ui, page) = await Open(api);
        Assert.True(page.Gpu.InUse);
        await page.Gpu.PillCommand.ExecuteAsync(null);
        var confirm = Assert.IsType<ConfirmDialog>(ui.Shell.Modal);
        Assert.Equal("Remove the files?", confirm.Title);
        Assert.Equal("Analysis runs on the CPU after Coral restarts.", confirm.Body);
        Assert.Equal("Remove", confirm.ConfirmLabel);
        api.Gpu(Arg.Any<CancellationToken>()).Returns(Task.FromResult(Gpus.Status(GpuStateDto.RemoveRestart)));
        await confirm.ConfirmCommand.ExecuteAsync(null);
        await api.Received(1).RemoveGpuFiles(Arg.Any<CancellationToken>());
        Assert.Null(ui.Shell.Modal);
        Assert.Equal("Restart Coral to remove the files.", page.Gpu.Line);
        Assert.False(page.Gpu.HasPill);
    }

    // MARK: The offer

    private static GpuOfferDialog Offer(ICoralApi api, GpuOfferStart start, Action? closed = null, IServerRestartHost? host = null) =>
        new(api, 2_000_000_000, start, closed ?? (() => { }), host, Gpus.Fast);

    [AvaloniaFact]
    public async Task NoDeclinesAndCloses()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.Available, held: 1));
        var closed = false;
        var offer = Offer(api, GpuOfferStart.Offer, () => closed = true);
        Assert.Equal(GpuOfferView.Offer, offer.View);
        Assert.Equal("Coral can scan your library faster with your GPU. This needs 2 GB of space. Coral must restart once.", offer.Body);
        await offer.NoCommand.ExecuteAsync(null);
        await api.Received(1).DeclineGpuOffer(Arg.Any<CancellationToken>());
        Assert.True(closed);
    }

    [AvaloniaFact]
    public async Task CancelInTheFilesDeclines()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.Available, held: 1));
        var closed = false;
        var offer = Offer(api, GpuOfferStart.Offer, () => closed = true);
        offer.YesCommand.Execute(null);
        await Gpus.Pump(() => offer.Files.Count == 5);
        Assert.Equal(GpuOfferView.Files, offer.View);
        Assert.True(offer.IsWide);
        await offer.CancelFilesCommand.ExecuteAsync(null);
        await api.Received(1).DeclineGpuOffer(Arg.Any<CancellationToken>());
        Assert.True(closed);
    }

    [AvaloniaFact]
    public async Task DownloadThenRestartThenTheServerComesBack()
    {
        var status = Gpus.Status(GpuStateDto.Available, held: 1);
        var api = Gpus.Api(status);
        api.Gpu(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(status));
        var closed = false;
        var offer = Offer(api, GpuOfferStart.Offer, () => closed = true);
        offer.YesCommand.Execute(null);
        await Gpus.Pump(() => offer.DownloadCommand.CanExecute(null));

        status = Gpus.Status(GpuStateDto.Downloading, held: 1);
        await offer.DownloadCommand.ExecuteAsync(null);
        await api.Received(1).StartGpuDownload(Arg.Any<CancellationToken>());
        Assert.Equal(GpuOfferView.Downloading, offer.View);
        Assert.Equal("Downloading: cuDNN", offer.Progress!.Item);

        status = Gpus.Status(GpuStateDto.Downloading, held: 1, download: Gpus.Download);
        await Gpus.Pump(() => offer.Progress?.Item == "Downloading: cuBLAS");
        Assert.Equal("41% · 352 MB of 839 MB", offer.Progress!.Line);
        Assert.Equal("File 3 of 5", offer.Progress.FileLine);

        status = Gpus.Status(GpuStateDto.RestartNeeded, held: 1);
        await Gpus.Pump(() => offer.View == GpuOfferView.Restart);
        Assert.Equal("The download is done. Restart Coral to start the scan.", offer.RestartBody);

        // Restart: down for a few probes, then back from a new start.
        var probes = 0;
        api.ProbeGpu(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(++probes < 4 ? null : Gpus.Status(GpuStateDto.InUse)));
        await offer.RestartCommand.ExecuteAsync(null);
        await api.Received(1).RestartServer(Arg.Any<CancellationToken>());
        Assert.True(offer.IsRestarting);
        Assert.Equal("Coral is restarting. The scan starts after that.", offer.RestartBody);
        Assert.False(offer.RestartCommand.CanExecute(null));
        await Gpus.Pump(() => closed);
        Assert.True(probes >= 4);
        await api.DidNotReceive().DeclineGpuOffer(Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// The built-in server runs in the app, so the app restarts, not only its server: that one never came back (beta 2).
    /// A copy that can't start itself again says so at once, and nothing stops.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(true, GpuOfferView.Restart)]
    [InlineData(false, GpuOfferView.Gone)]
    public async Task WithTheBuiltInServerTheAppRestarts(bool canRestart, GpuOfferView then)
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.RestartNeeded, held: 1));
        var host = Substitute.For<IServerRestartHost>();
        host.ServerIsInThisApp.Returns(true);
        host.RestartApp().Returns(canRestart);
        var offer = Offer(api, GpuOfferStart.Watch, host: host);
        await Gpus.Pump(() => offer.View == GpuOfferView.Restart);
        await offer.RestartCommand.ExecuteAsync(null);
        host.Received(1).RestartApp();
        host.DidNotReceive().RestartStarted();
        await api.DidNotReceive().RestartServer(Arg.Any<CancellationToken>());
        Assert.Equal(then, offer.View);
        Assert.Equal(canRestart, offer.IsRestarting);
        Assert.Equal(!canRestart, offer.RestartCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task ARestartWithNoAnswerSaysToStartCoralAgain()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.RestartNeeded, held: 1));
        var offer = Offer(api, GpuOfferStart.Watch);
        await Gpus.Pump(() => offer.View == GpuOfferView.Restart);
        api.ProbeGpu(Arg.Any<CancellationToken>()).Returns(Task.FromResult<GpuStatusDto?>(null));
        await offer.RestartCommand.ExecuteAsync(null);
        await Gpus.Pump(() => offer.View == GpuOfferView.Gone);
        Assert.False(offer.IsClosed);
        offer.OkCommand.Execute(null);
        Assert.True(offer.IsClosed);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(null)]
    public async Task TheProbeAnswersNullForAnyAnswerButOk(HttpStatusCode? status)
    {
        var api = new CoralApi(new Uri("http://203.0.113.5:5036/"), new Tokens("a", "r"), _ => { }, () => { }, new ProbeHandler(status));
        Assert.Null(await api.ProbeGpu());
    }

    [Fact]
    public async Task TheProbeReadsAnOkAnswer()
    {
        var api = new CoralApi(new Uri("http://203.0.113.5:5036/"), new Tokens("a", "r"), _ => { }, () => { }, new ProbeHandler(HttpStatusCode.OK));
        Assert.Equal(GpuStateDto.InUse, (await api.ProbeGpu())!.State);
    }

    /// <summary>Answers api/gpu with <c>status</c>; null refuses the connection.</summary>
    private sealed class ProbeHandler(HttpStatusCode? status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (status is not { } s) throw new HttpRequestException("Connection refused");
            return Task.FromResult(s == HttpStatusCode.OK
                ? new HttpResponseMessage(s)
                {
                    Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(Gpus.Status(GpuStateDto.InUse), CoralApi.Json),
                        System.Text.Encoding.UTF8, "application/json"),
                }
                : new HttpResponseMessage(s) { Content = new StringContent("<html>proxy</html>") });
        }
    }

    [AvaloniaFact]
    public async Task AProbeThatThrowsStillEndsInGoneAndClearsTheHold()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.RestartNeeded, held: 1));
        var ui = await ViewShell.Create(api, name: "gpu");
        var shell = ui.Shell;
        shell.GpuOfferTimings = Gpus.Fast;
        await shell.CheckHeldScans();
        var offer = Assert.IsType<GpuOfferDialog>(shell.Modal);
        await Gpus.Pump(() => offer.View == GpuOfferView.Restart);
        api.ProbeGpu(Arg.Any<CancellationToken>()).ThrowsAsync(new CoralApiException(new ApiError { Error = "Not found." }, HttpStatusCode.NotFound));
        await offer.RestartCommand.ExecuteAsync(null);
        Assert.True(shell.ServerRestarting);
        await Gpus.Pump(() => offer.View == GpuOfferView.Gone);
        Assert.False(shell.ServerRestarting);
        shell.GoOffline();
        Assert.True(shell.Offline);
    }

    [AvaloniaFact]
    public async Task AFailedStartDeclinesAndSaysSo()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.Available, held: 1));
        api.StartGpuDownload(Arg.Any<CancellationToken>()).ThrowsAsync(new CoralApiException(new ApiError { Error = "nope" }, HttpStatusCode.InternalServerError));
        var offer = Offer(api, GpuOfferStart.Offer);
        offer.YesCommand.Execute(null);
        await Gpus.Pump(() => offer.DownloadCommand.CanExecute(null));
        await offer.DownloadCommand.ExecuteAsync(null);
        Assert.Equal(GpuOfferView.Failed, offer.View);
        await api.Received(1).DeclineGpuOffer(Arg.Any<CancellationToken>());
    }

    [AvaloniaFact]
    public async Task AFailedStartWhileTheServerDownloadsFollowsTheDownload()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.Available, held: 1));
        api.StartGpuDownload(Arg.Any<CancellationToken>()).ThrowsAsync(new CoralApiException(new ApiError { Error = "Already" }, HttpStatusCode.Conflict));
        api.ProbeGpu(Arg.Any<CancellationToken>()).Returns(Task.FromResult<GpuStatusDto?>(Gpus.Status(GpuStateDto.Downloading, held: 1, download: Gpus.Download)));
        var offer = Offer(api, GpuOfferStart.Offer);
        offer.YesCommand.Execute(null);
        await Gpus.Pump(() => offer.DownloadCommand.CanExecute(null));
        await offer.DownloadCommand.ExecuteAsync(null);
        Assert.Equal(GpuOfferView.Downloading, offer.View);
        await api.DidNotReceive().DeclineGpuOffer(Arg.Any<CancellationToken>());
    }

    [AvaloniaFact]
    public async Task AFailedDownloadSaysTheScanRunsOnTheCpu()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.Failed, held: 0, reason: GpuFailureDto.Checksum));
        var offer = Offer(api, GpuOfferStart.Watch);
        await Gpus.Pump(() => offer.View == GpuOfferView.Failed);
        Assert.False(offer.IsClosed);
    }

    [AvaloniaFact]
    public async Task CancelDuringTheDownloadCancelsAndDeclines()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.Downloading, held: 1, download: Gpus.Download));
        var offer = Offer(api, GpuOfferStart.Watch);
        await Gpus.Pump(() => offer.Progress is not null);
        await offer.CancelDownloadCommand.ExecuteAsync(null);
        await api.Received(1).CancelGpuDownload(Arg.Any<CancellationToken>());
        await api.Received(1).DeclineGpuOffer(Arg.Any<CancellationToken>());
        Assert.True(offer.IsClosed);
    }

    [AvaloniaFact]
    public async Task CancelledInSettingsMeanwhileTheOfferCloses()
    {
        var status = Gpus.Status(GpuStateDto.Downloading, held: 1, download: Gpus.Download);
        var api = Gpus.Api(status);
        api.Gpu(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(status));
        var offer = Offer(api, GpuOfferStart.Watch);
        await Gpus.Pump(() => offer.Progress is not null);
        status = Gpus.Status(GpuStateDto.Available);
        await Gpus.Pump(() => offer.IsClosed);
    }

    [AvaloniaFact]
    public async Task EnterPressesTheStepsPrimaryButton()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.Available, held: 1));
        var offer = Offer(api, GpuOfferStart.Offer);
        offer.Confirm();
        Assert.Equal(GpuOfferView.Files, offer.View);
        await Gpus.Pump(() => offer.DownloadCommand.CanExecute(null));
        offer.Confirm();
        await Gpus.Pump(() => offer.View == GpuOfferView.Downloading);
        await api.Received(1).StartGpuDownload(Arg.Any<CancellationToken>());
        // Downloading: only Cancel answers.
        offer.Confirm();
        await api.DidNotReceive().CancelGpuDownload(Arg.Any<CancellationToken>());
    }

    // MARK: In the app

    [AvaloniaFact]
    public async Task EscAndTheScrimNeverAnswerTheOffer()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.Available, held: 1));
        var ui = await ViewShell.Create(api, name: "gpu");
        ui.Shell.GpuOfferTimings = Gpus.Fast;
        await ui.Shell.CheckHeldScans();
        var offer = Assert.IsType<GpuOfferDialog>(ui.Shell.Modal);
        ui.Shell.CloseModalCommand.Execute(null);
        offer.YesCommand.Execute(null);
        ui.Shell.CloseModalCommand.Execute(null);
        Assert.Same(offer, ui.Shell.Modal);
        await api.DidNotReceive().DeclineGpuOffer(Arg.Any<CancellationToken>());
    }

    [AvaloniaFact]
    public async Task HeldScansOpenTheOfferAtTheServersStep()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.Downloading, held: 2, download: Gpus.Download));
        var ui = await ViewShell.Create(api, name: "gpu");
        ui.Shell.GpuOfferTimings = Gpus.Fast;
        await ui.Shell.CheckHeldScans();
        var offer = Assert.IsType<GpuOfferDialog>(ui.Shell.Modal);
        await Gpus.Pump(() => offer.Progress is not null);
        Assert.Equal(GpuOfferView.Downloading, offer.View);
    }

    [AvaloniaFact]
    public async Task ClosedByHandTheHeldOfferStaysClosed()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.Available, held: 1));
        var ui = await ViewShell.Create(api, name: "gpu");
        await ui.Shell.CheckHeldScans();
        var offer = Assert.IsType<GpuOfferDialog>(ui.Shell.Modal);
        await offer.NoCommand.ExecuteAsync(null);
        Assert.Null(ui.Shell.Modal);
        await ui.Shell.CheckHeldScans();
        Assert.Null(ui.Shell.Modal);
    }

    [AvaloniaFact]
    public async Task NoHeldScansNoOffer()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.Available, held: 0));
        var ui = await ViewShell.Create(api, name: "gpu");
        await ui.Shell.CheckHeldScans();
        Assert.Null(ui.Shell.Modal);
    }

    [AvaloniaFact]
    public async Task TheHeldOfferWaitsForAnotherDialog()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.Available, held: 1));
        var ui = await ViewShell.Create(api, name: "gpu");
        var other = new ConfirmDialog("Delete Mix?", "Deletes Mix on every device. The tracks stay in your library.", "Delete playlist", () => Task.CompletedTask);
        ui.Shell.Modal = other;
        await ui.Shell.CheckHeldScans();
        Assert.Same(other, ui.Shell.Modal);
        ui.Shell.CloseModalCommand.Execute(null);
        Assert.IsType<GpuOfferDialog>(ui.Shell.Modal);
    }

    [AvaloniaFact]
    public async Task AddingAFolderWithAnOfferAsks()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.Available, held: 1));
        GpuOfferDto? asks = null;
        api.AddMusicFolders(Arg.Any<AddMusicFoldersRequest>(), Arg.Any<CancellationToken>()).Returns(ci => Task.FromResult(new MusicFoldersAddedDto
        {
            Folders = ci.Arg<AddMusicFoldersRequest>().Folders.Select(f => new MusicFolderDto
            {
                Id = Guid.NewGuid(), Path = f.Path, TrackCount = 0, LastScan = DateTimeOffset.UnixEpoch,
            }).ToList(),
            GpuOffer = asks,
        }));
        var ui = await ViewShell.Create(api, name: "gpu");
        var page = new MusicFoldersPageViewModel(ui.Shell);
        ui.Shell.Navigate(page);
        await Gpus.Pump(() => !page.IsLoading);

        async Task Add(string path)
        {
            ui.Shell.OpenAddMusic();
            var wizard = Assert.IsType<AddMusicWizard>(ui.Shell.Modal);
            wizard.Path = path;
            wizard.Enter();
            await wizard.DoneCommand.ExecuteAsync(null);
        }

        await Add("/other");
        Assert.Null(ui.Shell.Modal);

        asks = new GpuOfferDto { DownloadBytes = 1_800_000_000 };
        await Add("/music");
        var offer = Assert.IsType<GpuOfferDialog>(ui.Shell.Modal);
        Assert.Contains("This needs 1.8 GB of space.", offer.Body);
        api.ClearReceivedCalls();
        await offer.NoCommand.ExecuteAsync(null);
        Assert.Null(ui.Shell.Modal);
        // The scan starts once the offer closes: the list loads again.
        await Gpus.Pump(() => api.ReceivedCalls().Any(c => c.GetMethodInfo().Name == nameof(ICoralApi.MusicFolders)));
    }

    [AvaloniaFact]
    public async Task WhileTheServerRestartsTheAppStaysOnlineAndKeepsTheDialog()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.RestartNeeded, held: 1));
        var ui = await ViewShell.Create(api, name: "gpu");
        var shell = ui.Shell;
        shell.GpuOfferTimings = Gpus.Fast with { RestartWait = TimeSpan.FromSeconds(10) };
        await shell.CheckHeldScans();
        var offer = Assert.IsType<GpuOfferDialog>(shell.Modal);
        await Gpus.Pump(() => offer.View == GpuOfferView.Restart);

        var back = false;
        api.ProbeGpu(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(back ? Gpus.Status(GpuStateDto.InUse) : null));
        await offer.RestartCommand.ExecuteAsync(null);
        Assert.True(shell.ServerRestarting);

        // The server is gone: other calls fail, and a cached answer would say offline.
        api.Me(Arg.Any<CancellationToken>()).ThrowsAsync(Gpus.Unreachable());
        await shell.Guarded(() => throw Gpus.Unreachable());
        shell.GoOffline();
        await Task.Delay(200);
        Dispatcher.UIThread.RunJobs();
        Assert.False(shell.Offline);
        Assert.False(shell.ShowOfflineCard);
        Assert.False(shell.ShowOfflinePill);
        Assert.Same(offer, shell.Modal);
        Assert.True(offer.IsRestarting);

        back = true;
        await Gpus.Pump(() => shell.Modal is null);
        Assert.False(shell.ServerRestarting);
        Assert.False(shell.Offline);
    }

    [AvaloniaFact]
    public async Task AfterARestartWithNoAnswerTheAppCanGoOffline()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.RestartNeeded, held: 1));
        var ui = await ViewShell.Create(api, name: "gpu");
        var shell = ui.Shell;
        shell.GpuOfferTimings = Gpus.Fast;
        await shell.CheckHeldScans();
        var offer = Assert.IsType<GpuOfferDialog>(shell.Modal);
        await Gpus.Pump(() => offer.View == GpuOfferView.Restart);
        api.ProbeGpu(Arg.Any<CancellationToken>()).Returns(Task.FromResult<GpuStatusDto?>(null));
        await offer.RestartCommand.ExecuteAsync(null);
        await Gpus.Pump(() => offer.View == GpuOfferView.Gone);
        Assert.False(shell.ServerRestarting);
        Assert.Same(offer, shell.Modal);
        shell.GoOffline();
        Assert.True(shell.Offline);
        offer.OkCommand.Execute(null);
        Assert.Null(shell.Modal);
    }

    [AvaloniaFact]
    public async Task ARestartThatFailsToSendEndsTheHold()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.RestartNeeded, held: 1));
        api.RestartServer(Arg.Any<CancellationToken>()).ThrowsAsync(new CoralApiException(new ApiError { Error = "nope" }, HttpStatusCode.InternalServerError));
        var ui = await ViewShell.Create(api, name: "gpu");
        await ui.Shell.CheckHeldScans();
        var offer = Assert.IsType<GpuOfferDialog>(ui.Shell.Modal);
        await Gpus.Pump(() => offer.View == GpuOfferView.Restart);
        await offer.RestartCommand.ExecuteAsync(null);
        // The probe still says RestartNeeded: the Restart step stays, ready to try again.
        Assert.Equal(GpuOfferView.Restart, offer.View);
        Assert.False(offer.IsRestarting);
        Assert.False(ui.Shell.ServerRestarting);
    }

    [AvaloniaFact]
    public async Task SignOutEndsTheOffer()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.Downloading, held: 1));
        var ui = await ViewShell.Create(api, name: "gpu");
        ui.Shell.GpuOfferTimings = Gpus.Fast;
        await ui.Shell.CheckHeldScans();
        var offer = Assert.IsType<GpuOfferDialog>(ui.Shell.Modal);
        ui.Shell.SignOut();
        Assert.Null(ui.Shell.Modal);
        api.ClearReceivedCalls();
        await Task.Delay(100);
        Dispatcher.UIThread.RunJobs();
        await api.DidNotReceive().Gpu(Arg.Any<CancellationToken>());
        Assert.True(offer.IsClosed);
    }
}
