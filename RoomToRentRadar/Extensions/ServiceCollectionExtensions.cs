using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Storage;
using RoomToRentRadar.Constants;
using RoomToRentRadar.Services;
using RoomToRentRadar.Services.Auth;
using RoomToRentRadar.Services.Chat;
using RoomToRentRadar.Services.ErrorHandling;
using RoomToRentRadar.Services.Interactions;
using RoomToRentRadar.Services.Media;
using RoomToRentRadar.Services.Navigation;
using RoomToRentRadar.Services.Payments;
using RoomToRentRadar.Services.Profile;
using RoomToRentRadar.Services.Storage;
using RoomToRentRadar.ViewModels;
using RoomToRentRadar.Views;
using RoomToRentRadar.Services.Api;

namespace RoomToRentRadar.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddMobileInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<ITokenStore, SecureTokenStore>();
        services.AddTransient<AuthenticatedHttpMessageHandler>();
        services.AddApiClient<IApiClient, ApiClient>(TimeSpan.FromSeconds(15));
        services.AddSingleton<IListingsApiClient>(provider => provider.GetRequiredService<IApiClient>());
        services.AddSingleton<IAuthApiClient>(provider => provider.GetRequiredService<IApiClient>());
        services.AddSingleton<ISavedSearchesApiClient>(provider => provider.GetRequiredService<IApiClient>());
        services.AddSingleton<INotificationsApiClient>(provider => provider.GetRequiredService<IApiClient>());
        services.AddApiClient<IFavouritesApiClient, FavouritesApiClient>(TimeSpan.FromSeconds(15));
        services.AddApiClient<IBookingPaymentsApiClient, BookingPaymentsApiClient>(TimeSpan.FromSeconds(30));
        services.AddSingleton<ISePayCheckoutStore, SePayCheckoutStore>();
        services.AddSingleton<PaymentReturnHandler>();
        services.AddApiClient<PhotosApiClient, PhotosApiClient>(TimeSpan.FromSeconds(15));
        services.AddSingleton<IPhotosApiClient>(provider => provider.GetRequiredService<PhotosApiClient>());
        services.AddSingleton<IMediaBytesClient>(provider => provider.GetRequiredService<PhotosApiClient>());
        services.AddSingleton<IPanoramaImageCache>(provider => new PanoramaImageCache(
            provider.GetRequiredService<IMediaBytesClient>(),
            Path.Combine(FileSystem.CacheDirectory, "panoramas")));
        services.AddSingleton<IFavouritesService, FavouritesService>();
        services.AddSingleton<IUndoPrompt, SnackbarUndoPrompt>();
        services.AddSingleton<IAlertPrompt, ShellAlertPrompt>();
        services.AddSingleton<IDeviceLocationService, MauiDeviceLocationService>();
        services.AddSingleton<IUndoService, UndoService>();
        services.AddSingleton<AuthService>();
        services.AddApiClient<IListingManagementClient, ListingManagementClient>(TimeSpan.FromMinutes(3));
        services.AddApiClient<IListingReportsClient, ListingReportsClient>(TimeSpan.FromSeconds(15));
        services.AddApiClient<IModerationListingClient, ModerationListingClient>(TimeSpan.FromSeconds(15));
        services.AddApiClient<IModerationReportClient, ModerationReportClient>(TimeSpan.FromSeconds(15));
        services.AddApiClient<IProfileClient, ProfileClient>(TimeSpan.FromSeconds(15));
        services.AddSingleton<IProfileDetailsStore, InMemoryProfileDetailsStore>();
        services.AddSingleton<IAvatarPicker, MediaPickerAvatarPicker>();
        services.AddSingleton<IListingPhotoPicker, FilePickerListingPhotoPicker>();
        services.AddSingleton<IErrorHandler, ModalErrorHandler>();
        services.AddSingleton<IPreferences>(Preferences.Default);
        services.AddSingleton<ICampusSelectionStore, PreferencesCampusSelectionStore>();
        services.AddSingleton<IModerationAlertAckStore, PreferencesModerationAlertAckStore>();
        services.AddSingleton<IRoomComparisonStore, RoomComparisonStore>();
        services.AddApiClient<ITravelEstimatesClient, TravelEstimatesClient>(TimeSpan.FromSeconds(15));
        // The backend may run several provider calls (attempt up to ~30 s) behind one
        // area request, so the client budget must exceed the server's worst case.
        services.AddApiClient<INearbyAmenitiesClient, NearbyAmenitiesClient>(TimeSpan.FromSeconds(45));
        services.AddSingleton<ISavedAreaSearchStore>(provider => new FileSavedAreaSearchStore(
            FileSystem.AppDataDirectory, provider.GetRequiredService<IPreferences>()));
        services.AddSingleton<INavigationService, ShellNavigationService>();
        services.AddApiClient<IChatApiClient, ChatApiClient>(TimeSpan.FromSeconds(25));
        services.AddSingleton<IChatRealtimeClient, SignalRChatRealtimeClient>();
        return services;
    }

    public static IServiceCollection AddMobileFeatures(this IServiceCollection services)
    {
        services.AddSingleton<AppShell>();
        services.AddTransient<HomeViewModel>();
        services.AddTransient<HomePage>();
        services.AddTransient<RoomDetailViewModel>();
        services.AddTransient<RoomDetailTravelViewModel>();
        services.AddTransient<RoomDetailNearbyViewModel>();
        services.AddTransient<RoomReportViewModel>();
        services.AddTransient<RoomDetailPage>();
        services.AddTransient<CheckoutViewModel>();
        services.AddTransient<CheckoutPage>();
        services.AddTransient<SePayPaymentViewModel>();
        services.AddTransient<SePayPaymentPage>();
        services.AddTransient<BookingDetailViewModel>();
        services.AddTransient<BookingDetailPage>();
        services.AddTransient<MyBookingsViewModel>();
        services.AddTransient<MyBookingsPage>();
        services.AddTransient<FavouritesViewModel>();
        services.AddTransient<FavouritesPage>();
        services.AddTransient<DirectionsPage>();
        services.AddTransient<ComparisonViewModel>();
        services.AddTransient<ComparisonPage>();
        services.AddTransient<LoginViewModel>();
        services.AddTransient<LoginPage>();
        services.AddTransient<RegisterViewModel>();
        services.AddTransient<RegisterPage>();
        services.AddTransient<OtpVerificationViewModel>();
        services.AddTransient<OtpVerificationPage>();
        services.AddTransient<MyListingsViewModel>();
        services.AddTransient<MyListingsPage>();
        services.AddTransient<ModerationQueueViewModel>();
        services.AddTransient<ModerationQueuePage>();
        services.AddTransient<ModerationReportsViewModel>();
        services.AddTransient<ModerationReportsPage>();
        services.AddTransient<ModerationReportReviewViewModel>();
        services.AddTransient<ModerationReportReviewPage>();
        services.AddTransient<ProfileViewModel>();
        services.AddTransient<ProfilePage>();
        services.AddTransient<EditProfileViewModel>();
        services.AddTransient<EditProfilePage>();
        services.AddTransient<AccountSettingsViewModel>();
        services.AddTransient<AccountSettingsPage>();
        services.AddTransient<ListingEditorViewModel>();
        services.AddTransient<ListingEditorPage>();
        services.AddTransient<ListingPhotoManagerViewModel>();
        services.AddTransient<ListingPhotoManagerPage>();
        services.AddTransient<MapSearchViewModel>();
        services.AddTransient<MapSearchPage>();
        services.AddTransient<ListingChatViewModel>();
        services.AddTransient<ListingChatPage>();
        services.AddTransient<ChatInboxViewModel>();
        services.AddTransient<ChatInboxPage>();
        return services;
    }

    private static void AddApiClient<TInterface, TClient>(
        this IServiceCollection services,
        TimeSpan timeout)
        where TInterface : class
        where TClient : class, TInterface
    {
        services.AddSingleton<TInterface>(serviceProvider =>
        {
            var handler = serviceProvider.GetRequiredService<AuthenticatedHttpMessageHandler>();
            var httpClient = new HttpClient(handler)
            {
                BaseAddress = new Uri(ApiConstants.BaseAddress),
                Timeout = timeout
            };
            return ActivatorUtilities.CreateInstance<TClient>(serviceProvider, httpClient);
        });
    }
}
