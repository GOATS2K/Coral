using System.Runtime.CompilerServices;
using Coral.Desktop.Api;

namespace Coral.Desktop.Services;

/// <summary>
/// The one way to run something that can fail. It logs the whole exception, so nothing is lost, and nothing reaches the
/// window's thread, where it would end the app. A click goes through <c>ShellViewModel.Guarded</c>, which adds the toast.
/// </summary>
internal static class Guard
{
    /// <summary>For an error Coral has no words for.</summary>
    public const string Unexpected = "Something went wrong.";

    /// <returns>Whether it worked.</returns>
    /// <param name="what">For the log: the action that failed.</param>
    /// <param name="tell">Shows the failure to the user. Not called when the action was cancelled.</param>
    /// <param name="rollback">Undoes what the action showed at once. Also runs when the action was cancelled.</param>
    public static async Task<bool> Run(Func<Task> call, string what, Action<Exception>? tell = null, Action? rollback = null)
    {
        try
        {
            await call();
            return true;
        }
        catch (OperationCanceledException)
        {
            Attempt(rollback, what);
        }
        catch (Exception e)
        {
            Log(what, e);
            Attempt(rollback, what);
            Attempt(tell is null ? null : () => tell(e), what);
        }
        return false;
    }

    /// <summary>For work nobody waits for: a failure is logged.</summary>
    public static void Forget(this Task task, [CallerArgumentExpression(nameof(task))] string what = "") =>
        // Can't fail: Run catches everything.
        _ = Run(() => task, what.Split('(')[0]);

    /// <summary>Runs <paramref name="act"/>; a failure is logged and goes no further.</summary>
    public static bool Attempt(Action? act, string what)
    {
        try
        {
            act?.Invoke();
            return true;
        }
        catch (Exception e)
        {
            Log(what, e);
            return false;
        }
    }

    public static void Log(string what, Exception e) => Console.Error.WriteLine($"[Coral] {what}: {e}");

    /// <summary>What a toast or a page says about <paramref name="e"/>.</summary>
    /// <param name="unexpected">The action's own line for an error that has none.</param>
    public static string Text(Exception e, string unexpected = Unexpected) => e switch
    {
        CoralApiException { Unreachable: true } => "Couldn’t reach the server.",
        CoralApiException => e.Message,
        IOException io when VelopackUpdater.IsDiskFull(io) => "This computer is out of space.",
        _ => unexpected,
    };

    /// <summary>What a dialog says: its line has room for what to check when the server can't be reached.</summary>
    public static string DialogText(Exception e, string unexpected = Unexpected) => e is CoralApiException ? e.Message : Text(e, unexpected);
}
