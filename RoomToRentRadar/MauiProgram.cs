using CommunityToolkit.Maui;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Storage;
using RoomToRentRadar.Client.Adapters;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Caching;
using RoomToRentRadar.Client.Adapters.Session;
using RoomToRentRadar.DeviceAdapters;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Services;
using RoomToRentRadar.Services.Auth.Core;
using RoomToRentRadar.Services.Chat;
using RoomToRentRadar.Services.Chat.Core;
using RoomToRentRadar.Services.Compare.Core;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Favourites.Core;
using RoomToRentRadar.Services.Listings.Core;
using RoomToRentRadar.Services.Maps;
using RoomToRentRadar.Services.Maps.Core;
using RoomToRentRadar.Services.Media.Core;
using RoomToRentRadar.Services.Navigation;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Notifications.Core;
using RoomToRentRadar.Services.Search.Core;
using SkiaSharp.Views.Maui.Controls.Hosting;
using Syncfusion.Maui.Toolkit.Hosting;
using IAppConnectivity = RoomToRentRadar.Client.Adapters.Abstractions.IConnectivity;
#if DEBUG
using RoomToRentRadar.Services.Media;
#endif

namespace RoomToRentRadar
{
    public static class MauiProgram
    {
        public static MauiApp CreateMauiApp()
        {
            var builder = MauiApp.CreateBuilder();
            builder
                .UseMauiApp<App>()
                .UseMauiCommunityToolkit()
                .ConfigureSyncfusionToolkit()
                .UseSkiaSharp()
                .ConfigureMauiHandlers(handlers =>
                {
#if ANDROID
                    handlers.AddHandler<Microsoft.Maui.Controls.Border, SafeBorderHandler>();
                    // Inputs render inside rounded <Border> containers, so strip Android's native EditText underline and 9-patch padding.
                    Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping("BorderlessInput", (handler, _) =>
                    {
                        handler.PlatformView.Background = null;
                        handler.PlatformView.SetPadding(0, 0, 0, 0);
                    });
                    Microsoft.Maui.Handlers.EditorHandler.Mapper.AppendToMapping("BorderlessInput", (handler, _) =>
                    {
                        handler.PlatformView.Background = null;
                        handler.PlatformView.SetPadding(0, 0, 0, 0);
                    });
#endif
#if WINDOWS
    				Microsoft.Maui.Controls.Handlers.Items.CollectionViewHandler.Mapper.AppendToMapping("KeyboardAccessibleCollectionView", (handler, view) =>
    				{
    					handler.PlatformView.SingleSelectionFollowsFocus = false;
    				});
#endif
                })
                .ConfigureFonts(fonts =>
                {
                    fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                    fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
                    fonts.AddFont("SegoeUI-Semibold.ttf", "SegoeSemibold");
                    fonts.AddFont("FluentSystemIcons-Regular.ttf", FluentUI.FontFamily);
                });

#if DEBUG
    		builder.Logging.AddDebug();
    		builder.Services.AddLogging(configure => configure.AddDebug());
#endif

            // Register Client Gateways (ADR-003 Decision 5 & NFR-05) and Offline Cache (ADR-004)
            SQLitePCL.Batteries_V2.Init();
            var apiOptions = ApiOptionsFactory.Create();
            var cacheOptions = new CacheOptions(Path.Combine(FileSystem.AppDataDirectory, "roomtorentradar-cache.db3"));
            builder.Services.AddSingleton<IAppConnectivity, MauiConnectivity>();
            builder.Services.AddClientAdapters(apiOptions);
            builder.Services.AddOfflineCache(apiOptions, cacheOptions);

            // Core UI & Device Services
            builder.Services.AddSingleton<MauiSecureSessionStore>();
            builder.Services.AddSingleton<ISessionStore>(sp => new CacheClearingSessionStore(
                sp.GetRequiredService<MauiSecureSessionStore>(),
                sp.GetRequiredService<ICacheStore>()));
            builder.Services.AddSingleton<IAppSession, AppSession>();
            builder.Services.AddSingleton<INavigationService, NavigationService>();
            // Google Sign-In (US13 / T13.6, ADR-005): out-of-git OAuth client config + WebAuthenticator PKCE + transient Step 1->2 store.
            builder.Services.AddSingleton(_ => GoogleAuthOptionsFactory.Create());
            builder.Services.AddSingleton<IGoogleAuthClient, MauiGoogleAuthClient>();
            builder.Services.AddSingleton<IGooglePendingRegistrationStore, GooglePendingRegistrationStore>();
            builder.Services.AddSingleton<ITermsAcceptanceCoordinator, TermsAcceptanceCoordinator>();
            builder.Services.AddSingleton<IDeviceActions, MauiDeviceActions>();
            builder.Services.AddSingleton<ISearchCriteriaStore, SearchCriteriaStore>();
            builder.Services.AddSingleton<ISavedSearchDraftStore, SavedSearchDraftStore>();
            builder.Services.AddSingleton<IReportDraftStore, ReportDraftStore>();
            builder.Services.AddSingleton<IPreferencesStore, MauiPreferencesStore>();
            builder.Services.AddSingleton<IHouseRulesAcknowledgement, HouseRulesAcknowledgement>();
            builder.Services.AddSingleton<ICampusSelectionService, CampusSelectionService>();
            builder.Services.AddSingleton<CampusSearchBridge>();
            builder.Services.AddSingleton<ICultureApplier, LocalizedStringsCultureApplier>();
            builder.Services.AddSingleton<ILanguageService, LanguageService>();
            builder.Services.AddSingleton<LanguageSessionBridge>();
            builder.Services.AddSingleton<IThemeApplier, MauiThemeApplier>();
            builder.Services.AddSingleton<IThemeService, ThemeService>();
            builder.Services.AddSingleton<ILocationService, MauiLocationService>();
            // One tile cache and one download client for every map (ADR-014).
            builder.Services.AddSingleton(_ => MapTileOptions.ForAppCache(FileSystem.CacheDirectory));
            builder.Services.AddSingleton(sp =>
            {
                var tiles = sp.GetRequiredService<MapTileOptions>();
                return new BoundedFileTileCache(tiles.CacheDirectory, tiles.CacheAge, tiles.MaxCacheBytes);
            });
            builder.Services.AddSingleton<IMapTileSourceFactory, MapTileSourceFactory>();
            builder.Services.AddSingleton<IMapFocusStore, MapFocusStore>();
            builder.Services.AddSingleton<INotificationPermissionService, MauiNotificationPermissionService>();
            builder.Services.AddSingleton<IPushTokenProvider, MauiPushTokenProvider>();
            builder.Services.AddSingleton<INotificationBadgeService, NotificationBadgeService>();
            builder.Services.AddSingleton<IPushRegistrationCoordinator, PushRegistrationCoordinator>();
            builder.Services.AddSingleton<IScreenService, MauiScreenService>();
            builder.Services.AddSingleton<IShareService, MauiShareService>();
            builder.Services.AddSingleton<IDelayProvider, SystemDelayProvider>();
            builder.Services.AddSingleton<IFavouriteFeedbackService, MauiFavouriteFeedbackService>();
            builder.Services.AddSingleton<IFavouriteCoordinator, FavouriteCoordinator>();

            // In-app chat (US14 / T14.2): one realtime connection + the Messages tab badge state.
            builder.Services.AddSingleton<IUiDispatcher, MauiUiDispatcher>();
            builder.Services.AddSingleton<IChatUnreadState, ChatUnreadState>();
            builder.Services.AddSingleton<IChatRealtimeCoordinator, ChatRealtimeCoordinator>();

            // Listing editor (US08 / T08.1): per-user draft files + device photo picker.
            builder.Services.AddSingleton<IListingDraftStore>(_ =>
                new FileListingDraftStore(FileSystem.AppDataDirectory));
            builder.Services.AddSingleton<IListingPhotoPickerService, MauiListingPhotoPickerService>();

            // Room comparison (US10 / T10.1): on-device SQLite tray + SkiaSharp PNG export.
            builder.Services.AddSingleton<ICompareTrayStore>(sp => new SqliteCompareTrayStore(
                cacheOptions.DatabasePath,
                sp.GetService<ILogger<SqliteCompareTrayStore>>()));
            builder.Services.AddSingleton<ICompareTrayService, CompareTrayService>();
            builder.Services.AddSingleton<IComparisonImageRenderer, SkiaComparisonImageRenderer>();
            builder.Services.AddSingleton<IComparisonExportFileService, MauiComparisonExportFileService>();

            // Media gallery (US03 / T03.2): disk-backed photo cache + device orientation sensor.
            builder.Services.AddSingleton<IPhotoContentCache>(_ =>
                new DiskPhotoContentCache(
                    new HttpClient { Timeout = TimeSpan.FromSeconds(30) },
                    Path.Combine(FileSystem.CacheDirectory, "photo-content"),
                    allowLocalFiles: ClientBuildInfo.IsDebugBuild));
            builder.Services.AddSingleton<IDeviceMotionService, MauiDeviceMotionService>();
#if DEBUG
            builder.Services.AddSingleton<IDebugGalleryRoomSource, DebugRoomGallerySource>();
#endif

            builder.Services.AddAppPages();

            var app = builder.Build();

            // Apply saved/device language before any page or bridge constructs localized text (US15, BR-I18N-01).
            app.Services.GetRequiredService<ILanguageService>().ApplyStartupLanguage();
            app.Services.GetRequiredService<LanguageSessionBridge>();

            // Created eagerly: the stored campus must apply before the first search, and sign-in/connectivity must be observed.
            app.Services.GetRequiredService<CampusSearchBridge>();
            app.Services.GetRequiredService<IPendingOperationReplayer>();
            // Created eagerly so chat starts listening as soon as the user is signed in (ADR-009).
            app.Services.GetRequiredService<IChatRealtimeCoordinator>().Start();

            return app;
        }
    }
}
