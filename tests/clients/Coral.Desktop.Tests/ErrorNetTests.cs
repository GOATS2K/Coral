using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Logging;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

/// <summary>An error on the window's thread: in the log once with its stack, one toast, and the app goes on.</summary>
[Collection(nameof(Snapshots))]
public class ErrorNetTests
{
    /// <summary>A window with a button, its toasts and what was logged.</summary>
    private sealed class Screen : IDisposable
    {
        private readonly TextWriter _before = Console.Error;
        private readonly StringWriter _log = new();
        public ViewShell Ui { get; }
        public Views.MainWindow Window { get; }
        public List<string> Toasts { get; } = [];
        public Button Button { get; } = new() { Content = "Test", Width = 200, Height = 100, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center };
        public int Clicks { get; private set; }

        private Screen(ViewShell ui)
        {
            Ui = ui;
            Window = ui.Window();
            Panel().Children.Add(Button);
            Button.Click += (_, _) => Clicks++;
            Window.UpdateLayout();
            ErrorNet.Reset();
            ErrorNet.WindowOpened();
            ErrorNet.Repair = () => Views.WindowRepair.Start(() => [Window]);
            ErrorNet.Show = () => ui.Shell.ShowToast(Problems.ErrorToast(() => { }));
            ui.Shell.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ShellViewModel.Toast) && ui.Shell.Toast is { } toast) Toasts.Add(toast.Text);
            };
            Console.SetError(TextWriter.Synchronized(_log));
        }

        public static async Task<Screen> Open() => new(await ViewShell.Create(name: "error-net"));

        public string Log => _log.ToString();
        public int Logged(string text) => Log.Split(text).Length - 1;
        public Panel Panel() => (Panel)Window.FindControl<Border>("ToastPill")!.GetVisualParent()!;

        public void Click()
        {
            var at = Button.TranslatePoint(new Point(20, 20), Window)!.Value;
            Window.MouseDown(at, MouseButton.Left);
            Window.MouseUp(at, MouseButton.Left);
        }

        public async Task Pump(int ms = 200)
        {
            for (var end = DateTime.UtcNow.AddMilliseconds(ms); DateTime.UtcNow < end; await Task.Delay(10))
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
        }

        public void Dispose()
        {
            Console.SetError(_before);
            Window.Close();
            ErrorNet.Reset();
            ErrorNet.WindowOpened();
        }
    }

    /// <summary>A control that fails the first <paramref name="times"/> it is measured, drawn, or drawn on the drawing thread.</summary>
    private sealed class Bad(string where, int times = 1) : Control
    {
        protected override Size MeasureOverride(Size availableSize) =>
            where == "layout" && times-- > 0 ? throw new ExpectedError("test: layout") : new Size(50, 50);

        public override void Render(DrawingContext context)
        {
            if (where == "render" && times-- > 0) throw new ExpectedError("test: render");
            if (where == "drawing thread") context.Custom(new BadDraw());
        }

        private sealed class BadDraw : ICustomDrawOperation
        {
            public Rect Bounds => new(0, 0, 50, 50);
            public void Dispose() { }
            public bool Equals(ICustomDrawOperation? other) => false;
            public bool HitTest(Point p) => false;
            public void Render(ImmediateDrawingContext context) => throw new ExpectedError("test: drawing thread");
        }
    }

    private static async void FailLater()
    {
        await Task.Delay(10);
        throw new ExpectedError("test: async void");
    }

    [AvaloniaTheory]
    [InlineData("click")]
    [InlineData("posted")]
    [InlineData("async void")]
    [InlineData("render")]
    [InlineData("layout")]
    public async Task The_app_goes_on(string where)
    {
        using var screen = await Screen.Open();
        void Fail(object? sender, RoutedEventArgs e) => throw new ExpectedError("test: click");
        switch (where)
        {
            case "click":
                screen.Button.Click += Fail;
                screen.Click();
                screen.Button.Click -= Fail;
                break;
            case "posted": Dispatcher.UIThread.Post(() => throw new ExpectedError("test: posted")); break;
            case "async void": Dispatcher.UIThread.Post(FailLater); break;
            default: screen.Panel().Children.Add(new Bad(where)); break;
        }
        await screen.Pump();

        Assert.Equal(1, screen.Logged($"{nameof(ExpectedError)}: test: {where}"));
        Assert.Contains($"   at {typeof(ErrorNetTests).FullName}", screen.Log);
        Assert.Equal(["Something went wrong."], screen.Toasts);

        var before = screen.Clicks;
        screen.Click();
        Assert.Equal(before + 1, screen.Clicks);
    }

    /// <summary>
    /// An error while the window is laid out or drawn: without WindowRepair the app runs on, with a window that never
    /// changes again.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("layout", 1)]
    [InlineData("render", 1)]
    [InlineData("render", 3)]
    public async Task The_window_still_changes_after_an_error(string where, int times)
    {
        using var screen = await Screen.Open();
        screen.Panel().Children.Add(new Bad(where, times));
        await screen.Pump(times == 1 ? 200 : 1000);
        var before = Pixel(screen);
        screen.Panel().Children.Add(new Border { Background = Brushes.Lime });
        await screen.Pump();
        Assert.NotEqual(before, Pixel(screen));
        Assert.Equal(Colors.Lime, Pixel(screen));
    }

    /// <summary>The colour in the middle of the window, as drawn.</summary>
    private static Color Pixel(Screen screen)
    {
        using var frame = screen.Window.GetLastRenderedFrame()!;
        using var bits = frame.Lock();
        var at = bits.RowBytes * (bits.Size.Height / 2) + bits.Size.Width / 2 * 4;
        var bytes = new byte[4];
        System.Runtime.InteropServices.Marshal.Copy(bits.Address + at, bytes, 0, 4);
        return bits.Format == Avalonia.Platform.PixelFormat.Bgra8888
            ? Color.FromArgb(bytes[3], bytes[2], bytes[1], bytes[0])
            : Color.FromArgb(bytes[3], bytes[0], bytes[1], bytes[2]);
    }

    [AvaloniaFact]
    public async Task The_same_error_again_and_again_says_so_once()
    {
        using var screen = await Screen.Open();
        for (var i = 0; i < 1000; i++) Dispatcher.UIThread.Post(() => throw new ExpectedError("test: again"));
        await screen.Pump();
        Assert.Equal(["Something went wrong."], screen.Toasts);
        Assert.Equal(1, screen.Logged("   at " + typeof(ErrorNetTests).FullName));
        foreach (var times in new[] { 10, 100, 1000 }) Assert.Equal(1, screen.Logged($"({times} times)"));
        Assert.Equal(4, screen.Logged("test: again"));
    }

    [AvaloniaFact]
    public async Task Another_error_gets_its_own_toast_and_stack()
    {
        using var screen = await Screen.Open();
        Dispatcher.UIThread.Post(() => throw new ExpectedError("test: one"));
        Dispatcher.UIThread.Post(() => throw new ExpectedError("test: two"));
        await screen.Pump();
        Assert.Equal(2, screen.Toasts.Count);
        Assert.Contains("test: one", screen.Log);
        Assert.Contains("test: two", screen.Log);
    }

    /// <summary>One failed task awaited in two places. Avalonia offers an exception to a handler only once.</summary>
    [AvaloniaFact]
    public async Task The_same_exception_object_twice_is_caught_twice()
    {
        using var screen = await Screen.Open();
        var caught = 0;
        var before = ErrorNet.Caught;
        ErrorNet.Caught = _ => caught++;
        try
        {
            var error = new ExpectedError("test: one object");
            Dispatcher.UIThread.Post(() => throw error);
            Dispatcher.UIThread.Post(() => throw error);
            await screen.Pump();
        }
        finally
        {
            ErrorNet.Caught = before;
        }
        Assert.Equal(2, caught);
    }

    [AvaloniaFact]
    public async Task An_error_in_the_toast_is_only_logged()
    {
        using var screen = await Screen.Open();
        ErrorNet.Show = () => throw new ExpectedError("test: the toast");
        Dispatcher.UIThread.Post(() => throw new ExpectedError("test: first"));
        await screen.Pump();
        Assert.Equal(1, screen.Logged("test: the toast"));
        Assert.Empty(screen.Toasts);
    }

    [AvaloniaFact]
    public async Task An_error_on_the_drawing_thread_is_in_the_log()
    {
        using var screen = await Screen.Open();
        var before = Logger.Sink;
        Logger.Sink = new ErrorNet.AvaloniaLog(before);
        try
        {
            screen.Panel().Children.Add(new Bad("drawing thread"));
            await screen.Pump();
        }
        finally
        {
            Logger.Sink = before;
        }
        Assert.Contains("ExpectedError: test: drawing thread", screen.Log);
        Assert.Empty(screen.Toasts);
    }

    [AvaloniaFact]
    public async Task A_caught_error_is_not_logged_again_as_an_unobserved_task()
    {
        using var screen = await Screen.Open();
        var caught = new ExpectedError("test: caught");
        Dispatcher.UIThread.Post(() => throw caught);
        await screen.Pump();
        ErrorNet.Unobserved(new AggregateException(caught));
        Assert.Equal(1, screen.Logged("test: caught"));
        ErrorNet.Unobserved(new AggregateException(new ExpectedError("test: nobody looked")));
        Assert.Contains("unobserved task", screen.Log);
        Assert.Single(screen.Toasts);
    }

    private static async Task FailOne() { await Task.Yield(); throw new ExpectedError("test: task one"); }
    private static async Task FailTwo() { await Task.Yield(); throw new ExpectedError("test: task two"); }

    /// <summary>As .NET reports them: the AggregateException of a task was never thrown, so it has no stack itself.</summary>
    [AvaloniaFact]
    public async Task Two_different_unobserved_errors_are_both_in_the_log_with_their_stack()
    {
        using var screen = await Screen.Open();
        async Task<AggregateException> ErrorOf(Task task)
        {
            while (!task.IsCompleted) await screen.Pump(10);
            Assert.Null(task.Exception!.StackTrace);
            return task.Exception;
        }
        foreach (var fail in new[] { FailOne, FailTwo, FailOne }) ErrorNet.Unobserved(await ErrorOf(fail()));

        foreach (var name in new[] { "one", "two" }) Assert.Contains($"{nameof(ExpectedError)}: test: task {name}", screen.Log);
        foreach (var name in new[] { nameof(FailOne), nameof(FailTwo) }) Assert.Contains($".{name}()", screen.Log);
        Assert.Equal(2, screen.Logged("[Coral] unobserved task"));
        Assert.Empty(screen.Toasts);
    }

    [AvaloniaFact]
    public async Task A_failing_engine_event_doesnt_stop_the_player()
    {
        using var screen = await Screen.Open();
        var engine = new FakeEngine();
        var player = new Player(engine, () => null) { Autoplay = false };
        var seen = 0;
        player.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Player.Paused) && seen++ == 0) throw new ExpectedError("test: engine event");
        };
        player.Play([new QueueItem(Make.Track("One"), null), new QueueItem(Make.Track("Two"), null)]);
        var run = player.Run();
        engine.Raise(new EngineEvent.Paused(false));
        engine.Raise(new EngineEvent.Duration(321));
        await screen.Pump();
        Assert.False(run.IsCompleted);
        Assert.Equal(1, screen.Logged("test: engine event"));
        Assert.Equal(321, player.Duration);
    }
}
