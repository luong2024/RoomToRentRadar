using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RoomToRentRadar.Application.UseCases.Alerts;
using RoomToRentRadar.Application.UseCases.Addresses;
using RoomToRentRadar.Application.UseCases.Admin;
using RoomToRentRadar.Application.Assistant;
using RoomToRentRadar.Application.UseCases.Assistant;
using RoomToRentRadar.Application.UseCases.Audit;
using RoomToRentRadar.Application.UseCases.Auth;
using RoomToRentRadar.Application.UseCases.Campuses;
using RoomToRentRadar.Application.UseCases.Chat;
using RoomToRentRadar.Application.UseCases.Favourites;
using RoomToRentRadar.Application.UseCases.Landlord;
using RoomToRentRadar.Application.Payments;
using RoomToRentRadar.Application.UseCases.Notifications;
using RoomToRentRadar.Application.UseCases.Payments;
using RoomToRentRadar.Application.UseCases.Photos;
using RoomToRentRadar.Application.UseCases.Profile;
using RoomToRentRadar.Application.UseCases.Reports;
using RoomToRentRadar.Application.UseCases.Reviews;
using RoomToRentRadar.Application.UseCases.Rooms;
using RoomToRentRadar.Application.UseCases.SavedSearches;
using RoomToRentRadar.Ports.Inbound.UseCases.Alerts;
using RoomToRentRadar.Ports.Inbound.UseCases.Addresses;
using RoomToRentRadar.Ports.Inbound.UseCases.Admin;
using RoomToRentRadar.Ports.Inbound.UseCases.Assistant;
using RoomToRentRadar.Ports.Inbound.UseCases.Audit;
using RoomToRentRadar.Ports.Inbound.UseCases.Auth;
using RoomToRentRadar.Ports.Inbound.UseCases.Campuses;
using RoomToRentRadar.Ports.Inbound.UseCases.Chat;
using RoomToRentRadar.Ports.Inbound.UseCases.Favourites;
using RoomToRentRadar.Ports.Inbound.UseCases.Landlord;
using RoomToRentRadar.Ports.Inbound.UseCases.Notifications;
using RoomToRentRadar.Ports.Inbound.UseCases.Payments;
using RoomToRentRadar.Ports.Inbound.UseCases.Photos;
using RoomToRentRadar.Ports.Inbound.UseCases.Profile;
using RoomToRentRadar.Ports.Inbound.UseCases.Reports;
using RoomToRentRadar.Ports.Inbound.UseCases.Reviews;
using RoomToRentRadar.Ports.Inbound.UseCases.Rooms;
using RoomToRentRadar.Ports.Inbound.UseCases.SavedSearches;

namespace RoomToRentRadar.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        services.AddScoped<IRegisterUserUseCase, RegisterUserUseCase>();
        services.AddScoped<IVerifyEmailUseCase, VerifyEmailUseCase>();
        services.AddScoped<IResendEmailVerificationUseCase, ResendEmailVerificationUseCase>();
        services.AddScoped<ILoginUserUseCase, LoginUserUseCase>();
        services.AddScoped<ILoginWithGoogleUseCase, LoginWithGoogleUseCase>();
        services.AddScoped<IRefreshTokenUseCase, RefreshTokenUseCase>();
        services.AddScoped<IRevokeTokenUseCase, RevokeTokenUseCase>();
        services.AddScoped<IGetCurrentUserProfileUseCase, GetCurrentUserProfileUseCase>();
        services.AddScoped<IApproveLandlordUseCase, ApproveLandlordUseCase>();
        services.AddScoped<IGetAuditLogsUseCase, GetAuditLogsUseCase>();
        services.AddScoped<ISearchRoomsUseCase, SearchRoomsUseCase>();
        services.AddScoped<ISearchRoomsInAreaUseCase, SearchRoomsInAreaUseCase>();
        services.AddScoped<IGetRoomDetailUseCase, GetRoomDetailUseCase>();
        services.AddScoped<IGetSimilarRoomsUseCase, GetSimilarRoomsUseCase>();
        services.AddScoped<IGetRoomTravelTimesUseCase, GetRoomTravelTimesUseCase>();
        services.AddScoped<IGetRoomDirectionsUseCase, GetRoomDirectionsUseCase>();
        services.AddScoped<ICompareRoomsUseCase, CompareRoomsUseCase>();

        services.AddScoped<IUploadPhotoUseCase, UploadPhotoUseCase>();
        services.AddScoped<IDeletePhotoUseCase, DeletePhotoUseCase>();
        services.AddScoped<ICleanupExpiredPhotosUseCase, CleanupExpiredPhotosUseCase>();
        services.AddScoped<IReconcileMediaStorageUseCase, MediaReconciliationUseCase>();
        services.AddScoped<ICreateListingUseCase, CreateListingUseCase>();
        services.AddScoped<IGetMyListingUseCase, GetMyListingUseCase>();
        services.AddScoped<IUpdateListingUseCase, UpdateListingUseCase>();
        services.AddScoped<IListMyListingsUseCase, ListMyListingsUseCase>();
        services.AddScoped<IMarkListingRentedUseCase, MarkListingRentedUseCase>();
        services.AddScoped<IMarkListingAvailableUseCase, MarkListingAvailableUseCase>();
        services.AddScoped<IUnpublishListingUseCase, UnpublishListingUseCase>();
        services.AddScoped<IRepublishListingUseCase, RepublishListingUseCase>();
        services.AddScoped<IResubmitListingUseCase, ResubmitListingUseCase>();

        services.AddScoped<IListAddressProvincesUseCase, ListAddressProvincesUseCase>();
        services.AddScoped<IListAddressWardsUseCase, ListAddressWardsUseCase>();
        services.AddScoped<IListAddressHamletsUseCase, ListAddressHamletsUseCase>();
        services.AddScoped<IGetAddressCatalogVersionUseCase, GetAddressCatalogVersionUseCase>();

        services.AddScoped<IUpdateHouseRulesUseCase, UpdateHouseRulesUseCase>();
        services.AddScoped<IListHouseRulesVersionsUseCase, ListHouseRulesVersionsUseCase>();

        services.AddScoped<IListCampusesUseCase, ListCampusesUseCase>();

        services.AddScoped<IUpdateMyProfileUseCase, UpdateMyProfileUseCase>();

        services.AddScoped<IListMySavedSearchesUseCase, ListMySavedSearchesUseCase>();
        services.AddScoped<ICreateSavedSearchUseCase, CreateSavedSearchUseCase>();
        services.AddScoped<IUpdateSavedSearchUseCase, UpdateSavedSearchUseCase>();
        services.AddScoped<IDeleteSavedSearchUseCase, DeleteSavedSearchUseCase>();
        services.AddScoped<ISetSavedSearchAlertUseCase, SetSavedSearchAlertUseCase>();

        services.AddScoped<IListMyFavouritesUseCase, ListMyFavouritesUseCase>();
        services.AddScoped<IAddFavouriteUseCase, AddFavouriteUseCase>();
        services.AddScoped<IRemoveFavouriteUseCase, RemoveFavouriteUseCase>();

        services.AddScoped<IStartConversationUseCase, StartConversationUseCase>();
        services.AddScoped<IListMyConversationsUseCase, ListMyConversationsUseCase>();
        services.AddScoped<IGetConversationUseCase, GetConversationUseCase>();
        services.AddScoped<IGetConversationMessagesUseCase, GetConversationMessagesUseCase>();
        services.AddScoped<ISendMessageUseCase, SendMessageUseCase>();
        services.AddScoped<IMarkConversationReadUseCase, MarkConversationReadUseCase>();

        services.TryAddSingleton(RoomToRentRadar.Ports.Outbound.ExternalServices.PushRetryOptions.DefaultProduction);
        services.TryAddSingleton(RoomToRentRadar.Ports.Outbound.ExternalServices.AlertSweepOptions.Default);
        services.AddScoped<IRegisterDeviceUseCase, RegisterDeviceUseCase>();
        services.AddScoped<IUnregisterDeviceUseCase, UnregisterDeviceUseCase>();
        services.AddScoped<IListMyNotificationsUseCase, ListMyNotificationsUseCase>();
        services.AddScoped<IMarkNotificationsReadUseCase, MarkNotificationsReadUseCase>();
        services.AddScoped<IMatchListingAlertsUseCase, MatchListingAlertsUseCase>();
        services.AddScoped<ISweepPublishedListingAlertsUseCase, SweepPublishedListingAlertsUseCase>();

        services.AddScoped<IListModerationRoomsUseCase, ListModerationRoomsUseCase>();
        services.AddScoped<IGetModerationRoomUseCase, GetModerationRoomUseCase>();
        services.AddScoped<IApproveListingUseCase, ApproveListingUseCase>();
        services.AddScoped<IRejectListingUseCase, RejectListingUseCase>();
        services.AddScoped<ISuspendListingUseCase, SuspendListingUseCase>();
        services.AddScoped<IAcknowledgeListingChangesUseCase, AcknowledgeListingChangesUseCase>();

        services.AddScoped<ICreateRoomReviewUseCase, CreateRoomReviewUseCase>();
        services.AddScoped<IUpdateRoomReviewUseCase, UpdateRoomReviewUseCase>();
        services.AddScoped<IDeleteRoomReviewUseCase, DeleteRoomReviewUseCase>();
        services.AddScoped<IListRoomReviewsUseCase, ListRoomReviewsUseCase>();

        services.AddScoped<IListPendingLandlordsUseCase, ListPendingLandlordsUseCase>();
        services.AddScoped<IApproveLandlordAdminUseCase, ApproveLandlordAdminUseCase>();
        services.AddScoped<IRejectLandlordUseCase, RejectLandlordUseCase>();
        services.AddScoped<IListAdminUsersUseCase, ListAdminUsersUseCase>();
        services.AddScoped<IGetAdminUserUseCase, GetAdminUserUseCase>();
        services.AddScoped<ILockUserUseCase, LockUserUseCase>();
        services.AddScoped<IUnlockUserUseCase, UnlockUserUseCase>();

        services.AddScoped<IGetAdminDashboardSummaryUseCase, GetAdminDashboardSummaryUseCase>();
        services.AddScoped<IListAdminCampusesUseCase, ListAdminCampusesUseCase>();
        services.AddScoped<IGetAdminCampusUseCase, GetAdminCampusUseCase>();
        services.AddScoped<IUpdateAdminCampusUseCase, UpdateAdminCampusUseCase>();

        services.AddScoped<IReportRoomUseCase, ReportRoomUseCase>();
        services.AddScoped<IReportUserUseCase, ReportUserUseCase>();
        services.AddScoped<IListMyReportsUseCase, ListMyReportsUseCase>();
        services.AddScoped<IListReportsUseCase, ListReportsUseCase>();
        services.AddScoped<IGetReportDetailUseCase, GetReportDetailUseCase>();
        services.AddScoped<IResolveReportUseCase, ResolveReportUseCase>();

        services.AddSingleton<IAiToolRegistry, AiToolRegistry>();
        services.AddSingleton<AiSystemPromptBuilder>();
        services.AddScoped<AiAuditHelper>();
        services.AddScoped<IAiToolExecutor, AiToolExecutor>();
        services.AddScoped<ISendAssistantMessageUseCase, SendAssistantMessageUseCase>();
        services.AddScoped<IConfirmAssistantActionUseCase, ConfirmAssistantActionUseCase>();
        services.AddScoped<ICancelAssistantActionUseCase, CancelAssistantActionUseCase>();
        services.AddScoped<IListAssistantConversationsUseCase, ListAssistantConversationsUseCase>();
        services.AddScoped<IGetAssistantConversationMessagesUseCase, GetAssistantConversationMessagesUseCase>();

        services.AddScoped<PaymentEvidenceNotifier>();
        services.AddScoped<ICreatePaymentOrderUseCase, CreatePaymentOrderUseCase>();
        services.AddScoped<IListMyPaymentOrdersUseCase, ListMyPaymentOrdersUseCase>();
        services.AddScoped<IGetMyPaymentOrderUseCase, GetMyPaymentOrderUseCase>();
        services.AddScoped<ICreatePaymentAttemptUseCase, CreatePaymentAttemptUseCase>();
        services.AddScoped<ICancelPaymentOrderUseCase, CancelPaymentOrderUseCase>();
        services.AddScoped<IRenderPaymentCheckoutFormUseCase, RenderPaymentCheckoutFormUseCase>();
        services.AddScoped<IProcessSepayWebhookUseCase, ProcessSepayWebhookUseCase>();
        services.AddScoped<IReconcilePendingPaymentsUseCase, ReconcilePendingPaymentsUseCase>();
        services.AddScoped<IListLandlordDepositReceiptsUseCase, ListLandlordDepositReceiptsUseCase>();
        services.AddScoped<IListAdminPaymentOrdersUseCase, ListAdminPaymentOrdersUseCase>();
        services.AddScoped<IGetAdminPaymentOrderUseCase, GetAdminPaymentOrderUseCase>();
        services.AddScoped<IResolvePaymentOrderReviewUseCase, ResolvePaymentOrderReviewUseCase>();

        return services;
    }
}
