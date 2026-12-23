using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.InspectionChecklists;

namespace RoomToRentRadar.Bootstrap.DependencyInjection;

public static class InspectionChecklistServiceRegistration
{
    public static IServiceCollection AddInspectionChecklistFeature(this IServiceCollection services)
    {
        services.AddScoped<IInspectionChecklistRepository, CosmosInspectionChecklistRepository>();
        services.AddScoped<IGetInspectionChecklistUseCase, GetInspectionChecklistUseCase>();
        services.AddScoped<ISaveInspectionChecklistUseCase, SaveInspectionChecklistUseCase>();
        return services;
    }
}
