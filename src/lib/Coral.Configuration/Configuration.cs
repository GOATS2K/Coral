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

    /// <summary>The config volume of the Docker image (Dockerfile, docker-compose.yml).</summary>
    private const string DockerConfigDirectory = "/config";

    private static bool DockerConfigDirectoryExists => Directory.Exists(DockerConfigDirectory);

    /// <summary>
    /// The data directory this instance was started with (CORAL_Paths__Data), if any. Not in a Docker install with a
    /// /config volume: config.json (and its JWT secret) stays there whatever the data directory.
    /// </summary>
    public static string? DataDirectoryOverride => DataDirectoryOverrideFor(
        Environment.GetEnvironmentVariable("CORAL_Paths__Data"), RunningInDocker, DockerConfigDirectoryExists);

    /// <summary>
    /// CORAL_Paths__Data gives an instance its own folder for config.json and data, except in a Docker install that has
    /// a /config volume, which keeps its config there as before. A container without /config (a dev or agent box built
    /// from an SDK image) uses the folder it was given, like a machine without Docker.
    /// </summary>
    public static string? DataDirectoryOverrideFor(string? dataDirectory, bool runningInDocker, bool dockerConfigDirectoryExists) =>
        dataDirectory is { Length: > 0 } && !(runningInDocker && dockerConfigDirectoryExists) ? dataDirectory : null;

    /// <summary>
    /// False only in a container with no /config and no CORAL_Paths__Data: config.json would go to /config, which
    /// usually can't be created there. Tools that don't need the real configuration (EF design time) skip it then.
    /// </summary>
    public static bool HasConfigurationLocation =>
        HasConfigurationLocationFor(DataDirectoryOverride, RunningInDocker, DockerConfigDirectoryExists);

    public static bool HasConfigurationLocationFor(string? dataDirectoryOverride, bool runningInDocker, bool dockerConfigDirectoryExists) =>
        dataDirectoryOverride is not null || !runningInDocker || dockerConfigDirectoryExists;

    /// <summary>Where the installation's shared config.json lives: /config in Docker, else the user's config folder.</summary>
    private static string SharedConfigurationDirectory =>
        RunningInDocker
            ? DockerConfigDirectory
            : Path.Combine(GetConfigDirectory(), ApplicationName);

    private static string ConfigurationDirectory => ConfigurationDirectoryFor(DataDirectoryOverride, SharedConfigurationDirectory);

    /// <summary>
    /// An instance started with its own data directory (a test server, the desktop app's embedded server) keeps its
    /// config.json there, so it never rewrites the main server's. Without one, the shared location, as before.
    /// </summary>
    public static string ConfigurationDirectoryFor(string? dataDirectoryOverride, string sharedDirectory) =>
        dataDirectoryOverride ?? sharedDirectory;

    public static string ConfigurationFile => Path.Combine(ConfigurationDirectory, ConfigFileName);

    /// <summary>Set up once per process: threads that start at once must not each create config.json.</summary>
    private static readonly Lazy<IConfiguration> Configuration = new(LoadConfiguration);

    private static string GetConfigDirectory()
    {
        var folderPath = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return string.IsNullOrEmpty(folderPath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config")
            : folderPath;
    }

    public static IConfiguration GetConfiguration() => Configuration.Value;

    /// <summary>True once something read Coral's configuration in this process: its data folder is fixed then.</summary>
    public static bool IsLoaded => Configuration.IsValueCreated;

    private static IConfiguration LoadConfiguration()
    {
        EnsureDirectoriesCreated();
        EnsureConfigurationCreated();
        UpdateOutdatedConfiguration();

        return new ConfigurationBuilder()
            // Not watched: Linux can be out of inotify instances, and then Coral wouldn't start.
            // WriteConfiguration loads its own changes; after an edit by hand Coral needs a restart.
            .AddJsonFile(ConfigurationFile, optional: false, reloadOnChange: false)
            .AddEnvironmentVariables(prefix: "CORAL_")
            .Build();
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

    /// <summary>The oldest version Coral runs with when the migration can't be saved. Older files always had to be
    /// migrated (v1 has no JWT secret); the migrations after v4 only add settings with their defaults.</summary>
    private const int OldestVersionThatRunsUnmigrated = 4;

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
                try
                {
                    migration.Migrate();
                    Console.WriteLine("Configuration migration completed successfully.");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException
                                          && config.ConfigVersion >= OldestVersionThatRunsUnmigrated)
                {
                    // From v4 on, a migration only writes settings with the defaults Coral uses when they're missing,
                    // so a read-only config folder (a Docker volume mounted :ro) still starts as it did before.
                    Console.WriteLine($"Couldn't save the configuration at {ConfigurationFile}: {e.Message}");
                    Console.WriteLine($"Coral uses it as v{config.ConfigVersion}. New settings use their defaults.");
                }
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

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private static string Serialize(ServerConfiguration config) => JsonSerializer.Serialize(config, WriteOptions);

    public static void WriteConfiguration(ServerConfiguration config)
    {
        WriteOwnerOnly(ConfigurationFile, Serialize(config));
        if (IsLoaded)
            ((IConfigurationRoot)GetConfiguration()).Reload();
        Console.WriteLine($"Configuration saved to: {ConfigurationFile}");
    }

    /// <summary>
    /// Writes the file readable by its owner only (0600) where the system has Unix permissions: it holds secrets.
    /// It's written to a temp file first, then moved into place, so a crash can't leave half a file.
    /// </summary>
    public static void WriteOwnerOnly(string path, string contents)
    {
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temp, contents);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            MoveWithRetry(temp, path);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }

    /// <summary>Windows can't replace a file while it is being read, so try for about a second.</summary>
    private static void MoveWithRetry(string source, string target)
    {
        const int attempts = 10;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(source, target, overwrite: true);
                return;
            }
            catch (Exception e) when (attempt < attempts && e is (IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(100);
            }
        }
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