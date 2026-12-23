using Avalonia;
using Avalonia.Controls;
using Avalonia.Styling;

namespace Coral.Desktop.Views;

/// <summary>
/// Linux: asks for a title bar in Coral's own theme. The desktop draws the title bar, and each reads its own window
/// property: GNOME up to 43 and Cinnamon read _GTK_THEME_VARIANT, KDE's KWin reads _KDE_NET_WM_COLOR_SCHEME.
/// GNOME 44 and newer (mutter-x11-frames) read neither: there the title bar always follows the system's theme.
/// </summary>
internal static class LinuxTitleBar
{
    private const string GtkProperty = "_GTK_THEME_VARIANT";
    private const string KdeProperty = "_KDE_NET_WM_COLOR_SCHEME";

    /// <summary>What the two properties say; a null value removes the property.</summary>
    internal sealed record Look(string Gtk, string? Kde);

    private static bool _failed;

    /// <summary>Sets the properties now, before the window shows, and again when the theme changes.</summary>
    public static void Attach(Window window)
    {
        if (!OperatingSystem.IsLinux() || Application.Current is not { } app) return;
        void Apply() => Set(window, LookFor(window.ActualThemeVariant, app.RequestedThemeVariant, KdeScheme));
        window.ActualThemeVariantChanged += (_, _) => Apply();
        // From "Dark" to "Match system" while the system is dark: the theme on screen stays the same, KDE's scheme doesn't.
        app.PropertyChanged += (_, e) =>
        {
            if (e.Property == Application.RequestedThemeVariantProperty) Apply();
        };
        Apply();
    }

    /// <summary>
    /// KDE's scheme only when Settings › Appearance picks the theme: on "Match system" its title bars already follow
    /// the user's own scheme, which need not be Breeze.
    /// </summary>
    internal static Look LookFor(ThemeVariant actual, ThemeVariant? requested, Func<bool, string?> kdeScheme)
    {
        var dark = actual != ThemeVariant.Light;
        var picked = requested is not null && requested != ThemeVariant.Default;
        return new Look(dark ? "dark" : "light", picked ? kdeScheme(dark) : null);
    }

    /// <summary>Breeze's colour scheme file, or null where KDE isn't installed.</summary>
    private static string? KdeScheme(bool dark) =>
        KdeScheme(dark, Environment.GetEnvironmentVariable("XDG_DATA_DIRS"), File.Exists);

    internal static string? KdeScheme(bool dark, string? dataDirs, Func<string, bool> exists) =>
        (dataDirs is { Length: > 0 } ? dataDirs : "/usr/local/share:/usr/share").Split(':', StringSplitOptions.RemoveEmptyEntries)
            .Select(d => $"{d.TrimEnd('/')}/color-schemes/{(dark ? "BreezeDark" : "BreezeLight")}.colors")
            .FirstOrDefault(exists);

    private static void Set(Window window, Look look)
    {
        if (_failed || window.TryGetPlatformHandle() is not { HandleDescriptor: "XID" } handle) return;
        try
        {
            using var x11 = X11Connection.Open();
            x11?.SetText(handle.Handle, GtkProperty, look.Gtk);
            x11?.SetText(handle.Handle, KdeProperty, look.Kde);
        }
        catch (DllNotFoundException e)
        {
            _failed = true;
            Console.Error.WriteLine($"[Coral] title bar theme: {e.Message}");
        }
    }
}
