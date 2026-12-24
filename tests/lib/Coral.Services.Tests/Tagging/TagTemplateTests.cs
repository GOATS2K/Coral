using System.Text.Json;
using System.Text.Json.Nodes;
using Coral.Services.Tagging;
using Xunit;

namespace Coral.Services.Tests.Tagging;

/// <summary>
/// The template engine against tests/Content/tagging/templates.json, the cases Coral.Web's tagPattern.ts is tested
/// against too (tests/clients/Coral.Web.Tests/tagPattern.test.ts), so the live preview and the server agree.
/// </summary>
public class TagTemplateTests
{
    private static readonly JsonNode Cases = JsonNode.Parse(System.IO.File.ReadAllText(
        Path.Combine(AppContext.BaseDirectory, "Content", "tagging", "templates.json")))!;

    private static TemplateFile FileOf(JsonNode c) =>
        new(c["tags"]!.AsObject().ToDictionary(t => t.Key, t => t.Value!.GetValue<string>()), c["file"]!.GetValue<string>());

    public static TheoryData<int> FormatCases => new(Enumerable.Range(0, Cases["format"]!.AsArray().Count));
    public static TheoryData<int> ReadCases => new(Enumerable.Range(0, Cases["read"]!.AsArray().Count));
    public static TheoryData<int> CaseCases => new(Enumerable.Range(0, Cases["case"]!.AsArray().Count));

    [Theory]
    [MemberData(nameof(FormatCases))]
    public void Format_MatchesTheSharedCases(int index)
    {
        var c = Cases["format"]![index]!;
        var result = TagTemplate.Format(c["template"]!.GetValue<string>(), FileOf(c));

        if (c["error"] is { } error)
        {
            Assert.Equal(error.GetValue<string>(), result.Error);
            return;
        }
        Assert.Null(result.Error);
        Assert.Equal(c["text"]!.GetValue<string>(), result.Text);
        Assert.Equal(c["empty"]!.AsArray().Select(e => e!.GetValue<string>()), result.Empty);
        Assert.Equal(c["replaced"]?.GetValue<bool>() ?? false, result.Replaced);
    }

    [Theory]
    [MemberData(nameof(ReadCases))]
    public void Read_MatchesTheSharedCases(int index)
    {
        var c = Cases["read"]![index]!;
        var swaps = c["swaps"]?.AsArray().Select(s => new TextSwap(s!["find"]!.GetValue<string>(), s["replace"]!.GetValue<string>())).ToList() ?? [];
        var tagCase = Enum.Parse<TagCase>(c["case"]?.GetValue<string>() ?? "keep", ignoreCase: true);

        var result = TagTemplate.Read(c["template"]!.GetValue<string>(), FileOf(c), new NameCleanup(swaps, tagCase));

        Assert.Equal(c["names"]!.AsArray().Select(n => n!.GetValue<string>()), result.Names);
        if (c["values"] is null)
            Assert.Null(result.Values);
        else
            Assert.Equal(c["values"]!.AsArray().Select(v => v!.GetValue<string>()), result.Values!);
    }

    [Theory]
    [MemberData(nameof(CaseCases))]
    public void ApplyCase_MatchesTheSharedCases(int index)
    {
        var c = Cases["case"]![index]!;
        var to = Enum.Parse<TagCase>(c["case"]!.GetValue<string>(), ignoreCase: true);

        Assert.Equal(c["out"]!.GetValue<string>(), TagTemplate.ApplyCase(c["text"]!.GetValue<string>(), to));
    }
}

/// <summary>Renames from templates: never overwrite, never leave the music folder.</summary>
public class RenamePlannerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"coral-rename-{Guid.NewGuid():N}");

    public RenamePlannerTests() => Directory.CreateDirectory(Path.Combine(_root, "Moon Band", "Orbits"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <param name="folder">Its folders under the music folder, with "/": made into the system's own path.</param>
    private RenameSource Source(string name, string title, string track = "1", string folder = "Moon Band/Orbits") =>
        new(Guid.NewGuid(), Path.Combine([_root, .. folder.Split('/'), name]), _root, new Dictionary<string, string>
        {
            ["title"] = title, ["track"] = track, ["artist"] = "Moon Band", ["album_artist"] = "Moon Band", ["album"] = "Orbits", ["date"] = "2021-05-14",
        });

    [Theory]
    [InlineData("{title}", "con", "con")]
    [InlineData("{title}", "NUL ", "NUL")]
    [InlineData("{title}/x", "com1", "com1")]
    [InlineData("{title}", "Lpt9.live", "Lpt9")]
    public void Plan_AWindowsDeviceName_IsRefused(string template, string title, string named)
    {
        var plan = RenamePlanner.Plan(template, [Source("a.flac", title)]);

        Assert.Equal(RenamePlanner.ReservedName(named), plan.Error);
        Assert.Equal(0, plan.Count);
    }

    [Fact]
    public void Plan_ATabInATitle_BecomesADash()
    {
        var plan = RenamePlanner.Plan("{title}", [Source("a.flac", "Sun\tSong")]);

        Assert.Null(plan.Error);
        Assert.Equal("Sun-Song.flac", Assert.Single(plan.Results).Name);
    }

    [Theory]
    [InlineData("Console")]
    [InlineData("Con - Song")]
    [InlineData("COM10")]
    [InlineData("Auxiliary")]
    public void Plan_ANameThatOnlyStartsLikeADevice_IsFine(string title)
    {
        Assert.Null(RenamePlanner.Plan("{title}", [Source("a.flac", title)]).Error);
    }

    [Fact]
    public void Plan_WithoutSlash_KeepsTheFolder()
    {
        var plan = RenamePlanner.Plan("{track} - {title}", [Source("a.flac", "Tide")]);

        Assert.Null(plan.Error);
        var result = Assert.Single(plan.Results);
        Assert.Equal("01 - Tide.flac", result.Name);
        Assert.Equal(Path.Combine(_root, "Moon Band", "Orbits", "01 - Tide.flac"), result.Target);
        Assert.False(result.Moves);
        Assert.Equal(1, plan.Count);
    }

    [Fact]
    public void Plan_OneFolderLevel_RenamesTheAlbumFolderInItsPlace()
    {
        var plan = RenamePlanner.Plan("{albumartist} - {album} ({year})/{track} - {title}", [Source("a.flac", "Tide")]);

        var result = Assert.Single(plan.Results);
        Assert.Equal(Path.Combine(_root, "Moon Band", "Moon Band - Orbits (2021)", "01 - Tide.flac"), result.Target);
        Assert.True(result.Moves);
    }

    [Fact]
    public void Plan_MoreFoldersThanTheFileHas_StaysInsideTheMusicFolder()
    {
        var plan = RenamePlanner.Plan("a/b/c/d/{title}", [Source("a.flac", "Tide")]);

        var result = Assert.Single(plan.Results);
        Assert.Equal(Path.Combine(_root, "a", "b", "c", "d", "Tide.flac"), result.Target);
        Assert.True(RenamePlanner.IsInside(result.Target, _root));
    }

    [Fact]
    public void Plan_DotDot_StaysInsideTheMusicFolder()
    {
        var plan = RenamePlanner.Plan("../../../{title}", [Source("a.flac", "Tide")]);

        var result = Assert.Single(plan.Results);
        Assert.True(plan.Error != null || RenamePlanner.IsInside(result.Target, _root));
    }

    [Fact]
    public void Plan_EmptyTagOutsideBrackets_KeepsTheName()
    {
        var plan = RenamePlanner.Plan("{catalognumber} - {title}", [Source("a.flac", "Tide")]);

        var result = Assert.Single(plan.Results);
        Assert.True(result.Blocked);
        Assert.Equal(["CATALOGNUMBER"], result.Needs);
        Assert.Equal(result.Target, Path.Combine(_root, "Moon Band", "Orbits", "a.flac"));
        Assert.Equal(0, plan.Count);
    }

    [Fact]
    public void Plan_BlankName_IsRefused()
    {
        var plan = RenamePlanner.Plan("{title}", [Source("a.flac", "...")]);

        Assert.Equal(RenamePlanner.NoName, plan.Error);
        Assert.Equal(0, plan.Count);
    }

    [Fact]
    public void Plan_TwoFilesOneName_IsRefused()
    {
        var plan = RenamePlanner.Plan("{album}", [Source("a.flac", "Tide"), Source("b.flac", "Moon")]);

        Assert.Equal(RenamePlanner.SameName, plan.Error);
    }

    [Fact]
    public void Plan_NameOfAFileAlreadyThere_IsRefused()
    {
        System.IO.File.WriteAllText(Path.Combine(_root, "Moon Band", "Orbits", "01 - Tide.flac"), "another file");

        var plan = RenamePlanner.Plan("{track} - {title}", [Source("a.flac", "Tide")]);

        Assert.Equal(RenamePlanner.SameName, plan.Error);
    }

    [Fact]
    public void Plan_CharactersANameCannotHave_InTheTemplatesOwnText_BecomeDashes()
    {
        var plan = RenamePlanner.Plan("C:/{title}?", [Source("a.flac", "Tide")]);

        var result = Assert.Single(plan.Results);
        Assert.Equal("Tide-.flac", result.Name);
        Assert.Equal("C-", result.Folder);
        Assert.True(RenamePlanner.IsInside(result.Target, _root));
    }

    [Fact]
    public void Plan_TrailingDotsAndSpaces_Go()
    {
        var plan = RenamePlanner.Plan("{title}", [Source("a.flac", "Tide. ")]);

        Assert.Equal("Tide.flac", Assert.Single(plan.Results).Name);
    }

    [Fact]
    public void Plan_LongName_FitsIn255Bytes()
    {
        var plan = RenamePlanner.Plan("{title}", [Source("a.flac", new string('ö', 300))]);

        Assert.True(System.Text.Encoding.UTF8.GetByteCount(Assert.Single(plan.Results).Name) <= 255);
    }
}
