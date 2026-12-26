using Microsoft.Azure.Cosmos;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;

public interface ICosmosDbContext : IDisposable
{
    ICosmosContainer<UserDocument> Users { get; }

    ICosmosContainer<RefreshTokenDocument> RefreshTokens { get; }

    ICosmosContainer<EmailIndexDocument> EmailIndex { get; }

    ICosmosContainer<ExternalLoginIndexDocument> ExternalLoginIndex { get; }

    ICosmosContainer<UserProfileDocument> UserProfiles { get; }

    ICosmosContainer<FavouriteDocument> Favourites { get; }

    ICosmosContainer<RentalConfirmationDocument> RentalConfirmations { get; }

    ICosmosContainer<RoomHouseRulesDocument> HouseRules { get; }

    ICosmosContainer<ListingReportDocument> ListingReports { get; }

    ICosmosContainer<RoomPhotoDocument> RoomPhotos { get; }

    ICosmosContainer<ChatDocument> Chat { get; }

    ICosmosContainer<SavedSearchDocument> SavedSearches { get; }

    ICosmosContainer<SavedSearchAlertRecordDocument> SavedSearchAlerts { get; }

    ICosmosContainer<PushDeviceDocument> PushDevices { get; }

    ICosmosContainer<UserNotificationSettingsDocument> UserNotificationSettings { get; }

    ICosmosContainer<InspectionChecklistDocument> InspectionChecklists { get; }

    ICosmosContainer<TermsAcceptanceDocument> TermsAcceptances { get; }

    Container? RoomsContainer { get; }

    Task EnsureDatabaseAndContainersAsync(CancellationToken cancellationToken = default);

    Task EnsureFavouritesContainerAsync(CancellationToken cancellationToken = default);

    Task EnsureChatContainerAsync(CancellationToken cancellationToken = default);

    Task EnsureRoomPhotosContainerAsync(CancellationToken cancellationToken = default);

    Task EnsureSavedSearchesContainersAsync(CancellationToken cancellationToken = default);

    Task EnsureNotificationsContainersAsync(CancellationToken cancellationToken = default);
}
