using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Coral.Configuration;
using Coral.Dto.Auth;
using Coral.Services;
using DuckDB.NET.Data;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Coral.Api.EmbeddedTests;

/// <summary>The built-in server in this process, on <see cref="TestFolders.Data"/>. Each test starts and stops it.</summary>
[Collection(nameof(Embedded))]
public class BuiltInServerTests(LibraryFixture fixture)
{
    [Fact]
    public void FirstStart_OnAnEmptyFolder_MigratesAndAnswers()
    {
        Assert.Empty(fixture.PendingMigrations);
        Assert.NotEmpty(fixture.AppliedMigrations);
        Assert.True(fixture.FirstStatus.RequiresSetup);
        Assert.False(string.IsNullOrEmpty(fixture.FirstStatus.InstanceId));
        Assert.StartsWith("Healthy", fixture.FirstHealth.Replace("Degraded", "Healthy"));
        Assert.NotEmpty(fixture.Library.Albums);
    }

    [Fact]
    public void FirstStart_WhileTheEmptyFolderIsInUse_FailsBeforeWritingAnything()
    {
        var inUse = Assert.IsType<DataFolderInUseException>(fixture.InUseOnEmptyFolder);
        Assert.Equal(Path.GetFullPath(TestFolders.Data), inUse.Folder);
        // The holder (this test) wrote no server file: a server that is still starting
        Assert.Null(inUse.Holder);
        Assert.Equal([DataFolderLock.LockFileName], fixture.FilesAfterInUse);
        Assert.False(fixture.ConfigurationLoadedAfterInUse);
    }

    [Fact]
    public void FirstStart_MakesTheOwnerWithoutAPassword()
    {
        Assert.Equal(OwnerName.From(Environment.UserName), fixture.Library.OwnerName);
        Assert.False(fixture.Library.OwnerHasPassword);
    }

    [Fact]
    public async Task Start_WhileTheOwnerHasNoPassword_LogsAWarning()
    {
        var log = new ListLoggerProvider();
        await using (await CoralHost.StartEmbedded(new EmbeddedCoralOptions
                     {
                         DataDirectory = TestFolders.Data,
                         ConfigureServices = services =>
                         {
                             NoModelDownload.Use(services);
                             services.AddSingleton<ILoggerProvider>(log);
                         },
                     }))
        {
        }

        Assert.Contains($"The owner {fixture.Library.OwnerName} has no password. Anyone on the local network can set one.", log.Warnings);
    }

    [Fact]
    public async Task Owner_SignsInAgainAsTheSameUser_AndNeverWithAPassword()
    {
        await using var coral = await LibraryFixture.Start();
        using var api = LibraryFixture.Api(coral);

        var first = await coral.SignInOwner(CoralApi.Desktop);
        var again = await coral.SignInOwner(CoralApi.Desktop, first.DeviceId);
        Assert.Equal(fixture.Library.OwnerId, first.User.Id);
        Assert.Equal(first.User.Id, again.User.Id);
        Assert.Equal(first.DeviceId, again.DeviceId);

        foreach (var password in new[] { "", "anything" })
        {
            using var login = await api.Http.PostAsJsonAsync("api/auth/login",
                new LoginRequest(fixture.Library.OwnerName, password, CoralApi.Desktop));
            Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        }
    }

    [Fact]
    public async Task GetLocalFile_GivesTheTracksFile()
    {
        await using var coral = await LibraryFixture.Start();
        using var api = LibraryFixture.Api(coral);
        api.SignedInAs(await coral.SignInOwner(CoralApi.Desktop));
        var track = fixture.Library.Playlists.Single().Tracks[0];

        var path = await coral.GetLocalFile(track);

        Assert.NotNull(path);
        var original = Path.Combine(TestFolders.Content, Path.GetRelativePath(TestFolders.Music, path));
        Assert.Equal(await File.ReadAllBytesAsync(original), await File.ReadAllBytesAsync(path));
        Assert.Null(await coral.GetLocalFile(Guid.NewGuid()));
    }

    [Fact]
    public async Task Stream_ThroughTheHandler_GivesTheFile()
    {
        await using var coral = await LibraryFixture.Start();
        using var api = LibraryFixture.Api(coral);
        api.SignedInAs(await coral.SignInOwner(CoralApi.Desktop));
        var track = fixture.Library.Playlists.Single().Tracks[0];

        using var response = await api.Http.GetAsync($"api/stream/tracks/{track}/file?delivery=original&quality=original");

        response.EnsureSuccessStatusCode();
        Assert.Equal("audio/flac", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(await File.ReadAllBytesAsync((await coral.GetLocalFile(track))!), await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task AlbumList_IsSentWithGzip_OnlyWhenAskedFor()
    {
        await using var coral = await LibraryFixture.Start();
        using var api = LibraryFixture.Api(coral);
        api.SignedInAs(await coral.SignInOwner(CoralApi.Desktop));

        using var plain = await api.Http.GetAsync("api/albums/all");
        plain.EnsureSuccessStatusCode();
        Assert.Empty(plain.Content.Headers.ContentEncoding);
        var json = await plain.Content.ReadAsStringAsync();
        Assert.Contains("\"genres\"", json);

        using var request = new HttpRequestMessage(HttpMethod.Get, "api/albums/all");
        request.Headers.AcceptEncoding.ParseAdd("gzip");
        using var packed = await api.Http.SendAsync(request);
        packed.EnsureSuccessStatusCode();
        Assert.Equal(["gzip"], packed.Content.Headers.ContentEncoding);
        await using var unpacked = new System.IO.Compression.GZipStream(await packed.Content.ReadAsStreamAsync(),
            System.IO.Compression.CompressionMode.Decompress);
        Assert.Equal(json, await new StreamReader(unpacked).ReadToEndAsync());

        // Other answers stay plain
        using var other = new HttpRequestMessage(HttpMethod.Get, "api/albums?limit=5");
        other.Headers.AcceptEncoding.ParseAdd("gzip");
        using var otherAnswer = await api.Http.SendAsync(other);
        Assert.Empty(otherAnswer.Content.Headers.ContentEncoding);
    }

    public static TheoryData<string> Transports => new() { "LongPolling", "ServerSentEvents", "WebSockets" };

    [Theory]
    [MemberData(nameof(Transports))]
    public async Task PlaybackHub_ThroughTheHandler(string transport)
    {
        await using var coral = await LibraryFixture.Start();
        var login = await coral.SignInOwner(CoralApi.Desktop);
        var kind = Enum.Parse<HttpTransportType>(transport);

        await using var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(coral.BaseAddress, "hubs/playback"), o =>
            {
                o.Transports = kind;
                o.AccessTokenProvider = () => Task.FromResult(login.AccessToken);
                o.HttpMessageHandlerFactory = _ => coral.Handler;
                o.WebSocketFactory = async (context, cancel) =>
                {
                    var client = coral.CreateWebSocketClient();
                    // The hub reads the token from the query on WebSockets, as browsers send it
                    var uri = new UriBuilder(context.Uri) { Query = $"{context.Uri.Query.TrimStart('?')}&access_token={login.AccessToken}" };
                    return await client.ConnectAsync(uri.Uri, cancel);
                };
            })
            .Build();
        var devices = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<JsonElement>("DevicesChanged", list => devices.TrySetResult(list));

        await hub.StartAsync();
        var snapshot = await hub.InvokeAsync<JsonElement>("Register", true, true);

        Assert.Equal(JsonValueKind.Object, snapshot.ValueKind);
        Assert.Contains((await devices.Task.WaitAsync(TimeSpan.FromSeconds(10))).EnumerateArray(),
            d => d.GetProperty("id").GetGuid() == login.DeviceId);
        await hub.StopAsync();
    }

    [Fact]
    public async Task ServerFile_WhileRunning_SaysBuiltInWithNoAddress()
    {
        await using (await LibraryFixture.Start())
        {
            var holder = DataFolderLock.ReadHolder(TestFolders.Data);

            Assert.Equal(DataFolderHolderKind.Embedded, holder!.Kind);
            Assert.Equal(Environment.ProcessId, holder.Pid);
            Assert.Empty(holder.Addresses);
        }

        Assert.Null(DataFolderLock.ReadHolder(TestFolders.Data));
    }

    [Fact]
    public async Task Start_WhileTheFolderIsInUse_FailsAndChangesNothing()
    {
        var before = TestFolders.Files(TestFolders.Data);

        using (DataFolderLock.Acquire(TestFolders.Data))
        {
            await Assert.ThrowsAsync<DataFolderInUseException>(LibraryFixture.Start);
        }

        Assert.Equal(before, TestFolders.Files(TestFolders.Data));
    }

    [Fact]
    public async Task Restart_KeepsTheLibrary_AndLeavesNoFileOpen()
    {
        await using (var coral = await LibraryFixture.Start())
        {
            using var api = LibraryFixture.Api(coral);
            api.SignedInAs(await coral.SignInOwner(CoralApi.Desktop));
            Assert.Equivalent(fixture.Library, await api.Snapshot(), strict: true);
        }

        var data = TestFolders.Data;
        Assert.Empty(Directory.EnumerateFiles(data, "*-wal").Concat(Directory.EnumerateFiles(data, "*-shm")));
        Assert.False(File.Exists(Path.Combine(data, DataFolderLock.ServerFileName)));
        foreach (var database in new[] { "coral.db", "embeddings.db" })
        {
            using var exclusive = new FileStream(Path.Combine(data, database), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }

        using (var duck = new DuckDBConnection($"Data Source={Path.Combine(data, "embeddings.db")}"))
        {
            duck.Open();
        }

        using (DataFolderLock.Acquire(data))
        {
        }
    }
}

/// <summary>Keeps every warning logged.</summary>
public sealed class ListLoggerProvider : ILoggerProvider
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _warnings = new();

    public IReadOnlyCollection<string> Warnings => _warnings;

    public ILogger CreateLogger(string categoryName) => new Logger(_warnings);

    public void Dispose()
    {
    }

    private sealed class Logger(System.Collections.Concurrent.ConcurrentQueue<string> warnings) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
                warnings.Enqueue(formatter(state, exception));
        }
    }
}
