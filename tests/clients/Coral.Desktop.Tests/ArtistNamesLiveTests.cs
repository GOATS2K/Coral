using Coral.Desktop.Api;

namespace Coral.Desktop.Tests;

/// <summary>
/// Artist names against a real server: the suggestions and Done decode, the picker finds artists, and a merge undoes cleanly.
/// Opt-in: set CORAL_NAMES_SERVER (with CORAL_SNAPSHOT_USER and CORAL_SNAPSHOT_PASSWORD); it merges and unmerges
/// one spelling group, so point it at a scratch server only.
/// </summary>
public class ArtistNamesLiveTests
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("CORAL_NAMES_SERVER");

    private static async Task<CoralApi> SignIn()
    {
        var uri = new Uri(Server!);
        var file = Path.Combine(Path.GetTempPath(), "coral-names-test-device.txt");
        Guid? known = File.Exists(file) && Guid.TryParse(File.ReadAllText(file), out var g) ? g : null;
        var login = await CoralApi.Login(uri, Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_USER")!,
            Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_PASSWORD")!, known);
        File.WriteAllText(file, login.DeviceId.ToString());
        return new CoralApi(uri, new Tokens(login.AccessToken!, login.RefreshToken), _ => { }, () => { });
    }

    [Fact]
    public async Task SuggestionsDecodeAndAMergeUndoesCleanly()
    {
        if (Server is null) return;
        var api = await SignIn();
        var names = await api.ArtistNames();
        Console.WriteLine($"[live] {names.Spellings.Count} spellings, {names.Together.Count} together, {names.Done.Count} done");
        Assert.All(names.Spellings, s => Assert.True(s.Artists.Count >= 2));
        Assert.All(names.Together, t => Assert.NotEmpty(t.Artists));
        foreach (var t in names.Together.Take(3)) Console.WriteLine($"[live] {t.Name}: {t.Tracks} tracks, {string.Join(" / ", t.Artists.Select(a => a.Name))}, other {t.OtherSpelling?.Name}");

        var group = names.Spellings.FirstOrDefault();
        if (group is null) return;
        var found = await api.SearchArtists(group.Artists[0].Name, 9);
        Assert.Contains(found, a => a.Id == group.Artists[0].Id);

        var keep = group.Artists[0];
        var merge = await api.MergeArtists(keep.Id, group.Artists.Skip(1).Select(a => a.Id).ToList());
        var after = await api.ArtistNames();
        var rule = Assert.Single(after.Done, r => r.Id == merge);
        Assert.Equal(ArtistNameRuleKind.Merge, rule.Kind);
        Assert.DoesNotContain(after.Spellings, s => s.Id == group.Id);
        Console.WriteLine($"[live] merged into {rule.Name}, also {string.Join(", ", rule.Also)}");

        await api.RemoveArtistNameRule(ArtistNameRuleKind.Merge, merge);
        var restored = await api.ArtistNames();
        Assert.DoesNotContain(restored.Done, r => r.Id == merge);
        Assert.Contains(restored.Spellings, s => s.Artists.Select(a => a.Id).Order().SequenceEqual(group.Artists.Select(a => a.Id).Order()));
    }
}
