using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.Viewings;

namespace RoomToRentRadar.Bootstrap.DependencyInjection;

public static class ViewingAppointmentsServiceRegistration
{
    public static IServiceCollection AddViewingAppointmentsFeature(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IViewingAppointmentsContainerProvider>(sp =>
            (IViewingAppointmentsContainerProvider)sp.GetRequiredService<ICosmosDbContext>());
        services.TryAddScoped<IViewingAppointmentRepository, CosmosViewingAppointmentRepository>();
        services.TryAddScoped<ViewingAppointmentEnricher>(sp => new ViewingAppointmentEnricher(
            sp.GetService<IRoomReader>(),
            sp.GetService<IUserProfileRepository>()));
        services.TryAddScoped<IRequestViewingUseCase, RequestViewingUseCase>();
        services.TryAddScoped<IGetTenantViewingsUseCase, GetTenantViewingsUseCase>();
        services.TryAddScoped<IGetLandlordViewingsUseCase, GetLandlordViewingsUseCase>();
        services.TryAddScoped<IGetViewingByIdUseCase, GetViewingByIdUseCase>();
        services.TryAddScoped<IGetRoomViewingSlotsUseCase, GetRoomViewingSlotsUseCase>();
        services.TryAddScoped<IGetLandlordViewingSummaryUseCase, GetLandlordViewingSummaryUseCase>();
        services.TryAddScoped<IConfirmViewingUseCase, ConfirmViewingUseCase>();
        services.TryAddScoped<IDeclineViewingUseCase, DeclineViewingUseCase>();
        services.TryAddScoped<ICancelViewingUseCase, CancelViewingUseCase>();
        services.TryAddScoped<ICancelViewingByLandlordUseCase, CancelViewingByLandlordUseCase>();

        return services;
    }
}
