namespace Coral.Services.Tagging;

/// <summary>
/// Done once the tag editor's work a crash cut off is finished (copies removed, renames finished or taken back).
/// Scans wait for it: a scan before it could find a renamed file at a path the library doesn't know yet, and delete
/// its track with the plays and playlists.
/// </summary>
public class TagStartup
{
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task Ready => _ready.Task;
    public void Done() => _ready.TrySetResult();
}
