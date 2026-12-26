using System.Reflection;
using System.Reflection.Emit;
using Coral.Configuration.Models;
using Coral.Services.LastFm;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>The signature of a request to Last.fm, and which key Coral uses.</summary>
public class LastFmTests
{
    /// <summary>md5("api_keykartist[10]A & Öartist[1]Bartist[2]Cmethodtrack.scrobbleskssecret"), made with Python's hashlib.</summary>
    [Fact]
    public void Signature_SortsTheFieldsInAsciiOrder()
    {
        var fields = new Dictionary<string, string>
        {
            ["method"] = "track.scrobble", ["api_key"] = "k", ["artist[1]"] = "B", ["artist[10]"] = "A & Ö", ["artist[2]"] = "C", ["sk"] = "s",
        };
        Assert.Equal("041fce4ba0bf2b2b09ae83df08241ed7", LastFmClient.Signature(fields, "secret"));
    }

    private static Assembly Build(params (string Key, string Value)[] metadata)
    {
        var build = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Release"), AssemblyBuilderAccess.Run);
        foreach (var (key, value) in metadata)
            build.SetCustomAttribute(new CustomAttributeBuilder(typeof(AssemblyMetadataAttribute).GetConstructor([typeof(string), typeof(string)])!, [key, value]));
        return build;
    }

    [Fact]
    public void TheConfiguredKeyWins_ThenTheReleases_ElseNone()
    {
        var release = Build(("LastFmApiKey", "ours"), ("LastFmSharedSecret", "our-secret"));
        var mine = LastFmKey.Of(new LastFmSettings { ApiKey = "mine", SharedSecret = "my-secret" }, release);
        Assert.Equal(("mine", "my-secret"), (mine.ApiKey, mine.SharedSecret));
        // Half a key is none: a key and another account's secret never mix.
        var half = LastFmKey.Of(new LastFmSettings { ApiKey = "mine" }, release);
        Assert.Equal(("ours", "our-secret"), (half.ApiKey, half.SharedSecret));
        Assert.True(LastFmKey.Of(null, release).Exists);
        Assert.False(LastFmKey.Of(new LastFmSettings(), Build()).Exists);
    }
}
