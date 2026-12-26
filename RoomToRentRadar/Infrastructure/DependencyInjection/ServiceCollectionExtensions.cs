using Microsoft.Maui.ApplicationModel.DataTransfer;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.ViewModels.Authentication;
using RoomToRentRadar.Views.Authentication;
using RoomToRentRadar.ViewModels.Home;
using RoomToRentRadar.Views.Home;
using RoomToRentRadar.Services.RoomDetails;
using RoomToRentRadar.Services.RoomGallery;
using RoomToRentRadar.ViewModels.RoomDetails;
using RoomToRentRadar.ViewModels.RoomGallery;
using RoomToRentRadar.Views.RoomDetails;
using RoomToRentRadar.Views.RoomGallery;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.Services.MapSearch;
using RoomToRentRadar.ViewModels.RoomListings;
using RoomToRentRadar.Views.RoomListings;
using RoomToRentRadar.Services.Profile;
using RoomToRentRadar.Services.Notifications;
using RoomToRentRadar.ViewModels.Notifications;
using RoomToRentRadar.Views.Notifications;
using RoomToRentRadar.Services.RentalConfirmations;
using RoomToRentRadar.Services.Viewings;
using RoomToRentRadar.Services.Chat;
using RoomToRentRadar.ViewModels.Chat;
using RoomToRentRadar.Views.Chat;
using RoomToRentRadar.ViewModels.Viewings;
using RoomToRentRadar.Views.Viewings;
using RoomToRentRadar.Services.Moderation;
using RoomToRentRadar.ViewModels.Moderation;
using RoomToRentRadar.ViewModels.Profile;
using RoomToRentRadar.ViewModels.RentalConfirmations;
using RoomToRentRadar.Views.Moderation;
using RoomToRentRadar.Views.Profile;
using RoomToRentRadar.Views.RentalConfirmations;
using RoomToRentRadar.Infrastructure.Adapters;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Infrastructure.Services;
using RoomToRentRadar.Shared.Services;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace RoomToRentRadar.Infrastructure.DependencyInjection;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddMobileInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<IErrorHandler, ModalErrorHandler>();
        services.AddSingleton<INavigationService, ShellNavigationService>();
        // Secure storage abstraction for token persistence
        services.AddSingleton<ISecureStorage>(SecureStorage.Default);
        services.AddSingleton<ISecureStorageService, MauiSecureStorageService>();

        // DelegatingHandler for bearer token insertion & auto-refresh
        services.AddTransient<AuthenticationHeaderHandler>();

        // Authentication session manager & state provider
        services.AddSingleton<IAuthenticationSessionService, AuthenticationSessionService>();
        services.AddSingleton<IAuthSessionState>(sp => sp.GetRequiredService<IAuthenticationSessionService>());

        // Base HttpClient for Auth endpoints and general HTTP access
        services.AddSingleton(sp => new HttpClient
        {
            BaseAddress = ApiConfiguration.GetBaseAddress(),
            Timeout = TimeSpan.FromSeconds(15)
        });
        services.AddSingleton<IAuthenticationPort, HttpAuthAdapter>();

        // ApiClient with AuthenticationHeaderHandler for authorized API requests
        services.AddSingleton<ApiClient>(sp =>
        {
            var handler = sp.GetRequiredService<AuthenticationHeaderHandler>();
            var httpClient = new HttpClient(handler)
            {
                BaseAddress = ApiConfiguration.GetBaseAddress(),
                Timeout = ApiClient.DefaultMultipartTimeout
            };
            return new ApiClient(httpClient);
        });
        services.AddSingleton<IApiClient>(sp => sp.GetRequiredService<ApiClient>());
        services.AddSingleton<IDeleteApiClient>(sp => sp.GetRequiredService<ApiClient>());
        services.AddSingleton<IPatchApiClient>(sp => sp.GetRequiredService<ApiClient>());
        services.AddSingleton<IMultipartPutApiClient>(sp => sp.GetRequiredService<ApiClient>());
        services.AddSingleton<IConversationService, ConversationService>();
        services.AddSingleton<IMessageService, MessageService>();
        services.AddSingleton<IConversationMetadataResolver, ConversationMetadataResolver>();
        services.AddTransient<IChatRealtimeClient, PollingChatRealtimeClient>();

        // Route guard service
        services.AddSingleton<IRouteGuardService, RouteGuardService>();

        services.AddSingleton<IGoogleAuthAdapter, GoogleAuthAdapter>();
        services.AddSingleton<IProfileService>(sp => new ProfileService(
            sp.GetRequiredService<IApiClient>(),
            new HttpClient { Timeout = ApiClient.DefaultMultipartTimeout },
            sp.GetRequiredService<IAuthenticationSessionService>()));
        services.AddSingleton<IProfileAvatarPicker, ProfileAvatarPicker>();
        services.AddSingleton<IProfileUiThreadDispatcher, MauiProfileUiThreadDispatcher>();
        services.AddSingleton<IRoomDetailService, RoomDetailService>();
        services.AddSingleton<IRentalContractPicker, RentalContractPicker>();
        services.AddSingleton<PendingRentalSubmissions>();
        services.AddSingleton<RentalConfirmationService>(sp =>
            new RentalConfirmationService(new HttpClient(sp.GetRequiredService<AuthenticationHeaderHandler>())
            {
                BaseAddress = ApiConfiguration.GetBaseAddress(),
                Timeout = ApiClient.DefaultMultipartTimeout
            }));
        services.AddSingleton<IRentalConfirmationService>(sp => sp.GetRequiredService<RentalConfirmationService>());
        services.AddSingleton<IRentalWorkspaceService>(sp => sp.GetRequiredService<RentalConfirmationService>());
        services.AddSingleton<IRoomGalleryService, RoomGalleryService>();
        services.AddSingleton<IPanoramaViewerHtmlBuilder, PanoramaViewerHtmlBuilder>();
        services.AddSingleton<IRoomMediaFilePicker, MauiRoomMediaFilePicker>();
        services.AddSingleton<IRoomMediaManagementService>(sp =>
        {
            var handler = sp.GetRequiredService<AuthenticationHeaderHandler>();
            var httpClient = new HttpClient(handler)
            {
                BaseAddress = ApiConfiguration.GetBaseAddress(),
                Timeout = ApiClient.DefaultMultipartTimeout
            };
            return new RoomMediaManagementService(httpClient, sp.GetRequiredService<IRoomGalleryService>());
        });
        services.AddSingleton<RoomComparisonSelection>();
        services.AddSingleton<IRoomSecurityInfoProvider, AmenityRoomSecurityInfoProvider>();
        services.AddSingleton<IListingReportService, ListingReportService>();
        services.AddSingleton<IViewingAppointmentService, ViewingAppointmentService>();
        services.AddSingleton<ITravelTimeService, TravelTimeService>();
        services.AddSingleton<IMediaPickerService, MediaPickerService>();
        services.AddSingleton<IExploreRefreshNotifier, ExploreRefreshNotifier>();
        services.AddSingleton<IAdministrativeDivisionService, VietnamAdministrativeDivisionService>();
        services.AddSingleton<IAddressGeocodingService, MauiAddressGeocodingService>();
        services.AddDepositPaymentInfrastructure();
        services.AddInspectionChecklistInfrastructure();
        return services;
    }

    public static IServiceCollection AddMobileFeatures(this IServiceCollection services)
    {
        services.AddTransient<AppShell>();
        services.AddTransient<HomeViewModel>();
        services.AddTransient<HomePage>();
        services.AddTransient<AuthViewModel>();
        services.AddTransient<AuthPage>();
#if DEBUG
        services.AddTransient<RoomListingsService>();
        services.AddSingleton<MockRoomListingsService>();
        services.AddTransient<IRoomListingsService>(sp => new FallbackRoomListingsService(
            sp.GetRequiredService<RoomListingsService>(),
            sp.GetRequiredService<MockRoomListingsService>()));
#else
        services.AddTransient<IRoomListingsService, RoomListingsService>();
#endif
        services.AddTransient<IFavouritesService, FavouritesService>();
        services.AddTransient<IFavouriteIdsReader>(provider => provider.GetRequiredService<IFavouritesService>());
        services.AddSingleton<IFavouritesCoordinator, FavouritesCoordinator>();
        services.AddTransient<FavouritesCache>();
        services.AddTransient<FavouritesListStore>();
        services.AddTransient<IFavoriteFeedbackService, FavoriteFeedbackService>();
        services.AddTransient<RoomListingsViewModel>();
        services.AddTransient<RoomListingsPage>();
        services.AddTransient<RoomDetailsViewModel>();
        services.AddTransient<RoomDetailsPage>();
        services.AddTransient<ProfileViewModel>();
        services.AddTransient<ProfilePage>();
        services.AddTransient<RentalInboxViewModel>();
        services.AddTransient<RentalInboxBadge>();
        services.AddTransient<RentalInboxPage>();
        services.AddTransient<RentalReviewDetailViewModel>();
        services.AddTransient<RentalReviewDetailPage>();
        services.AddTransient<RentalConfirmationFormViewModel>();
        services.AddTransient<RentalConfirmationFormPage>();
        services.AddTransient<RentalConfirmationHistoryViewModel>();
        services.AddTransient<RentalConfirmationHistoryPage>();
        services.AddTransient<RentalConfirmationDetailViewModel>();
        services.AddTransient<RentalConfirmationDetailPage>();

        services.AddTransient<RoomGalleryViewModel>();
        services.AddTransient<RoomDetailViewModel>();
        services.AddTransient<RoomDetailPage>();
        services.AddTransient<PhotoGalleryViewerViewModel>();
        services.AddTransient<PhotoGalleryViewerPage>();
        services.AddTransient<Panorama360ViewerViewModel>();
        services.AddTransient<Panorama360ViewerPage>();
        services.AddTransient<ManageRoomMediaViewModel>();
        services.AddTransient<ManageRoomMediaPage>();
        services.AddSingleton<IShare>(_ => Share.Default);
        services.AddSingleton<IFileSystem>(_ => FileSystem.Current);
        services.AddTransient<RoomComparisonImageShare>();
        services.AddTransient<RoomComparisonViewModel>();
        services.AddTransient<RoomComparisonPage>();
        services.AddTransient<ViewingAppointmentsViewModel>();
        services.AddTransient<ViewingAppointmentsPage>();
        services.AddTransient<ChatBubble>();
        services.AddTransient<ConversationsViewModel>();
        services.AddTransient<ConversationsPage>();
        services.AddTransient<ConversationViewModel>();
        services.AddTransient<ConversationPage>();
        services.AddSingleton(_ => new SavedMapAreaStore(
            Path.Combine(FileSystem.AppDataDirectory, "saved-map-areas.json")));
        services.AddTransient<IMapRoomSearchService, MapRoomSearchService>();
        services.AddTransient<RoomToRentRadar.ViewModels.MapSearch.MapSearchViewModel>();
        // Shell owns the Map Search page so its draft survives the sign-in round trip.
        services.AddTransient<ICreateListingService, CreateListingService>();
        services.AddTransient<CreateListingViewModel>();
        services.AddTransient<CreateListingPage>();
        services.AddTransient<ILandlordListingManagementService, LandlordListingManagementService>();
        services.AddTransient<MyListingsViewModel>();
        services.AddTransient<MyListingsPage>();
        services.AddTransient<EditListingViewModel>();
        services.AddTransient<EditListingPage>();
        services.AddTransient<ListingLocationPickerViewModel>();
        services.AddTransient<ListingLocationPickerPage>();
        services.AddSingleton<IPlatformNotificationPermissionService, PlatformNotificationPermissionService>();
#if ANDROID
        services.AddSingleton<INativePushTokenProvider, RoomToRentRadar.Platforms.Android.FirebasePushTokenProvider>();
#else
        services.AddSingleton<INativePushTokenProvider, NativePushTokenProvider>();
#endif
        services.AddSingleton<ISavedSearchCriteriaSummaryFormatter, SavedSearchCriteriaSummaryFormatter>();
        services.AddSingleton<ISavedSearchAlertsClient, SavedSearchAlertsClient>();
        services.AddSingleton<INotificationPreferencesClient, NotificationPreferencesClient>();
        services.AddSingleton<IPushNotificationService, PushNotificationService>();
        services.AddSingleton<INotificationNavigationCoordinator, NotificationNavigationCoordinator>();
        services.AddTransient<AlertSettingsViewModel>();
        services.AddTransient<AlertSettingsPage>();
        services.AddAdminModerationFeature();
        services.AddDepositPaymentFeature();
        services.AddInspectionChecklistFeature();
        return services;
    }

    public static IServiceCollection AddAdminModerationFeature(this IServiceCollection services)
    {
        services.TryAddTransient<IAdminModerationService, AdminModerationService>();
        services.TryAddTransient<AdminModerationViewModel>();
        services.TryAddTransient<AdminModerationPage>();
        return services;
    }
}
