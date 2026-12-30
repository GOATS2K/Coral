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

    public static TheoryData<int> ReadCases => new(Enumerable.Range(0, Cases["read"]!.AsArray().Count));
    public static TheoryData<int> WriteCases => new(Enumerable.Range(0, Cases["write"]!.AsArray().Count));
    public static TheoryData<int> CaseCases => new(Enumerable.Range(0, Cases["case"]!.AsArray().Count));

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
            Assert.Equal(c["values"]!.AsArray().Select(v => v?.GetValue<string>()), result.Values!);
    }

    [Theory]
    [MemberData(nameof(WriteCases))]
    public void Write_MatchesTheSharedCases(int index)
    {
        var c = Cases["write"]![index]!;

        var result = TagTemplate.Write(c["template"]!.GetValue<string>(), FileOf(c));

        Assert.Equal(c["empty"]!.AsArray().Select(e => e!.GetValue<string>()), result.Empty);
        if (c["name"] is { } name)
            Assert.Equal((name.GetValue<string>(), c["folder"]?.GetValue<string>()), (result.Name, result.Folder));
    }

    [Theory]
    [InlineData("{track} - {title}", null)]
    [InlineData("{album}/{title}", null)]
    [InlineData(@"{album}\{title}", null)]
    [InlineData("{album}//{title}", "The template gives no folder name.")]
    [InlineData("/{title}", "The template gives no folder name.")]
    [InlineData("../{title}", "The template gives no folder name.")]
    [InlineData("{track", "A { has no }.")]
    [InlineData("track}", "A } has no {.")]
    [InlineData("{} {title}", "A {} has no tag name.")]
    [InlineData("{? - }{title}", "A {} has no tag name.")]
    [InlineData("{album?/}{title}", null)]
    [InlineData("{album?/}/{title}", "The template gives no folder name.")]
    public void WriteError_SaysWhatIsWrongWithATemplate(string template, string? error) =>
        Assert.Equal(error, TagTemplate.WriteError(template));

    [Theory]
    [MemberData(nameof(CaseCases))]
    public void ApplyCase_MatchesTheSharedCases(int index)
    {
        var c = Cases["case"]![index]!;
        var to = Enum.Parse<TagCase>(c["case"]!.GetValue<string>(), ignoreCase: true);

        Assert.Equal(c["out"]!.GetValue<string>(), TagTemplate.ApplyCase(c["text"]!.GetValue<string>(), to));
    }

    [Theory]
    [InlineData("{track? - }{title}", false)]
    [InlineData("{album?}/{title}", true)]
    [InlineData("{album?/}{title}", true)]
    public void HasFolder_AlsoInAnOptionalPart(string template, bool folder) => Assert.Equal(folder, TagTemplate.HasFolder(template));
}
