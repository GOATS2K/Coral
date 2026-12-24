using Coral.Desktop.Theme;

namespace Coral.Desktop.ViewModels;

/// <summary>What Coral says when something unexpected went wrong: one line and "Show log". The details are only in the log.</summary>
public static class Problems
{
    public const string Error = "Something went wrong";
    public const string Closed = "Coral closed unexpectedly";
    public const string Settings = "Coral can’t read your settings";
    public const string SettingsDetail = "Coral now uses the default settings.";

    /// <summary>An error the app survived.</summary>
    public static ToastViewModel ErrorToast(Action showLog) => Toast(Error, showLog);

    /// <summary>The last run ended in a crash: stays until the user clicks, presses Esc or plays something.</summary>
    public static ToastViewModel ClosedToast(Action showLog) => Toast(Closed, showLog, sticky: true);

    /// <summary>The settings file is damaged or can't be opened.</summary>
    public static ToastViewModel SettingsToast(Action showLog) => Toast(Settings, showLog, SettingsDetail, sticky: true);

    private static ToastViewModel Toast(string text, Action showLog, string? detail = null, bool sticky = false) => new(null, text, null)
    {
        Icon = Icons.Warning,
        Detail = detail,
        Pill = "Show log",
        PillAction = showLog,
        QuietPill = true,
        Sticky = sticky,
    };
}
