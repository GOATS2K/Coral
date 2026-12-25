using System.Collections;
using System.Reflection;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

/// <summary>
/// Runs every command and menu item of every page, of the shell and of the dialogs they open, while the API fails. None may
/// reach the window's thread (that ends the app), and no failed task may go unobserved. It finds pages and commands by
/// itself: a new one is covered with nothing added here.
/// </summary>
[Collection(nameof(Snapshots))]
public class EveryCommandTests
{
    /// <summary>Commands this test leaves out, and why.</summary>
    private static readonly Dictionary<string, string> LeftOut = new()
    {
        ["ShowLogCommand"] = "opens the system's file manager",
        ["SoundAnalysisPageViewModel.MoreCommand"] = "the made-up server is at its most; Less runs the same code",
    };

    private static readonly IReadOnlyList<Type> Pages = typeof(PageViewModel).Assembly.GetTypes()
        .Where(t => t.IsSubclassOf(typeof(PageViewModel)) && !t.IsAbstract).ToList();

    [AvaloniaTheory]
    [InlineData(Fault.Unreachable)]
    [InlineData(Fault.NotFound)]
    [InlineData(Fault.BrokenJson)]
    [InlineData(Fault.Unexpected)]
    [InlineData(Fault.NoSession)]
    public async Task No_command_ends_the_app(Fault fault)
    {
        using var seen = new Escaped();
        foreach (var page in Pages.Append(null))
        {
            var name = page?.Name ?? "Shell";
            // The page opens while the API fails.
            seen.At = $"{name} opens";
            if (page is not null) await World.Open(page, fault);
            // The page has loaded, then the API fails. Without this the lists are empty and Play has nothing to do.
            foreach (var act in (await World.Open(page)).Acts().Select(a => a.Name).Distinct())
            {
                var world = await World.Open(page);
                seen.At = act;
                await seen.Run(world, world.Acts().First(a => a.Name == act), fault);
            }
            seen.Collect();
        }
        seen.Check();
    }

    [AvaloniaFact]
    public async Task No_command_of_a_dialog_ends_the_app()
    {
        using var seen = new Escaped();
        var dialogs = new HashSet<Type>();
        foreach (var page in Pages.Append(null))
        {
            foreach (var act in (await World.Open(page)).Acts().Select(a => a.Name).Distinct())
            {
                var world = await World.Open(page);
                seen.At = act;
                await seen.Run(world, world.Acts().First(a => a.Name == act), fault: null);
                if (world.Shell.Modal is not { } dialog || !dialogs.Add(dialog.GetType())) continue;
                foreach (var command in Acts(dialog, dialog.GetType().Name).Select(a => a.Name).Distinct())
                    foreach (var fault in Enum.GetValues<Fault>())
                    {
                        // A new dialog each time: a command can move it to another step.
                        world = await World.Open(page);
                        world.Acts().First(a => a.Name == act).Run();
                        await Pump();
                        dialog = world.Shell.Modal!;
                        seen.At = $"{command}, opened by {act}, {fault}";
                        await seen.Run(world, Acts(dialog, dialog.GetType().Name).FirstOrDefault(a => a.Name == command), fault);
                    }
            }
            seen.Collect();
        }
        seen.Check();
        Assert.True(dialogs.Count >= 8, $"Only these dialogs opened: {string.Join(", ", dialogs.Select(d => d.Name))}");
    }

    /// <summary>Something a user can click.</summary>
    private sealed record Act(string Name, object Owner, Func<bool> Can, Action Run);

    /// <summary>A signed-in shell with a page open and music playing.</summary>
    private sealed record World(ViewShell Ui, FailingApi Api, object Root)
    {
        public ShellViewModel Shell => Ui.Shell;

        public static async Task<World> Open(Type? page, Fault? fault = null)
        {
            var api = FailingApi.Create(out var control);
            var ui = await ViewShell.Create(api);
            ui.Shell.ApiHandler = control.Http;
            ui.Shell.IsAdmin = true;
            ui.Shell.Play((List<SimpleTrackDto>)FailingApi.Any(typeof(List<SimpleTrackDto>))!, 0, null);
            var world = new World(ui, control, ui.Shell);
            if (page is not null)
            {
                var make = page.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).MaxBy(c => c.GetParameters().Length)!;
                world = world with { Root = make.Invoke(make.GetParameters().Select(p => p.ParameterType == typeof(ShellViewModel) ? ui.Shell : FailingApi.Any(p.ParameterType)).ToArray()) };
            }
            if (fault is { } f) world.Break(f);
            if (page is not null) ui.Shell.Navigate((PageViewModel)world.Root);
            await Pump();
            return world;
        }

        public void Break(Fault fault)
        {
            Api.Fault = fault;
            if (fault == Fault.NoSession) Shell.Api = null;
        }

        public IReadOnlyList<Act> Acts() => EveryCommandTests.Acts(Root, Root is ShellViewModel ? "Shell" : Root.GetType().Name);
    }

    private static async Task Pump()
    {
        for (var i = 0; i < 2; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(1);
        }
    }

    /// <summary>
    /// The commands and menu items on <paramref name="root"/> and on what it holds: rows, cards, the first of each list. A page's
    /// walk leaves the shell out, which has its own.
    /// </summary>
    private static IReadOnlyList<Act> Acts(object root, string name)
    {
        List<Act> acts = [];
        List<object> found = [];
        Walk(root, name, 0);
        return acts;

        void Walk(object o, string path, int depth)
        {
            if (depth > 5 || found.Contains(o, ReferenceEqualityComparer.Instance)) return;
            found.Add(o);
            foreach (var p in o.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetIndexParameters().Length == 0))
            {
                if (p.PropertyType == typeof(ShellViewModel) || p.PropertyType == typeof(PageViewModel)) continue;
                switch (p.GetValue(o))
                {
                    case IRelayCommand command: Command(o, $"{path}.{p.Name}", command); break;
                    case { } v when Ours(v): Walk(v, $"{path}.{p.Name}", depth + 1); break;
                    case IEnumerable list and not string:
                        if (list.Cast<object?>().FirstOrDefault() is { } first && Ours(first)) Walk(first, $"{path}.{p.Name}[0]", depth + 1);
                        break;
                }
            }
            foreach (var m in o.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => typeof(IEnumerable<MenuEntry>).IsAssignableFrom(m.ReturnType)))
                if (m.Name != nameof(ShellViewModel.MenuFor) && !m.IsSpecialName) // MenuFor picks one of the others
                    Menu(o, $"{path}.{m.Name}", (IEnumerable<MenuEntry>)m.Invoke(o, m.GetParameters().Select(x => FailingApi.Any(x.ParameterType)).ToArray())!);
        }

        void Command(object owner, string path, IRelayCommand command)
        {
            if (LeftOut.Keys.Any(k => path == k || path.EndsWith($".{k}", StringComparison.Ordinal))) return;
            var takes = command.GetType().GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRelayCommand<>))?.GenericTypeArguments[0];
            // A row's command takes the row; anything else takes a made-up value.
            object? Argument() => takes is null ? null : found.FirstOrDefault(takes.IsInstanceOfType) ?? FailingApi.Any(takes);
            acts.Add(new Act(path, owner, () => command.CanExecute(Argument()), () => command.Execute(Argument())));
        }

        void Menu(object owner, string path, IEnumerable<MenuEntry> menu)
        {
            foreach (var entry in menu)
            {
                if (entry.Pick is { } pick) acts.Add(new Act($"{path} › {entry.Label}", owner, () => true, pick));
                if (entry.Children is { } children) Menu(owner, $"{path} › {entry.Label}", children);
            }
        }

        static bool Ours(object v) => v is RemoteControl
            || v.GetType() is { IsValueType: false, Namespace: "Coral.Desktop.ViewModels" } && v is not (MenuEntry or MenuTarget or ShellViewModel);
    }

    /// <summary>Collects what would have ended the app or gone unseen, with the command that did it.</summary>
    private sealed class Escaped : IDisposable
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _problems = new();
        public string At { get; set; } = "";

        public Escaped()
        {
            Dispatcher.UIThread.UnhandledException += Unhandled;
            TaskScheduler.UnobservedTaskException += Unobserved;
        }

        public async Task Run(World world, Act? act, Fault? fault)
        {
            if (act is null)
            {
                Add($"{At} is gone: it can't be run.");
                return;
            }
            if (!act.Can())
            {
                Fill(act.Owner);
                await Prepare(act);
            }
            var can = act.Can();
            if (!can)
            {
                Add($"{At} can't run: fill its form here, or leave it out with a reason.");
                return;
            }
            if (fault is { } f) world.Break(f);
            try
            {
                act.Run();
            }
            catch (Exception e)
            {
                Add($"{At} threw: {e}");
            }
            await Pump();
        }

        /// <summary>A form's text fields, so its button can be pressed.</summary>
        private static void Fill(object form)
        {
            foreach (var p in form.GetType().GetProperties().Where(p => p.PropertyType == typeof(string) && p.SetMethod is { IsPublic: true })) p.SetValue(form, "name");
        }

        /// <summary>Forms that need more than text before a button can be pressed.</summary>
        private static async Task Prepare(Act act)
        {
            if (act.Owner is MergeWizardDialog wizard)
            {
                await wizard.Searched();
                foreach (var artist in wizard.Matches.ToList()) wizard.TickCommand.Execute(artist);
                // Next asks the server from step 2 on, and Merge is on step 3.
                do
                {
                    wizard.NextCommand.Execute(null);
                    await Pump();
                } while (!act.Can() && wizard.NextCommand.CanExecute(null));
            }
            else if (act.Owner is TracklistTextDialog)
                // The dialog reads the text on the server first.
                for (var i = 0; i < 100 && !act.Can(); i++) await Task.Delay(10);
        }

        public void Collect()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Dispatcher.UIThread.RunJobs();
        }

        public void Check() => Assert.True(_problems.IsEmpty, string.Join("\n\n", _problems.Keys.Order()));

        private void Add(string problem) => _problems.TryAdd(problem, 0);

        private void Unhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            e.Handled = true;
            Add($"{At} ended the app: {e.Exception}");
        }

        private void Unobserved(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            e.SetObserved();
            Add($"A failed task nobody looked at, at {At} or before: {e.Exception.InnerException}");
        }

        public void Dispose()
        {
            Dispatcher.UIThread.UnhandledException -= Unhandled;
            TaskScheduler.UnobservedTaskException -= Unobserved;
        }
    }
}
