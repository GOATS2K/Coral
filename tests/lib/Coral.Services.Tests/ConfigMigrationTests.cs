using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Coral.Configuration.Migrator;
using Coral.Configuration.Models;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>Migrating config.json between versions. Each test uses its own folder and never the static configuration.</summary>
public sealed class ConfigMigrationTests : IDisposable
{
    /// <summary>
    /// The settings each config version added or removed, by their key in config.json. Change it together with
    /// <see cref="ServerConfiguration"/>: a new setting needs a new version and a ConfigMigrator that writes it.
    /// </summary>
    private static readonly SortedDictionary<int, VersionSettings> SettingsPerVersion = new()
    {
        [1] = new(Added:
        [
            "ConfigVersion", "Paths.Data",
            "FileWatcher.DebounceSeconds", // Added later without a version. v5 writes it when it is missing.
        ]),
        [2] = new(Added: ["Jwt.Secret", "Jwt.SessionExpirationDays"]),
        [3] = new(Added: ["Inference.MaxConcurrentInstances"]),
        [4] = new(Added: ["ScheduledTasks.ScanOnStartup", "ScheduledTasks.LibraryScanIntervalMinutes"]),
        [5] = new(Added:
        [
            "Inference.CpuMemoryArena", "Inference.Device", "Inference.GpuOfferDeclined",
            "Transcoding.MaxConcurrentJobs", "Transcoding.AbandonedStreamSeconds",
            "Auth.LocalNetworkSignIn", "Auth.TrustedHostNames", "Auth.TrustedOrigins", "Auth.AllowHttpCookies",
            "UpdateCheck.Enabled",
        ]),
        [6] = new(Added: ["Listen.Address", "Listen.Port"]),
        [7] = new(Added: ["LastFm.ApiKey", "LastFm.SharedSecret"]),
        [8] = new(Added: ["Listen.LocalNetworkOnly"]),
    };

    private sealed record VersionSettings(string[]? Added = null, string[]? Removed = null);

    private const string Secret = "dGVzdC1zZWNyZXQtdGhhdC1pcy1ub3QtcmVhbC0xMjM0NTY=";

    /// <summary>A v4 file as Coral wrote it in January 2026, with some values changed and a key Coral doesn't know.</summary>
    private const string V4File = $$"""
        {
          "ConfigVersion": 4,
          "Paths": {
            "Data": "/srv/coral"
          },
          "FileWatcher": {
            "DebounceSeconds": 9
          },
          "Jwt": {
            "Secret": "{{Secret}}",
            "SessionExpirationDays": 7
          },
          "Inference": {
            "MaxConcurrentInstances": 4
          },
          "ScheduledTasks": {
            "ScanOnStartup": false,
            "LibraryScanIntervalMinutes": 15
          },
          "Custom": {
            "Note": "kept"
          }
        }
        """;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"coral-config-migration-{Guid.NewGuid():N}");
    private string ConfigFile => Path.Combine(_folder, "config.json");

    public ConfigMigrationTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Settings_MatchTheListForTheCurrentVersion()
    {
        Assert.True(SettingsPerVersion.Keys.Max() == ServerConfiguration.CurrentVersion,
            $"ServerConfiguration.CurrentVersion is {ServerConfiguration.CurrentVersion}, but SettingsPerVersion in " +
            $"{nameof(ConfigMigrationTests)} ends at v{SettingsPerVersion.Keys.Max()}. Add the new version's settings to it.");

        var expected = SettingsAt(ServerConfiguration.CurrentVersion);
        var actual = SettingNames(typeof(ServerConfiguration), "").ToHashSet();
        var added = actual.Except(expected).Order().ToList();
        var removed = expected.Except(actual).Order().ToList();

        Assert.True(added.Count == 0 && removed.Count == 0,
            $"ServerConfiguration's settings changed without a new config version " +
            $"(added: [{string.Join(", ", added)}], removed: [{string.Join(", ", removed)}]). " +
            $"Raise ServerConfiguration.CurrentVersion to {ServerConfiguration.CurrentVersion + 1}, add " +
            $"ConfigMigrator{ServerConfiguration.CurrentVersion} that writes the new settings with the model's defaults " +
            $"(or removes the old ones), and add v{ServerConfiguration.CurrentVersion + 1} to SettingsPerVersion in " +
            $"{nameof(ConfigMigrationTests)}.");
    }

    [Fact]
    public void Migrate_V4File_KeepsItsValuesAndAddsTheMissingSettings()
    {
        File.WriteAllText(ConfigFile, V4File);

        new ConfigMigration(4, ConfigFile).Migrate();

        var before = JsonNode.Parse(V4File)!.AsObject();
        var after = ReadConfig();
        Assert.Equal(ServerConfiguration.CurrentVersion, (int)after["ConfigVersion"]!);

        // Every value of the old file is the same, except the version.
        foreach (var (path, value) in Leaves(before).Where(l => l.Path != "ConfigVersion"))
            Assert.True(JsonNode.DeepEquals(value, Find(after, path)), $"{path} changed");
        Assert.Equal(Secret, (string)after["Jwt"]!["Secret"]!);
        Assert.Equal(4, (int)after["Inference"]!["MaxConcurrentInstances"]!);
        Assert.Equal("kept", (string)after["Custom"]!["Note"]!);

        // The new settings are there with the model's defaults, and nothing else is added.
        var defaults = JsonSerializer.SerializeToNode(new ServerConfiguration())!.AsObject();
        var addedPaths = Leaves(after).Select(l => l.Path).Except(Leaves(before).Select(l => l.Path)).Order().ToList();
        Assert.Equal(SettingsPerVersion[5].Added!.Concat(SettingsPerVersion[6].Added!).Concat(SettingsPerVersion[7].Added!).Concat(SettingsPerVersion[8].Added!).Order(), addedPaths);
        foreach (var path in addedPaths)
            Assert.True(JsonNode.DeepEquals(Find(defaults, path), Find(after, path)), $"{path} isn't the default");
        Assert.True((bool)after["Auth"]!["LocalNetworkSignIn"]!);
        Assert.False((bool)after["Auth"]!["AllowHttpCookies"]!);
        Assert.Equal("Auto", (string)after["Inference"]!["Device"]!);
        Assert.Equal(60, (int)after["Transcoding"]!["AbandonedStreamSeconds"]!);
        Assert.Equal(Environment.ProcessorCount, (int)after["Transcoding"]!["MaxConcurrentJobs"]!);
        Assert.True((bool)after["UpdateCheck"]!["Enabled"]!);
        Assert.Equal("0.0.0.0", (string)after["Listen"]!["Address"]!);
        Assert.True((bool)after["Listen"]!["LocalNetworkOnly"]!);
        Assert.Equal(5000, (int)after["Listen"]!["Port"]!);

        // The backup is the old file, owner-only like config.json, and no temp files are left.
        var backup = Path.Combine(_folder, "config.v4.json.bak");
        Assert.Equal(V4File, File.ReadAllText(backup));
        Assert.Equal(new[] { backup, Path.Combine(_folder, "config.v5.json.bak"), Path.Combine(_folder, "config.v6.json.bak"), Path.Combine(_folder, "config.v7.json.bak"), ConfigFile }.Order(),
            Directory.GetFiles(_folder).Order());
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(ConfigFile));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(backup));
        }
    }

    [Fact]
    public void Migrate_PartialSections_AddsOnlyTheMissingKeys()
    {
        // A file from December 2026: Auth without AllowHttpCookies, Inference without Device. Keys in other case
        // count as present, as Coral reads them without case.
        File.WriteAllText(ConfigFile, $$"""
            {
              "ConfigVersion": 4,
              "Paths": { "Data": "/data" },
              "Jwt": { "Secret": "{{Secret}}", "SessionExpirationDays": 30 },
              "Inference": { "MaxConcurrentInstances": 2, "CpuMemoryArena": true },
              "Transcoding": { "maxConcurrentJobs": 3 },
              "ScheduledTasks": { "ScanOnStartup": true, "LibraryScanIntervalMinutes": 60 },
              "auth": {
                "LocalNetworkSignIn": false,
                "TrustedHostNames": [ "saturn" ],
                "TrustedOrigins": [ "https://coral.example.com" ],
                "Extra": 1
              }
            }
            """);

        new ConfigMigration(4, ConfigFile).Migrate();

        var after = ReadConfig();
        Assert.Null(after["Auth"]);
        var auth = after["auth"]!.AsObject();
        Assert.False((bool)auth["LocalNetworkSignIn"]!);
        Assert.Equal("saturn", (string)auth["TrustedHostNames"]![0]!);
        Assert.Equal("https://coral.example.com", (string)auth["TrustedOrigins"]![0]!);
        Assert.Equal(1, (int)auth["Extra"]!);
        Assert.False((bool)auth["AllowHttpCookies"]!);
        Assert.Equal(5, auth.Count);

        var transcoding = after["Transcoding"]!.AsObject();
        Assert.Equal(3, (int)transcoding["maxConcurrentJobs"]!);
        Assert.Null(transcoding["MaxConcurrentJobs"]);
        Assert.Equal(60, (int)transcoding["AbandonedStreamSeconds"]!);

        var inference = after["Inference"]!.AsObject();
        Assert.Equal(2, (int)inference["MaxConcurrentInstances"]!);
        Assert.True((bool)inference["CpuMemoryArena"]!);
        Assert.Equal("Auto", (string)inference["Device"]!);
        Assert.False((bool)inference["GpuOfferDeclined"]!);
        Assert.Equal(Secret, (string)after["Jwt"]!["Secret"]!);

        // Coral can read it: no key appears twice.
        var config = Bind(new ConfigurationBuilder().AddJsonFile(ConfigFile).Build());
        Assert.False(config.Auth.LocalNetworkSignIn);
        Assert.Equal(3, config.Transcoding.MaxConcurrentJobs);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Migrate_OlderFile_GoesThroughEveryStepAndHasEverySetting(int version)
    {
        var file = new JsonObject { ["ConfigVersion"] = version, ["Paths"] = new JsonObject { ["Data"] = "/data" } };
        if (version >= 2)
            file["Jwt"] = new JsonObject { ["Secret"] = Secret, ["SessionExpirationDays"] = 30 };
        if (version >= 3)
            file["Inference"] = new JsonObject { ["MaxConcurrentInstances"] = 4 };
        File.WriteAllText(ConfigFile, file.ToJsonString());

        new ConfigMigration(version, ConfigFile).Migrate();

        var after = ReadConfig();
        Assert.Equal(ServerConfiguration.CurrentVersion, (int)after["ConfigVersion"]!);
        var paths = Leaves(after).Select(l => l.Path).ToHashSet();
        var missing = SettingNames(typeof(ServerConfiguration), "").Where(n => !paths.Contains(n)).ToList();
        Assert.True(missing.Count == 0, $"Missing after the migration: {string.Join(", ", missing)}");
        if (version >= 2)
            Assert.Equal(Secret, (string)after["Jwt"]!["Secret"]!);
        for (var v = version; v < ServerConfiguration.CurrentVersion; v++)
            Assert.True(File.Exists(Path.Combine(_folder, $"config.v{v}.json.bak")), $"No backup of v{v}");
    }

    [Fact]
    public void Migrate_V5File_AddsListenOnTheNetwork()
    {
        // An install from before v6 answers on the network after the update, as a new one does.
        File.WriteAllText(ConfigFile, """{ "ConfigVersion": 5, "Paths": { "Data": "/data" } }""");

        new ConfigMigration(5, ConfigFile).Migrate();

        var after = ReadConfig();
        Assert.Equal(ServerConfiguration.CurrentVersion, (int)after["ConfigVersion"]!);
        Assert.Equal("0.0.0.0", (string)after["Listen"]!["Address"]!);
        Assert.True((bool)after["Listen"]!["LocalNetworkOnly"]!);
        Assert.Equal(5000, (int)after["Listen"]!["Port"]!);
        Assert.Equal("/data", (string)after["Paths"]!["Data"]!);
    }

    [Theory]
    [InlineData("Network", "0.0.0.0", true)]
    [InlineData("thiscomputer", "127.0.0.1", true)]
    // An address of one's own let every device in before, and still does
    [InlineData("192.168.1.20", "192.168.1.20", false)]
    [InlineData("0.0.0.0", "0.0.0.0", false)]
    public void Migrate_V7Listen_BecomesAnIpAddress(string before, string address, bool localNetworkOnly)
    {
        File.WriteAllText(ConfigFile,
            $$"""{ "ConfigVersion": 7, "Paths": { "Data": "/data" }, "listen": { "address": "{{before}}", "Port": 5123 } }""");

        new ConfigMigration(7, ConfigFile).Migrate();

        var after = ReadConfig();
        Assert.Equal(ServerConfiguration.CurrentVersion, (int)after["ConfigVersion"]!);
        var listen = after["listen"]!.AsObject();
        Assert.Equal(address, (string)listen["address"]!);
        Assert.Equal(5123, (int)listen["Port"]!);
        Assert.Equal(localNetworkOnly, (bool)listen["LocalNetworkOnly"]!);
        Assert.Equal(3, listen.Count);
    }

    [Fact]
    public void Migrate_V8File_IsNotWrittenAgain()
    {
        File.WriteAllText(ConfigFile, """{ "ConfigVersion": 8, "Paths": { "Data": "/data" } }""");
        var written = File.GetLastWriteTimeUtc(ConfigFile);

        new ConfigMigration(8, ConfigFile).Migrate();

        Assert.Equal(written, File.GetLastWriteTimeUtc(ConfigFile));
        Assert.Equal([ConfigFile], Directory.GetFiles(_folder));
    }

    [Fact]
    public void Migrate_ReadOnlyFolder_FailsWithAnAccessErrorAndKeepsTheFile()
    {
        // A Docker /config mounted read-only: Coral starts with the v4 file when this throws an access error.
        if (OperatingSystem.IsWindows() || Environment.UserName == "root")
            return; // Unix permissions only, and root can write anyway.

        File.WriteAllText(ConfigFile, V4File);
        File.SetUnixFileMode(_folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            var error = Record.Exception(() => new ConfigMigration(4, ConfigFile).Migrate());
            Assert.True(error is IOException or UnauthorizedAccessException, $"Got {error?.GetType().Name ?? "no error"}");
            Assert.Equal(V4File, File.ReadAllText(ConfigFile));
        }
        finally
        {
            File.SetUnixFileMode(_folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void Migrate_EnvironmentValue_StillWinsAndIsNotWritten()
    {
        // A prefix of its own, so other tests never read this variable. Coral adds CORAL_ the same way.
        var prefix = $"CORALTEST{Guid.NewGuid():N}_";
        Environment.SetEnvironmentVariable($"{prefix}Auth__LocalNetworkSignIn", "false");
        try
        {
            File.WriteAllText(ConfigFile, V4File);
            new ConfigMigration(4, ConfigFile).Migrate();

            Assert.True((bool)ReadConfig()["Auth"]!["LocalNetworkSignIn"]!);
            var config = Bind(new ConfigurationBuilder()
                .AddJsonFile(ConfigFile)
                .AddEnvironmentVariables(prefix: prefix)
                .Build());
            Assert.False(config.Auth.LocalNetworkSignIn);
        }
        finally
        {
            Environment.SetEnvironmentVariable($"{prefix}Auth__LocalNetworkSignIn", null);
        }
    }

    private JsonObject ReadConfig() => JsonNode.Parse(File.ReadAllText(ConfigFile))!.AsObject();

    private static ServerConfiguration Bind(IConfiguration configuration)
    {
        var config = new ServerConfiguration();
        configuration.Bind(config);
        return config;
    }

    private static HashSet<string> SettingsAt(int version)
    {
        var settings = new HashSet<string>();
        foreach (var (_, change) in SettingsPerVersion.Where(v => v.Key <= version))
        {
            settings.UnionWith(change.Added ?? []);
            settings.ExceptWith(change.Removed ?? []);
        }
        return settings;
    }

    /// <summary>The keys config.json has for the type: a section's settings as "Section.Key".</summary>
    private static IEnumerable<string> SettingNames(Type type, string prefix)
    {
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.SetMethod is not { IsPublic: true } || property.GetCustomAttribute<JsonIgnoreAttribute>() is not null)
                continue;

            var name = prefix + property.Name;
            var t = property.PropertyType;
            var isValue = t.IsPrimitive || t.IsEnum || t == typeof(string) || typeof(IEnumerable).IsAssignableFrom(t);
            if (isValue)
                yield return name;
            else
                foreach (var nested in SettingNames(t, name + "."))
                    yield return nested;
        }
    }

    private sealed record Leaf(string Path, JsonNode? Value);

    /// <summary>The file's values by path; arrays count as one value.</summary>
    private static IEnumerable<Leaf> Leaves(JsonObject obj, string prefix = "")
    {
        foreach (var (key, value) in obj)
        {
            if (value is JsonObject nested)
                foreach (var leaf in Leaves(nested, prefix + key + "."))
                    yield return leaf;
            else
                yield return new Leaf(prefix + key, value);
        }
    }

    private static JsonNode? Find(JsonObject obj, string path)
    {
        JsonNode? node = obj;
        foreach (var part in path.Split('.'))
            node = node?[part];
        return node;
    }
}
