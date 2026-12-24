using Microsoft.OpenApi;
using RoomToRentRadar.Api.Filters;
using RoomToRentRadar.Api.Repositories;
using RoomToRentRadar.Api.Services;
using RoomToRentRadar.Api.Services.Compare;
using RoomToRentRadar.Api.Services.Favourites;
using RoomToRentRadar.Api.Services.HouseRules;
using RoomToRentRadar.Api.Services.Landlord;
using RoomToRentRadar.Api.Services.Moderation;
using RoomToRentRadar.Api.Services.Notifications;
using RoomToRentRadar.Api.Services.Places;
using RoomToRentRadar.Api.Services.Recommendations;
using RoomToRentRadar.Api.Services.Reports;
using RoomToRentRadar.Api.Services.Safety;
using RoomToRentRadar.Api.Services.SavedSearches;
using RoomToRentRadar.Api.Services.Support;

namespace RoomToRentRadar.Api.DependencyInjection;

/// <summary>
/// Tách cấu hình DI khỏi <c>Program.cs</c> theo từng nhóm trách nhiệm (SRP).
/// </summary>
public static class ApiServiceCollectionExtensions
{
    public static IServiceCollection AddRadarPersistence(this IServiceCollection services)
    {
        // Factory bắt buộc: nếu để DI tự chọn constructor, nó sẽ chọn overload (IEnumerable<ListingDocument>)
        // và inject một danh sách RỖNG => API chạy không có dữ liệu seed.
        services.AddSingleton(_ => new InMemoryListingRepository());
        services.AddSingleton<IListingRepository>(sp => sp.GetRequiredService<InMemoryListingRepository>());
        services.AddSingleton<ILandlordListingRepository>(sp => sp.GetRequiredService<InMemoryListingRepository>());
        services.AddSingleton<IFavouriteRepository, InMemoryFavouriteRepository>();
        services.AddSingleton<IModerationAuditRepository, InMemoryModerationAuditRepository>();
        services.AddSingleton<ISavedSearchRepository, InMemorySavedSearchRepository>();
        services.AddSingleton<IHouseRulesHistoryRepository, InMemoryHouseRulesHistoryRepository>();
        services.AddSingleton<IListingReportRepository, InMemoryListingReportRepository>();
        services.AddSingleton<ISafetyZoneRepository>(_ => new InMemorySafetyZoneRepository());
        return services;
    }

    public static IServiceCollection AddRadarApplicationServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<IListingService, ListingService>();
        services.AddScoped<IListingDetailService, ListingDetailService>();
        services.AddScoped<IListingSearchService, ListingSearchService>();
        services.AddScoped<IFavouriteService, FavouriteService>();
        services.AddScoped<IFavouriteRecommendationService, FavouriteRecommendationService>();
        services.AddScoped<IListingModerationService, ListingModerationService>();
        services.AddScoped<IListingReportService, ListingReportService>();
        services.AddScoped<ISafetyZoneService, SafetyZoneService>();
        services.AddScoped<IHouseRulesService, HouseRulesService>();
        services.AddScoped<ISpatialSearchService, SpatialSearchService>();
        services.AddScoped<ISavedSearchService, SavedSearchService>();
        services.AddScoped<ISavedSearchAlertRules, SavedSearchAlertRules>();
        services.AddScoped<ILandlordListingService, LandlordListingService>();
        services.AddSupportFeedback(configuration);
        services.AddSingleton<IVerifiedListingAlertQueue, InMemoryVerifiedListingAlertQueue>();
        services.AddSingleton<IPushNotificationSender, InMemoryPushNotificationSender>();
        services.AddSingleton<IPushNotificationStore, InMemoryPushNotificationStore>();
        services.AddScoped<IVerifiedListingNotificationProcessor, VerifiedListingNotificationProcessor>();
        services.AddHostedService<VerifiedListingNotificationWorker>();
        services.AddPhotoPipeline(configuration);
        services.AddCommuteRouting(configuration);
        services.AddRadarAi(configuration);
        services.AddScoped<IRoomComparisonService, RoomComparisonService>();
        services.AddScoped<ISupportChatService, SupportChatService>();
        services.AddSingleton<IMapPlacesService, MapPlacesService>();
        return services;
    }

    private const string BearerSchemeId = "Bearer";

    public static IServiceCollection AddRadarApiDocs(this IServiceCollection services)
    {
        services.AddControllers(options => options.Filters.Add<RequestValidationExceptionFilter>());
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(options =>
        {
            options.CustomSchemaIds(type => type.FullName?.Replace("+", "."));

            // US17 T17.1: nút "Authorize" trên Swagger UI để dán JWT lấy từ POST /api/v1/auth/login.
            options.AddSecurityDefinition(BearerSchemeId, new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                In = ParameterLocation.Header,
                Description = "Dán accessToken (không kèm chữ 'Bearer') nhận được từ /api/v1/auth/login."
            });
            options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference(BearerSchemeId, document)] = []
            });
            var xml = Path.Combine(AppContext.BaseDirectory, $"{typeof(Program).Assembly.GetName().Name}.xml");
            if (File.Exists(xml))
            {
                options.IncludeXmlComments(xml);
            }
        });
        return services;
    }
}
