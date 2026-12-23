using RoomToRentRadar.Services.InspectionChecklists;
using RoomToRentRadar.ViewModels.InspectionChecklists;
using RoomToRentRadar.Views.InspectionChecklists;

namespace RoomToRentRadar.Infrastructure.DependencyInjection;

public static class InspectionChecklistMobileRegistration
{
    public static IServiceCollection AddInspectionChecklistInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<IInspectionChecklistService, InspectionChecklistService>();
        return services;
    }

    public static IServiceCollection AddInspectionChecklistFeature(this IServiceCollection services)
    {
        services.AddTransient<InspectionChecklistViewModel>();
        services.AddTransient<InspectionChecklistPage>();
        return services;
    }
}
