using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Features.Home.ViewModels;
using RoomToRentRadar.Features.Home.Views;
using RoomToRentRadar.Features.RoomListings.Services;
using RoomToRentRadar.Features.RoomListings.ViewModels;
using RoomToRentRadar.Features.RoomListings.Views;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Shared.Services;

namespace RoomToRentRadar.Infrastructure.DependencyInjection;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddMobileInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<IErrorHandler, ModalErrorHandler>();
        services.AddSingleton<INavigationService, ShellNavigationService>();
        services.AddSingleton(_ => ApiSettings.CreateHttpClient(ApiSettings.BaseUrl));
        services.AddSingleton<IApiClient, ApiClient>();
        return services;
    }

    public static IServiceCollection AddMobileFeatures(this IServiceCollection services)
    {
        services.AddTransient<HomeViewModel>();
        services.AddTransient<HomePage>();

#if DEBUG
        services.AddTransient<RoomListingsService>();
        services.AddSingleton<MockRoomListingsService>();
        services.AddTransient<IRoomListingsService>(sp => new FallbackRoomListingsService(
            sp.GetRequiredService<RoomListingsService>(),
            sp.GetRequiredService<MockRoomListingsService>()));
#else
        services.AddTransient<IRoomListingsService, RoomListingsService>();
#endif

        services.AddTransient<RoomListingsViewModel>();
        services.AddTransient<RoomListingsPage>();
        services.AddTransient<RoomDetailsViewModel>();
        services.AddTransient<RoomDetailsPage>();
        return services;
    }
}
