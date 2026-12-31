using System.Reflection;
using System.Runtime.InteropServices;

namespace Coral.Desktop.Playback;

/// <summary>
/// The few libmpv client API calls Coral uses (mpv/client.h, API 2.x). libmpv is LGPL, so it is linked
/// dynamically: loaded at runtime from next to the app, else from the system (Homebrew on macOS, the distro's
/// libmpv2 on Linux, libmpv-2.dll from an mpv build on Windows). It is never compiled in.
/// </summary>
internal static unsafe partial class LibMpv
{
    private const string Lib = "mpv";

    public const int FormatNone = 0, FormatString = 1, FormatFlag = 3, FormatInt64 = 4, FormatDouble = 5;

    public const int EventNone = 0, EventShutdown = 1, IdLogMessage = 2, IdEndFile = 7, EventFileLoaded = 8,
        EventPropertyChange = 22;

    public const int EndFileReasonError = 4;

    [StructLayout(LayoutKind.Sequential)]
    public struct Event
    {
        public int EventId;
        public int Error;
        public ulong ReplyUserdata;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventProperty
    {
        public IntPtr Name;
        public int Format;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventEndFile
    {
        public int Reason;
        public int Error;
        public long PlaylistEntryId;
        public long PlaylistInsertId;
        public int PlaylistInsertNumEntries;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventLogMessage
    {
        public IntPtr Prefix;
        public IntPtr Level;
        public IntPtr Text;
        public int LogLevel;
    }

    [LibraryImport(Lib, EntryPoint = "mpv_create")]
    public static partial IntPtr Create();

    [LibraryImport(Lib, EntryPoint = "mpv_initialize")]
    public static partial int Initialize(IntPtr ctx);

    [LibraryImport(Lib, EntryPoint = "mpv_terminate_destroy")]
    public static partial void TerminateDestroy(IntPtr ctx);

    [LibraryImport(Lib, EntryPoint = "mpv_set_option_string", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int SetOptionString(IntPtr ctx, string name, string data);

    [LibraryImport(Lib, EntryPoint = "mpv_set_property_string", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int SetPropertyString(IntPtr ctx, string name, string data);

    [LibraryImport(Lib, EntryPoint = "mpv_set_property", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int SetProperty(IntPtr ctx, string name, int format, void* data);

    [LibraryImport(Lib, EntryPoint = "mpv_get_property", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int GetProperty(IntPtr ctx, string name, int format, void* data);

    /// <summary>The text is mpv's: <see cref="GetString"/> frees it.</summary>
    [LibraryImport(Lib, EntryPoint = "mpv_get_property_string", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr GetPropertyString(IntPtr ctx, string name);

    [LibraryImport(Lib, EntryPoint = "mpv_free")]
    private static partial void Free(IntPtr data);

    [LibraryImport(Lib, EntryPoint = "mpv_observe_property", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int ObserveProperty(IntPtr ctx, ulong replyUserdata, string name, int format);

    [LibraryImport(Lib, EntryPoint = "mpv_command")]
    public static partial int Command(IntPtr ctx, IntPtr* args);

    [LibraryImport(Lib, EntryPoint = "mpv_wait_event")]
    public static partial Event* WaitEvent(IntPtr ctx, double timeout);

    [LibraryImport(Lib, EntryPoint = "mpv_wakeup")]
    public static partial void Wakeup(IntPtr ctx);

    [LibraryImport(Lib, EntryPoint = "mpv_request_log_messages", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int RequestLogMessages(IntPtr ctx, string minLevel);

    [LibraryImport(Lib, EntryPoint = "mpv_error_string")]
    public static partial IntPtr ErrorString(int error);

    public static string Error(int code) => Marshal.PtrToStringUTF8(ErrorString(code)) ?? code.ToString();

    /// <summary>A property as text, a map or list as JSON; null when mpv has none now.</summary>
    public static string? GetString(IntPtr ctx, string name)
    {
        var text = GetPropertyString(ctx, name);
        try { return Marshal.PtrToStringUTF8(text); }
        finally { Free(text); }
    }

    /// <summary>Runs a command such as ["loadfile", url, "append"].</summary>
    public static int Command(IntPtr ctx, params string[] args)
    {
        var ptrs = new IntPtr[args.Length + 1];
        try
        {
            for (var i = 0; i < args.Length; i++) ptrs[i] = Marshal.StringToCoTaskMemUTF8(args[i]);
            fixed (IntPtr* p = ptrs) return Command(ctx, p);
        }
        finally
        {
            foreach (var p in ptrs) if (p != IntPtr.Zero) Marshal.FreeCoTaskMem(p);
        }
    }

    // MARK: Finding the library

    private static int _resolverSet;

    /// <summary>Points "mpv" at the first libmpv found. Call once before any other call.</summary>
    public static void UseResolver()
    {
        if (Interlocked.Exchange(ref _resolverSet, 1) == 1) return;
        NativeLibrary.SetDllImportResolver(typeof(LibMpv).Assembly, Resolve);
    }

    /// <summary>The places libmpv is looked for, in order. CORAL_LIBMPV overrides them all.</summary>
    public static IEnumerable<string> Candidates()
    {
        if (Environment.GetEnvironmentVariable("CORAL_LIBMPV") is { Length: > 0 } custom) yield return custom;
        var here = AppContext.BaseDirectory;
        if (System.OperatingSystem.IsMacOS())
        {
            yield return Path.Combine(here, "libmpv.2.dylib");
            yield return Path.Combine(here, "..", "Frameworks", "libmpv.2.dylib");
            yield return "/opt/homebrew/lib/libmpv.2.dylib";
            yield return "/usr/local/lib/libmpv.2.dylib";
            yield return "/opt/local/lib/libmpv.2.dylib";
        }
        else if (System.OperatingSystem.IsWindows())
        {
            yield return Path.Combine(here, "libmpv-2.dll");
            yield return Path.Combine(here, "mpv-2.dll");
            yield return "libmpv-2.dll";
            yield return "mpv-2.dll";
        }
        else
        {
            yield return Path.Combine(here, "libmpv.so.2");
            yield return "libmpv.so.2";
            yield return "libmpv.so";
        }
    }

    /// <summary>libmpv's file name on this platform.</summary>
    public static string FileName =>
        OperatingSystem.IsWindows() ? "libmpv-2.dll" : OperatingSystem.IsMacOS() ? "libmpv.2.dylib" : "libmpv.so.2";

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? path) =>
        name != Lib ? IntPtr.Zero : Find(Candidates(), NativeLibrary.Load, File.Exists, FileName);

    /// <summary>
    /// The first candidate that loads. A full path is tried only if the file is there; a bare name goes to the
    /// system's search. When none loads: LoadFailed for the first file that was there but didn't load (the loader's
    /// text goes to the log), else NotFound with the places looked in.
    /// </summary>
    internal static IntPtr Find(IEnumerable<string> candidates, Func<string, IntPtr> load, Func<string, bool> exists, string fileName)
    {
        var searched = new List<string>();
        AudioEngineFailure? failed = null;
        foreach (var candidate in candidates)
        {
            var rooted = System.IO.Path.IsPathRooted(candidate);
            var place = rooted ? System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(candidate))!.TrimEnd('/', '\\') : AudioEngineFailure.SystemPath;
            if (!searched.Contains(place)) searched.Add(place);
            if (rooted && !exists(candidate)) continue;
            try
            {
                return load(candidate);
            }
            catch (Exception e) when (e is DllNotFoundException or BadImageFormatException)
            {
                // A bare name that isn't anywhere fails the same way as one that is but didn't load; only a wrong
                // architecture says it was found.
                if (!rooted && e is not BadImageFormatException) continue;
                Console.Error.WriteLine($"[Coral] libmpv at {candidate} didn’t load: {e.Message}");
                failed ??= new AudioEngineFailure(AudioEngineProblem.LoadFailed, fileName, searched, candidate, Classify(e));
            }
        }
        var failure = failed is not null ? failed with { Searched = searched } : new AudioEngineFailure(AudioEngineProblem.NotFound, fileName, searched);
        throw new AudioEngineException(failure, failure.Kind == AudioEngineProblem.NotFound
            ? $"{fileName} wasn’t found in {string.Join(", ", searched.Select(p => p.Length == 0 ? "the system’s library path" : p))}."
            : $"{failure.Path} didn’t load ({failure.Reason}).");
    }

    /// <summary>The loader's message in plain words; Windows, macOS (dlopen) and Linux (ld.so) phrasings.</summary>
    internal static LoadFailureReason Classify(Exception e)
    {
        var m = e.Message;
        bool Has(string s) => m.Contains(s, StringComparison.OrdinalIgnoreCase);
        if (e is BadImageFormatException || Has("incompatible architecture") || Has("wrong ELF class") || Has("not a valid Win32 application")
            || Has("0x800700C1") || Has("wrong architecture"))
            return LoadFailureReason.WrongProcessor;
        if (Has("code signature") || Has("not valid for use in process") || Has("Access is denied") || Has("0x80070005")
            || Has("blocked") || Has("digital signature") || Has("Operation not permitted") || Has("Permission denied"))
            return LoadFailureReason.Blocked;
        if (Has("Symbol not found") || Has("undefined symbol") || Has("specified procedure could not be found") || Has("0x8007007F"))
            return LoadFailureReason.OlderVersion;
        if (Has("Library not loaded") || Has("specified module could not be found") || Has("0x8007007E")
            || Has("cannot open shared object file"))
            return LoadFailureReason.MissingDependency;
        return LoadFailureReason.Unknown;
    }
}
