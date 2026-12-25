namespace Coral.Services.Tagging;

/// <summary>
/// Done once the tag editor's work a crash cut off is finished or taken back. Scans wait for it, so none reads a file
/// that is about to change back.
/// </summary>
public class TagStartup
{
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task Ready => _ready.Task;
    public void Done() => _ready.TrySetResult();
}
