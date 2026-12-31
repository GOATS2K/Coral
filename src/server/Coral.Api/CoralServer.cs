using System.IdentityModel.Tokens.Jwt;
using System.Reflection;
using Coral.Api.Auth;
using Coral.Api.Middleware;
using Coral.Api.Workers;
using Coral.Configuration;
using Coral.Configuration.Models;
using Coral.Database;
using Coral.Dto.Auth;
using Coral.Services.DataMigrations;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Coral.Api;

public record CoralServerOptions
{
    public string[] Args { get; init; } = [];

    /// <summary>
    /// Hosted inside the desktop app: requests are served in-process (TestServer) with no network listener, no
    /// HTTPS redirect and no Swagger UI. See <see cref="CoralHost.StartEmbedded"/>.
    /// </summary>
    public bool Embedded { get; init; }

    /// <summary>Runs last on the service collection, before the app is built. For tests: replace a service.</summary>
    public Action<IServiceCollection>? ConfigureServices { get; init; }
}

/// <summary>
/// Builds the Coral server: services, workers, authentication and the request pipeline. The standalone server
/// (Program.cs) and the desktop app's embedded server both build it here, so they behave the same.
/// </summary>
public static class CoralServer
{
    /// <summary>The one answer sent with gzip when an app asks for it.</summary>
    public const string AlbumListPath = "/api/albums/all";

    /// <exception cref="DataFolderInUseException">
    /// Another Coral process has the data folder open. Nothing in it was written.
    /// </exception>
    /// <exception cref="ListenException">Listen in config.json has an address Coral can't use.</exception>
    public static WebApplication Build(CoralServerOptions options)
    {
        // One process per data folder. A folder given with CORAL_Paths__Data (StartEmbedded sets it) is locked before
        // the configuration is read, so a folder in use gets no config.json. The default folder is known only from
        // the configuration; if another server has it, its config.json exists already and reading writes nothing.
        var folderLock = ApplicationConfiguration.DataDirectoryOverride is { } givenFolder
            ? DataFolderLock.Acquire(givenFolder)
            : null;
        try
        {
            var coralConfig = ApplicationConfiguration.GetConfiguration();
            folderLock ??= DataFolderLock.Acquire(ApplicationConfiguration.AppData);
            return Build(options, coralConfig, folderLock);
        }
        catch
        {
            folderLock?.Dispose();
            throw;
        }
    }

    private static WebApplication Build(CoralServerOptions options, IConfiguration coralConfig, DataFolderLock folderLock)
    {
        ApplicationConfiguration.EnsureDirectoriesAreCreated();

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            // appsettings.json isn't watched either (see ApplicationConfiguration.LoadConfiguration)
            Args = ["--hostBuilder:reloadConfigOnChange=false", .. options.Args],
            // MVC finds controllers from the application name; inside the desktop app the entry assembly isn't this one
            ApplicationName = typeof(CoralServer).Assembly.GetName().Name,
            ContentRootPath = options.Embedded ? AppContext.BaseDirectory : null,
        });

        if (options.Embedded)
        {
            builder.WebHost.UseTestServer();
        }
        else
        {
            // --urls and ASPNETCORE_URLS win; else Listen in config.json says where the server answers
            var listen = ListenAddress.Decide(builder.Configuration,
                coralConfig.GetSection("Listen").Get<ListenSettings>() ?? new ListenSettings());
            builder.Services.AddSingleton(listen);
            builder.WebHost.ConfigureKestrel(listen.Configure);
        }

        // Configure IOptions for ServerConfiguration
        builder.Services.Configure<ServerConfiguration>(coralConfig);

        // Add services to the container.
        builder.Services.AddSingleton(folderLock);
        builder.Services.AddSingleton(new ServerInstance(folderLock.InstanceId));
        builder.Services.AddDbContext<CoralDbContext>();
        builder.Services.AddServices();
        // gzip for the album list only (AlbumListPath): 4.2 MB of JSON for 5,052 albums, 1.25 MB packed. Also
        // over https: the answer has no secret in it that a guessed request could find out.
        builder.Services.AddResponseCompression(compression =>
        {
            compression.EnableForHttps = true;
            compression.Providers.Clear();
            compression.Providers.Add<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProvider>();
            compression.MimeTypes = ["application/json"];
        });
        builder.Services.Configure<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProviderOptions>(gzip =>
            gzip.Level = System.IO.Compression.CompressionLevel.Fastest);
        builder.Services.AddHttpClient();
        builder.Services.AddHostedService<PluginInitializer>();
        builder.Services.AddSingleton<EmbeddingWorker>();
        builder.Services.AddHostedService<EmbeddingWorker>(sp => sp.GetRequiredService<EmbeddingWorker>());
        builder.Services.AddHostedService<FingerprintWorker>();
        builder.Services.AddHostedService<MixWorker>();
        builder.Services.AddHostedService<DataMigrationWorker>();
        builder.Services.AddHostedService<ScanWorker>();
        builder.Services.AddHostedService<TagWriteWorker>();
        builder.Services.AddHostedService<FileSystemWatcherWorker>();
        builder.Services.AddHostedService<ScheduledTasksWorker>();
        builder.Services.AddSingleton(Coral.Services.LastFm.LastFmKey.Of(
            coralConfig.GetSection("LastFm").Get<LastFmSettings>(), typeof(CoralServer).Assembly));
        builder.Services.AddHttpClient(nameof(Coral.Services.LastFm.LastFmClient), http => http.Timeout = TimeSpan.FromSeconds(30))
            .RemoveAllLoggers(); // Several lines for each request, every few seconds while a user connects
        builder.Services.AddHostedService<ScrobbleWorker>();
        builder.Services.AddGpuRuntime();
        builder.Services.AddHttpContextAccessor();

        builder.Services.AddControllers(mvc => mvc.Filters.Add<EmbeddingsUnavailableFilter>()).ConfigureApiBehaviorOptions(api =>
        {
            // Malformed ids and invalid bodies answer with an ApiError like every other error, not ProblemDetails
            api.InvalidModelStateResponseFactory = context => new Microsoft.AspNetCore.Mvc.BadRequestObjectResult(new Coral.Dto.ApiError(
                string.Join(" ", context.ModelState
                    .Where(entry => entry.Value?.Errors.Count > 0)
                    .Select(entry => $"{(entry.Key.Length > 0 ? entry.Key : "body")}: " +
                                     string.Join(" ", entry.Value!.Errors.Select(e =>
                                         e.ErrorMessage.Length > 0 ? e.ErrorMessage : "is invalid.")))))
            );
        });
        // A queue report holds every entry (about 130 bytes each): a queue from the Tracks page has 500, and an album or
        // playlist can be longer. SignalR's default of 32 KB closed the connection at about 250 entries.
        builder.Services.AddSignalR(hub => hub.MaximumReceiveMessageSize = 1024 * 1024).AddJsonProtocol(signalR =>
            signalR.PayloadSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
        builder.Services.AddSingleton(TimeProvider.System);
        // Settings › About: this server's version, commit and commit date (GET /api/version).
        builder.Services.AddSingleton(BuildInfo.Of(typeof(CoralServer).Assembly));
        // The newest Coral release, read once a day in Release builds outside Development (GET /api/version's latest).
        builder.Services.AddHttpClient(Coral.Api.Updates.GitHubReleaseSource.ClientName, (sp, http) =>
            Coral.Api.Updates.GitHubReleaseSource.Configure(http, sp.GetRequiredService<BuildInfo>()));
        builder.Services.AddSingleton<Coral.Api.Updates.IReleaseSource, Coral.Api.Updates.GitHubReleaseSource>();
        builder.Services.AddSingleton<Coral.Api.Updates.UpdateCheck>();
        // The built-in server in Coral Desktop never checks: the app checks for itself and its server (one notice).
        if (!options.Embedded) builder.Services.AddHostedService<UpdateCheckWorker>();
        builder.Services.AddSingleton<Coral.Services.RemoteControl.PlayingTracks>();
        builder.Services.AddSingleton<Coral.Api.RemoteControl.PlaybackCoordinator>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<Coral.Api.RemoteControl.PlaybackCoordinator>());
        // ASP.NET warns on every request that finds a check Degraded; a monitor polling /api/health would flood the log.
        // The artwork service logs its reason once instead.
        builder.Logging.AddFilter("Microsoft.Extensions.Diagnostics.HealthChecks.DefaultHealthCheckService", LogLevel.Error);
        builder.Services.AddHealthChecks()
            // Degraded, not Unhealthy: music still indexes and plays without artwork
            .AddCheck("artwork", () => Coral.Services.ArtworkImage.Unavailable is { } problem
                ? Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Degraded(problem)
                : Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy())
            .AddCheck<DataMigrationHealthCheck>("data-migrations")
            // Degraded: everything but sound analysis works (osx-x64 has no ONNX Runtime library)
            .AddCheck("sound-analysis", () => Coral.Inference.SoundAnalysisSupport.Unavailable is { } problem
                ? Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Degraded(problem)
                : Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy())
            // Degraded: everything but recommendations works
            .AddCheck("embeddings", () => Coral.Services.EmbeddingService.Unavailable is { } problem
                ? Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Degraded(problem)
                : Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy());
        // Web sessions are signed with these keys; the default (the user profile, /root in Docker) is lost on every
        // container recreate and missing for service accounts. Native clients use the JWT secret in config.json.
        var keysDirectory = Directory.CreateDirectory(ApplicationConfiguration.DataProtectionKeys);
        builder.Services.AddDataProtection()
            .PersistKeysToFileSystem(keysDirectory)
            .SetApplicationName("Coral");

        // Authentication with Cookie + JWT Bearer schemes
        var jwtSettings = coralConfig.GetSection("Jwt").Get<JwtSettings>() ?? new JwtSettings();
        var jwtKey = new SymmetricSecurityKey(Convert.FromBase64String(jwtSettings.Secret));

        builder.Services.AddAuthentication(authOptions =>
        {
            // Default scheme selection based on request
            authOptions.DefaultScheme = AuthConstants.Schemes.CoralAuth;
            authOptions.DefaultChallengeScheme = AuthConstants.Schemes.CoralAuth;
        })
        .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, cookieOptions =>
        {
            // Plain http works from the local network; from anywhere outside Production or with Auth:AllowHttpCookies
            var allowHttpCookies = coralConfig.GetValue<bool>("Auth:AllowHttpCookies");
            cookieOptions.Cookie = new AuthCookieBuilder(
                allowHttpFromAnywhere: builder.Environment.EnvironmentName != "Production" || allowHttpCookies)
            {
                Name = AuthConstants.Cookies.AuthCookie,
                HttpOnly = true,
                IsEssential = true,
                SameSite = builder.Environment.EnvironmentName == "Production" ? SameSiteMode.Strict : SameSiteMode.Unspecified,
            };
            cookieOptions.ExpireTimeSpan = TimeSpan.FromDays(jwtSettings.SessionExpirationDays);
            cookieOptions.SlidingExpiration = true;
            cookieOptions.Events.OnRedirectToLogin = context =>
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
        })
        .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, jwtOptions =>
        {
            jwtOptions.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = jwtKey,
                ValidateIssuer = false,
                ValidateAudience = false,
                ValidateLifetime = true,
                RequireExpirationTime = false, // Session validity is controlled by the database
                NameClaimType = JwtRegisteredClaimNames.Sub,
                RoleClaimType = AuthConstants.ClaimTypes.Role
            };
            // Browsers and native WebSocket clients can't set headers on a WebSocket: hubs take the token from the query
            jwtOptions.Events = new JwtBearerEvents
            {
                OnMessageReceived = context =>
                {
                    var token = context.Request.Query["access_token"].FirstOrDefault();
                    if (!string.IsNullOrEmpty(token) && context.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                        context.Token = token;
                    return Task.CompletedTask;
                },
            };
        })
        .AddPolicyScheme(AuthConstants.Schemes.CoralAuth, "Cookie or JWT", policyOptions =>
        {
            policyOptions.ForwardDefaultSelector = context =>
            {
                // Check for Authorization header with Bearer token
                var authHeader = context.Request.Headers.Authorization.FirstOrDefault();
                if (!string.IsNullOrEmpty(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                {
                    return JwtBearerDefaults.AuthenticationScheme;
                }

                // Check for cookie
                return context.Request.Cookies.ContainsKey(AuthConstants.Cookies.AuthCookie)
                    ? CookieAuthenticationDefaults.AuthenticationScheme
                    // Default to JWT (will fail auth if no token, which is correct behavior)
                    : JwtBearerDefaults.AuthenticationScheme;
            };
        });
        builder.Services.AddAuthorization();
        // Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(conf =>
        {
            conf.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo
            {
                Title = "Coral",
                Version = "v1",
            });
            conf.SupportNonNullableReferenceTypes();
            conf.SchemaFilter<RequiredNotNullableSchemaFilter>();
            conf.SchemaFilter<DescriptionSchemaFilter>();
            conf.OperationFilter<JsonOnlyOperationFilter>();
            // Use method name as operationId
            conf.CustomOperationIds(apiDesc => apiDesc.TryGetMethodInfo(out MethodInfo methodInfo) ? methodInfo.Name : null);
        });
        // return enums via their names instead of rank
        builder.Services.Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(jsonOptions =>
        {
            jsonOptions.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
            jsonOptions.SerializerOptions.Converters.Add(new UtcDateTimeConverter());
        });
        builder.Services.Configure<Microsoft.AspNetCore.Mvc.JsonOptions>(jsonOptions =>
        {
            jsonOptions.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
            jsonOptions.JsonSerializerOptions.Converters.Add(new UtcDateTimeConverter());
        });

        options.ConfigureServices?.Invoke(builder.Services);

        var app = builder.Build();

        // coral.server.json: who has the folder, and where it answers (Kestrel's real addresses, known once started)
        app.Lifetime.ApplicationStarted.Register(() =>
        {
            try
            {
                var addresses = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>().Features
                    .Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()?.Addresses ?? [];
                folderLock.WriteServerFile(
                    options.Embedded ? DataFolderHolderKind.Embedded : DataFolderHolderKind.Standalone, addresses);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                app.Logger.LogWarning(e, "Couldn't write {File}. Coral Desktop can't find this server.",
                    DataFolderLock.ServerFileName);
            }
        });
        app.Lifetime.ApplicationStopping.Register(() =>
        {
            try
            {
                folderLock.DeleteServerFile();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The next holder deletes it
            }
        });

        // Any exception no controller handled: logged, and answered with an ApiError (500), never a stack trace
        app.UseExceptionHandler(handler => handler.Run(async context =>
        {
            var exception = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
            context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Coral.Api.UnhandledException")
                .LogError(exception, "Unhandled exception on {Method} {Path}", context.Request.Method, context.Request.Path);
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            await context.Response.WriteAsJsonAsync(new Coral.Dto.ApiError("Something went wrong on the server. Check the server log."));
        }));

        // API responses that carry no body (a bad or expired token, an unknown route) get an ApiError too
        app.UseStatusCodePages(async statusContext =>
        {
            var http = statusContext.HttpContext;
            if (!http.Request.Path.StartsWithSegments("/api"))
                return;
            var error = http.Response.StatusCode switch
            {
                StatusCodes.Status401Unauthorized => "You’re signed out. Sign in again.",
                StatusCodes.Status403Forbidden => "Not allowed.",
                StatusCodes.Status404NotFound => "Not found.",
                StatusCodes.Status405MethodNotAllowed => "This route doesn't take that method.",
                _ => null,
            };
            if (error != null)
                await http.Response.WriteAsJsonAsync(new Coral.Dto.ApiError(error));
        });

        // Configure the HTTP request pipeline.
        if (app.Environment.IsDevelopment() && !options.Embedded)
        {
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        app.UseCors(cors =>
        {
            cors
            .SetIsOriginAllowed(_ => true)
            .AllowAnyMethod()
            .AllowAnyHeader()
            .AllowCredentials();
        });

        if (!options.Embedded)
        {
            app.UseHttpsRedirection();
        }

        // A shared album's page and API: no search engine lists them, and the address (its link) goes to no other site
        app.UseWhen(http => http.Request.Path.StartsWithSegments("/share") || http.Request.Path.StartsWithSegments("/api/shared"),
            branch => branch.Use((http, next) =>
            {
                http.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
                http.Response.Headers["Referrer-Policy"] = "no-referrer";
                return next(http);
            }));

        // serve SPA route
        app.UseStaticFiles();

        // Only when the app asks for it (Accept-Encoding). Apps that don't ask get plain JSON, as before.
        app.UseWhen(http => http.Request.Path.Equals(AlbumListPath, StringComparison.OrdinalIgnoreCase),
            branch => branch.UseResponseCompression());

        app.UseAuthentication();
        app.UseSessionValidation();
        app.UseAuthorization();

        app.MapHealthChecks("/api/health", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
        {
            // The status, then each check's own description: only fixed, friendly lines (the endpoint is anonymous, so
            // no paths or exception text)
            ResponseWriter = async (context, report) =>
            {
                context.Response.ContentType = "text/plain; charset=utf-8";
                var reasons = report.Entries.Values
                    .Where(e => e.Status != Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Healthy && e.Description != null)
                    .Select(e => e.Description);
                await context.Response.WriteAsync(string.Join("\n", reasons.Prepend(report.Status.ToString())));
            },
        }).AllowAnonymous();
        app.MapControllers();
        app.MapHub<LibraryHub>("/hubs/library");
        app.MapHub<Coral.Api.RemoteControl.PlaybackHub>("/hubs/playback");
        // An unknown API route is an ApiError 404, never the web client's index.html
        app.MapFallback("/api/{**path}", (HttpContext http) =>
            Results.Json(new Coral.Dto.ApiError($"No API route {http.Request.Method} {http.Request.Path}."),
                statusCode: StatusCodes.Status404NotFound));
        // A shared album's page has its preview card in the HTML. It opens also in a browser whose session has ended
        app.MapMethods("/share/{token}/{page?}", ["GET", "HEAD"], SharePage.Get).AllowAnonymous()
            .WithMetadata(new Attributes.SkipSessionValidationAttribute()).ExcludeFromDescription();
        // The web client (coral-web) routes on the client: every other path gets its index.html
        app.MapFallbackToFile("index.html");

        return app;
    }

    /// <summary>
    /// A database a newer Coral migrated has migrations this build doesn't know. Running on it would use a schema this
    /// build was not written for, so it stops before anything opens the database (task 438).
    /// </summary>
    public static async Task RefuseNewerDatabase(CoralDbContext db)
    {
        var known = db.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
        var unknown = (await db.Database.GetAppliedMigrationsAsync()).Where(m => !known.Contains(m)).ToList();
        if (unknown.Count > 0) throw new DatabaseTooNewException(unknown);
    }

    /// <summary>
    /// Before migrations change a database that already has data, a copy of it goes to backups/ next to it
    /// (coral-before-&lt;the last migration it had&gt;.db), so going back to the older Coral by hand is possible. With
    /// no schema migration pending, a data migration this database hasn't had (<see cref="DataMigrationRunner"/>) also
    /// gets a copy first (coral-before-&lt;its Id&gt;.db); a database with no tracks has nothing to keep. SQLite
    /// writes it (VACUUM INTO): a file copy can miss what is still in the WAL. Only the newest copy is kept, and the
    /// older one is deleted only after the new one is made. When the copy can't be made (no space, no access), this
    /// throws <see cref="DatabaseBackupException"/> before anything changed: the migration never runs without it.
    /// </summary>
    /// <param name="freeBytes">For tests: the free bytes in a folder.</param>
    /// <param name="dataMigrations">For tests: the Ids of the data migrations this build has.</param>
    public static async Task BackUpBeforeMigrating(CoralDbContext db, ILogger logger, Func<string, long>? freeBytes = null,
        IEnumerable<string>? dataMigrations = null)
    {
        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToList();
        if (applied.Count == 0) return;
        var schemaPending = (await db.Database.GetPendingMigrationsAsync()).Any();
        var dataPending = await PendingDataMigrations(db, dataMigrations ?? DataMigrationRunner.Discover().Select(m => m.Id), schemaPending);
        var before = schemaPending ? applied[^1] : dataPending.FirstOrDefault();
        if (before == null) return;
        var file = db.Database.GetDbConnection().DataSource;
        if (string.IsNullOrEmpty(file) || file == ":memory:" || !File.Exists(file)) return;
        var folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!, "backups");
        // A data migration that failed or was stopped runs again on the next start. The copy made before it is kept:
        // a new one would hold the half-migrated database and replace the only copy from before the update.
        if (!schemaPending && CopyBefore(folder, dataPending) is { } kept)
        {
            logger.LogInformation("Kept the database copy {Backup}", kept);
            return;
        }
        var backup = Path.Combine(folder, $"coral-before-{before}.db");
        try
        {
            Directory.CreateDirectory(folder);
            // The copy is at most the database and its WAL; keep a little more for the file system.
            var needed = new FileInfo(file).Length + (File.Exists(file + "-wal") ? new FileInfo(file + "-wal").Length : 0) + 16 * 1024 * 1024;
            var free = freeBytes?.Invoke(folder) ?? new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace;
            if (free < needed)
                throw new DatabaseBackupException(DatabaseBackupException.NoSpace,
                    $"{free} bytes free in {folder}, {needed} needed");
            if (File.Exists(backup)) File.Delete(backup);
            await db.Database.ExecuteSqlRawAsync("VACUUM INTO {0}", backup);
            // The data migrations still to run when it was made, one Id a line (see CopyBefore)
            await File.WriteAllLinesAsync(backup + PendingSuffix, dataPending);
            foreach (var old in Directory.EnumerateFiles(folder, "coral-before-*.db").Where(f => !string.Equals(f, backup, StringComparison.Ordinal)))
            {
                File.Delete(old);
                File.Delete(old + PendingSuffix);
            }
            logger.LogInformation("Copied the database to {Backup} before migrating it", backup);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            try { if (File.Exists(backup)) File.Delete(backup); File.Delete(backup + PendingSuffix); } catch (IOException) { }
            var noSpace = e is Microsoft.Data.Sqlite.SqliteException { SqliteErrorCode: 13 } // SQLITE_FULL
                          || (e is IOException io && ((io.HResult & 0xFFFF) is 0x27 or 0x70 || io.HResult == 28));
            logger.LogError(e, "Couldn't copy the database to {Backup} before migrating it: the migration doesn't run", backup);
            throw new DatabaseBackupException(noSpace ? DatabaseBackupException.NoSpace : DatabaseBackupException.Failed, e.Message, e);
        }
    }

    private const string PendingSuffix = ".pending";

    /// <summary>
    /// The data migrations this database hasn't had, in the order they run. Before schema migrations, a database that
    /// has no DataMigrations table yet has had none. With no schema migration pending: none when the database has no
    /// tracks and nothing recorded (the runner records them all without running).
    /// </summary>
    private static async Task<List<string>> PendingDataMigrations(CoralDbContext db, IEnumerable<string> ids, bool schemaPending)
    {
        HashSet<string> applied;
        try
        {
            applied = (await db.DataMigrations.Select(m => m.Id).ToListAsync()).ToHashSet(StringComparer.Ordinal);
        }
        catch (Microsoft.Data.Sqlite.SqliteException) when (schemaPending)
        {
            applied = [];
        }
        var pending = ids.Where(id => !applied.Contains(id)).Order(StringComparer.Ordinal).ToList();
        if (!schemaPending && applied.Count == 0 && !await db.Tracks.AnyAsync()) return [];
        return pending;
    }

    /// <summary>A copy in this folder made when all of these data migrations were still to run, or null.</summary>
    private static string? CopyBefore(string folder, List<string> dataPending)
    {
        if (!Directory.Exists(folder)) return null;
        return Directory.EnumerateFiles(folder, "coral-before-*.db")
            .Order(StringComparer.Ordinal)
            .FirstOrDefault(copy => File.Exists(copy + PendingSuffix)
                                    && dataPending.All(File.ReadAllLines(copy + PendingSuffix).ToHashSet(StringComparer.Ordinal).Contains));
    }

    /// <summary>
    /// Entity Framework marks a migration that runs with a row in __EFMigrationsLock, and waits forever while there is
    /// one. A Coral killed during a migration leaves its row. This process holds the data folder (<see cref="DataFolderLock"/>),
    /// so a row here is always such a leftover.
    /// </summary>
    public static async Task RemoveLeftoverMigrationLock(CoralDbContext db)
    {
        var hasTable = await db.Database
            .SqlQueryRaw<int>("SELECT count(*) AS Value FROM sqlite_master WHERE type = 'table' AND name = '__EFMigrationsLock'").SingleAsync();
        if (hasTable > 0)
            await db.Database.ExecuteSqlRawAsync("DELETE FROM __EFMigrationsLock");
    }

    /// <summary>Makes a new database, or brings an older one up to date.</summary>
    public static async Task Migrate(CoralDbContext db, ILogger logger)
    {
        await RefuseNewerDatabase(db);
        await BackUpBeforeMigrating(db, logger);
        await RemoveLeftoverMigrationLock(db);
        // Entity Framework turns WAL on only when it makes the file itself, and the lines above already opened it.
        // Without WAL a save can be lost with no error while something else reads the database.
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode = WAL");
        await db.Database.MigrateAsync();
    }

    /// <summary>Applies database migrations and initializes the embeddings database. Call before starting.</summary>
    public static async Task InitializeDatabases(WebApplication app)
    {
        try
        {
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CoralDbContext>();
            await Migrate(db, app.Logger);

            WarnAboutMissingTools(app.Logger);
            await WarnAboutOwnerWithoutPassword(db, app.Logger);
        }
        catch (Exception ex) when (ex is not (DatabaseTooNewException or DatabaseBackupException))
        {
            Console.WriteLine("Failed to run migrations or initialize databases.");
            Console.WriteLine(ex.Message);
        }

        // Logs and records its own failure (EmbeddingService.Unavailable, shown by /api/health)
        await app.Services.GetRequiredService<Coral.Services.IEmbeddingService>().InitializeAsync();
    }

    /// <summary>One warning at startup naming the external programs that aren't on PATH, and what goes without them.</summary>
    private static void WarnAboutMissingTools(ILogger logger)
    {
        var tools = new List<MissingTool>
        {
            new("ffmpeg", "no transcoding, HLS or downloads in other formats"),
            new("ffprobe", "files ATL can't identify have no codec until a restart finds ffprobe"),
        };
        if (OperatingSystem.IsWindows())
            tools.Add(new("qaac", "AAC uses FFmpeg's encoder instead of Apple's"));

        var missing = tools.Where(t => !Coral.Encoders.CommonEncoderMethods.CheckEncoderExists(t.Program)).ToList();
        if (missing.Count > 0)
            logger.LogWarning("Not on PATH: {Tools}",
                string.Join("; ", missing.Select(t => $"{t.Program} ({t.WithoutIt})")));
    }

    /// <summary>
    /// While the owner has no password, anyone who signs in as them with local sign-in can set the first one: say so
    /// on every start until it is set.
    /// </summary>
    private static async Task WarnAboutOwnerWithoutPassword(CoralDbContext db, ILogger logger)
    {
        var owner = await db.Users
            .Where(u => u.Role == Coral.Database.Models.UserRole.Admin)
            .OrderBy(u => u.CreatedAt)
            .FirstOrDefaultAsync();
        if (owner is { HasPassword: false })
            logger.LogWarning("The owner {Username} has no password. Anyone on the local network can set one.", owner.Username);
    }

    private record MissingTool(string Program, string WithoutIt);
}
