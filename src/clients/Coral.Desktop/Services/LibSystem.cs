using System.Runtime.InteropServices;

namespace Coral.Desktop.Services;

/// <summary>The C library of macOS.</summary>
internal static partial class LibSystem
{
    /// <summary>
    /// _exit (unistd.h): ends the process at once. Environment.Exit calls exit instead, which first runs the destructors
    /// and exit handlers of every loaded library.
    /// </summary>
    [LibraryImport("/usr/lib/libSystem.B.dylib", EntryPoint = "_exit")]
    public static partial void ExitNow(int exitCode);
}
