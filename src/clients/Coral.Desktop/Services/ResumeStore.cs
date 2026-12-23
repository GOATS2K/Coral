using System.Text.Json;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;

namespace Coral.Desktop.Services;

/// <summary>What a restart from inside Coral keeps: the version an update installs (null: no update), and the music here (paused).</summary>
public sealed record ResumeState(string? Expected, PlayerState? Player);

/// <summary>
/// resume.json next to prefs.json: written when the user clicks Restart (an update, the GPU files), read and deleted at
/// the next start. Only the app writes and reads it, in one place each.
/// </summary>
public sealed class ResumeStore(string? directory = null)
{
    private readonly string _path = Path.Combine(directory ?? AppData.Root, "resume.json");

    public void Save(ResumeState state)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(state, CoralApi.Json));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Console.Error.WriteLine($"[Coral] couldn't save where the music is: {e.Message}");
        }
    }

    /// <summary>The saved state, once: the file is deleted as it is read.</summary>
    public ResumeState? Take()
    {
        try
        {
            if (!File.Exists(_path)) return null;
            var text = File.ReadAllText(_path);
            File.Delete(_path);
            return JsonSerializer.Deserialize<ResumeState>(text, CoralApi.Json);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            Console.Error.WriteLine($"[Coral] couldn't read where the music was: {e.Message}");
            return null;
        }
    }
}
