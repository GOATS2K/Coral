using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using NSubstitute;
using Velopack;
using Velopack.Logging;

namespace Coral.Desktop.Tests;

/// <summary>Settings › Updates (task 438): the controller's states, the signed feed, the texts and the resume after a restart.</summary>
public class UpdateTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("coral-update-tests-").FullName;

    public void Dispose()
    {
        try
        {
            if (!OperatingSystem.IsWindows())
                foreach (var d in Directory.EnumerateDirectories(_dir, "*", SearchOption.AllDirectories))
                    File.SetUnixFileMode(d, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            Directory.Delete(_dir, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // MARK: The feed's signature

    /// <summary>A key pair: the base64 SubjectPublicKeyInfo the app holds, and the private key that signs feeds.</summary>
    private sealed record KeyPair(string Public, ECDsa Private);

    private static KeyPair NewKey()
    {
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return new KeyPair(key.ExportSubjectPublicKeyInfoPem(), key);
    }

    private static byte[] Sign(KeyPair key, byte[] data) =>
        key.Private.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

    /// <summary>
    /// macOS checks the downloaded app's signature before it installs it. Velopack's package holds the bundle's content
    /// in lib/app and its links as files, so the bundle is put together first. Links need a right on Windows.
    /// </summary>
    [Fact]
    public void AMacUpdateIsABundleWithItsLinksAgain()
    {
        if (OperatingSystem.IsWindows()) return;
        var content = Path.Combine(_dir, "lib", "app", "Contents");
        Directory.CreateDirectory(Path.Combine(content, "MacOS"));
        Directory.CreateDirectory(Path.Combine(content, "Resources", "app", "licenses"));
        File.WriteAllText(Path.Combine(content, "MacOS", "Coral.Desktop"), "the app");
        File.WriteAllText(Path.Combine(content, "Resources", "app", "appsettings.json"), "{}");
        File.WriteAllText(Path.Combine(content, "MacOS", "appsettings.json.__symlink"), "../Resources/app/appsettings.json");
        // A folder's link ends in a slash there; the signature has it without one.
        File.WriteAllText(Path.Combine(content, "MacOS", "licenses.__symlink"), "../Resources/app/licenses/");

        var app = VelopackUpdater.RestoreBundle(_dir);

        Assert.Equal(Path.Combine(_dir, "Coral.app"), app);
        var macos = Path.Combine(app!, "Contents", "MacOS");
        Assert.Equal(["Coral.Desktop", "appsettings.json", "licenses"], Directory.GetFileSystemEntries(macos).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("../Resources/app/appsettings.json", new FileInfo(Path.Combine(macos, "appsettings.json")).LinkTarget);
        Assert.Equal("../Resources/app/licenses", new DirectoryInfo(Path.Combine(macos, "licenses")).LinkTarget);
        Assert.Equal("{}", File.ReadAllText(Path.Combine(macos, "appsettings.json")));
    }

    [Fact]
    public void AMacUpdateWithoutAnAppIsNoBundle()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "lib", "app"));
        Assert.Null(VelopackUpdater.RestoreBundle(_dir));
    }

    [Fact]
    public void ASignatureVerifiesOnlyWithItsKeyAndData()
    {
        var key = NewKey();
        var other = NewKey();
        var data = "feed"u8.ToArray();
        var signature = Sign(key, data);
        Assert.True(UpdateKey.Verify(key.Public, data, signature));
        Assert.False(UpdateKey.Verify(key.Public, "feeD"u8.ToArray(), signature));
        Assert.False(UpdateKey.Verify(other.Public, data, signature));
        Assert.False(UpdateKey.Verify("not a key", data, signature));
        Assert.False(UpdateKey.Verify(key.Public, data, [1, 2, 3]));
        // The current key or the spare.
        Assert.True(UpdateKey.Verify([other.Public, key.Public], data, signature));
        Assert.False(UpdateKey.Verify([], data, signature));
    }

    /// <summary>
    /// The release job's way: a P-256 key from openssl genpkey (PKCS#8 PEM), the public key as SubjectPublicKeyInfo
    /// PEM, and openssl dgst's DER signature (Packaging/sign-feed.sh), which the app must accept.
    /// </summary>
    [Fact]
    public void ASignatureMadeByOpensslVerifies()
    {
        if (!Openssl("version", out _)) return; // no openssl on this machine (CI's runners have it)
        var key = Path.Combine(_dir, "feed-key.pem");
        var pub = Path.Combine(_dir, "feed-key.pub.pem");
        var feed = Path.Combine(_dir, "releases.desktop-linux-x64.json");
        var sig = feed + ".sig";
        File.WriteAllText(feed, "{\"Assets\":[]}");
        Assert.True(Openssl($"genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 -pkeyopt ec_param_enc:named_curve -out {key}", out var e1), e1);
        Assert.StartsWith("-----BEGIN PRIVATE KEY-----", File.ReadAllText(key));
        Assert.True(Openssl($"pkey -in {key} -pubout -out {pub}", out var e2), e2);
        Assert.True(Openssl($"dgst -sha256 -sign {key} -out {sig} {feed}", out var e3), e3);
        var publicKey = File.ReadAllText(pub);
        Assert.StartsWith("-----BEGIN PUBLIC KEY-----", publicKey);
        Assert.True(UpdateKey.Verify(publicKey, File.ReadAllBytes(feed), File.ReadAllBytes(sig)));
        Assert.False(UpdateKey.Verify(publicKey, "{}"u8.ToArray(), File.ReadAllBytes(sig)));
        Assert.Matches("^[0-9a-f]{16}$", UpdateKey.Fingerprint([publicKey]));
        // CI's test key goes in as the PEM's base64 body (an MSBuild property can't hold its lines).
        var body = string.Concat(publicKey.Split('\n').Where(l => l.Length > 0 && !l.StartsWith("-----", StringComparison.Ordinal)));
        Assert.True(UpdateKey.Verify(UpdateKey.Pem(body), File.ReadAllBytes(feed), File.ReadAllBytes(sig)));
    }

    private static bool Openssl(string args, out string output)
    {
        try
        {
            var start = new System.Diagnostics.ProcessStartInfo("openssl", args) { RedirectStandardError = true, RedirectStandardOutput = true };
            using var p = System.Diagnostics.Process.Start(start)!;
            output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit();
            return p.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            output = e.Message;
            return false;
        }
    }

    [Fact]
    public void ThisBuildHasTheReleaseKeys()
    {
        // The test build has no CoralUpdateKey: the release keys, current first.
        Assert.Equal(UpdateKey.Release, UpdateKey.Current);
        Assert.Equal("none", UpdateKey.Fingerprint([]));
        Assert.Equal("b8de01e526c5dec5", UpdateKey.Fingerprint(UpdateKey.Current));
    }

    /// <summary>Writes releases.&lt;channel&gt;.json with one full and one delta package (and the files), signed with <paramref name="key"/>.</summary>
    private string Feed(string channel, string version, KeyPair? key, bool tamper = false)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_dir, $"feed-{Guid.NewGuid():N}")).FullName;
        var package = Encoding.UTF8.GetBytes($"the package of {version}");
        var full = $"CoralDesktop-{version}-{channel}-full.nupkg";
        File.WriteAllBytes(Path.Combine(folder, full), package);
        File.WriteAllBytes(Path.Combine(folder, $"CoralDesktop-{version}-{channel}-delta.nupkg"), package);
        var json = JsonSerializer.SerializeToUtf8Bytes(new
        {
            Assets = new object[]
            {
                new { PackageId = "CoralDesktop", Version = version, Type = "Full", FileName = full,
                    SHA1 = Convert.ToHexString(SHA1.HashData(package)), SHA256 = Convert.ToHexString(SHA256.HashData(package)),
                    Size = package.Length, NotesMarkdown = "* Added updates in the app" },
                new { PackageId = "CoralDesktop", Version = version, Type = "Delta", FileName = $"CoralDesktop-{version}-{channel}-delta.nupkg",
                    SHA1 = "", SHA256 = "", Size = package.Length, NotesMarkdown = "" },
            },
        });
        var feed = Path.Combine(folder, GitHubFeedReader.FeedName(channel));
        File.WriteAllBytes(feed, json);
        if (key is not null)
        {
            var signature = Sign(key, json);
            File.WriteAllBytes(feed + ".sig", signature);
        }
        if (tamper) File.WriteAllBytes(feed, json.Concat(" "u8.ToArray()).ToArray());
        return folder;
    }

    private sealed class NoLog : IVelopackLogger
    {
        public void Log(VelopackLogLevel logLevel, string? message, Exception? exception) { }
    }

    [Fact]
    public async Task ASignedFeedGivesItsFullPackagesOnly()
    {
        var key = NewKey();
        var source = new CoralReleaseSource(new FolderFeedReader(Feed("desktop-linux-x64", "2.2.0", key)), [key.Public], new HttpClient(), "desktop-linux-x64");
        var feed = await source.GetReleaseFeed(new NoLog(), "CoralDesktop", "desktop-linux-x64");
        var asset = Assert.Single(feed.Assets);
        Assert.Equal("2.2.0", asset.Version.ToString());
        Assert.Equal(VelopackAssetType.Full, asset.Type);

        var target = Path.Combine(_dir, "download.nupkg");
        var progress = new List<int>();
        await source.DownloadReleaseEntry(new NoLog(), asset, target, progress.Add);
        Assert.Equal("the package of 2.2.0", File.ReadAllText(target));
        Assert.Equal(100, progress[^1]);
    }

    [Theory]
    [InlineData("unsigned")]
    [InlineData("other key")]
    [InlineData("changed")]
    public async Task AFeedWithoutAValidSignatureFailsTheCheck(string how)
    {
        var key = NewKey();
        var folder = how switch
        {
            "unsigned" => Feed("desktop-linux-x64", "2.2.0", null),
            "other key" => Feed("desktop-linux-x64", "2.2.0", NewKey()),
            _ => Feed("desktop-linux-x64", "2.2.0", key, tamper: true),
        };
        var source = new CoralReleaseSource(new FolderFeedReader(folder), [key.Public], new HttpClient(), "desktop-linux-x64");
        await Assert.ThrowsAsync<FeedSignatureException>(() => source.GetReleaseFeed(new NoLog(), "CoralDesktop", "desktop-linux-x64"));
    }

    /// <summary>A correctly signed feed of another platform, renamed to this one's, or of another app, is refused.</summary>
    [Fact]
    public async Task ASignedFeedForAnotherPlatformOrAppIsRefused()
    {
        var key = NewKey();
        var windows = Feed("desktop-win-x64", "2.2.0", key);
        File.Move(Path.Combine(windows, "releases.desktop-win-x64.json"), Path.Combine(windows, "releases.desktop-linux-x64.json"));
        File.Move(Path.Combine(windows, "releases.desktop-win-x64.json.sig"), Path.Combine(windows, "releases.desktop-linux-x64.json.sig"));
        var source = new CoralReleaseSource(new FolderFeedReader(windows), [key.Public], new HttpClient(), "desktop-linux-x64");
        await Assert.ThrowsAsync<FeedMismatchException>(() => source.GetReleaseFeed(new NoLog(), "CoralDesktop", "desktop-linux-x64"));

        // Velopack asking for another channel (an install of another platform's package) is refused too.
        var linux = new CoralReleaseSource(new FolderFeedReader(Feed("desktop-linux-x64", "2.2.0", key)), [key.Public], new HttpClient(), "desktop-linux-x64");
        await Assert.ThrowsAsync<FeedMismatchException>(() => linux.GetReleaseFeed(new NoLog(), "CoralDesktop", "desktop-win-x64"));

        // Another app's package, signed with the same key.
        var other = Feed("desktop-linux-x64", "2.2.0", null);
        var feed = Path.Combine(other, "releases.desktop-linux-x64.json");
        var json = File.ReadAllText(feed).Replace("\"PackageId\":\"CoralDesktop\"", "\"PackageId\":\"CoralServer\"");
        File.WriteAllText(feed, json);
        File.WriteAllBytes(feed + ".sig", Sign(key, File.ReadAllBytes(feed)));
        var otherSource = new CoralReleaseSource(new FolderFeedReader(other), [key.Public], new HttpClient(), "desktop-linux-x64");
        await Assert.ThrowsAsync<FeedMismatchException>(() => otherSource.GetReleaseFeed(new NoLog(), "CoralDesktop", "desktop-linux-x64"));
    }

    /// <summary>Feeds of several releases.</summary>
    private sealed class ManyFeeds(params string[] folders) : IFeedReader
    {
        public async Task<IReadOnlyList<SignedFeed>> Feeds(string channel, CancellationToken cancellationToken)
        {
            var all = new List<SignedFeed>();
            foreach (var folder in folders) all.AddRange(await new FolderFeedReader(folder).Feeds(channel, cancellationToken));
            return all;
        }
    }

    /// <summary>After a key is replaced, older releases' feeds no longer verify: they are skipped, and the newer ones still count.</summary>
    [Fact]
    public async Task FeedsNoKeyVerifiesAreSkippedWhenAnotherCounts()
    {
        var dropped = NewKey();
        var current = NewKey();
        var reader = new ManyFeeds(Feed("desktop-linux-x64", "2.3.0", current), Feed("desktop-linux-x64", "2.1.0", dropped),
            Feed("desktop-linux-x64", "2.0.0", null));
        var source = new CoralReleaseSource(reader, [current.Public], new HttpClient(), "desktop-linux-x64");
        var asset = Assert.Single((await source.GetReleaseFeed(new NoLog(), "CoralDesktop", "desktop-linux-x64")).Assets);
        Assert.Equal("2.3.0", asset.Version.ToString());

        // None counts: the check fails.
        var none = new CoralReleaseSource(new ManyFeeds(Feed("desktop-linux-x64", "2.1.0", dropped)), [current.Public], new HttpClient(), "desktop-linux-x64");
        await Assert.ThrowsAsync<FeedSignatureException>(() => none.GetReleaseFeed(new NoLog(), "CoralDesktop", "desktop-linux-x64"));
    }

    [Fact]
    public async Task AFolderWithoutTheChannelsFeedHasNoUpdate()
    {
        var key = NewKey();
        var source = new CoralReleaseSource(new FolderFeedReader(Feed("desktop-win-x64", "2.2.0", key)), [key.Public], new HttpClient(), "desktop-linux-x64");
        Assert.Empty((await source.GetReleaseFeed(new NoLog(), "CoralDesktop", "desktop-linux-x64")).Assets);
        Assert.StartsWith("desktop-", CoralReleaseSource.ChannelForThisApp);
    }

    // MARK: GitHub's releases

    /// <summary>Answers GitHub's releases list and the asset URLs in it.</summary>
    private sealed class FakeGitHub(Dictionary<string, byte[]> files) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            Asked.Add(url);
            return Task.FromResult(files.TryGetValue(url, out var body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static object Release(string tag, bool prerelease, params string[] assets) => new
    {
        tag_name = tag,
        body = $"* Notes of {tag}",
        draft = false,
        prerelease,
        assets = assets.Select(a => new { name = a, browser_download_url = $"https://github.com/GOATS2K/Coral/releases/download/{tag}/{a}" }),
    };

    [Theory]
    [InlineData(false, new[] { "v2.2.0" })]
    [InlineData(true, new[] { "v2.3.0-beta.1", "v2.2.0" })]
    public async Task GitHubGivesDesktopsFeedOfEachReleaseAndSkipsTheServerZips(bool prerelease, string[] expected)
    {
        var channel = "desktop-linux-x64";
        var feed = GitHubFeedReader.FeedName(channel);
        var releases = JsonSerializer.SerializeToUtf8Bytes(new[]
        {
            Release("v2.3.0-beta.1", true, feed, feed + ".sig", "coral-v2.3.0-beta.1-linux-amd64.zip"),
            Release("v2.2.0", false, "coral-v2.2.0-linux-amd64.zip", feed, feed + ".sig", "CoralDesktop-2.2.0-desktop-linux-x64-full.nupkg"),
            Release("v2.1.0", false, "coral-v2.1.0-linux-amd64.zip"),
        });
        var files = new Dictionary<string, byte[]> { [GitHubFeedReader.Releases.ToString()] = releases };
        foreach (var tag in new[] { "v2.3.0-beta.1", "v2.2.0" })
        {
            files[$"https://github.com/GOATS2K/Coral/releases/download/{tag}/{feed}"] = Encoding.UTF8.GetBytes(tag);
            files[$"https://github.com/GOATS2K/Coral/releases/download/{tag}/{feed}.sig"] = [1];
        }
        var github = new FakeGitHub(files);
        var feeds = await new GitHubFeedReader(new HttpClient(github), prerelease).Feeds(channel, CancellationToken.None);
        Assert.Equal(expected, feeds.Select(f => f.Origin));
        Assert.DoesNotContain(github.Asked, u => u.EndsWith(".zip", StringComparison.Ordinal));
        var stable = feeds.Single(f => f.Origin == "v2.2.0");
        Assert.Equal("https://github.com/GOATS2K/Coral/releases/download/v2.2.0/CoralDesktop-2.2.0-desktop-linux-x64-full.nupkg",
            stable.Locate("CoralDesktop-2.2.0-desktop-linux-x64-full.nupkg"));
        Assert.Null(stable.Locate("CoralDesktop-2.3.0-desktop-linux-x64-full.nupkg"));
        Assert.Equal("* Notes of v2.2.0", stable.Notes);
    }

    [Theory]
    [InlineData("2.0.0", false)]
    [InlineData("2.0.0-beta.1", true)]
    [InlineData("2.0.0+4e4eeea", false)]
    [InlineData("2.0.0-rc.2+4e4eeea", true)]
    public void APreReleaseAlsoGetsPreReleases(string version, bool prerelease) =>
        Assert.Equal(prerelease, VelopackUpdater.Prerelease(version));

    [Fact]
    public void TestBuildsNeverUpdate() => Assert.Equal("a debug build", VelopackUpdater.Off(["key"]));

    // MARK: Where it installs

    [Fact]
    public void ThePlaceMustBeWritable()
    {
        if (OperatingSystem.IsWindows() || Environment.UserName == "root") return;
        var folder = Directory.CreateDirectory(Path.Combine(_dir, "apps")).FullName;
        var appImage = Path.Combine(folder, "Coral.AppImage");
        File.WriteAllText(appImage, "");
        Assert.Equal(UpdatePlace.Writable, VelopackUpdater.PlaceOf(appImage, mac: false));

        // An AppImage owned by another user: it can't be written.
        File.SetUnixFileMode(appImage, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        Assert.Equal(UpdatePlace.ReadOnly, VelopackUpdater.PlaceOf(appImage, mac: false));
        File.SetUnixFileMode(appImage, UnixFileMode.UserRead | UnixFileMode.UserWrite);

        // A read-only folder.
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        Assert.Equal(UpdatePlace.ReadOnly, VelopackUpdater.PlaceOf(appImage, mac: false));
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        Assert.Equal(UpdatePlace.Translocated,
            VelopackUpdater.PlaceOf("/private/var/folders/x/T/AppTranslocation/1234/d/Coral.app", mac: true));
        Assert.Equal(UpdatePlace.ReadOnly, VelopackUpdater.PlaceOf(null, mac: false));
    }

    /// <summary>Ubuntu makes new folders writable for the user's group: beta 2 then refused the update folder it had made.</summary>
    [Fact]
    public void OnLinuxOnlyTheUserCanUseTheUpdateFolder()
    {
        if (!OperatingSystem.IsLinux()) return;
        const UnixFileMode onlyTheUser = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        var folder = Path.Combine(TestTemp.Root, "update-folder", Guid.NewGuid().ToString("N"), "updates");
        Assert.Equal(onlyTheUser, File.GetUnixFileMode(LinuxUpdateFolder.Make(folder)));

        File.SetUnixFileMode(folder, onlyTheUser | UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead);
        Assert.Equal(onlyTheUser, File.GetUnixFileMode(LinuxUpdateFolder.Make(folder)));
    }

    [Fact]
    public void ADiskFullErrorIsKnown()
    {
        Assert.True(VelopackUpdater.IsDiskFull(new IOException("full", 28)));
        Assert.True(VelopackUpdater.IsDiskFull(new IOException("full", unchecked((int)0x80070070))));
        Assert.False(VelopackUpdater.IsDiskFull(new IOException("gone")));
    }

    // MARK: Texts

    [Fact]
    public void TheNotesAreTheReleasesListItems()
    {
        const string generated = """
            ## What's Changed
            * Release Coral Desktop packages with the built-in server by @GOATS2K in https://github.com/GOATS2K/Coral/pull/281
            * Fixed **signing in** to the [web app](https://example.com) by @kiruna-bot[bot] in https://github.com/GOATS2K/Coral/pull/290

            **Full Changelog**: https://github.com/GOATS2K/Coral/compare/v2.1.0...v2.2.0
            """;
        var section = Assert.Single(UpdateText.Notes(generated));
        Assert.Equal("What’s new", section.Title);
        Assert.Equal(["Release Coral Desktop packages with the built-in server", "Fixed signing in to the web app"], section.Items);
        Assert.Empty(UpdateText.Notes(""));
        Assert.Equal(8, Assert.Single(UpdateText.Notes(string.Join("\n", Enumerable.Range(1, 12).Select(i => $"- Item {i}")))).Items.Count);
    }

    [Fact]
    public void HandWrittenNotesGiveTheirWhatsNewItems()
    {
        const string handWritten = """
            # Coral 2.1.0-beta.1

            The first beta of Coral Desktop.

            ## What’s new
            - **Coral Desktop** checks for updates and installs them. See [the README](https://example.com).
            - Settings shows *what is new*.

            ## Fixed
            - Fixed `scans` that stopped.
            """;
        Assert.Equal(["Coral Desktop checks for updates and installs them. See the README.", "Settings shows what is new."],
            Assert.Single(UpdateText.Notes(handWritten)).Items);
        Assert.Equal(["One"], Assert.Single(UpdateText.Notes("## What's new\n* One\n\n## Other\n* Two")).Items);
    }

    /// <summary>The notes of a real release: only its features and bug fixes, not the tables or "Good to know".</summary>
    [Fact]
    public void FeaturesAndBugFixesAreTheirOwnSections()
    {
        var notes = UpdateText.Notes(File.ReadAllText(Path.Combine(SettingsVersionTests.RepoRoot(), "docs", "releases", "v2.1.0-beta.2.md")));
        Assert.Equal(["Features", "Bug fixes"], notes.Select(n => n.Title));
        Assert.All(notes, n => Assert.InRange(n.Items.Count, 1, 8));
        Assert.All(notes[1].Items, i => Assert.StartsWith("Fixed", i));
        Assert.DoesNotContain(notes.SelectMany(n => n.Items), i => i.Contains("AppImage") || i.Contains('['));

        // A section with nothing in it isn't shown.
        Assert.Equal(["Bug fixes"], UpdateText.Notes("## Features\n\n## Bug fixes\n- Fixed one").Select(n => n.Title));
    }

    /// <summary>"**Windows:** Added …" shows only on Windows, without the name. The 8 items are counted after that.</summary>
    [Fact]
    public void ItemsForAnotherSystemAreLeftOut()
    {
        var others = string.Join("\n", Enumerable.Range(1, 8).Select(i => $"- **Linux:** Added {i}"));
        var notes = $"## Features\n{others}\n- **Windows:** Added buttons\n- **Mac:** Added a menu bar\n- Added a setting: Windows: and Mac";

        Assert.Equal(["Added buttons", "Added a setting: Windows: and Mac"], Assert.Single(UpdateText.Notes(notes, "Windows")).Items);
        Assert.Equal(["Added a menu bar", "Added a setting: Windows: and Mac"], Assert.Single(UpdateText.Notes(notes, "Mac")).Items);
        Assert.Equal("Linux: Added 1", Assert.Single(UpdateText.Notes(notes)).Items[0]);
        // Nothing for this system: no notes, and not the rest of the page.
        Assert.Empty(UpdateText.Notes("## Features\n- **Mac:** Added a menu bar\n\n## Good to know\n- Read this", "Linux"));
        Assert.Contains(UpdateText.ThisSystem, new[] { "Windows", "Mac", "Linux" });
    }

    [Fact]
    public void LastCheckedSaysTodayOrTheDay()
    {
        var now = new DateTimeOffset(2026, 12, 22, 18, 0, 0, TimeSpan.FromHours(1));
        Assert.Equal("Last checked today at 09:12.", UpdateText.LastChecked(new DateTimeOffset(2026, 12, 22, 8, 12, 0, TimeSpan.Zero), now));
        Assert.Equal("Last checked 21 Dec.", UpdateText.LastChecked(new DateTimeOffset(2026, 12, 21, 8, 12, 0, TimeSpan.Zero), now));
        Assert.Equal("", UpdateText.LastChecked(null, now));
        Assert.Equal("41% · 46 MB of 112 MB", UpdateText.Downloading(41, 112_000_000));
    }

    [Theory]
    [InlineData(null, null, true)]
    [InlineData("false", null, false)]
    [InlineData(null, """{ "UpdateCheck": { "Enabled": false } }""", false)]
    [InlineData(null, """{ "UpdateCheck": { "Enabled": true } }""", true)]
    [InlineData("true", """{ "UpdateCheck": { "Enabled": false } }""", true)]
    [InlineData(null, "not json", true)]
    public void UpdateCheckEnabledTurnsTheDailyCheckOff(string? variable, string? config, bool daily) =>
        Assert.Equal(daily, UpdateSettings.DailyCheck(variable, config));

    // MARK: The controller

    private sealed class FakeUpdater : IUpdater
    {
        public string Current { get; init; } = "2.1.0";
        public string? OffReason { get; init; }
        public Func<UpdateRelease?> Found { get; set; } = () => null;
        public UpdatePlace Where { get; set; } = UpdatePlace.Writable;
        public long? Free { get; set; } = 10_000_000_000;
        public Func<Action<int>, CancellationToken, Task> Downloading { get; set; } = (p, _) => { p(50); p(100); return Task.CompletedTask; };
        public int Checks { get; private set; }
        public int Installs { get; private set; }

        public Task<UpdateRelease?> Check(CancellationToken cancellationToken)
        {
            Checks++;
            return Task.FromResult(Found());
        }

        public UpdatePlace Place() => Where;
        public long? FreeBytes() => Free;
        public Task Download(Action<int> progress, CancellationToken cancellationToken) => Downloading(progress, cancellationToken);
        public void InstallOnExit(bool restart = true) => Installs++;
    }

    private static readonly UpdateRelease Next = new("2.2.0", 112_000_000, "* Added updates in the app");

    private sealed record Run(UpdateController Controller, UpdatesViewModel View, List<UpdateRelease> Restarts, List<string> Opened);

    private static Run Start(FakeUpdater updater, UpdateControllerOptions? options = null)
    {
        var view = new UpdatesViewModel();
        var restarts = new List<UpdateRelease>();
        var opened = new List<string>();
        var controller = new UpdateController(view, updater, (options ?? new UpdateControllerOptions { Daily = false }) with
        {
            Restart = restarts.Add,
            OpenRelease = opened.Add,
            Log = _ => { },
        });
        return new Run(controller, view, restarts, opened);
    }

    private static async Task Until(Func<bool> done)
    {
        var end = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!done() && DateTime.UtcNow < end) await Task.Delay(10);
        Assert.True(done());
    }

    [Fact]
    public async Task OffCopiesSayItAndNeverCheck()
    {
        var updater = new FakeUpdater { OffReason = "a debug build" };
        var run = Start(updater, new UpdateControllerOptions { Daily = true, FirstCheck = TimeSpan.Zero });
        await run.Controller.Settled();
        Assert.Equal(UpdateState.Off, run.View.State);
        Assert.Equal("This copy of Coral doesn’t update itself.", run.View.Line);
        Assert.False(run.View.HasPill);
        run.Controller.Pill();
        await run.Controller.Settled();
        Assert.Equal(0, updater.Checks);
        await run.Controller.DisposeAsync();
    }

    [Fact]
    public async Task CheckingFindsNothingThenAnUpdate()
    {
        var updater = new FakeUpdater();
        var run = Start(updater);
        Assert.Equal(UpdateState.Idle, run.View.State);
        Assert.Equal("Check now", run.View.PillLabel);

        run.Controller.Pill();
        await run.Controller.Settled();
        Assert.Equal(UpdateState.UpToDate, run.View.State);
        Assert.Equal("Coral is up to date.", run.View.Line);
        Assert.Equal("Coral 2.1.0", run.View.Title);

        updater.Found = () => Next;
        run.Controller.Pill();
        await run.Controller.Settled();
        Assert.Equal(UpdateState.Available, run.View.State);
        Assert.Equal("Coral 2.2.0 is available", run.View.Title);
        Assert.Equal("112 MB to download.", run.View.Line);
        Assert.Equal(["Added updates in the app"], Assert.Single(run.View.Notes).Items);
        Assert.True(run.View.HasNotice);
        await run.Controller.DisposeAsync();
    }

    [Fact]
    public async Task DownloadThenRestartOnlyWhenAsked()
    {
        var updater = new FakeUpdater { Found = () => Next };
        var run = Start(updater);
        run.Controller.Check();
        await run.Controller.Settled();
        Assert.Equal(0, updater.Installs);

        run.Controller.Pill(); // Download
        await Until(() => run.View.State == UpdateState.Ready);
        Assert.Equal("Coral 2.2.0 is ready", run.View.Title);
        Assert.Equal("Restart Coral to finish the update.", run.View.Line);
        Assert.Equal("Restart", run.View.PillLabel);
        Assert.Equal(0, updater.Installs);
        Assert.Empty(run.Restarts);

        // A check while it is ready changes nothing.
        run.Controller.Check();
        await run.Controller.Settled();
        Assert.Equal(UpdateState.Ready, run.View.State);

        run.Controller.Pill(); // Restart
        await run.Controller.Settled();
        Assert.Equal(1, updater.Installs);
        Assert.Equal([Next], run.Restarts);
        await run.Controller.DisposeAsync();
    }

    [Fact]
    public async Task ADownloadShowsItsProgressAndCanBeCancelled()
    {
        var gate = new TaskCompletionSource();
        var updater = new FakeUpdater
        {
            Found = () => Next,
            Downloading = async (p, ct) =>
            {
                p(41);
                gate.SetResult();
                await Task.Delay(Timeout.Infinite, ct);
            },
        };
        var run = Start(updater);
        run.Controller.Check();
        await run.Controller.Settled();
        run.Controller.Pill();
        await Until(() => run.View.State == UpdateState.Downloading);
        await gate.Task;
        await Until(() => run.View.Line == "41% · 46 MB of 112 MB");
        Assert.Equal(0.41, run.View.Fraction, 3);
        Assert.Equal("Downloading Coral 2.2.0", run.View.Title);
        Assert.True(run.View.HasNotice); // the bubble stays until the update is installed
        Assert.Equal("Cancel", run.View.PillLabel);

        run.Controller.Pill(); // Cancel
        await Until(() => run.View.State == UpdateState.Available);
        await run.Controller.DisposeAsync();
    }

    [Theory]
    [InlineData(DownloadFailure.Stopped, UpdateState.DownloadStopped, "The download stopped. Try again.")]
    [InlineData(DownloadFailure.Damaged, UpdateState.Damaged, "The files were damaged. Try again.")]
    [InlineData(DownloadFailure.NoSpace, UpdateState.NoSpace, "This computer is out of space.")]
    public async Task AFailedDownloadSaysWhyAndTriesAgain(DownloadFailure failure, UpdateState state, string line)
    {
        var fail = true;
        var updater = new FakeUpdater
        {
            Found = () => Next,
            Downloading = (_, _) => fail ? throw new UpdateDownloadException(failure, "no") : Task.CompletedTask,
        };
        var run = Start(updater);
        run.Controller.Check();
        await run.Controller.Settled();
        run.Controller.Pill();
        await Until(() => run.View.State == state);
        Assert.Equal(line, run.View.Line);
        Assert.True(run.View.IsError);
        Assert.Equal("Try again", run.View.PillLabel);
        Assert.Equal(0, updater.Installs);

        fail = false;
        run.Controller.Pill();
        await Until(() => run.View.State == UpdateState.Ready);
        await run.Controller.DisposeAsync();
    }

    [Fact]
    public async Task NoSpaceIsSeenBeforeTheDownload()
    {
        var updater = new FakeUpdater { Found = () => Next, Free = 150_000_000 };
        var started = false;
        updater.Downloading = (_, _) => { started = true; return Task.CompletedTask; };
        var run = Start(updater);
        run.Controller.Check();
        await run.Controller.Settled();
        run.Controller.Pill();
        await run.Controller.Settled();
        Assert.Equal(UpdateState.NoSpace, run.View.State);
        Assert.False(started);
        await run.Controller.DisposeAsync();
    }

    [Theory]
    [InlineData(UpdatePlace.ReadOnly, "Coral can’t update itself in this folder.")]
    [InlineData(UpdatePlace.Translocated, "Move Coral to Applications, then open it again.")]
    public async Task APlaceItCantWriteOffersTheReleasePage(UpdatePlace place, string line)
    {
        var updater = new FakeUpdater { Found = () => Next, Where = place };
        var run = Start(updater);
        run.Controller.Check();
        await run.Controller.Settled();
        Assert.Equal(UpdateState.CantUpdateHere, run.View.State);
        Assert.Equal(line, run.View.Line);
        Assert.Equal("Open release", run.View.PillLabel);
        run.Controller.Pill();
        await run.Controller.Settled();
        Assert.Equal(["https://github.com/GOATS2K/Coral/releases/tag/v2.2.0"], run.Opened);
        await run.Controller.DisposeAsync();
    }

    [Theory]
    [InlineData("2.1.0", UpdateState.NeedsNewerServer)]
    [InlineData("2.2.0", UpdateState.Available)]
    [InlineData("2.3.4", UpdateState.Available)]
    [InlineData("3.0.0", UpdateState.NeedsNewerServer)]
    [InlineData(null, UpdateState.Available)]
    public async Task TheNewAppMustWorkWithTheServer(string? server, UpdateState state)
    {
        var run = Start(new FakeUpdater { Found = () => Next },
            new UpdateControllerOptions { Daily = false, ServerVersion = () => Task.FromResult(server) });
        run.Controller.Check();
        await run.Controller.Settled();
        Assert.Equal(state, run.View.State);
        if (state == UpdateState.NeedsNewerServer)
        {
            Assert.Equal("Update your server to 2.2 first.", run.View.Line);
            Assert.False(run.View.HasPill);
            Assert.NotEmpty(run.View.Notes);
        }
        await run.Controller.DisposeAsync();
    }

    [Fact]
    public async Task AFailedCheckSaysSoOnlyWhenAsked()
    {
        var updater = new FakeUpdater { Found = () => throw new HttpRequestException("offline") };
        var checkedAt = new List<DateTimeOffset>();
        var run = Start(updater, new UpdateControllerOptions
        {
            Daily = true, FirstCheck = TimeSpan.FromMilliseconds(10), Every = TimeSpan.FromHours(1), SaveChecked = checkedAt.Add,
        });
        await Until(() => updater.Checks == 1);
        await run.Controller.Settled();
        Assert.Equal(UpdateState.Idle, run.View.State);

        run.Controller.Pill();
        await run.Controller.Settled();
        Assert.Equal(UpdateState.CheckFailed, run.View.State);
        Assert.Equal("Couldn’t check for updates.", run.View.Line);
        Assert.Empty(checkedAt);
        await run.Controller.DisposeAsync();
    }

    [Fact]
    public async Task TheDailyCheckShowsTheNoticeAndNeverDownloads()
    {
        var downloads = 0;
        var updater = new FakeUpdater { Found = () => Next, Downloading = (_, _) => { downloads++; return Task.CompletedTask; } };
        var run = Start(updater, new UpdateControllerOptions { Daily = true, FirstCheck = TimeSpan.FromMilliseconds(10), Every = TimeSpan.FromHours(1) });
        await Until(() => run.View.State == UpdateState.Available);
        Assert.True(run.View.HasNotice);
        Assert.Equal("Settings, update available", run.View.SettingsName);
        await Task.Delay(100);
        Assert.Equal(0, downloads);
        await run.Controller.DisposeAsync();
    }

    [Fact]
    public async Task TheDailyCheckWaitsADayFromTheLastCheck()
    {
        var updater = new FakeUpdater();
        var now = new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero); // noon: five minutes earlier is the same day
        var run = Start(updater, new UpdateControllerOptions
        {
            Daily = true, FirstCheck = TimeSpan.FromMilliseconds(10), Every = TimeSpan.FromHours(1), LastChecked = now.AddMinutes(-5), Now = () => now,
        });
        await Task.Delay(200);
        Assert.Equal(0, updater.Checks);
        Assert.Matches(@"^Last checked today at \d\d:\d\d\.$", run.View.Line);
        await run.Controller.DisposeAsync();
    }

    [Fact]
    public async Task WithTheDailyCheckOffTheButtonStillWorks()
    {
        var updater = new FakeUpdater { Found = () => Next };
        var run = Start(updater, new UpdateControllerOptions { Daily = false, FirstCheck = TimeSpan.Zero });
        await Task.Delay(100);
        Assert.Equal(0, updater.Checks);
        run.Controller.Pill();
        await run.Controller.Settled();
        Assert.Equal(UpdateState.Available, run.View.State);
        await run.Controller.DisposeAsync();
    }

    [Fact]
    public async Task ARestartThatKeptTheOldVersionSaysSo()
    {
        var updater = new FakeUpdater { Found = () => Next };
        var run = Start(updater, new UpdateControllerOptions { Daily = false, Expected = "2.2.0" });
        await run.Controller.Settled();
        Assert.Equal(UpdateState.NotInstalled, run.View.State);
        Assert.Equal("The update didn’t install. Try again.", run.View.Line);
        Assert.Equal("Coral 2.2.0 is available", run.View.Title);

        run.Controller.Pill(); // Try again: check, then download
        await Until(() => run.View.State == UpdateState.Ready);
        await run.Controller.DisposeAsync();

        var installed = Start(new FakeUpdater { Current = "2.2.0" }, new UpdateControllerOptions { Daily = false, Expected = "2.2.0" });
        await installed.Controller.Settled();
        Assert.Equal(UpdateState.Idle, installed.View.State);
        await installed.Controller.DisposeAsync();
    }

    // MARK: Back where it was

    [Fact]
    public void TheQueueAndPositionComeBackPaused()
    {
        var player = new Player(new FakeEngine(), () => Make.Api()) { Autoplay = false };
        Assert.Null(player.Snapshot());
        var tracks = new[] { Make.Track("One"), Make.Track("Two"), Make.Track("Three") };
        player.Play(tracks.Select(t => new QueueItem(t, null) { PlaylistEntry = t.Id }).ToList(), start: 1, new PlaybackContext(PlaybackContextKind.Album, Guid.NewGuid()));
        player.Position = 42;
        var snapshot = player.Snapshot()!;
        Assert.False(snapshot.Playing);
        Assert.Equal(1, snapshot.Index);

        var store = new ResumeStore(_dir);
        store.Save(new ResumeState("2.2.0", snapshot));
        var read = store.Take()!;
        Assert.Null(store.Take()); // once
        Assert.Equal("2.2.0", read.Expected);
        Assert.Equal(tracks.Select(t => t.Id), read.Player!.Queue.Select(q => q.Track.Id));
        Assert.Equal(tracks.Select(t => t.Id), read.Player.Queue.Select(q => q.PlaylistEntry!.Value));
        Assert.Equal(42, read.Player.Position);
        Assert.Equal(snapshot.Context, read.Player.Context);

        var after = new Player(new FakeEngine(), () => Make.Api()) { Autoplay = false };
        after.Resume(read.Player);
        Assert.Equal(1, after.Index);
        Assert.True(after.Paused);
        Assert.Equal(tracks[1].Id, after.Current!.Track.Id);
    }

    [Fact]
    public async Task MusicFromLastTimeStaysPausedWhenTheServerAnswersLate()
    {
        var api = Make.Api();
        var link = await api.Stream(Guid.NewGuid(), "original", "original");
        api.Stream(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>()).Returns(
            _ => throw CoralApiException.UnreachableServer(new HttpRequestException()), _ => link);
        var engine = new FakeEngine();
        var player = new Player(engine, () => api) { Autoplay = false };
        player.Resume(new PlayerState([new QueueItem(Make.Track("One"), null)], 0, false, 42, false, null, RepeatMode.Off, false, null, null));
        await Until(() => engine.Playlist.Count > 0); // it asks again after 5 s
        player.Handle(new EngineEvent.FileLoaded());
        Assert.True(player.Paused);
        Assert.Equal(42, player.Position);
        Assert.DoesNotContain("play", engine.Calls);
    }

    [Fact]
    public void NothingToResumeWhileAnotherDevicePlays()
    {
        var player = new Player(new FakeEngine(), () => Make.Api()) { Autoplay = false };
        player.Play([new QueueItem(Make.Track("One"), null)]);
        player.Remote = _ => { };
        Assert.Null(player.Snapshot());
    }
}
