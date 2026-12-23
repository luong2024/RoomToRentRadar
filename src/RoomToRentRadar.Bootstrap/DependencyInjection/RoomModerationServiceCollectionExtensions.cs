using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Configurations;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Adapters.Outbound.Persistence.InMemory;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.Moderation;

namespace RoomToRentRadar.Bootstrap.DependencyInjection;

public static class RoomModerationServiceCollectionExtensions
{
    public static IServiceCollection AddRoomModerationServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var cosmosOptions = configuration.GetSection(CosmosDbOptions.SectionName).Get<CosmosDbOptions>() ?? new CosmosDbOptions();
        var endpoint = !string.IsNullOrWhiteSpace(cosmosOptions.AccountEndpoint)
            ? cosmosOptions.AccountEndpoint
            : configuration["CosmosDb:AccountEndpoint"];

        if (string.Equals(endpoint, "in-memory", StringComparison.OrdinalIgnoreCase))
        {
            services.TryAddScoped<IRoomModerationRepository, InMemoryRoomModerationRepository>();
            services.TryAddScoped<IRoomModerationProjectionSynchronizer, InMemoryRoomModerationProjectionSynchronizer>();
        }
        else
        {
            services.TryAddScoped<IRoomModerationRepository, CosmosRoomModerationRepository>();
            services.TryAddScoped<IRoomModerationProjectionSynchronizer, CosmosRoomModerationProjectionSynchronizer>();
        }

        services.TryAddScoped<IListingReportRepository, CosmosListingReportRepository>();
        services.TryAddScoped<IGetPendingRoomListingsUseCase, GetPendingRoomListingsUseCase>();
        services.TryAddScoped<IApproveRoomListingUseCase, ApproveRoomListingUseCase>();
        services.TryAddScoped<IRejectRoomListingUseCase, RejectRoomListingUseCase>();
        services.TryAddScoped<IRemoveReportedListingUseCase, RemoveReportedListingUseCase>();
        services.TryAddScoped<IGetAdminRoomDetailUseCase, GetAdminRoomDetailUseCase>();

        return services;
    }
}
