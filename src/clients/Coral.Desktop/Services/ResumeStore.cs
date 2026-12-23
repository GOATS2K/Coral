using System.Text.Json;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;

namespace Coral.Desktop.Services;

/// <summary>The music on this computer when Coral last ran, and the version a restart for an update installs.</summary>
/// <param name="Expected">Only after the Restart button: the version this start should have.</param>
/// <param name="Library">
/// Whose music it is (<see cref="ViewModels.ShellViewModel.LibraryKey"/>). Null: a file of 2.1.0-beta.2 or older, which
/// wrote it only for the restart that follows at once.
/// </param>
public sealed record ResumeState(string? Expected, PlayerState? Player, string? Library = null);

/// <summary>How far the music has come since the whole state was written: small, so it can be written often.</summary>
public sealed record ResumePlace(Guid Item, double Position);

/// <summary>
/// resume.json next to prefs.json, and resume-place.json with the newer place in that queue. <see cref="PlayerMemory"/>
/// writes them, and the next start reads them. A failure is logged and only loses the place.
/// </summary>
public sealed class ResumeStore(string? directory = null)
{
    private readonly string _state = Path.Combine(directory ?? AppData.Root, "resume.json");
    private readonly string _place = Path.Combine(directory ?? AppData.Root, "resume-place.json");

    public void Save(ResumeState state) => Try("save where the music is", () =>
    {
        Write(_state, state);
        File.Delete(_place);
    });

    /// <summary>The music moved on in the queue that <see cref="Save"/> wrote.</summary>
    public void SavePlace(ResumePlace place) => Try("save where the music is", () => Write(_place, place));

    public void Forget() => Try("forget where the music was", () =>
    {
        File.Delete(_state);
        File.Delete(_place);
    });

    /// <summary>
    /// What was saved, at the newest place. It stays saved, for a start that closes before the music is back. Only the
    /// expected version is given once: a later start isn't the one that installed it.
    /// </summary>
    public ResumeState? Take()
    {
        ResumeState? taken = null;
        Try("read where the music was", () =>
        {
            taken = Read<ResumeState>(_state) is { } state ? At(state, Read<ResumePlace>(_place)) : null;
            if (taken is { Expected: not null }) Save(taken with { Expected = null });
        });
        return taken;
    }

    private static ResumeState At(ResumeState state, ResumePlace? place)
    {
        if (place is null || state.Player is not { } player) return state;
        var index = player.Queue.ToList().FindIndex(q => q.Id == place.Item);
        return index < 0 ? state : state with { Player = player with { Index = index, Position = place.Position } };
    }

    private static T? Read<T>(string path) where T : class =>
        File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), CoralApi.Json) : null;

    /// <summary>Beside the file and then over it: a Coral that is killed meanwhile leaves the old one whole.</summary>
    private static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var fresh = path + ".new";
        File.WriteAllBytes(fresh, JsonSerializer.SerializeToUtf8Bytes(value, CoralApi.Json));
        File.Move(fresh, path, overwrite: true);
    }

    private static void Try(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            Console.Error.WriteLine($"[Coral] couldn't {what}: {e.Message}");
        }
    }
}
