using System.Text.Json;
using Coral.Configuration.Migrator;
using Coral.Configuration.Models;
using Microsoft.Extensions.Configuration;

namespace Coral.Configuration;

public static class ApplicationConfiguration
{
    private const string ApplicationName = "Coral";
    private const string ConfigFileName = "config.json";

    private static bool RunningInDocker => File.Exists("/.dockerenv");

    /// <summary>
    /// The data directory this instance was started with (CORAL_Paths__Data), if any. Not in Docker, where /config is
    /// the mounted volume for config.json whatever the data directory.
    /// </summary>
    private static string? DataDirectoryOverride =>
        !RunningInDocker && Environment.GetEnvironmentVariable("CORAL_Paths__Data") is { Length: > 0 } data ? data : null;

    /// <summary>Where the installation's shared config.json lives: /config in Docker, else the user's config folder.</summary>
    private static string SharedConfigurationDirectory =>
        RunningInDocker
            ? "/config"
            : Path.Combine(GetConfigDirectory(), ApplicationName);

    private static string ConfigurationDirectory => ConfigurationDirectoryFor(DataDirectoryOverride, SharedConfigurationDirectory);

    /// <summary>
    /// An instance started with its own data directory (a test server, the desktop app's embedded server) keeps its
    /// config.json there, so it never rewrites the main server's. Without one, the shared location, as before.
    /// </summary>
    public static string ConfigurationDirectoryFor(string? dataDirectoryOverride, string sharedDirectory) =>
        dataDirectoryOverride ?? sharedDirectory;

    public static string ConfigurationFile => Path.Combine(ConfigurationDirectory, ConfigFileName);

    private static IConfiguration? _configuration;

    private static string GetConfigDirectory()
    {
        var folderPath = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return string.IsNullOrEmpty(folderPath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config")
            : folderPath;
    }

    public static IConfiguration GetConfiguration()
    {
        if (_configuration == null)
        {
            EnsureDirectoriesCreated();
            EnsureConfigurationCreated();
            UpdateOutdatedConfiguration();

            _configuration = new ConfigurationBuilder()
                .AddJsonFile(ConfigurationFile, optional: false, reloadOnChange: true)
                .AddEnvironmentVariables(prefix: "CORAL_")
                .Build();
        }

        return _configuration;
    }

    private static ServerConfiguration Config
    {
        get
        {
            var config = new ServerConfiguration();
            GetConfiguration().Bind(config);
            return config;
        }
    }

    // Existing static properties
    public static string HLSDirectory => Config.Paths.HlsDirectory;
    public static string TranscodeDirectory => Config.Paths.TranscodeDirectory;
    public static string AppData => Config.Paths.Data;
    public static string DataProtectionKeys => Config.Paths.DataProtectionKeys;
    public static string Thumbnails => Config.Paths.Thumbnails;
    public static string ExtractedArtwork => Config.Paths.ExtractedArtwork;
    public static string Plugins => Config.Paths.Plugins;
    public static string Models => Config.Paths.Models;
    public static InferenceSettings Inference => Config.Inference;

    // Database properties
    public static string SqliteDbPath => Config.Paths.SqliteDbPath;
    public static string DuckDbEmbeddingsPath => Config.Paths.DuckDbEmbeddingsPath;

    private static void EnsureDirectoriesCreated()
    {
        Directory.CreateDirectory(ConfigurationDirectory);
    }

    private static void EnsureConfigurationCreated()
    {
        if (File.Exists(ConfigurationFile))
            return;

        // A new instance with its own data directory starts from the shared config (inference set-up), pointed at its
        // own data and with its own JWT secret; it's a copy, so later changes on either side stay apart.
        var shared = Path.Combine(SharedConfigurationDirectory, ConfigFileName);
        if (DataDirectoryOverride is { } data && File.Exists(shared))
        {
            var config = JsonSerializer.Deserialize<ServerConfiguration>(File.ReadAllBytes(shared))!;
            config.Paths.Data = data;
            config.Jwt = new JwtSettings { SessionExpirationDays = config.Jwt.SessionExpirationDays };
            WriteConfiguration(config);
            Console.WriteLine($"Copied the configuration at {shared} to: {ConfigurationFile}");
            return;
        }

        var defaultConfig = CreateDefaultConfiguration();
        if (DataDirectoryOverride is { } dataDirectory)
            defaultConfig.Paths.Data = dataDirectory;
        WriteConfiguration(defaultConfig);
        Console.WriteLine($"Created default configuration at: {ConfigurationFile}");
    }

    private static void UpdateOutdatedConfiguration()
    {
        try
        {
            var configBytes = File.ReadAllBytes(ConfigurationFile);
            var config = JsonSerializer.Deserialize<ServerConfiguration>(configBytes)!;

            if (config.ConfigVersion < ServerConfiguration.CurrentVersion)
            {
                Console.WriteLine($"Configuration needs migration: v{config.ConfigVersion} → v{ServerConfiguration.CurrentVersion}");
                var migration = new ConfigMigration(config.ConfigVersion, ConfigurationFile);
                migration.Migrate();
                Console.WriteLine("Configuration migration completed successfully.");
            }
        }
        catch (JsonException ex)
        {
            Console.WriteLine($"Error reading configuration: {ex.Message}");
            Console.WriteLine($"Your configuration file at {ConfigurationFile} may be corrupt. Please delete it to regenerate.");
            throw;
        }
    }

    private static ServerConfiguration CreateDefaultConfiguration()
    {
        return new ServerConfiguration
        {
            ConfigVersion = ServerConfiguration.CurrentVersion,
            Paths = new PathSettings
            {
                Data = PathSettings.GetDefaultDataDirectory()
            },
            FileWatcher = new FileWatcherSettings(),
            Jwt = new JwtSettings(),
            Inference = new InferenceSettings(),
            ScheduledTasks = new ScheduledTaskSettings()
        };
    }

    public static void WriteConfiguration(ServerConfiguration config)
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true
        };

        var json = JsonSerializer.Serialize(config, options);
        WriteOwnerOnly(ConfigurationFile, json);
        Console.WriteLine($"Configuration saved to: {ConfigurationFile}");
    }

    /// <summary>Writes the file readable by its owner only (0600) where the system has Unix permissions: it holds secrets.</summary>
    public static void WriteOwnerOnly(string path, string contents)
    {
        File.WriteAllText(path, contents);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    public static void EnsureDirectoriesAreCreated()
    {
        Directory.CreateDirectory(Config.Paths.Data);
        Directory.CreateDirectory(Config.Paths.HlsDirectory);
        Directory.CreateDirectory(Config.Paths.TranscodeDirectory);
        Directory.CreateDirectory(Plugins);
        Directory.CreateDirectory(Models);
    }
}