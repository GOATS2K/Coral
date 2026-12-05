namespace Coral.Desktop.Playback;

/// <summary>Why there's no audio engine (W11): libmpv wasn't found, was found but didn't load, or loaded but didn't start.</summary>
public enum AudioEngineProblem
{
    NotFound,
    LoadFailed,
    StartFailed,
}

/// <summary>Why a libmpv that exists didn't load, in plain words (the loader's own text goes to the log).</summary>
public enum LoadFailureReason
{
    Unknown,
    WrongProcessor,
    MissingDependency,
    Blocked,
    /// <summary>It lacks a function Coral calls: an older libmpv.</summary>
    OlderVersion,
}

/// <param name="FileName">libmpv's file name on this platform (libmpv-2.dll, libmpv.2.dylib, libmpv.so.2).</param>
/// <param name="Searched">NotFound: where Coral looked, in order; the system's own search is <see cref="SystemPath"/>.</param>
/// <param name="Path">LoadFailed: the file that didn't load.</param>
/// <param name="Detail">StartFailed: mpv's error string.</param>
public sealed record AudioEngineFailure(
    AudioEngineProblem Kind,
    string FileName,
    IReadOnlyList<string> Searched,
    string? Path = null,
    LoadFailureReason Reason = LoadFailureReason.Unknown,
    string? Detail = null)
{
    /// <summary>Stands for the OS's own library search (PATH, the loader's paths) in <see cref="Searched"/>.</summary>
    public const string SystemPath = "";
}

/// <summary>Thrown when libmpv can't be found, loaded or started; <see cref="Failure"/> says which.</summary>
public sealed class AudioEngineException(AudioEngineFailure failure, string message, Exception? inner = null)
    : DllNotFoundException(message, inner)
{
    public AudioEngineFailure Failure { get; } = failure;
}
