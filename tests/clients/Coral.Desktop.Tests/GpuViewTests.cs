using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Coral.Desktop.Tests;

/// <summary>
/// The GPU group and the GPU offer drawn by the real views, in light and dark. With CORAL_VIEW_OUT set, each state
/// and step is saved as a PNG (gpu-*-light.png, gpu-*-dark.png).
/// </summary>
[Collection(nameof(Snapshots))]
public class GpuViewTests
{
    private static readonly string? Dir = Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");

    /// <summary>A state of the group, its file name and the line it shows.</summary>
    private sealed record GroupState(string Name, GpuStatusDto Status, string Line);

    /// <summary>A theme and the file name suffix.</summary>
    private sealed record Theme(ThemeVariant Variant, string Name);

    /// <summary>Both only for pictures: drawing takes long.</summary>
    private static readonly Theme[] Themes = string.IsNullOrEmpty(Dir) ? [new(ThemeVariant.Dark, "dark")] : [new(ThemeVariant.Light, "light"), new(ThemeVariant.Dark, "dark")];

    private static readonly GroupState[] States =
    [
        new("available", Gpus.Status(GpuStateDto.Available), "Download 2 GB of files to use it."),
        new("downloading", Gpus.Status(GpuStateDto.Downloading, download: Gpus.Download), "41% · 352 MB of 839 MB · File 3 of 5"),
        new("restart-needed", Gpus.Status(GpuStateDto.RestartNeeded), "Restart Coral to use it."),
        new("in-use", Gpus.Status(GpuStateDto.InUse), "Analysis runs on this GPU."),
        new("not-used", Gpus.Status(GpuStateDto.NotUsed), "Coral can’t use this GPU. Analysis runs on the CPU."),
        new("failed-download", Gpus.Status(GpuStateDto.Failed, reason: GpuFailureDto.Download), "The download stopped. Try again."),
        new("failed-checksum", Gpus.Status(GpuStateDto.Failed, reason: GpuFailureDto.Checksum), "The files were damaged. Try again."),
        new("failed-space", Gpus.Status(GpuStateDto.Failed, reason: GpuFailureDto.Space), "The server is out of space."),
        new("driver-too-old", Gpus.Status(GpuStateDto.DriverTooOld), "Update the NVIDIA driver to version 580 or newer."),
        new("remove-restart", Gpus.Status(GpuStateDto.RemoveRestart), "Restart Coral to remove the files."),
        new("built-in-in-use", Gpus.BuiltIn(GpuStateDto.InUse), "Analysis runs on this GPU."),
        new("built-in-not-used", Gpus.BuiltIn(GpuStateDto.NotUsed), "Coral can’t use this GPU. Analysis runs on the CPU."),
    ];

    [AvaloniaFact]
    public async Task TheGroupDrawsEachState()
    {
        var status = States[0].Status;
        var api = Gpus.Api(status);
        api.Gpu(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(status));
        var ui = await ViewShell.Create(api, name: "gpu-view");
        var window = ui.Window();
        try
        {
            foreach (var (theme, t) in Themes)
            {
                Application.Current!.RequestedThemeVariant = theme;
                foreach (var (name, s, line) in States)
                {
                    status = s;
                    var page = new SoundAnalysisPageViewModel(ui.Shell);
                    ui.Shell.Navigate(page);
                    await Gpus.Pump(() => !page.IsLoading && page.Gpu.Status == s && Visible(window).Contains(line));
                    var texts = Visible(window);
                    Assert.Contains("GPU", texts);
                    Assert.Contains(s.Gpu!, texts);
                    Assert.Equal(GpuText.HasFooter(s.State), texts.Contains(GpuText.Footer));
                    var pills = window.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Classes.Contains("smallPill"))
                        .Select(b => b.Content as string).ToList();
                    Assert.Equal(!s.BuiltIn && GpuText.Pill(s.State) is { } p ? [p] : [], pills);
                    if (s.State == GpuStateDto.Downloading) Assert.Contains("Downloading: cuBLAS", texts);
                    await Crop(window, $"gpu-{name}-{t}.png", new Rect(240, 0, 1000, 900));
                }
            }

            // No usable GPU: no group.
            status = Gpus.Status(GpuStateDto.None);
            var none = new SoundAnalysisPageViewModel(ui.Shell);
            ui.Shell.Navigate(none);
            await Gpus.Pump(() => !none.IsLoading && none.Gpu.Status is not null);
            Assert.DoesNotContain("GPU", Visible(window));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task TheOfferDrawsEachStep()
    {
        var status = Gpus.Status(GpuStateDto.Available, held: 1);
        GpuStatusDto? probe = status;
        var api = Gpus.Api(status);
        api.Gpu(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(status));
        api.ProbeGpu(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(probe));
        var ui = await ViewShell.Create(api, name: "gpu-view");
        var shell = ui.Shell;
        var window = ui.Window();
        try
        {
            foreach (var (theme, t) in Themes)
            {
                Application.Current!.RequestedThemeVariant = theme;
                shell.GpuOfferTimings = null;
                api.ClearReceivedCalls();
                status = Gpus.Status(GpuStateDto.Available, held: 1);
                probe = status;

                // Use your GPU?
                shell.OpenGpuOffer(2_000_000_000, GpuOfferStart.Offer);
                var offer = Assert.IsType<GpuOfferDialog>(shell.Modal);
                await Gpus.Pump(() => Visible(window).Contains("Use your GPU?"));
                Assert.Contains("Coral can scan your library faster with your GPU. This needs 2 GB of space. Coral must restart once.", Visible(window));
                await Shot(window, $"gpu-offer-{t}.png");

                // Esc and a click on the scrim leave it open, here and on every step below.
                await EscAndScrim(window, shell, api, GpuOfferView.Offer);

                // Files to download.
                Click(window, "Yes");
                await Gpus.Pump(() => Visible(window).Contains("Files to download") && Visible(window).Contains("cuDNN"));
                Assert.Contains("Coral downloads these files from their owners.", Visible(window));
                Assert.Contains("NVIDIA · developer.download.nvidia.com", Visible(window));
                await EscAndScrim(window, shell, api, GpuOfferView.Files);
                await Shot(window, $"gpu-offer-files-{t}.png");

                // The download.
                status = Gpus.Status(GpuStateDto.Downloading, held: 1, download: Gpus.Download);
                Click(window, "Download");
                await Gpus.Pump(() => Visible(window).Contains("Downloading: cuBLAS"));
                Assert.Contains("41% · 352 MB of 839 MB", Visible(window));
                Assert.Contains("File 3 of 5", Visible(window));
                Assert.Equal(["Cancel"], VisibleButtons(window));
                await EscAndScrim(window, shell, api, GpuOfferView.Downloading);
                await api.DidNotReceive().CancelGpuDownload(Arg.Any<CancellationToken>());
                await Shot(window, $"gpu-offer-downloading-{t}.png");

                // Restart Coral.
                status = Gpus.Status(GpuStateDto.RestartNeeded, held: 1);
                probe = status;
                await Gpus.Pump(() => Visible(window).Contains("The download is done. Restart Coral to start the scan."), TimeSpan.FromSeconds(5));
                await EscAndScrim(window, shell, api, GpuOfferView.Restart);
                await api.DidNotReceive().RestartServer(Arg.Any<CancellationToken>());
                await Shot(window, $"gpu-offer-restart-{t}.png");

                // Restarting: the server is away; the app stays online and keeps the dialog.
                probe = null;
                Click(window, "Restart");
                await Gpus.Pump(() => Visible(window).Contains("Coral is restarting. The scan starts after that."));
                shell.GoOffline();
                Assert.False(shell.Offline);
                await EscAndScrim(window, shell, api, GpuOfferView.Restart);
                Assert.True(offer.IsRestarting);
                await Shot(window, $"gpu-offer-restarting-{t}.png");
                offer.Stop();
                shell.Modal = null;

                // The server didn't come back.
                shell.GpuOfferTimings = Gpus.Fast;
                shell.OpenGpuOffer(2_000_000_000, GpuOfferStart.Watch);
                await Gpus.Pump(() => Visible(window).Contains("The download is done. Restart Coral to start the scan."));
                Click(window, "Restart");
                await Gpus.Pump(() => Visible(window).Contains("Start Coral again to finish."));
                await EscAndScrim(window, shell, api, GpuOfferView.Gone);
                await Shot(window, $"gpu-offer-gone-{t}.png");
                Click(window, "OK");
                await Gpus.Pump(() => shell.Modal is null);

                // Download failed.
                status = Gpus.Status(GpuStateDto.Available, held: 1);
                probe = status;
                api.StartGpuDownload(Arg.Any<CancellationToken>()).ThrowsAsync(new CoralApiException(new ApiError { Error = "nope" }, System.Net.HttpStatusCode.InternalServerError));
                shell.OpenGpuOffer(2_000_000_000, GpuOfferStart.Offer);
                await Gpus.Pump(() => Visible(window).Contains("Use your GPU?"));
                Click(window, "Yes");
                await Gpus.Pump(() => Visible(window).Contains("cuDNN"));
                Click(window, "Download");
                await Gpus.Pump(() => Visible(window).Contains("Download failed"));
                Assert.Contains("Coral scans your library on the CPU.", Visible(window));
                api.ClearReceivedCalls();
                await EscAndScrim(window, shell, api, GpuOfferView.Failed);
                await Shot(window, $"gpu-offer-failed-{t}.png");
                Click(window, "OK");
                await Gpus.Pump(() => shell.Modal is null);
                api.StartGpuDownload(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task SettingsFilesToDownloadClosesWithEsc()
    {
        var api = Gpus.Api(Gpus.Status(GpuStateDto.Available));
        var ui = await ViewShell.Create(api, name: "gpu-view");
        var window = ui.Window();
        try
        {
            Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
            var page = new SoundAnalysisPageViewModel(ui.Shell);
            ui.Shell.Navigate(page);
            await Gpus.Pump(() => Visible(window).Contains("Download 2 GB of files to use it."));
            Click(window, "Download");
            await Gpus.Pump(() => ui.Shell.Modal is GpuFilesDialog && Visible(window).Contains("cuDNN"));
            await Shot(window, "gpu-files-dark.png");
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            await Gpus.Pump(() => ui.Shell.Modal is null);
            await api.DidNotReceive().StartGpuDownload(Arg.Any<CancellationToken>());
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// Presses Esc and clicks the scrim (bottom left, outside every dialog) through the real ModalLayer: the same offer
    /// stays at the same step, and nothing was declined.
    /// </summary>
    private static async Task EscAndScrim(Window window, ShellViewModel shell, ICoralApi api, GpuOfferView step)
    {
        var offer = Assert.IsType<GpuOfferDialog>(shell.Modal);
        Assert.Equal(step, offer.View);
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await Gpus.Pump(() => true);
        Assert.Same(offer, shell.Modal);
        var scrim = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "Scrim");
        Assert.True(scrim.IsEffectivelyVisible);
        Assert.Same(scrim, window.InputHitTest(new Point(20, 880)));
        window.MouseDown(new Point(20, 880), MouseButton.Left);
        window.MouseUp(new Point(20, 880), MouseButton.Left);
        await Gpus.Pump(() => true);
        Assert.Same(offer, shell.Modal);
        Assert.False(offer.IsClosed);
        Assert.Equal(step, offer.View);
        await api.DidNotReceive().DeclineGpuOffer(Arg.Any<CancellationToken>());
    }

    private static List<string> Visible(Window window) =>
        window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Text is { Length: > 0 }).Select(t => t.Text!).ToList();

    private static List<string?> VisibleButtons(Window window) =>
        window.GetVisualDescendants().OfType<ModalLayer>().Single().GetVisualDescendants().OfType<Button>()
            .Where(b => b.IsEffectivelyVisible).Select(b => b.Content as string).ToList();

    /// <summary>Clicks the visible button with this label, as the mouse would.</summary>
    private static void Click(Window window, string label)
    {
        var button = window.GetVisualDescendants().OfType<Button>().Last(b => b.IsEffectivelyVisible && (b.Content as string == label
            || b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == label)));
        var at = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
    }

    /// <summary>The dialog with 40px around it.</summary>
    private static async Task Shot(Window window, string name)
    {
        await Gpus.Pump(() => true);
        var dialog = window.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("dialog") && b.IsEffectivelyVisible);
        if (dialog?.TranslatePoint(default, window) is not { } p) return;
        await Crop(window, name, new Rect(p.X - 40, p.Y - 40, dialog.Bounds.Width + 80, dialog.Bounds.Height + 80));
    }

    private static async Task Crop(TopLevel window, string name, Rect area)
    {
        if (Dir is not { Length: > 0 }) return;
        await Task.Delay(300);
        await Gpus.Pump(() => true);
        using var frame = window.CaptureRenderedFrame();
        if (frame is null) return;
        Directory.CreateDirectory(Dir);
        using var src = frame.Lock();
        var x = Math.Clamp((int)area.X, 0, src.Size.Width - 1);
        var y = Math.Clamp((int)area.Y, 0, src.Size.Height - 1);
        var w = Math.Clamp((int)area.Width, 1, src.Size.Width - x);
        var h = Math.Clamp((int)area.Height, 1, src.Size.Height - y);
        using var cut = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), src.Format, AlphaFormat.Premul);
        using (var dst = cut.Lock())
        {
            var row = new byte[w * 4];
            for (var r = 0; r < h; r++)
            {
                Marshal.Copy(src.Address + (y + r) * src.RowBytes + x * 4, row, 0, row.Length);
                Marshal.Copy(row, 0, dst.Address + r * dst.RowBytes, row.Length);
            }
        }
        cut.Save(Path.Combine(Dir, name));
    }
}
