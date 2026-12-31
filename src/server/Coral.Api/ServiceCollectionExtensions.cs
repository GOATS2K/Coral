using Coral.Services.Delivery;
using Coral.Database.Models;
using Coral.Encoders;
using Coral.Events;
using Coral.PluginBase;
using Coral.PluginHost;
using Coral.Services;
using Coral.Services.Mixes;
using Coral.Services.ChannelWrappers;
using Coral.Services.Helpers;
using Coral.Services.Indexer;
using Coral.Services.LastFm;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace Coral.Api
{
    public static class ServiceCollectionExtensions
    {
        public static void AddServices(this IServiceCollection services)
        {
            // Add memory caching for recommendations with size limit
            services.AddMemoryCache(options =>
            {
                options.SizeLimit = 1000; // Maximum 1000 cached entries
            });

            services.AddScoped<IAlbumMappingHelper, AlbumMappingHelper>();
            services.AddScoped<Coral.Database.ICurrentUser, HttpCurrentUser>();
            services.AddScoped<IFavoritedMappingHelper, FavoritedMappingHelper>();
            services.AddScoped<ILibraryService, LibraryService>();
            services.AddSingleton<TrackListCache>();
            services.AddSingleton(new AudioMd5Reader());
            services.AddSingleton<MergedNamesCache>();
            services.AddScoped<ITrackGroupService, TrackGroupService>();
            services.AddScoped<IIndexerService, IndexerService>();
            // A factory: the constructor's optional migration list is for tests, and DI would hand it an empty one
            services.AddSingleton<Coral.Services.DataMigrations.DataMigrationStatus>();
            services.AddScoped(sp => new Coral.Services.DataMigrations.DataMigrationRunner(
                sp.GetRequiredService<Coral.Database.CoralDbContext>(),
                sp.GetRequiredService<Coral.Services.DataMigrations.DataMigrationStatus>(),
                sp.GetRequiredService<ILogger<Coral.Services.DataMigrations.DataMigrationRunner>>()));
            services.AddScoped<ISearchService, SearchService>();
            services.AddScoped<IArtworkService, ArtworkService>();
            services.AddScoped<IPaginationService, PaginationService>();
            services.AddScoped<IPlaylistService, PlaylistService>();
            services.AddScoped<PlaylistRecommender>();
            services.AddScoped<IUserPlaylistService, UserPlaylistService>();
            services.AddScoped<ITrackDeliveryService, TrackDeliveryService>();
            services.AddSingleton<ISyncJobStore, SyncJobStore>();
            services.AddScoped<IFileSystemService, FileSystemService>();
            services.AddSingleton<FolderCounter>();
            services.AddScoped<IFavoritesService, FavoritesService>();
            services.AddScoped<IRecommendationExclusionService, RecommendationExclusionService>();
            services.AddScoped<IArtistListService, ArtistListService>();
            services.AddScoped<IArtistNamesService, ArtistNamesService>();
            services.AddScoped<IHistoryService, HistoryService>();

            // The tag editor: one queue for every change to music files
            services.AddSingleton<Coral.Services.Tagging.TagWriter>();
            services.AddSingleton<Coral.Services.Tagging.TagSteps>();
            // Its work runs in the scan worker's queue: no scan or file event ever runs beside a save or its Undo
            services.AddSingleton(sp => new Coral.Services.Tagging.TagWriteQueue
            {
                Owner = work => sp.GetRequiredService<IScanChannel>().Queue(
                    new ScanJob(new MusicLibrary { LibraryPath = "" }, ScanType.Tagging, Work: work)),
            });
            services.AddSingleton<Coral.Services.Tagging.TagSaveProgress>();
            services.AddSingleton<Coral.Services.Tagging.OwnChanges>();
            services.AddSingleton<Coral.Services.Tagging.TagStartup>();
            services.AddSingleton(new Coral.Services.Tagging.TagUndoStore(
                Path.Combine(Coral.Configuration.ApplicationConfiguration.AppData, "tag-undo")));
            services.AddScoped<Coral.Services.Tagging.ILibraryRefresh, Coral.Services.Tagging.LibraryRefresh>();
            services.AddScoped<Coral.Services.Tagging.TagEditService>();
            services.AddScoped<Coral.Services.Converting.ConvertService>();
            services.AddSingleton<IHostServiceProxy, HostServiceProxy>();
            services.AddSingleton<IPluginContext, PluginContext>();
            services.AddSingleton<MusicLibraryRegisteredEventEmitter>();
            services.AddSingleton<IServiceProxy, ServiceProxy>();
            services.AddSingleton<IEncoderFactory, EncoderFactory>();
            services.AddSingleton<ITranscoderService, TranscoderService>();
            services.AddSingleton<IActionDescriptorChangeProvider>(MyActionDescriptorChangeProvider.Instance);
            services.AddSingleton(MyActionDescriptorChangeProvider.Instance);
            services.AddSingleton<IEmbeddingChannel, EmbeddingChannel>();
            services.AddSingleton<IEmbeddingService, EmbeddingService>();
            services.AddScoped<IAnalysisRequests, AnalysisRequests>();
            services.AddSingleton(sp => new InferenceService(sp.GetRequiredService<HttpClient>(),
                sp.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping));
            services.AddSingleton<IEmbeddingModelDownloader>(sp => sp.GetRequiredService<InferenceService>());
            services.AddSingleton<ITrackAnalyser>(sp => sp.GetRequiredService<InferenceService>());
            services.AddSingleton<IChromaReader>(sp => sp.GetRequiredService<InferenceService>());
            services.AddSingleton<IMixIdentifier, MixIdentifier>();
            services.AddSingleton<LibraryLearning>();
            services.AddSingleton<MixQueue>();
            services.AddSingleton<IMixEvents, MixEvents>();
            services.AddScoped<IMixService, MixService>();
            services.AddScoped<MixSearches>();
            services.AddScoped<MixFiles>();

            // Phase 1: New refactored services
            services.AddSingleton<IScanChannel, ScanChannel>();
            services.AddSingleton<RunningScan>();

            // Phase 2: Indexer refactored services
            services.AddScoped<IDirectoryScanner, DirectoryScanner>();
            services.AddSingleton<LibraryHubAdmins>();
            services.AddSingleton<ScanReporter>();
            services.AddSingleton<IScanReporter>(sp => sp.GetRequiredService<ScanReporter>());
            // The channel tells the reporter of each queued scan, so clients can show it waits
            services.AddSingleton<IScanQueueListener>(sp => sp.GetRequiredService<ScanReporter>());

            // Auth services
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton<ISessionCacheService, SessionCacheService>();
            services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
            services.AddScoped<IUserService, UserService>();
            services.AddScoped<IAuthService, AuthService>();
            services.AddScoped<IDeviceService, DeviceService>();
            services.AddSingleton<ISignedUrlService, SignedUrlService>();

            // Albums shared with a link
            services.AddSingleton<Coral.Services.Sharing.SharedLinkCutoff>();
            services.AddSingleton<Coral.Services.Sharing.SharedStreams>();
            services.AddSingleton(new Coral.Services.Sharing.FileCodecs());
            services.AddScoped<Coral.Services.Sharing.SharedLinkService>();
            services.AddScoped<SharedLinkFilter>();
            services.AddScoped<Coral.Services.Sharing.SharedAlbumService>();
            services.AddScoped<Coral.Services.Sharing.SharedAudio>();
            services.AddSingleton<Coral.Services.Sharing.SharedAudioSignal>();
            services.AddHostedService<Coral.Api.Workers.SharedAudioWorker>();

            // Last.fm
            services.AddSingleton<ScrobbleQueue>();
            services.AddSingleton(sp => new LastFmClient(
                () => sp.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(LastFmClient)), sp.GetRequiredService<LastFmKey>()));
            services.AddScoped<LastFmAccounts>();
        }
    }
}
