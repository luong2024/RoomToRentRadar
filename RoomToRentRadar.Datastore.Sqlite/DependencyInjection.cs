using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Datastore.Sqlite.Configurations;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Datastore.Sqlite.Transactions;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;

namespace RoomToRentRadar.Datastore.Sqlite
{
    public static class DependencyInjection
    {
        public static IServiceCollection AddSqliteDatastore(
            this IServiceCollection services,
            SqliteSettings? settings = null)
        {
            var effectiveSettings = settings ?? new SqliteSettings();
            services.AddSingleton(effectiveSettings);
            services.AddSingleton<SqliteDbContext>();
            services.AddScoped<IUserRepository, SqliteUserRepository>();
            services.AddScoped<IPendingEmailRegistrationRepository, SqlitePendingEmailRegistrationRepository>();
            services.AddScoped<ISsoUserLookupRepository, SqliteUserRepository>();
            services.AddScoped<IAdminUserQueryRepository, SqliteUserRepository>();
            services.AddScoped<IAdminDashboardQueryRepository, SqliteAdminDashboardQueryRepository>();
            services.AddScoped<IAuditLogRepository, SqliteAuditLogRepository>();
            services.AddScoped<IRoomRepository, SqliteRoomRepository>();
            services.AddScoped<IRoomPhotoRepository, SqliteRoomPhotoRepository>();
            services.AddScoped<IUnitOfWork, SqliteUnitOfWork>();
            services.AddScoped<ICampusRepository, SqliteCampusRepository>();
            services.AddScoped<ICampusWriteRepository, SqliteCampusRepository>();
            services.AddScoped<IAddressCatalogRepository, SqliteAddressCatalogRepository>();
            services.AddScoped<IRoomSearchReadModel, SqliteRoomSearchReadModel>();
            services.AddScoped<IModerationRoomReadRepository, SqliteModerationRoomReadRepository>();
            services.AddScoped<ITravelTimeCacheRepository, SqliteTravelTimeCacheRepository>();
            services.AddScoped<ITravelTimeCacheMaintenanceRepository, SqliteTravelTimeCacheRepository>();
            services.AddScoped<IFavouriteRepository, SqliteFavouriteRepository>();
            services.AddScoped<IConversationRepository, SqliteConversationRepository>();
            services.AddScoped<IMessageRepository, SqliteMessageRepository>();
            services.AddScoped<ISavedSearchRepository, SqliteSavedSearchRepository>();
            services.AddScoped<IDeviceRegistrationRepository, SqliteDeviceRegistrationRepository>();
            services.AddScoped<INotificationRepository, SqliteNotificationRepository>();
            services.AddScoped<IAlertLogRepository, SqliteAlertLogRepository>();
            services.AddScoped<IAlertMatchingQueryRepository, SqliteAlertMatchingReadRepository>();
            services.AddScoped<IRoomReviewRepository, SqliteRoomReviewRepository>();
            services.AddScoped<IListingReportRepository, SqliteListingReportRepository>();
            services.AddScoped<IAssistantConversationRepository, SqliteAssistantConversationRepository>();
            services.AddScoped<IAssistantPendingActionRepository, SqliteAssistantPendingActionRepository>();
            services.AddScoped<IPaymentOrderRepository, SqlitePaymentOrderRepository>();
            services.AddScoped<IPaymentWebhookEventRepository, SqlitePaymentWebhookEventRepository>();
            services.AddScoped<IPaymentAdminRecipientRepository, SqlitePaymentAdminRecipientRepository>();

            return services;
        }
    }
}
