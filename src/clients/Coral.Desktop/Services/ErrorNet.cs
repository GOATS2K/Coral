using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Avalonia.Logging;
using Avalonia.Threading;

namespace Coral.Desktop.Services;

/// <summary>
/// The last net under the app: an error nothing else caught (<see cref="Guard"/> catches a failed click before it gets
/// here). It is always a bug. The log gets the whole error and the user a toast, and the app goes on.
/// </summary>
internal static class ErrorNet
{
    private enum Phase { Starting, Open, Closing }

    private static volatile Phase _phase;

    /// <summary>How often each error came, by <see cref="KeyOf"/>.</summary>
    private static readonly ConcurrentDictionary<string, int> Seen = new();

    /// <summary>The errors that are in the log, for the ones .NET reports a second time.</summary>
    private static readonly ConditionalWeakTable<Exception, object> Logged = [];

    /// <summary>Shows the toast. Called on the window's thread.</summary>
    public static Action? Show { get; set; }

    /// <summary>Gets the windows going again (<see cref="Views.WindowRepair"/>). Called on the window's thread.</summary>
    public static Action? Repair { get; set; }

    /// <summary>For tests: every error the net catches. A test fails when there is one it doesn't expect.</summary>
    internal static Action<Exception>? Caught { get; set; }

    /// <summary>The window has never opened: an error now ends the app, with a message box.</summary>
    public static bool Starting => _phase == Phase.Starting;

    public static void WindowOpened() => _phase = Phase.Open;

    /// <summary>From here an error ends the app: without its window, nobody could close it.</summary>
    public static void Closing() => _phase = Phase.Closing;

    /// <summary>Catches what a click, a posted action, an async method nobody awaits, a layout or a Render on this thread lets through.</summary>
    public static void Attach(Dispatcher dispatcher) => dispatcher.UnhandledException += (_, e) =>
    {
        if (_phase != Phase.Open) return;
        e.Handled = true;
        LetItComeAgain(e.Exception);
        Catch("unexpected error", e.Exception);
        Repair?.Invoke();
    };

    /// <summary>Logs the error, and shows the toast the first time it comes.</summary>
    /// <param name="what">For the log: where it was caught.</param>
    public static void Catch(string what, Exception e)
    {
        Caught?.Invoke(e);
        if (!Log(what, e) || Show is not { } show) return;
        // Posted: the error may have come in the middle of a layout. An error in Show itself is only logged.
        Dispatcher.UIThread.Post(() => Guard.Attempt(show, "the toast for an unexpected error"));
    }

    /// <summary>
    /// The whole error the first time, then a line when it came 10, 100, 1000... times, so an error on every frame
    /// doesn't fill the log.
    /// </summary>
    /// <returns>Whether this is the first time.</returns>
    public static bool Log(string what, Exception e)
    {
        Logged.AddOrUpdate(e, e);
        return Log(KeyOf(e), $"[Coral] {what}: {e}", $"[Coral] {what}, again: {e.GetType()}: {e.Message}");
    }

    private static bool Log(string key, string first, string again)
    {
        var count = Seen.AddOrUpdate(key, 1, (_, n) => n + 1);
        if (count == 1) Console.Error.WriteLine(first);
        else if (IsPowerOfTen(count)) Console.Error.WriteLine($"{again} ({count} times)");
        return count == 1;
    }

    private static bool IsPowerOfTen(int count)
    {
        while (count % 10 == 0) count /= 10;
        return count == 1;
    }

    /// <summary>
    /// The same error: its type and where it came from, with the ones inside it. An unobserved task's error is an
    /// AggregateException that was never thrown, so only what is inside has a stack. The message can differ (a time, a name).
    /// </summary>
    private static string KeyOf(Exception e)
    {
        IEnumerable<Exception> inside = e is AggregateException several ? several.InnerExceptions : e.InnerException is { } one ? [one] : [];
        return string.Join("\n--- inside:\n", inside.Select(KeyOf).Prepend($"{e.GetType()}\n{e.StackTrace}"));
    }

    /// <summary>A failed task nobody looked at. The dispatcher keeps each error in a task too, and those are in the log already.</summary>
    public static void Unobserved(AggregateException e)
    {
        if (!e.Flatten().InnerExceptions.All(x => Logged.TryGetValue(x, out _))) Log("unobserved task", e);
    }

    /// <summary>
    /// Avalonia marks an exception it has seen, and doesn't offer it a second time: that would end the app. The same one
    /// does come again, when two places await one failed task. The mark (Dispatcher.ExceptionDataKey) is a plain object.
    /// </summary>
    private static void LetItComeAgain(Exception e)
    {
        foreach (var mark in e.Data.Keys.Cast<object>().Where(k => k.GetType() == typeof(object)).ToList()) e.Data.Remove(mark);
    }

    /// <summary>For tests: as the app is when it starts.</summary>
    internal static void Reset()
    {
        _phase = Phase.Starting;
        Seen.Clear();
        Show = null;
        Repair = null;
    }

    /// <summary>
    /// Avalonia's own log, with its errors in Coral's log too. Its drawing thread catches an error, tells only this log and
    /// goes on.
    /// </summary>
    internal sealed class AvaloniaLog(ILogSink? next) : ILogSink
    {
        public bool IsEnabled(LogEventLevel level, string area) => level >= LogEventLevel.Error || next?.IsEnabled(level, area) == true;

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate) => Log(level, area, source, messageTemplate, []);

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues)
        {
            if (next?.IsEnabled(level, area) == true) next.Log(level, area, source, messageTemplate, propertyValues);
            if (level < LogEventLevel.Error) return;
            if (propertyValues.OfType<Exception>().FirstOrDefault() is { } e)
            {
                Caught?.Invoke(e);
                ErrorNet.Log($"Avalonia, {area}", e);
            }
            else
            {
                var line = $"[Coral] Avalonia, {area}: {messageTemplate} {string.Join(", ", propertyValues)}";
                ErrorNet.Log(messageTemplate, line, line);
            }
        }
    }
}
