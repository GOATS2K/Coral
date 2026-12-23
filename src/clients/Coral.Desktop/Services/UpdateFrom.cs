namespace Coral.Desktop.Services;

/// <summary>
/// <c>Coral.Desktop --update-from &lt;folder or http:// address&gt;</c>: CI's update test (Packaging/check-update.sh). The same check,
/// download and install as Settings › Updates, from a folder with a signed feed, with no window. One line per step.
/// The update is installed when this process exits; it doesn't start Coral after it.
/// Exit codes: 0 installing (or up to date), 3 off, 4 the check failed, 5 the download failed, 6 can't update here.
/// </summary>
public static class UpdateFrom
{
    public const string Argument = "--update-from";

    public static int FromArguments(string[] args, TextWriter output)
    {
        var index = Array.IndexOf(args, Argument);
        if (index < 0 || index + 1 >= args.Length)
        {
            output.WriteLine($"Usage: Coral.Desktop {Argument} <feed folder>");
            return 2;
        }
        var from = args[index + 1];
        if (!from.StartsWith("http://", StringComparison.Ordinal) && !from.StartsWith("https://", StringComparison.Ordinal)) from = Path.GetFullPath(from);
        return Task.Run(() => Run(new VelopackUpdater(from), output)).GetAwaiter().GetResult();
    }

    public static async Task<int> Run(IUpdater updater, TextWriter output)
    {
        output.WriteLine($"update: this is {updater.Current}, key {UpdateKey.Fingerprint(UpdateKey.Current)}");
        if (updater.OffReason is { } off)
        {
            output.WriteLine($"update: off ({off})");
            return 3;
        }
        UpdateRelease? release;
        try
        {
            release = await updater.Check(CancellationToken.None);
        }
        catch (Exception e)
        {
            output.WriteLine($"update: check failed: {e.Message}");
            return 4;
        }
        if (release is null)
        {
            output.WriteLine("update: up to date");
            return 0;
        }
        output.WriteLine($"update: {release.Version} is available, {release.Size} bytes");
        if (updater.Place() is not UpdatePlace.Writable and var place)
        {
            output.WriteLine($"update: can't update here ({place})");
            return 6;
        }
        try
        {
            await updater.Download(_ => { }, CancellationToken.None);
        }
        catch (Exception e)
        {
            output.WriteLine($"update: download failed ({(e as UpdateDownloadException)?.Failure.ToString() ?? "Stopped"}): {e.Message}");
            return 5;
        }
        output.WriteLine($"update: {release.Version} downloaded and checked; installing it after exit");
        updater.InstallOnExit(restart: false);
        return 0;
    }
}
