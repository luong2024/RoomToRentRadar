using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Requests.Audit;
using RoomToRentRadar.Ports.Contracts.Requests.Chat;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Requests.Notifications;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Requests.Profile;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Requests.Reviews;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Requests.SavedSearches;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Addresses;
using RoomToRentRadar.Ports.Contracts.Responses.Audit;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Campuses;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;
using RoomToRentRadar.Ports.Contracts.Responses.Favourites;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Notifications;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Reviews;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.SavedSearches;

namespace RoomToRentRadarUnitTests.ClientAdapters.Gateways;

/// <summary>
/// T00.14 Phase 7 (AC-3): the not-yet-implemented gateway operations are Http stubs returning a
/// faulted task with NotImplementedException("Txx.y: operationId ..."); the operations listed in
/// <c>RealOperationIds</c> are real. Task-id families are cross-checked against docs/use-cases.md §4 (PLAN §5.4).
/// </summary>
[TestFixture]
public class HttpGatewayStubsTests
{
    private static readonly Type[] GatewayInterfaces = typeof(IRoomGateway).Assembly
        .GetTypes()
        .Where(t => t.IsInterface
            && t.Namespace == "RoomToRentRadar.Client.Adapters.Abstractions"
            && t.Name.EndsWith("Gateway", StringComparison.Ordinal)
            && t != typeof(IAuthGateway))
        .OrderBy(t => t.Name, StringComparer.Ordinal)
        .ToArray();

    private static readonly MethodInfo[] GatewayMethods =
        GatewayInterfaces.SelectMany(t => t.GetMethods()).ToArray();

    private static readonly string[] RealOperationIds =
    [
        "searchRooms", "searchRoomsInArea", "compareRooms", "listCampuses", "getRoomDetail", "getSimilarRooms", "getRoomTravelTimes",
        "getRoomDirections", "updateMyProfile", "reportRoom", "reportUser", "listMyReports", "listReports", "getReportDetail", "resolveReport",
        "listMyFavourites", "addFavourite", "removeFavourite",
        "listMySavedSearches", "createSavedSearch", "updateSavedSearch", "deleteSavedSearch", "setSavedSearchAlert",
        "registerDevice", "unregisterDevice", "listMyNotifications", "markNotificationsRead",
        "listModerationRooms", "getModerationRoom", "approveListing", "rejectListing", "suspendListing",
        "acknowledgeListingChanges",
        "uploadPhoto", "deletePhoto", "listMyListings", "getMyListing", "createListing", "updateListing",
        "markListingRented", "markListingAvailable", "unpublishListing", "republishListing", "resubmitListing",
        "updateHouseRules", "listHouseRulesVersions",
        "startConversation", "listMyConversations", "getConversation", "getConversationMessages", "sendMessage", "markConversationRead",
        "listPendingLandlords", "approveLandlordAdmin", "rejectLandlord", "listAdminUsers", "getAdminUser", "lockUser", "unlockUser",
        "listRoomReviews", "createRoomReview", "updateRoomReview", "deleteRoomReview",
        "listAddressProvinces", "listAddressWards", "listAddressHamlets", "getAddressCatalogVersion",
        "createPaymentOrder", "listMyPaymentOrders", "getMyPaymentOrder", "createPaymentAttempt", "cancelPaymentOrder",
        "listLandlordDepositReceipts", "listAdminPaymentOrders", "getAdminPaymentOrder", "resolvePaymentOrderReview",
        "getAdminDashboardSummary", "listAdminCampuses", "getAdminCampus", "updateAdminCampus", "getAuditLogs"
    ];

    private static IEnumerable<TestCaseData> StubCases() =>
        GatewayMethods
            .Where(m => !RealOperationIds.Contains(OperationId(m)))
            .Select(m => new TestCaseData(m).SetName($"Stub({m.DeclaringType!.Name}.{m.Name})"));

    [TestCaseSource(nameof(StubCases))]
    public void Stub_ThrowsNotImplementedWithTaskId(MethodInfo method)
    {
        var operationId = OperationId(method);
        var task = InvokeWithDefaultArgs(method);

        var ex = Assert.ThrowsAsync<NotImplementedException>(async () => await task);

        Assert.That(ex!.Message, Does.Match($@"^T\d{{2}}\.\d+: {Regex.Escape(operationId)} "),
            $"{method.DeclaringType!.Name}.{method.Name} must throw NotImplementedException with its task id and operationId.");
    }

    [TestCaseSource(nameof(StubCases))]
    public void Stub_ReturnsFaultedTask_NotSynchronousThrow(MethodInfo method)
    {
        // Invoke must return normally: a synchronous throw would surface as TargetInvocationException here.
        var task = InvokeWithDefaultArgs(method);

        Assert.Multiple(() =>
        {
            Assert.That(task.IsCompleted, Is.True);
            Assert.That(task.IsFaulted, Is.True);
            Assert.That(task.Exception!.InnerException, Is.InstanceOf<NotImplementedException>());
        });
    }

    [Test]
    public async Task RealOperations_CompleteHttpRoundTrip()
    {
        var stubMethods = GatewayMethods.Where(m => !RealOperationIds.Contains(OperationId(m))).ToArray();
        Assert.That(GatewayMethods, Has.Length.EqualTo(82));
        Assert.That(stubMethods, Has.Length.EqualTo(1));
        Assert.That(OperationId(stubMethods[0]), Is.EqualTo("approveLandlord"));
        foreach (var method in stubMethods)
        {
            var task = InvokeWithDefaultArgs(method);
            Assert.That(task.IsFaulted, Is.True, $"{method.DeclaringType!.Name}.{method.Name} must be a stub.");
            Assert.That(task.Exception!.InnerException, Is.InstanceOf<NotImplementedException>());
        }

        // The real operations complete an actual HTTP round-trip instead of throwing NotImplementedException.
        var stub = new StubHttpMessageHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/api/rooms" => Json(new PagedResult<RoomCardDto>([], 0, 1, 20)),
            "/api/rooms/area-search" => Json(new AreaSearchResultDto([], 0, false)),
            "/api/rooms/compare" => Json(new ComparisonDto("ICTU", [])),
            "/api/campuses" => Json(Array.Empty<CampusDto>()),
            "/api/rooms/room-1" => Json(SampleRoomDetail()),
            "/api/rooms/room-1/similar" => Json(Array.Empty<RoomCardDto>()),
            "/api/rooms/room-1/travel-times" => Json(new TravelTimesDto("ICTU", 0.5, false, [])),
            "/api/rooms/room-1/directions" => Json(new DirectionsDto(TravelMode.Motorbike, false, 500, 600, 90, [], [])),
            "/api/me/profile" => Json(SampleProfile()),
            "/api/me/saved-searches" when request.Method == HttpMethod.Get => Json(Array.Empty<SavedSearchDto>()),
            "/api/me/saved-searches" => new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = Json(SampleSavedSearch()).Content
            },
            "/api/me/saved-searches/ss-1" when request.Method == HttpMethod.Delete => new HttpResponseMessage(HttpStatusCode.NoContent),
            "/api/me/saved-searches/ss-1" => Json(SampleSavedSearch()),
            "/api/me/saved-searches/ss-1/alert" => Json(SampleSavedSearch()),
            "/api/me/favourites" => Json(new PagedResult<FavouriteDto>([], 0, 1, 20)),
            "/api/me/favourites/room-1" => new HttpResponseMessage(HttpStatusCode.NoContent),
            "/api/me/devices/11111111-1111-1111-1111-111111111111" => new HttpResponseMessage(HttpStatusCode.NoContent),
            "/api/me/notifications" => Json(new PagedNotifications([], 0, 1, 20, 0)),
            "/api/me/notifications/read" => new HttpResponseMessage(HttpStatusCode.NoContent),
            "/api/rooms/room-1/reports" => Json(new ReportCreatedDto(
                "rpt-1", ReportStatus.Open, new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc)), HttpStatusCode.Created),
            "/api/users/u-1/reports" => Json(new ReportCreatedDto(
                "rpt-u1", ReportStatus.Open, new DateTime(2026, 11, 30, 8, 5, 0, DateTimeKind.Utc)), HttpStatusCode.Created),
            "/api/me/reports" => Json(new PagedResult<MyReportDto>([], 0, 1, 20)),
            "/api/rooms/room-1/reviews" when request.Method == HttpMethod.Get => Json(new RoomReviewsPageDto(
                new RoomRatingSummaryDto(null, 0, new StarBreakdownDto(0, 0, 0, 0, 0), RatingTier.Unrated),
                new PagedResult<RoomReviewDto>([], 0, 1, 10))),
            "/api/rooms/room-1/reviews" => Json(new RoomReviewDto(
                "rev-1", "room-1", "u-1", "Student", 5, "Great",
                new DateTime(2026, 12, 8, 8, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 12, 8, 8, 0, 0, DateTimeKind.Utc),
                "1"), HttpStatusCode.Created),
            "/api/rooms/room-1/reviews/rev-1" when request.Method == HttpMethod.Put => Json(new RoomReviewDto(
                "rev-1", "room-1", "u-1", "Student", 4, "Updated",
                new DateTime(2026, 12, 8, 8, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 12, 8, 9, 0, 0, DateTimeKind.Utc),
                "2")),
            "/api/rooms/room-1/reviews/rev-1" => new HttpResponseMessage(HttpStatusCode.NoContent),
            "/api/admin/reports" => Json(new PagedResult<ReportDto>([], 0, 1, 20)),
            "/api/admin/reports/rpt-1" => Json(new ReportDetailDto(
                "rpt-1", ReportTargetType.Listing, ReportReason.Scam, null, ReportStatus.Open, true, 1, 2,
                new ReportReporterContextDto("u-1", "Reporter", "u1@example.com", UserRole.Student),
                new ReportListingContextDto("room-1", "Room", ListingStatus.Available, 2_000_000, "12 Z115", null, "ll-1", "Landlord", "ll@example.com", "0912345678", true, false),
                null, null, null, null, null, null,
                new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc), null, 1)),
            "/api/admin/reports/rpt-1/resolve" => Json(new ReportDto(
                "rpt-1", "room-1", "Room", ListingStatus.Suspended, "u-1", "Reporter",
                ReportReason.Scam, null, ReportStatus.ActionTaken, true,
                new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc),
                "Suspended", ReportTargetType.Listing, null, null, null,
                ReportEnforcementAction.SuspendListing, null, 2)),
            "/api/landlord/photos" => Json(SamplePhotoUpload(), HttpStatusCode.Created),
            "/api/landlord/photos/photo-1" => new HttpResponseMessage(HttpStatusCode.NoContent),
            "/api/landlord/rooms" when request.Method == HttpMethod.Get => Json(
                new PagedMyListings([], 0, 1, 20, new Dictionary<ListingStatus, int>())),
            "/api/landlord/rooms" => Json(SampleMyListingDetail(), HttpStatusCode.Created),
            "/api/landlord/rooms/room-1" => Json(SampleMyListingDetail()),
            "/api/landlord/rooms/room-1/mark-rented" => Json(SampleMyListingDetail()),
            "/api/landlord/rooms/room-1/mark-available" => Json(SampleMyListingDetail()),
            "/api/landlord/rooms/room-1/unpublish" => Json(SampleMyListingDetail()),
            "/api/landlord/rooms/room-1/republish" => Json(SampleMyListingDetail()),
            "/api/landlord/rooms/room-1/resubmit" => Json(SampleMyListingDetail()),
            "/api/landlord/rooms/room-1/house-rules" => Json(SampleHouseRules()),
            "/api/landlord/rooms/room-1/house-rules/versions" => Json(new[] { SampleHouseRules() }),
            "/api/rooms/room-1/conversations" => Json(SampleConversation(), HttpStatusCode.Created),
            "/api/me/conversations" => Json(new PagedResult<ConversationDto>([], 0, 1, 20)),
            "/api/conversations/conv-1" => Json(SampleConversation()),
            "/api/conversations/conv-1/messages" when request.Method == HttpMethod.Get => Json(new MessagePage([], null)),
            "/api/conversations/conv-1/messages" => Json(SampleMessage(), HttpStatusCode.Created),
            "/api/conversations/conv-1/read" => new HttpResponseMessage(HttpStatusCode.NoContent),
            "/api/admin/landlords" => Json(new PagedResult<PendingLandlordDto>([], 0, 1, 20)),
            "/api/admin/landlords/u-1/approve" => Json(SampleAdminUserDetail()),
            "/api/admin/landlords/u-1/reject" => Json(SampleAdminUserDetail()),
            "/api/admin/users" => Json(new PagedResult<AdminUserSummaryDto>([], 0, 1, 20)),
            "/api/admin/users/u-1" => Json(SampleAdminUserDetail()),
            "/api/admin/users/u-1/lock" => Json(SampleAdminUserDetail()),
            "/api/admin/users/u-1/unlock" => Json(SampleAdminUserDetail()),
            "/api/me/payment-orders" when request.Method == HttpMethod.Get => Json(new PagedResult<PaymentOrderSummaryDto>([], 0, 1, 20)),
            "/api/me/payment-orders" => Json(SamplePaymentOrderDetail(), HttpStatusCode.Created),
            "/api/me/payment-orders/po-1" => Json(SamplePaymentOrderDetail()),
            "/api/me/payment-orders/po-1/attempts" => Json(SamplePaymentOrderDetail()),
            "/api/me/payment-orders/po-1/cancel" => Json(SamplePaymentOrderDetail()),
            "/api/landlord/payment-orders" => Json(new PagedResult<LandlordDepositReceiptDto>([], 0, 1, 20)),
            "/api/admin/payment-orders" => Json(new PagedResult<AdminPaymentOrderSummaryDto>([], 0, 1, 20)),
            "/api/admin/payment-orders/po-1" => Json(SampleAdminPaymentOrderDetail()),
            "/api/admin/payment-orders/po-1/resolve-review" => Json(SampleAdminPaymentOrderDetail()),
            "/api/admin/dashboard/summary" => Json(new AdminDashboardSummaryDto(
                new AdminUsersByRoleCountDto(10, 2, 1, 13), 1,
                new AdminListingsSummaryCountDto(5, 0, 0), 2,
                new DateTime(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc))),
            "/api/admin/campuses" => Json(Array.Empty<AdminCampusDto>()),
            "/api/admin/campuses/ictu" => Json(new AdminCampusDto(
                "ictu", "ICTU", "ICTU", "Z115", 21.5851, 105.8066, true, true, 1,
                new DateTime(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc), 1)),
            "/api/admin/audit-logs" => Json(new PagedResult<AuditLogDto>([], 0, 1, 20)),
            "/api/addresses/provinces" => Json(Array.Empty<AddressProvinceDto>()),
            "/api/addresses/wards" => Json(Array.Empty<AddressWardDto>()),
            "/api/addresses/hamlets" => Json(Array.Empty<AddressHamletDto>()),
            "/api/addresses/catalog-version" => Json(new AddressCatalogVersionDto("2025-07-01", new DateOnly(2025, 7, 1), "test", 34, 0, 0)),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        });
        using var client = new HttpClient(stub) { BaseAddress = new Uri("http://localhost") };

        var page = await new HttpRoomGateway(client).SearchRoomsAsync(new RoomSearchRequest());
        var area = await new HttpRoomGateway(client).SearchRoomsInAreaAsync(new AreaSearchRequest(
            "ICTU", null, null, null, null, null, null, "distance", []));
        var comparison = await new HttpRoomGateway(client).CompareRoomsAsync(["room-1", "room-2"]);
        var campuses = await new HttpCampusGateway(client).ListCampusesAsync();
        var detail = await new HttpRoomGateway(client).GetRoomDetailAsync("room-1");
        var similar = await new HttpRoomGateway(client).GetSimilarRoomsAsync("room-1");
        var travelTimes = await new HttpRoomGateway(client).GetRoomTravelTimesAsync("room-1");
        var directions = await new HttpDirectionsGateway(client)
            .GetRoomDirectionsAsync("room-1", new DirectionsRequest(new GeoPointDto(21.5851, 105.8066), TravelMode.Motorbike));
        var profile = await new HttpProfileGateway(client)
            .UpdateMyProfileAsync(new UpdateMyProfileRequest(null, null, "ICTU", null));
        var savedSearchGateway = new HttpSavedSearchGateway(client);
        var savedList = await savedSearchGateway.ListMySavedSearchesAsync();
        var savedCriteria = new SearchCriteriaDto("ICTU", null, null, null, null, null, null, "distance", null);
        var savedCreated = await savedSearchGateway.CreateSavedSearchAsync(new CreateSavedSearchRequest("Test", savedCriteria, AlertState.Active));
        var savedUpdated = await savedSearchGateway.UpdateSavedSearchAsync("ss-1", new UpdateSavedSearchRequest("Test", savedCriteria));
        var savedAlert = await savedSearchGateway.SetSavedSearchAlertAsync("ss-1", new SetAlertStateRequest(AlertState.Paused));
        await savedSearchGateway.DeleteSavedSearchAsync("ss-1");
        var reportGateway = new HttpReportGateway(client);
        var report = await reportGateway
            .ReportRoomAsync("room-1", new CreateReportRequest(ReportReason.Scam, null));
        var userReport = await reportGateway
            .ReportUserAsync("u-1", new CreateReportRequest(ReportReason.Harassment, "Rude"));
        var myReports = await reportGateway.ListMyReportsAsync();
        var adminGateway = new HttpAdminGateway(client);
        var adminReports = await adminGateway.ListReportsAsync();
        var adminReportDetail = await adminGateway.GetReportDetailAsync("rpt-1");
        var resolvedReport = await adminGateway.ResolveReportAsync(
            "rpt-1",
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Suspended"),
            1);
        var pendingLandlords = await adminGateway.ListPendingLandlordsAsync();
        var approvedLandlord = await adminGateway.ApproveLandlordAdminAsync("u-1", 1);
        var rejectedLandlord = await adminGateway.RejectLandlordAsync("u-1", new ReasonRequest("Invalid"), 1);
        var adminUsers = await adminGateway.ListAdminUsersAsync();
        var adminUserDetail = await adminGateway.GetAdminUserAsync("u-1");
        var lockedUser = await adminGateway.LockUserAsync("u-1", new ReasonRequest("Violation"), 1);
        var unlockedUser = await adminGateway.UnlockUserAsync("u-1", 1);
        var favourites = await new HttpFavouriteGateway(client).ListMyFavouritesAsync();
        await new HttpFavouriteGateway(client).AddFavouriteAsync("room-1");
        await new HttpFavouriteGateway(client).RemoveFavouriteAsync("room-1");
        var notificationGateway = new HttpNotificationGateway(client);
        var deviceId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        await notificationGateway.RegisterDeviceAsync(deviceId, new RegisterDeviceRequest("tok-1", DevicePlatform.Android));
        var notifications = await notificationGateway.ListMyNotificationsAsync();
        await notificationGateway.MarkNotificationsReadAsync(new MarkNotificationsReadRequest(null, true));
        await notificationGateway.UnregisterDeviceAsync(deviceId);
        var myListingGateway = new HttpMyListingGateway(client);
        using var photoStream = new MemoryStream([0xFF, 0xD8, 0xFF, 0xE0]);
        var uploadedPhoto = await myListingGateway.UploadPhotoAsync(photoStream, "photo.jpg", "image/jpeg", PhotoKind.Standard);
        await myListingGateway.DeletePhotoAsync("photo-1");
        var myListings = await myListingGateway.ListMyListingsAsync();
        var myListing = await myListingGateway.GetMyListingAsync("room-1");
        var createdListing = await myListingGateway.CreateListingAsync(SampleUpsertListing());
        var updatedListing = await myListingGateway.UpdateListingAsync("room-1", SampleUpsertListing(), 1);
        var rentedListing = await myListingGateway.MarkListingRentedAsync("room-1", 1);
        var availableListing = await myListingGateway.MarkListingAvailableAsync("room-1", 1);
        var unpublishedListing = await myListingGateway.UnpublishListingAsync("room-1", 1);
        var republishedListing = await myListingGateway.RepublishListingAsync("room-1", 1);
        var resubmittedListing = await myListingGateway.ResubmitListingAsync("room-1", 1);
        var updatedHouseRules = await myListingGateway.UpdateHouseRulesAsync("room-1", new UpdateHouseRulesRequest(
            null, null, null, GuestPolicy.Allowed, null, CookingPolicy.Allowed, true, null, false, false, null));
        var houseRulesVersions = await myListingGateway.ListHouseRulesVersionsAsync("room-1");
        var chatGateway = new HttpChatGateway(client);
        var startedConv = await chatGateway.StartConversationAsync("room-1");
        var convList = await chatGateway.ListMyConversationsAsync();
        var convDetail = await chatGateway.GetConversationAsync("conv-1");
        var convMsgs = await chatGateway.GetConversationMessagesAsync("conv-1");
        var sentMsg = await chatGateway.SendMessageAsync("conv-1", new SendMessageRequest(Guid.NewGuid().ToString("D"), "Hello"));
        await chatGateway.MarkConversationReadAsync("conv-1");
        var reviewGateway = new HttpRoomReviewGateway(client);
        var reviewsPage = await reviewGateway.ListReviewsAsync("room-1");
        var createdReview = await reviewGateway.CreateReviewAsync("room-1", new CreateRoomReviewRequest(5, "Great"));
        var updatedReview = await reviewGateway.UpdateReviewAsync("room-1", "rev-1", "1", new UpdateRoomReviewRequest(4, "Updated"));
        await reviewGateway.DeleteReviewAsync("room-1", "rev-1");
        var addressGateway = new HttpAddressCatalogGateway(client);
        var provinces = await addressGateway.ListProvincesAsync(true);
        var wards = await addressGateway.ListWardsAsync("19");
        var hamlets = await addressGateway.ListHamletsAsync("00019", null);
        var catalogVersion = await addressGateway.GetCatalogVersionAsync();
        var paymentGateway = new HttpPaymentGateway(client);
        var createdPaymentOrder = await paymentGateway.CreatePaymentOrderAsync(
            new CreatePaymentOrderRequest("RoomDeposit", "room-1"), "payment-idem-1");
        var myPaymentOrders = await paymentGateway.ListMyPaymentOrdersAsync();
        var paymentOrder = await paymentGateway.GetMyPaymentOrderAsync("po-1");
        var paymentAttempt = await paymentGateway.CreatePaymentAttemptAsync("po-1", 1);
        var cancelledPaymentOrder = await paymentGateway.CancelPaymentOrderAsync("po-1", 1);
        var landlordReceipts = await new HttpLandlordPaymentGateway(client).ListLandlordDepositReceiptsAsync();
        var adminPaymentGateway = new HttpAdminPaymentGateway(client);
        var adminPaymentOrders = await adminPaymentGateway.ListAdminPaymentOrdersAsync(PaymentOrderStatus.RequiresReview);
        var adminPaymentOrder = await adminPaymentGateway.GetAdminPaymentOrderAsync("po-1");
        var resolvedPaymentOrder = await adminPaymentGateway.ResolvePaymentOrderReviewAsync(
            "po-1",
            new ResolvePaymentReviewRequest(PaymentReviewResolutionAction.ResolveOffline, "Manual refund"),
            1);
        var us21AdminGateway = new HttpAdminGateway(client);
        var dashSummary = await us21AdminGateway.GetAdminDashboardSummaryAsync();
        var adminCampuses = await us21AdminGateway.ListAdminCampusesAsync();
        var adminCampus = await us21AdminGateway.GetAdminCampusAsync("ictu");
        var updatedCampus = await us21AdminGateway.UpdateAdminCampusAsync("ictu",
            new UpdateAdminCampusRequest("ICTU", "ICTU", "Z115", 21.5851, 105.8066, true), 1);
        var auditLogs = await us21AdminGateway.GetAuditLogsAsync(new AuditLogQueryRequest());

        Assert.That(dashSummary.UsersByRole.TotalUsers, Is.EqualTo(13));
        Assert.That(adminCampuses, Is.Empty);
        Assert.That(adminCampus.Id, Is.EqualTo("ictu"));
        Assert.That(updatedCampus.Id, Is.EqualTo("ictu"));
        Assert.That(auditLogs.TotalCount, Is.EqualTo(0));

        Assert.That(reviewsPage.Summary.TotalReviews, Is.EqualTo(0));
        Assert.That(createdReview.Id, Is.EqualTo("rev-1"));
        Assert.That(updatedReview.ConcurrencyToken, Is.EqualTo("2"));
        Assert.That(createdPaymentOrder.PaymentOrderId, Is.EqualTo("po-1"));
        Assert.That(myPaymentOrders.TotalCount, Is.EqualTo(0));
        Assert.That(paymentOrder.PaymentOrderId, Is.EqualTo("po-1"));
        Assert.That(paymentAttempt.PaymentOrderId, Is.EqualTo("po-1"));
        Assert.That(cancelledPaymentOrder.PaymentOrderId, Is.EqualTo("po-1"));
        Assert.That(landlordReceipts.TotalCount, Is.EqualTo(0));
        Assert.That(adminPaymentOrders.TotalCount, Is.EqualTo(0));
        Assert.That(adminPaymentOrder.PaymentOrderId, Is.EqualTo("po-1"));
        Assert.That(resolvedPaymentOrder.PaymentOrderId, Is.EqualTo("po-1"));
        Assert.That(provinces, Is.Empty);
        Assert.That(wards, Is.Empty);
        Assert.That(hamlets, Is.Empty);
        Assert.That(catalogVersion.Version, Is.EqualTo("2025-07-01"));

        Assert.That(page.TotalCount, Is.EqualTo(0));
        Assert.That(area.TotalCount, Is.EqualTo(0));
        Assert.That(comparison.CampusId, Is.EqualTo("ICTU"));
        Assert.That(campuses, Is.Empty);
        Assert.That(detail.Id, Is.EqualTo("room-1"));
        Assert.That(similar, Is.Empty);
        Assert.That(travelTimes.CampusId, Is.EqualTo("ICTU"));
        Assert.That(directions.DistanceMeters, Is.EqualTo(600));
        Assert.That(profile.Id, Is.EqualTo("user-1"));
        Assert.That(savedList, Is.Empty);
        Assert.That(savedCreated.Id, Is.EqualTo("ss-1"));
        Assert.That(savedUpdated.Id, Is.EqualTo("ss-1"));
        Assert.That(savedAlert.Id, Is.EqualTo("ss-1"));
        Assert.That(report.Id, Is.EqualTo("rpt-1"));
        Assert.That(userReport.Id, Is.EqualTo("rpt-u1"));
        Assert.That(myReports.TotalCount, Is.EqualTo(0));
        Assert.That(adminReports.TotalCount, Is.EqualTo(0));
        Assert.That(adminReportDetail.Id, Is.EqualTo("rpt-1"));
        Assert.That(resolvedReport.Id, Is.EqualTo("rpt-1"));
        Assert.That(pendingLandlords.TotalCount, Is.EqualTo(0));
        Assert.That(approvedLandlord.Id, Is.EqualTo("u-1"));
        Assert.That(rejectedLandlord.Id, Is.EqualTo("u-1"));
        Assert.That(adminUsers.TotalCount, Is.EqualTo(0));
        Assert.That(adminUserDetail.Id, Is.EqualTo("u-1"));
        Assert.That(lockedUser.Id, Is.EqualTo("u-1"));
        Assert.That(unlockedUser.Id, Is.EqualTo("u-1"));
        Assert.That(favourites.TotalCount, Is.EqualTo(0));
        Assert.That(notifications.TotalCount, Is.EqualTo(0));
        Assert.That(uploadedPhoto.Id, Is.EqualTo("photo-1"));
        Assert.That(myListings.TotalCount, Is.EqualTo(0));
        Assert.That(myListing.Id, Is.EqualTo("room-1"));
        Assert.That(createdListing.Id, Is.EqualTo("room-1"));
        Assert.That(updatedListing.Id, Is.EqualTo("room-1"));
        Assert.That(rentedListing.Id, Is.EqualTo("room-1"));
        Assert.That(availableListing.Id, Is.EqualTo("room-1"));
        Assert.That(unpublishedListing.Id, Is.EqualTo("room-1"));
        Assert.That(republishedListing.Id, Is.EqualTo("room-1"));
        Assert.That(resubmittedListing.Id, Is.EqualTo("room-1"));
        Assert.That(updatedHouseRules.VersionNumber, Is.EqualTo(1));
        Assert.That(houseRulesVersions, Has.Count.EqualTo(1));
        Assert.That(startedConv.Id, Is.EqualTo("conv-1"));
        Assert.That(convList.TotalCount, Is.EqualTo(0));
        Assert.That(convDetail.Id, Is.EqualTo("conv-1"));
        Assert.That(convMsgs.Items, Is.Empty);
        Assert.That(sentMsg.Id, Is.EqualTo("msg-1"));
        Assert.That(stub.CountForPath("/api/me/profile"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/me/favourites"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/me/favourites/room-1"), Is.EqualTo(2));
        Assert.That(stub.CountForPath("/api/rooms"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/campuses"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/rooms/area-search"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/rooms/compare"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/me/saved-searches"), Is.EqualTo(2));
        Assert.That(stub.CountForPath("/api/me/saved-searches/ss-1"), Is.EqualTo(2));
        Assert.That(stub.CountForPath("/api/me/saved-searches/ss-1/alert"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/rooms/room-1"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/rooms/room-1/similar"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/rooms/room-1/travel-times"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/rooms/room-1/directions"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/rooms/room-1/reports"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/users/u-1/reports"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/me/reports"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/landlord/photos"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/landlord/photos/photo-1"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/landlord/rooms"), Is.EqualTo(2));
        Assert.That(stub.CountForPath("/api/landlord/rooms/room-1"), Is.EqualTo(2));
        Assert.That(stub.CountForPath("/api/landlord/rooms/room-1/mark-rented"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/landlord/rooms/room-1/mark-available"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/landlord/rooms/room-1/unpublish"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/landlord/rooms/room-1/republish"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/landlord/rooms/room-1/resubmit"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/landlord/rooms/room-1/house-rules"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/landlord/rooms/room-1/house-rules/versions"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/rooms/room-1/conversations"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/me/conversations"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/conversations/conv-1"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/conversations/conv-1/messages"), Is.EqualTo(2));
        Assert.That(stub.CountForPath("/api/conversations/conv-1/read"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/me/payment-orders"), Is.EqualTo(2));
        Assert.That(stub.CountForPath("/api/me/payment-orders/po-1"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/me/payment-orders/po-1/attempts"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/me/payment-orders/po-1/cancel"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/landlord/payment-orders"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/admin/payment-orders"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/admin/payment-orders/po-1"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/admin/payment-orders/po-1/resolve-review"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/addresses/provinces"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/addresses/wards"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/addresses/hamlets"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/addresses/catalog-version"), Is.EqualTo(1));
    }

    [Test]
    public void StubTaskIds_FamilyMatchesUseCaseTraceability()
    {
        var familiesByOperation = ReadUseCaseTraceability();
        foreach (var method in GatewayMethods.Where(m => !RealOperationIds.Contains(OperationId(m))))
        {
            var operationId = OperationId(method);
            var message = InvokeWithDefaultArgs(method).Exception!.InnerException!.Message;
            var family = Regex.Match(message, @"^T(\d{2})\.\d+: ").Groups[1].Value;

            Assert.That(familiesByOperation, Does.ContainKey(operationId),
                $"operationId '{operationId}' has no US row in docs/use-cases.md §4.");
            Assert.That(familiesByOperation[operationId], Does.Contain(family),
                $"Task family T{family} of '{operationId}' matches no US row containing it in docs/use-cases.md §4.");
        }
    }

    private static string OperationId(MethodInfo method) =>
        method.GetCustomAttribute<ApiOperationAttribute>()!.OperationId;

    private static Task InvokeWithDefaultArgs(MethodInfo method)
    {
        var httpType = typeof(IRoomGateway).Assembly.GetType(
            "RoomToRentRadar.Client.Adapters.Http.Http" + method.DeclaringType!.Name[1..], throwOnError: true)!;
        var gateway = Activator.CreateInstance(httpType, new HttpClient(), null)!;
        var args = method.GetParameters().Select(DefaultArg).ToArray();
        return (Task)method.Invoke(gateway, args)!;
    }

    private static object? DefaultArg(ParameterInfo parameter)
    {
        if (parameter.HasDefaultValue)
        {
            return parameter.DefaultValue;
        }

        if (!parameter.ParameterType.IsValueType || Nullable.GetUnderlyingType(parameter.ParameterType) is not null)
        {
            return null;
        }

        return Activator.CreateInstance(parameter.ParameterType);
    }

    private static IReadOnlyDictionary<string, HashSet<string>> ReadUseCaseTraceability()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        string? path = null;
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "docs", "use-cases.md");
            if (File.Exists(candidate))
            {
                path = candidate;
                break;
            }

            dir = dir.Parent;
        }

        Assert.That(path, Is.Not.Null, "docs/use-cases.md was not found by walking up from AppContext.BaseDirectory.");
        var map = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var line in File.ReadLines(path!))
        {
            var row = Regex.Match(line, @"^\| US(\d{2}) \|");
            if (!row.Success)
            {
                continue;
            }

            var family = row.Groups[1].Value;
            foreach (Match token in Regex.Matches(line, @"`([^`]+)`"))
            {
                var operationId = token.Groups[1].Value;
                if (!map.TryGetValue(operationId, out var families))
                {
                    map[operationId] = families = new HashSet<string>(StringComparer.Ordinal);
                }

                families.Add(family);
            }
        }

        return map;
    }

    private static AdminUserDetailDto SampleAdminUserDetail() => new(
        "u-1", "u@example.com", "User One", UserRole.Landlord, AuthProvider.Local,
        "0912345678", null, false, LandlordVerificationStatus.Pending, null,
        false, false, null, null, null, 0, "en",
        new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc),
        new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc),
        1);

    private static HttpResponseMessage Json(object body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(body, ApiResponseReader.JsonOptions), Encoding.UTF8, "application/json")
        };

    private static UserProfileDto SampleProfile() => new(
        "user-1", "student@ictu.edu.vn", "Student", "Student", "Local", null, null, true,
        new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), "ICTU", "en");

    private static SavedSearchDto SampleSavedSearch() => new(
        "ss-1",
        "Near ICTU",
        new SearchCriteriaDto("ICTU", null, null, null, null, null, null, "distance", null),
        AlertState.Active,
        new DateTime(2026, 11, 15, 0, 0, 0, DateTimeKind.Utc),
        new DateTime(2026, 11, 15, 0, 0, 0, DateTimeKind.Utc));

    private static RoomDetailDto SampleRoomDetail() => new(
        "room-1", "Phòng trọ test", "Mô tả", RoomType.BoardingRoom, ListingStatus.Available, true,
        2_500_000, 2_500_000, 25.0, 2, Furnishing.Full, new DateOnly(2026, 12, 1),
        new AddressDto("12 Z115", "Quyết Thắng", "Thái Nguyên"),
        new GeoPointDto(21.5851, 105.8066),
        1.2,
        new UtilitiesView(3500, 100000, WaterPriceUnit.PerPerson, null, 50000, null, 2950000),
        [Amenity.Wifi, Amenity.AirConditioner],
        new SafetyDto(4, true, [SafetyFeature.Cctv, SafetyFeature.SecureEntrance]),
        null,
        Array.Empty<PhotoDto>(),
        new LandlordContactDto("landlord-1", "Nguyễn Thị Hoa", true, new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc), null, null),
        false,
        new DateTime(2026, 11, 15, 0, 0, 0, DateTimeKind.Utc),
        new DateTime(2026, 11, 15, 0, 0, 0, DateTimeKind.Utc));

    private static PhotoUploadDto SamplePhotoUpload() => new(
        "photo-1",
        PhotoKind.Standard,
        "http://localhost/media/rooms/photo-1/thumb.jpg",
        "http://localhost/media/rooms/photo-1/medium.jpg",
        1280,
        720,
        12_345);

    private static UpsertListingRequest SampleUpsertListing() => new(
        "Phòng trọ sinh viên test",
        null,
        RoomType.BoardingRoom,
        2_000_000,
        2_000_000,
        22.0,
        2,
        Furnishing.Basic,
        null,
        new AddressDto("12 Z115", "Quyết Thắng", "TP. Thái Nguyên"),
        new GeoPointDto(21.5851, 105.8066),
        null,
        [Amenity.Wifi],
        [SafetyFeature.Cctv],
        ["photo-1", "photo-2", "photo-3"],
        null);

    private static MyListingDetailDto SampleMyListingDetail() => new(
        "room-1",
        ListingStatus.PendingReview,
        null,
        false,
        false,
        false,
        1,
        SampleUpsertListing(),
        Array.Empty<PhotoDto>(),
        null,
        null,
        new DateTime(2026, 11, 15, 0, 0, 0, DateTimeKind.Utc),
        new DateTime(2026, 11, 15, 0, 0, 0, DateTimeKind.Utc));

    private static HouseRulesDto SampleHouseRules() => new(
        null, null, null,
        GuestPolicy.Allowed, null,
        CookingPolicy.Allowed,
        ParkingAvailable: true, null,
        PetsAllowed: false, SmokingAllowed: false, null,
        VersionNumber: 1,
        UpdatedAtUtc: new DateTime(2026, 11, 15, 0, 0, 0, DateTimeKind.Utc));

    private static ConversationDto SampleConversation() => new(
        "conv-1",
        new ConversationRoomDto("room-1", "Phòng đẹp", null, 2_000_000, ListingStatus.Available),
        new ConversationPartyDto("landlord-1", "Chủ Trọ", UserRole.Landlord),
        null,
        null,
        0,
        true,
        new DateTime(2026, 11, 15, 0, 0, 0, DateTimeKind.Utc));

    private static MessageDto SampleMessage() => new(
        "msg-1",
        "conv-1",
        "student-1",
        "11111111-1111-1111-1111-111111111111",
        "Hello",
        new DateTime(2026, 11, 15, 0, 1, 0, DateTimeKind.Utc));

    private static PaymentOrderDetailDto SamplePaymentOrderDetail() => new(
        "po-1",
        "room-1",
        PaymentPurposeType.RoomDeposit,
        500_000,
        PaymentCurrency.VND,
        PaymentProvider.Mock,
        PaymentOrderStatus.Created,
        1,
        new DateTime(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc),
        new DateTime(2026, 12, 10, 8, 15, 0, DateTimeKind.Utc),
        null,
        null,
        null,
        null,
        null,
        new PaymentCheckoutActionDto(
            "ServerLandingPage",
            "https://payments.example.test/api/payments/checkout/token",
            new DateTime(2026, 12, 10, 8, 5, 0, DateTimeKind.Utc)));

    private static AdminPaymentOrderDetailDto SampleAdminPaymentOrderDetail() => new(
        "po-1",
        "payer-1",
        "room-1",
        PaymentPurposeType.RoomDeposit,
        500_000,
        PaymentCurrency.VND,
        PaymentProvider.Mock,
        PaymentOrderStatus.RequiresReview,
        1,
        new DateTime(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc),
        new DateTime(2026, 12, 10, 8, 1, 0, DateTimeKind.Utc),
        new DateTime(2026, 12, 10, 8, 15, 0, DateTimeKind.Utc),
        null,
        null,
        null,
        null,
        PaymentReviewReasonCode.AmountMismatch,
        null,
        null,
        null,
        [
            new AdminPaymentAttemptDto(
                "attempt-1",
                1,
                PaymentProvider.Mock,
                "RTR-payment-1",
                null,
                null,
                PaymentAttemptStatus.Initiated,
                null,
                null,
                null,
                new DateTime(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc))
        ],
        []);
}