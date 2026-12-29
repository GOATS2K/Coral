using System.Globalization;

namespace Coral.Configuration;

/// <summary>
/// Coral writes and reads with the invariant culture, the same on every system. Only what people read in their own
/// language follows the system: the order of names, and release dates.
/// </summary>
public static class SystemCulture
{
    /// <summary>The system's culture; the invariant one in tests, which don't call <see cref="UseInvariant"/>.</summary>
    public static CultureInfo Current { get; set; } = CultureInfo.InvariantCulture;

    /// <summary>Names in the order of the system's alphabet: Norwegian has Å after Z.</summary>
    public static StringComparer Names => StringComparer.Create(Current, ignoreCase: true);

    /// <summary>First thing in each program: keeps the system's culture here and sets the invariant one.</summary>
    public static void UseInvariant()
    {
        Current = CultureInfo.CurrentCulture;
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
    }
}
