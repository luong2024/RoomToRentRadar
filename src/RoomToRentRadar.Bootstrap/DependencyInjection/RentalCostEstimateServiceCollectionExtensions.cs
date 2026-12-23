using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.RentalCostEstimates;

namespace RoomToRentRadar.Bootstrap.DependencyInjection;

public static class RentalCostEstimateServiceCollectionExtensions
{
    public static IServiceCollection AddRentalCostEstimatesFeature(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IRentalCostEstimatesContainerProvider>(sp =>
            (IRentalCostEstimatesContainerProvider)sp.GetRequiredService<ICosmosDbContext>());

        services.TryAddScoped<IRentalCostEstimateRepository, CosmosRentalCostEstimateRepository>();

        services.TryAddScoped<ICalculateRentalCostUseCase, CalculateRentalCostUseCase>();
        services.TryAddScoped<ICreateRentalCostEstimateUseCase, CreateRentalCostEstimateUseCase>();
        services.TryAddScoped<IGetMyRentalCostEstimatesUseCase, GetMyRentalCostEstimatesUseCase>();
        services.TryAddScoped<IGetRentalCostEstimateByIdUseCase, GetRentalCostEstimateByIdUseCase>();
        services.TryAddScoped<IDeleteRentalCostEstimateUseCase, DeleteRentalCostEstimateUseCase>();

        return services;
    }
}
