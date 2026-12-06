using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Configurations;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Adapters.Outbound.Persistence.InMemory;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases;
using RoomToRentRadar.Application.UseCases.HouseRules;

namespace RoomToRentRadar.Bootstrap.DependencyInjection;

public static class RoomDetailServiceRegistration
{
    public static IServiceCollection AddRoomDetailServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddRoomSearchComponents();
        var cosmosOptions = configuration.GetSection(CosmosDbOptions.SectionName).Get<CosmosDbOptions>() ?? new CosmosDbOptions();
        var endpoint = !string.IsNullOrWhiteSpace(cosmosOptions.AccountEndpoint)
            ? cosmosOptions.AccountEndpoint
            : configuration["CosmosDb:AccountEndpoint"];

        services.AddScoped<IHouseRulesRepository, CosmosHouseRulesRepository>();
        services.TryAddScoped<IGetRoomHouseRulesUseCase, GetRoomHouseRulesUseCase>();
        services.TryAddScoped<IGetHouseRulesHistoryUseCase, GetHouseRulesHistoryUseCase>();
        services.TryAddScoped<IUpdateRoomHouseRulesUseCase, UpdateRoomHouseRulesUseCase>();
        services.TryAddScoped<IAssignRoomLandlordUseCase, AssignRoomLandlordUseCase>();
        services.TryAddScoped<IRoomReader>(sp => sp.GetRequiredService<IRoomRepository>());

        if (string.Equals(endpoint, "in-memory", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<InMemoryRoomRepository>();
            services.AddScoped<IRoomRepository>(sp => sp.GetRequiredService<InMemoryRoomRepository>());
            services.TryAddScoped<IGetRoomDetailsUseCase, GetRoomDetailsUseCase>();
            services.TryAddScoped<ISearchRoomsUseCase>(CreateRoomSearchUseCase);
            return services;
        }

        // Reuse CosmosDbContext's Rooms container
        services.AddScoped<Container>(sp =>
        {
            var dbContext = sp.GetRequiredService<ICosmosDbContext>();
            return dbContext.RoomsContainer
                ?? throw new InvalidOperationException("Cosmos DB RoomsContainer is not available.");
        });

        services.AddScoped<IRoomRepository, CosmosRoomRepository>();
        services.TryAddScoped<IGetRoomDetailsUseCase, GetRoomDetailsUseCase>();
        services.TryAddScoped<ISearchRoomsUseCase>(CreateRoomSearchUseCase);

        return services;
    }

    internal static IServiceCollection AddRoomSearchComponents(this IServiceCollection services)
    {
        services.TryAddScoped<SearchQueryNormalizer>();
        services.TryAddScoped<CampusLocationResolver>();
        services.TryAddScoped<RoomListingMapper>();
        services.TryAddScoped<RoomDetailsMapper>();
        services.TryAddScoped<RoomDetailsQueryValidator>();
        return services;
    }

    internal static SearchRoomsUseCase CreateRoomSearchUseCase(IServiceProvider services) =>
        new(services.GetRequiredService<IRoomRepository>(),
            services.GetRequiredService<SearchQueryNormalizer>(),
            services.GetRequiredService<CampusLocationResolver>(),
            services.GetRequiredService<RoomListingMapper>(),
            services.GetService<ICacheService>());
}
