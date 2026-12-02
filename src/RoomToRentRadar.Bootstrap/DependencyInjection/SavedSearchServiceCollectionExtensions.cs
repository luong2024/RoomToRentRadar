using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.SavedSearches;
using RoomToRentRadar.Domain.Services;

namespace RoomToRentRadar.Bootstrap.DependencyInjection;

public static class SavedSearchServiceCollectionExtensions
{
    public static IServiceCollection AddSavedSearchesFeature(this IServiceCollection services)
    {
        services.AddSingleton<SavedSearchAlertEvaluator>();
        services.AddSingleton<ISavedSearchRepository, CosmosSavedSearchRepository>();
        services.AddSingleton<ISavedSearchAlertLogRepository, CosmosSavedSearchAlertLogRepository>();

        services.AddScoped<ICreateSavedSearchUseCase, CreateSavedSearchUseCase>();
        services.AddScoped<IGetMySavedSearchesUseCase, GetMySavedSearchesUseCase>();
        services.AddScoped<IGetSavedSearchByIdUseCase, GetSavedSearchByIdUseCase>();
        services.AddScoped<IUpdateSavedSearchUseCase, UpdateSavedSearchUseCase>();
        services.AddScoped<IUpdateSavedSearchAlertRuleUseCase, UpdateSavedSearchAlertRuleUseCase>();
        services.AddScoped<IDeleteSavedSearchUseCase, DeleteSavedSearchUseCase>();
        services.AddScoped<IEvaluateListingAlertsUseCase, EvaluateListingAlertsUseCase>();

        return services;
    }
}
