using System.Diagnostics;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using Coral.Configuration;
using Velopack;
using Velopack.Exceptions;
using Velopack.Locators;

namespace Coral.Desktop.Services;

/// <summary>A newer release: its version ("2.2.0"), the package's size and its release notes (Markdown).</summary>
public sealed record UpdateRelease(string Version, long Size, string Notes);

/// <summary>Why Coral can't put an update in place where it is installed.</summary>
public enum UpdatePlace
{
    Writable,
    /// <summary>A read-only folder, or an AppImage (or its folder) owned by root.</summary>
    ReadOnly,
    /// <summary>A Mac app started from Downloads or a disk image: macOS runs it from a read-only copy.</summary>
    Translocated,
}

/// <summary>Why a download failed.</summary>
public enum DownloadFailure { Stopped, Damaged, NoSpace }

/// <summary>Coral's own updates; Velopack in a package, fakes in tests.</summary>
public interface IUpdater
{
    /// <summary>This app's version ("2.1.0").</summary>
    string Current { get; }

    /// <summary>Null when this copy updates itself; else why not, for the log.</summary>
    string? OffReason { get; }

    /// <summary>The newest release for this copy, or null when it is up to date. Throws when it can't check.</summary>
    Task<UpdateRelease?> Check(CancellationToken cancellationToken);

    /// <summary>Whether the update can be put in place.</summary>
    UpdatePlace Place();

    /// <summary>Free bytes where the download goes, or null when unknown.</summary>
    long? FreeBytes();

    /// <summary>Downloads the release <see cref="Check"/> found, with progress from 0 to 100. Throws <see cref="UpdateDownloadException"/>.</summary>
    Task Download(Action<int> progress, CancellationToken cancellationToken);

    /// <summary>Installs the downloaded release once this process has exited, then starts Coral again (unless not <paramref name="restart"/>).</summary>
    void InstallOnExit(bool restart = true);
}

/// <summary>A download that failed, and why.</summary>
public sealed class UpdateDownloadException(DownloadFailure failure, string message, Exception? inner = null) : Exception(message, inner)
{
    public DownloadFailure Failure { get; } = failure;
}

/// <summary>
/// Velopack's UpdateManager with Coral's source (signed feeds) and checks: no deltas, the place and space checked
/// before, the macOS signature checked after the download, silent installs (no password prompt).
/// </summary>
public sealed class VelopackUpdater : IUpdater
{
    private readonly UpdateManager? _manager;
    private UpdateInfo? _found;

    public string Current { get; }
    public string? OffReason { get; }

    /// <param name="feedFolder">CI's update test: a folder (or its http:// address) with a feed (--update-from); null for GitHub.</param>
    public VelopackUpdater(string? feedFolder = null)
    {
        var build = BuildInfo.Of(typeof(VelopackUpdater).Assembly);
        Current = build.Version;
        OffReason = Off(UpdateKey.Current);
        if (OffReason is not null) return;
        try
        {
            var http = Http(build.Version);
            IFeedReader reader = feedFolder is null ? new GitHubFeedReader(http, Prerelease(Current))
                : Uri.TryCreate(feedFolder, UriKind.Absolute, out var web) && web.Scheme is "http" or "https"
                    ? new WebFolderFeedReader(http, new Uri(web.ToString().TrimEnd('/') + "/"))
                    : new FolderFeedReader(feedFolder);
            _manager = new UpdateManager(new CoralReleaseSource(reader, UpdateKey.Current, http),
                new UpdateOptions { MaximumDeltasBeforeFallback = 0 });
            if (!_manager.IsInstalled) OffReason = "it was not installed by Coral's installer";
            else Current = _manager.CurrentVersion?.ToString() ?? Current;
        }
        catch (Exception e)
        {
            OffReason = $"the updater didn't start: {e.Message}";
        }
    }

    /// <summary>Copies that never update themselves: debug builds, try copies, builds with no update key.</summary>
    internal static string? Off(IReadOnlyList<string> keys)
    {
#if DEBUG
        return "a debug build";
#else
        if (TryCopy.Task is { } task) return $"a try copy of task {task}";
        return keys.Count == 0 ? "this build has no update key" : null;
#endif
    }

    /// <summary>A pre-release (2.0.0-beta.1) also gets newer pre-releases; a stable version stable releases only.</summary>
    internal static bool Prerelease(string version) => version.Split('+')[0].Contains('-');

    private static HttpClient Http(string version)
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CoralDesktop", version.Split('+')[0]));
        return http;
    }

    public async Task<UpdateRelease?> Check(CancellationToken cancellationToken)
    {
        if (_manager is null) return null;
        _found = await _manager.CheckForUpdatesAsync().WaitAsync(cancellationToken);
        return _found?.TargetFullRelease is { } r ? new UpdateRelease(r.Version.ToString(), r.Size, r.NotesMarkdown ?? "") : null;
    }

    public UpdatePlace Place() => PlaceOf(VelopackLocator.Current.RootAppDir, RuntimeInformation.IsOSPlatform(OSPlatform.OSX));

    /// <summary>Linux: the AppImage file (its folder must be writable); macOS: the .app; Windows: the install root.</summary>
    internal static UpdatePlace PlaceOf(string? root, bool mac)
    {
        if (root is null) return UpdatePlace.ReadOnly;
        if (mac && root.Contains("/AppTranslocation/", StringComparison.Ordinal)) return UpdatePlace.Translocated;
        var folder = File.Exists(root) || mac ? Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(root)) : root;
        if (folder is null || !CanWrite(folder)) return UpdatePlace.ReadOnly;
        // An AppImage owned by root in a writable folder: mv could replace it, but it isn't ours to replace.
        if (File.Exists(root) && !CanWriteFile(root)) return UpdatePlace.ReadOnly;
        return UpdatePlace.Writable;
    }

    internal static bool CanWrite(string folder)
    {
        try
        {
            var probe = Path.Combine(folder, $".coral-write-{Guid.NewGuid():N}");
            using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Whether this user may replace <paramref name="file"/> (an AppImage owned by root may not). Asks the system
    /// (access W_OK): opening the file would fail while it runs (ETXTBSY), which access reports the same way, and a
    /// running AppImage can still be replaced (Velopack renames the new one over it).
    /// </summary>
    internal static bool CanWriteFile(string file)
    {
        if (OperatingSystem.IsWindows()) return true;
        if (access(file, 2) == 0) return true;
        return Marshal.GetLastPInvokeError() == 26; // ETXTBSY: writable, and running
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int access([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int mode);

    public long? FreeBytes()
    {
        try
        {
            var dir = VelopackLocator.Current.PackagesDir;
            if (dir is null) return null;
            Directory.CreateDirectory(dir);
            return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir))!).AvailableFreeSpace;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    public async Task Download(Action<int> progress, CancellationToken cancellationToken)
    {
        if (_manager is null || _found is null) throw new InvalidOperationException("Nothing to download.");
        try
        {
            KeepPackagesPrivate();
            await _manager.DownloadUpdatesAsync(_found, progress, cancellationToken);
            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) await CheckMacSignature(cancellationToken);
        }
        catch (OperationCanceledException) { throw; }
        catch (UpdateDownloadException) { throw; }
        catch (ChecksumFailedException e) { throw new UpdateDownloadException(DownloadFailure.Damaged, e.Message, e); }
        catch (IOException e) when (IsDiskFull(e)) { throw new UpdateDownloadException(DownloadFailure.NoSpace, e.Message, e); }
        catch (Exception e) { throw new UpdateDownloadException(DownloadFailure.Stopped, e.Message, e); }
    }

    /// <summary>ENOSPC (28) on Linux and macOS, ERROR_HANDLE_DISK_FULL and ERROR_DISK_FULL on Windows.</summary>
    internal static bool IsDiskFull(IOException e) => (e.HResult & 0xFFFF) is 0x27 or 0x70 || e.HResult == 28;

    /// <summary>
    /// Linux: Velopack downloads to /var/tmp/velopack/&lt;id&gt;/packages and makes the folders with the default mode
    /// when they are missing, so the shared /var/tmp/velopack may be another user's. Whoever can write it can move this
    /// user's folder away and put another package in its place after the SHA-256 check. So:
    /// - /var/tmp/velopack must be this user's or root's, and nobody else may write it unless it has the sticky bit
    ///   (as /tmp: then nobody can move another user's folder). Otherwise the download stops.
    /// - Coral's own folder and its packages folder are made private (only their owner can change the mode, so this
    ///   also checks that they are this user's).
    /// </summary>
    private static void KeepPackagesPrivate()
    {
        if (!OperatingSystem.IsLinux() || VelopackLocator.Current.PackagesDir is not { } packages) return;
        var root = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(packages))!;
        var shared = Path.GetDirectoryName(root)!;
        Directory.CreateDirectory(packages);
        if (SharedFolderProblem(shared, Stat(shared), geteuid()) is { } problem)
            throw new UpdateDownloadException(DownloadFailure.Stopped, problem);
        try
        {
            File.SetUnixFileMode(root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.SetUnixFileMode(packages, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new UpdateDownloadException(DownloadFailure.Stopped, $"{root} belongs to another user: {e.Message}", e);
        }
    }

    /// <summary>A folder's owner and mode (octal digits, as stat prints them: "1777", "755").</summary>
    internal sealed record FolderOwner(uint Uid, int Mode);

    /// <summary>Why the shared folder can't be trusted, or null.</summary>
    internal static string? SharedFolderProblem(string folder, FolderOwner? owner, uint me)
    {
        if (owner is null) return $"Coral can't read who owns {folder}.";
        if (owner.Uid != me && owner.Uid != 0) return $"{folder} belongs to another user (uid {owner.Uid}).";
        var othersWrite = (owner.Mode & 0b000_010_010) != 0; // group or others may write
        var sticky = (owner.Mode & 0b001_000_000_000) != 0;
        return othersWrite && !sticky ? $"Other users can write {folder} (mode {Convert.ToString(owner.Mode, 8)})." : null;
    }

    /// <summary>The owner and mode of <paramref name="folder"/> (coreutils' stat; .NET has no owner API).</summary>
    private static FolderOwner? Stat(string folder)
    {
        try
        {
            var start = new ProcessStartInfo("stat") { RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in new[] { "-c", "%u %a", "--", folder }) start.ArgumentList.Add(a);
            using var process = Process.Start(start)!;
            var parts = process.StandardOutput.ReadToEnd().Trim().Split(' ');
            process.WaitForExit();
            return process.ExitCode == 0 && parts.Length == 2 && uint.TryParse(parts[0], out var uid)
                ? new FolderOwner(uid, Convert.ToInt32(parts[1], 8))
                : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FormatException or InvalidOperationException)
        {
            return null;
        }
    }

    [DllImport("libc")]
    private static extern uint geteuid();

    /// <summary>
    /// macOS: the new Coral.app must pass codesign --verify --deep --strict, and be signed by the same team when this app
    /// is signed with a Developer ID. Gatekeeper doesn't check it: the download has no quarantine flag. An ad hoc
    /// signed app (a release without keys, every pull request's build) has no team to compare, and an ad hoc signature
    /// proves nothing about who made it: there the signed feed is the check, and this only tests the package's layout.
    /// </summary>
    private async Task CheckMacSignature(CancellationToken cancellationToken)
    {
        var team = await TeamOf(VelopackLocator.Current.RootAppDir, cancellationToken);
        var package = Path.Combine(VelopackLocator.Current.PackagesDir!, _found!.TargetFullRelease.FileName);
        var temp = Directory.CreateTempSubdirectory("coral-update-");
        try
        {
            // ditto, as macOS packs it: it keeps the modes and symlinks the signature covers (ZipFile drops them).
            var unpacked = await Run("ditto", ["-x", "-k", package, temp.FullName], cancellationToken);
            if (!unpacked.Ok) throw new UpdateDownloadException(DownloadFailure.Damaged, $"The update didn't unpack: {unpacked.Output}");
            var app = RestoreBundle(temp.FullName)
                      ?? throw new UpdateDownloadException(DownloadFailure.Damaged, "The update has no app bundle.");
            string[] sameTeam = team is null ? [] : [$"-R=anchor apple generic and certificate leaf[subject.OU] = \"{team}\""];
            var signed = await Run("codesign", ["--verify", "--deep", "--strict", .. sameTeam, app], cancellationToken);
            if (signed.Ok) return;
            var problem = team is null ? "The update's signature is not valid" : $"The update is not signed by team {team}";
            throw new UpdateDownloadException(DownloadFailure.Damaged, $"{problem}: {signed.Output}");
        }
        finally
        {
            try { temp.Delete(true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// The Coral.app in an unpacked update package, as Velopack installs it (extract_lib_contents_to_path in its
    /// bundle.rs, 1.2.161); null when there is none. The package holds the bundle's content in lib/app, with no .app
    /// folder, and each link as a file "name.__symlink" whose text is the target. The bundle's signature covers the
    /// links, so they must be links again before codesign checks it.
    /// </summary>
    internal static string? RestoreBundle(string unpacked)
    {
        const string link = ".__symlink";
        var content = Path.Combine(unpacked, "lib", "app");
        if (!Directory.Exists(Path.Combine(content, "Contents"))) return null;
        foreach (var file in Directory.GetFiles(content, $"*{link}", SearchOption.AllDirectories))
        {
            var target = File.ReadAllText(file).TrimEnd('/');
            File.Delete(file);
            File.CreateSymbolicLink(file[..^link.Length], target);
        }
        var app = Path.Combine(unpacked, "Coral.app");
        Directory.Move(content, app);
        return app;
    }

    /// <summary>The Developer ID team of a signed app, or null for an ad hoc signature.</summary>
    private static async Task<string?> TeamOf(string? app, CancellationToken cancellationToken)
    {
        if (app is null) return null;
        var details = await Run("codesign", ["-dv", app], cancellationToken);
        var line = details.Output.Split('\n').FirstOrDefault(l => l.StartsWith("TeamIdentifier=", StringComparison.Ordinal));
        return line?["TeamIdentifier=".Length..].Trim() is { Length: > 0 } t && t != "not set" ? t : null;
    }

    /// <summary>A program's result: whether it exited with 0, and what it wrote (stdout, then stderr).</summary>
    private sealed record RunResult(bool Ok, string Output);

    private static async Task<RunResult> Run(string program, string[] args, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(program) { RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var a in args) start.ArgumentList.Add(a);
        using var process = Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync(cancellationToken) + await process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        return new RunResult(process.ExitCode == 0, output.Trim());
    }

    public void InstallOnExit(bool restart = true)
    {
        if (_manager is null || _found is null) return;
        // Silent: no password prompt (pkexec, osascript); a place Coral can't write was refused before the download.
        _manager.WaitExitThenApplyUpdates(_found.TargetFullRelease, silent: true, restart: restart);
    }
}
