using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Abstractions.Rooms;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Client.Adapters.Mocks;

namespace RoomToRentRadar.Client.Adapters;

public static partial class DependencyInjection
{
    private static void AddFeatureGateways(IServiceCollection services, ApiOptions options)
    {
        AddRoomGateways(services, options);
        AddGateway<ICampusGateway, HttpCampusGateway, MockCampusGateway>(services, options);
        AddApiHttpClient<IAddressCatalogGateway, HttpAddressCatalogGateway>(services, options);
        AddApiHttpClient<IDirectionsGateway, HttpDirectionsGateway>(services, options);
        AddApiHttpClient<IFavouriteGateway, HttpFavouriteGateway>(services, options);
        AddGateway<ISavedSearchGateway, HttpSavedSearchGateway, MockSavedSearchGateway>(services, options);
        AddGateway<INotificationGateway, HttpNotificationGateway, MockNotificationGateway>(services, options);
        AddGateway<IPaymentGateway, HttpPaymentGateway, MockPaymentGateway>(services, options);
        AddGateway<ILandlordPaymentGateway, HttpLandlordPaymentGateway, MockLandlordPaymentGateway>(services, options);
        AddGateway<IAdminPaymentGateway, HttpAdminPaymentGateway, MockAdminPaymentGateway>(services, options);
        AddApiHttpClient<IChatGateway, HttpChatGateway>(services, options);
        AddApiHttpClient<IMyListingGateway, HttpMyListingGateway>(services, options);
        AddGateway<IReportGateway, HttpReportGateway, MockReportGateway>(services, options);
        AddApiHttpClient<IAdminGateway, HttpAdminGateway>(services, options);
        AddApiHttpClient<IProfileGateway, HttpProfileGateway>(services, options);
        AddApiHttpClient<IRoomReviewGateway, HttpRoomReviewGateway>(services, options);
    }

    private static void AddRoomGateways(IServiceCollection services, ApiOptions options)
    {
        if (options.UseMocks)
        {
            services.AddSingleton<MockRoomGateway>();
            RegisterRoomGatewayAliases<MockRoomGateway>(services);
        }
        else
        {
            EnsureApiHttpClient<HttpRoomGateway, HttpRoomGateway>(services, options);
            RegisterRoomGatewayAliases<HttpRoomGateway>(services);
        }
    }

    private static void RegisterRoomGatewayAliases<TImpl>(IServiceCollection services)
        where TImpl : class,
            IRoomGateway,
            IRoomSearchGateway,
            IRoomDetailGateway,
            IRoomComparisonGateway,
            IRoomTravelTimesGateway
    {
        services.AddTransient<IRoomGateway>(sp => sp.GetRequiredService<TImpl>());
        services.AddTransient<IRoomSearchGateway>(sp => sp.GetRequiredService<TImpl>());
        services.AddTransient<IRoomDetailGateway>(sp => sp.GetRequiredService<TImpl>());
        services.AddTransient<IRoomComparisonGateway>(sp => sp.GetRequiredService<TImpl>());
        services.AddTransient<IRoomTravelTimesGateway>(sp => sp.GetRequiredService<TImpl>());
    }

    private static void AddGateway<TService, THttp, TMock>(IServiceCollection services, ApiOptions options)
        where TService : class
        where THttp : class, TService
        where TMock : class, TService
    {
        if (options.UseMocks)
        {
            services.AddSingleton<TService, TMock>();
        }
        else
        {
            AddApiHttpClient<TService, THttp>(services, options);
        }
    }
}
