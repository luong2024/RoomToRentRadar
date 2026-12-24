using System.Reflection;
using CommunityToolkit.Maui;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Extensions;
using Syncfusion.Maui.Toolkit.Hosting;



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
                .ConfigureMauiHandlers(handlers =>
                {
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

            // Override the emulator/desktop default with -p:RadarApiBaseUrl for other deployments.
            var configuredApiUrl = builder.Configuration["RadarApi:BaseUrl"]
                ?? typeof(MauiProgram).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                    .FirstOrDefault(metadata => metadata.Key == "RadarApiBaseUrl")?.Value;
            var apiUrl = string.IsNullOrWhiteSpace(configuredApiUrl)
                ? DeviceInfo.Platform == DevicePlatform.Android ? "http://10.0.2.2:5000" : "http://localhost:5000"
                : configuredApiUrl.Trim();
            if (!Uri.TryCreate(apiUrl, UriKind.Absolute, out var apiBaseAddress)
                || apiBaseAddress.Scheme is not ("http" or "https"))
                throw new InvalidOperationException("RadarApiBaseUrl must be an absolute HTTP or HTTPS URL.");

            builder.Services.AddSingleton(new RadarApiEndpoint(apiBaseAddress));
            builder.Services.AddSingleton<INavigationService, MauiNavigationService>();

            // US01 / T01.2: Refit API + Mock fallback + RoomListViewModel
            builder.Services.AddSingleton<IAuthSessionService, AuthSessionService>();
            builder.Services.AddTransient<AuthHeaderHandler>();
            builder.Services.AddRadarRefitClient<IAuthApiService>();
            builder.Services.AddTransient<AuthViewModel>();
            builder.Services.AddTransient<LoginPage>();
            builder.Services.AddTransient<RegisterPage>();
            builder.Services.AddRadarRefitClient<IListingsApiService>();
            builder.Services.AddSingleton<MockListingsService>();
            builder.Services.AddSingleton<IListingsService, ListingsService>();
            builder.Services.AddSingleton(sp => new RoomListViewModel(
                sp.GetRequiredService<IListingsService>(),
                sp.GetService<IFavouritesService>(),
                sp.GetService<INavigationService>(),
                sp.GetRequiredService<ISearchFilterService>(),
                sp.GetRequiredService<IAuthSessionService>(),
                async ct =>
                {
                    var places = await sp.GetRequiredService<MapPlacesService>().LoadAsync(ct);
                    if (!places.IsFromLiveApi)
                        return RoomToRentRadar.Utilities.ThaiNguyenCampusCatalog.AllCampuses;

                    return RoomToRentRadar.Utilities.ThaiNguyenCampusCatalog.MapFromLiveCampuses(
                        places.Items
                            .Where(p => string.Equals(p.Category, "campus", StringComparison.OrdinalIgnoreCase))
                            .Select(p => (p.Id, p.Name, p.Latitude, p.Longitude)));
                }));
            builder.Services.AddSingleton<RoomListPage>();
            builder.Services.AddRadarRefitClient<IListingNotificationsApiService>();

            // US05 / T05.1: Spatial Search API + Mock + MapSearchViewModel/Page
            builder.Services.AddRadarRefitClient<ISpatialSearchApiService>();
            builder.Services.AddRadarRefitClient<ISafetyZonesApiService>();
            builder.Services.AddRadarRefitClient<IMapPlacesApiService>();
            builder.Services.AddSingleton<MapPlacesService>();
            builder.Services.AddTransient<SafetyZonesViewModel>();
            builder.Services.AddSingleton<MockSpatialSearchService>();
            builder.Services.AddSingleton<ISpatialSearchService, SpatialSearchService>();
            builder.Services.AddSingleton<MapSearchViewModel>();
            builder.Services.AddSingleton<MapSearchPage>();

            // US02 / T02.2 & US04 / T04.2: Refit API + Mock Fallback + Navigation + RoomDetailPage & FilterBottomSheet
            builder.Services.AddRadarRefitClient<IRoomDetailApiService>(timeoutSeconds: 3);
            builder.Services.AddRadarRefitClient<ISearchFilterApiService>(timeoutSeconds: 3);
            builder.Services.AddSingleton<IAppNavigationService, MauiAppNavigationService>();
            builder.Services.AddSingleton<MockRoomDetailService>();
            builder.Services.AddSingleton<IRoomDetailService, RoomDetailService>();
            builder.Services.AddSingleton(sp => new MockSearchFilterService(sp.GetRequiredService<MockListingsService>()));
            builder.Services.AddSingleton<ISearchFilterService, SearchFilterService>();
            builder.Services.AddTransientWithShellRoute<RoomDetailPage, RoomDetailViewModel>("roomdetail");
            builder.Services.AddSingleton<SearchFilterViewModel>();
            builder.Services.AddTransient<FilterBottomSheet>();

            // US03 / T03.2: Photo Gallery API + Mock + Modal & 360 Viewer
            builder.Services.AddRadarRefitClient<IPhotoGalleryApiService>();
            builder.Services.AddSingleton<MockPhotoGalleryService>();
            builder.Services.AddSingleton<IPhotoGalleryService, PhotoGalleryService>();
            builder.Services.AddTransient<PhotoGalleryViewModel>();
            builder.Services.AddTransient<PhotoGalleryModal>();
            builder.Services.AddTransient<Viewer360Page>();

            // US06 / T06.2: Favourites API + Mock + FavouritesViewModel/Page
            builder.Services.AddRadarRefitClient<IFavouritesApiService>();
            builder.Services.AddSingleton<MockFavouritesService>();
            builder.Services.AddSingleton<IFavouritesService, FavouritesService>();
            builder.Services.AddSingleton(sp => new FavouritesViewModel(sp.GetRequiredService<IFavouritesService>()));
            builder.Services.AddTransient<FavouritesPage>();
            builder.Services.AddRadarRefitClient<IFavouriteRecommendationsApiService>();
            builder.Services.AddTransient<SavedRecommendationsViewModel>();

            // US08 / T08.1: Landlord Listing Creation API + Mock Fallback + CreateListingViewModel/Page
            builder.Services.AddRadarRefitClient<ILandlordListingApiService>();
            builder.Services.AddSingleton<MockLandlordListingService>();
            builder.Services.AddSingleton<ILandlordListingService, LandlordListingService>();
            builder.Services.AddTransient<CreateListingViewModel>();
            builder.Services.AddTransient<CreateListingPage>();

            // US10 / T10.1 & US14 / T14.2: CompareRoomsViewModel, AI Summary + Mock Fallback & CompareRoomsPage
            builder.Services.AddRadarRefitClient<ICompareAiApiService>();
            builder.Services.AddSingleton<MockCompareAiService>();
            builder.Services.AddSingleton<ICompareAiService, CompareAiService>();
            builder.Services.AddSingleton<CompareRoomsViewModel>();
            builder.Services.AddTransient<CompareRoomsPage>();
            builder.Services.AddTransient<AppShell>();

            // US15 / T15.3: Support Center Overlay + Mock Fallback
            builder.Services.AddRadarRefitClient<ISupportCenterApiService>();
            builder.Services.AddSingleton<MockSupportCenterService>();
            builder.Services.AddSingleton<ISupportCenterService, SupportCenterService>();
            builder.Services.AddTransient<SupportCenterViewModel>();

            // US11 / T11.2: House Rules API + Mock Fallback + HouseRulesSectionViewModel
            builder.Services.AddRadarRefitClient<IHouseRulesApiService>();
            builder.Services.AddSingleton<MockHouseRulesService>();
            builder.Services.AddSingleton<IHouseRulesService, HouseRulesService>();
            builder.Services.AddTransient<HouseRulesSectionViewModel>();

            // US09 / T09.2: Commute & Haversine Fallback + PreviewPage
            builder.Services.AddRadarRefitClient<ICommuteApiService>();
            builder.Services.AddSingleton<MockCommuteService>();
            builder.Services.AddSingleton<ICommuteService, CommuteService>();
            builder.Services.AddTransient<CommuteViewModel>();
            builder.Services.AddTransient<CommutePreviewPage>();

            builder.Services.AddRadarRefitClient<IListingReportsApiService>();
            builder.Services.AddTransient<ReportListingViewModel>();

#if ANDROID
            builder.ConfigureMauiHandlers(handlers => handlers.AddHandler<AppShell, Platforms.Android.CountedTabShellRenderer>());
#endif
            return builder.Build();
        }
    }
}
