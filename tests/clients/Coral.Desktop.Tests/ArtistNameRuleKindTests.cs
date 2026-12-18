using System.Net;
using Coral.Desktop.Api;

namespace Coral.Desktop.Tests;

/// <summary>The real client reads the server's artist name rules: a kind this app doesn't know reads as NeverSplit.</summary>
public class ArtistNameRuleKindTests
{
    private static readonly Guid MergeId = Guid.NewGuid(), NewId = Guid.NewGuid(), NoSplitId = Guid.NewGuid();

    [Fact]
    public async Task AnUnknownKindReadsAsNeverSplitAndTheListLoads()
    {
        var api = new CoralApi(new Uri("http://203.0.113.5:5036/"), new Tokens("token", null), _ => { }, () => { }, new RulesHandler());

        var rules = (await api.ArtistNames()).Done.ToDictionary(r => r.Id, r => r.Kind);

        Assert.Equal(3, rules.Count);
        Assert.Equal(ArtistNameRuleKind.Merge, rules[MergeId]);
        Assert.Equal(ArtistNameRuleKind.NeverSplit, rules[NewId]);
        Assert.Equal(ArtistNameRuleKind.NeverSplit, rules[NoSplitId]);
    }

    private sealed class RulesHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.RequestUri!.AbsolutePath switch
            {
                "/api/artists/name-suggestions" => """{"count":0,"spellings":[],"creditedTogether":[]}""",
                "/api/artists/merges" => $$"""
                    [
                      {"id":"{{MergeId}}","kind":"Merge","artistId":null,"name":"DJ Marky","mergedNames":["Dj Marky"],"createdAt":"2026-12-15T12:00:00Z"},
                      {"id":"{{NewId}}","kind":"SomethingNew","artistId":null,"name":"Kano","mergedNames":[],"createdAt":"2026-12-14T12:00:00Z"},
                      {"id":"{{NoSplitId}}","kind":"NoSplit","artistId":null,"name":"Chase & Status","mergedNames":[],"createdAt":"2026-12-13T12:00:00Z"}
                    ]
                    """,
                _ => null,
            };
            return Task.FromResult(body is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
        }
    }
}
