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
    private static string? DataDirectoryOverride => DataDirectoryOverrideFor(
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
        if (_configuration is { } existing)
            return existing;

        EnsureDirectoriesCreated();
        EnsureConfigurationCreated();
        UpdateOutdatedConfiguration();

        // The configuration doesn't own a provider passed in, so the losing thread below disposes it.
        var provider = new ShareDeleteFileProvider(ConfigurationDirectory);
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(provider, ConfigFileName, optional: false, reloadOnChange: true)
            .AddEnvironmentVariables(prefix: "CORAL_")
            .Build();

        // Threads that start at once each build one; the first stored is the one everyone uses.
        var stored = Interlocked.CompareExchange(ref _configuration, configuration, null);
        if (stored is null)
            return configuration;

        (configuration as IDisposable)?.Dispose();
        provider.Dispose();
        return stored;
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
            var config = JsonSerializer.Deserialize<ServerConfiguration>(ReadConfigurationBytes(shared))!;
            config.Paths.Data = data;
            config.Jwt = new JwtSettings { SessionExpirationDays = config.Jwt.SessionExpirationDays };
            if (!CreateOwnerOnly(ConfigurationFile, Serialize(config)))
                return;
            Console.WriteLine($"Copied the configuration at {shared} to: {ConfigurationFile}");
            return;
        }

        var defaultConfig = CreateDefaultConfiguration();
        if (DataDirectoryOverride is { } dataDirectory)
            defaultConfig.Paths.Data = dataDirectory;
        if (!CreateOwnerOnly(ConfigurationFile, Serialize(defaultConfig)))
            return;
        Console.WriteLine($"Created default configuration at: {ConfigurationFile}");
    }

    private static void UpdateOutdatedConfiguration()
    {
        try
        {
            var configBytes = ReadConfigurationBytes(ConfigurationFile);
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

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private static string Serialize(ServerConfiguration config) => JsonSerializer.Serialize(config, WriteOptions);

    public static void WriteConfiguration(ServerConfiguration config)
    {
        WriteOwnerOnly(ConfigurationFile, Serialize(config));
        Console.WriteLine($"Configuration saved to: {ConfigurationFile}");
    }

    /// <summary>
    /// Writes the file readable by its owner only (0600) where the system has Unix permissions: it holds secrets.
    /// The contents go to a temp file in the same folder, which then replaces the file in one rename, so a reader sees
    /// the old file or the new one, never a half-written one. On Windows the rename needs every open reader to allow
    /// delete: read the file with <see cref="OpenForRead"/>.
    /// </summary>
    public static void WriteOwnerOnly(string path, string contents)
    {
        var temp = WriteTemp(path, contents);
        try
        {
            if (OperatingSystem.IsWindows())
                WindowsRename.Replace(temp, path);
            else
                File.Move(temp, path, overwrite: true);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }

    /// <summary>
    /// Like <see cref="WriteOwnerOnly"/>, but only if the file doesn't exist yet. False when another thread or process
    /// created it first; that file is kept.
    /// </summary>
    public static bool CreateOwnerOnly(string path, string contents)
    {
        var temp = WriteTemp(path, contents);
        try
        {
            PublishIfMissing(temp, path);
            return true;
        }
        catch (IOException) when (File.Exists(path))
        {
            return false;
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>
    /// Puts <paramref name="temp"/> at <paramref name="path"/> in one step, failing if the path exists. On Windows a move
    /// without overwrite does this. On Unix .NET's move checks, then renames, so two callers can both pass the check;
    /// a hard link (link(2)) fails if the path exists. A file system without hard links falls back to the move.
    /// </summary>
    private static void PublishIfMissing(string temp, string path)
    {
        if (OperatingSystem.IsWindows())
        {
            File.Move(temp, path, overwrite: false);
            return;
        }

        try
        {
            File.CreateHardLink(path, temp);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException && !File.Exists(path))
        {
            File.Move(temp, path, overwrite: false);
        }
    }

    private static string WriteTemp(string path, string contents)
    {
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temp, contents);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            return temp;
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }

    /// <summary>Opens a config file to read, letting a writer replace it meanwhile (see <see cref="WriteOwnerOnly"/>).</summary>
    public static FileStream OpenForRead(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1, FileOptions.SequentialScan);

    /// <summary>Reads a config file whole, letting a writer replace it meanwhile (see <see cref="WriteOwnerOnly"/>).</summary>
    public static byte[] ReadConfigurationBytes(string path)
    {
        using var stream = OpenForRead(path);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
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