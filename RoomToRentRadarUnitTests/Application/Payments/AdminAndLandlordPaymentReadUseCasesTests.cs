using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using RoomToRentRadar.Application.Payments;
using RoomToRentRadar.Application.UseCases.Payments;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.Application.Payments;

/// <summary>
/// US15/T15.2 Admin and landlord payment read use cases (UC-56/UC-57, BR-PAY-15) against real SQLite
/// repositories: landlord receipt scoping, admin list filter/paging, and admin detail projection.
/// </summary>
[TestFixture]
public class AdminAndLandlordPaymentReadUseCasesTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc);
    private const string LandlordId = "landlord-owner";
    private const string OtherLandlordId = "landlord-other";
    private const string PayerId = "student-payer";

    private InMemorySqliteTestDatabase _db = null!;
    private IUserRepository _users = null!;
    private IRoomRepository _rooms = null!;
    private IPaymentOrderRepository _orders = null!;
    private IPaymentWebhookEventRepository _webhooks = null!;
    private ListLandlordDepositReceiptsUseCase _listLandlordReceipts = null!;
    private ListAdminPaymentOrdersUseCase _listAdminOrders = null!;
    private GetAdminPaymentOrderUseCase _getAdminOrder = null!;

    [SetUp]
    public void SetUp()
    {
        _db = new InMemorySqliteTestDatabase();
        _users = new SqliteUserRepository(_db.DbContext);
        _rooms = new SqliteRoomRepository(_db.DbContext);
        _orders = new SqlitePaymentOrderRepository(_db.DbContext);
        _webhooks = new SqlitePaymentWebhookEventRepository(_db.DbContext);
        _listLandlordReceipts = new ListLandlordDepositReceiptsUseCase(_orders);
        _listAdminOrders = new ListAdminPaymentOrdersUseCase(_orders);
        _getAdminOrder = new GetAdminPaymentOrderUseCase(_orders, _webhooks);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    [Test]
    public async Task ExecuteAsync_LandlordReceipts_ReturnsOnlyCallersSucceededOrders()
    {
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        await SeedUserAsync(OtherLandlordId, UserRole.Landlord);
        await SeedUserAsync("student-1", UserRole.Student);
        await SeedUserAsync("student-2", UserRole.Student);
        await SeedUserAsync("student-3", UserRole.Student);

        var olderRoom = await SeedRoomAsync(LandlordId, "Phòng cũ gần ICTU", 500_000);
        var newerRoom = await SeedRoomAsync(LandlordId, "Phòng mới gần ICTU", 700_000);
        var otherRoom = await SeedRoomAsync(OtherLandlordId, "Phòng chủ khác", 600_000);
        var createdRoom = await SeedRoomAsync(LandlordId, "Phòng đang tạo", 400_000);
        var pendingRoom = await SeedRoomAsync(LandlordId, "Phòng chờ xác nhận", 450_000);
        var reviewRoom = await SeedRoomAsync(LandlordId, "Phòng cần duyệt", 550_000);

        var olderOrder = await SeedOrderAsync(
            "student-1", olderRoom.Id, FixedNow.AddMinutes(-30),
            PaymentOrderStatus.Succeeded, succeededAtUtc: FixedNow.AddMinutes(-20), amountVnd: 500_000);
        var newerOrder = await SeedOrderAsync(
            "student-2", newerRoom.Id, FixedNow.AddMinutes(-10),
            PaymentOrderStatus.Succeeded, succeededAtUtc: FixedNow.AddMinutes(-5), amountVnd: 700_000);
        var otherOrder = await SeedOrderAsync(
            "student-1", otherRoom.Id, FixedNow.AddMinutes(-25),
            PaymentOrderStatus.Succeeded, succeededAtUtc: FixedNow.AddMinutes(-15), amountVnd: 600_000);
        var createdOrder = await SeedOrderAsync("student-3", createdRoom.Id, FixedNow);
        var pendingOrder = await SeedOrderAsync(
            "student-1", pendingRoom.Id, FixedNow, PaymentOrderStatus.Pending);
        var reviewOrder = await SeedOrderAsync(
            "student-2", reviewRoom.Id, FixedNow, PaymentOrderStatus.RequiresReview);

        var result = await _listLandlordReceipts.ExecuteAsync(
            new ListLandlordDepositReceiptsQuery(LandlordId, 1, 10));
        var returnedIds = result.Items.Select(item => item.PaymentOrderId).ToArray();

        Assert.Multiple(() =>
        {
            Assert.That(result.TotalCount, Is.EqualTo(2));
            Assert.That(result.PageNumber, Is.EqualTo(1));
            Assert.That(result.PageSize, Is.EqualTo(10));
            Assert.That(returnedIds, Is.EqualTo(new[] { newerOrder.Id, olderOrder.Id }));
            Assert.That(returnedIds, Does.Not.Contain(otherOrder.Id));
            Assert.That(returnedIds, Does.Not.Contain(createdOrder.Id));
            Assert.That(returnedIds, Does.Not.Contain(pendingOrder.Id));
            Assert.That(returnedIds, Does.Not.Contain(reviewOrder.Id));
            Assert.That(result.Items[0].RoomId, Is.EqualTo(newerRoom.Id));
            Assert.That(result.Items[0].RoomTitle, Is.EqualTo("Phòng mới gần ICTU"));
            Assert.That(result.Items[0].AmountVnd, Is.EqualTo(700_000));
            Assert.That(result.Items[0].Currency, Is.EqualTo(PaymentCurrency.VND));
            Assert.That(result.Items[0].SucceededAtUtc, Is.EqualTo(FixedNow.AddMinutes(-5)));
            Assert.That(result.Items[1].RoomTitle, Is.EqualTo("Phòng cũ gần ICTU"));
            Assert.That(result.Items[1].AmountVnd, Is.EqualTo(500_000));
            Assert.That(result.Items[1].SucceededAtUtc, Is.EqualTo(FixedNow.AddMinutes(-20)));
        });
    }

    [Test]
    public async Task ExecuteAsync_LandlordReceipts_PaginatesBySucceededAtDescThenIdDesc()
    {
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        await SeedUserAsync("student-1", UserRole.Student);
        await SeedUserAsync("student-2", UserRole.Student);
        await SeedUserAsync("student-3", UserRole.Student);

        var oldestRoom = await SeedRoomAsync(LandlordId, "Phòng cũ nhất", 300_000);
        var tieRoomA = await SeedRoomAsync(LandlordId, "Phòng đồng hạng A", 400_000);
        var tieRoomB = await SeedRoomAsync(LandlordId, "Phòng đồng hạng B", 500_000);

        var oldestOrder = await SeedOrderAsync(
            "student-1", oldestRoom.Id, FixedNow.AddMinutes(-30),
            PaymentOrderStatus.Succeeded, succeededAtUtc: FixedNow.AddMinutes(-20));
        var tieOrderA = await SeedOrderAsync(
            "student-2", tieRoomA.Id, FixedNow.AddMinutes(-15),
            PaymentOrderStatus.Succeeded, succeededAtUtc: FixedNow.AddMinutes(-5));
        var tieOrderB = await SeedOrderAsync(
            "student-3", tieRoomB.Id, FixedNow.AddMinutes(-10),
            PaymentOrderStatus.Succeeded, succeededAtUtc: FixedNow.AddMinutes(-5));

        var expectedIds = new[] { tieOrderA, tieOrderB }
            .OrderByDescending(order => order.Id, StringComparer.Ordinal)
            .Select(order => order.Id)
            .Append(oldestOrder.Id)
            .ToArray();

        var firstPage = await _listLandlordReceipts.ExecuteAsync(
            new ListLandlordDepositReceiptsQuery(LandlordId, 1, 1));
        var secondPage = await _listLandlordReceipts.ExecuteAsync(
            new ListLandlordDepositReceiptsQuery(LandlordId, 2, 1));
        var thirdPage = await _listLandlordReceipts.ExecuteAsync(
            new ListLandlordDepositReceiptsQuery(LandlordId, 3, 1));

        Assert.Multiple(() =>
        {
            Assert.That(firstPage.TotalCount, Is.EqualTo(3));
            Assert.That(firstPage.PageNumber, Is.EqualTo(1));
            Assert.That(firstPage.PageSize, Is.EqualTo(1));
            Assert.That(firstPage.Items, Has.Count.EqualTo(1));
            Assert.That(firstPage.Items[0].PaymentOrderId, Is.EqualTo(expectedIds[0]));
            Assert.That(secondPage.TotalCount, Is.EqualTo(3));
            Assert.That(secondPage.PageNumber, Is.EqualTo(2));
            Assert.That(secondPage.Items, Has.Count.EqualTo(1));
            Assert.That(secondPage.Items[0].PaymentOrderId, Is.EqualTo(expectedIds[1]));
            Assert.That(thirdPage.TotalCount, Is.EqualTo(3));
            Assert.That(thirdPage.PageNumber, Is.EqualTo(3));
            Assert.That(thirdPage.Items, Has.Count.EqualTo(1));
            Assert.That(thirdPage.Items[0].PaymentOrderId, Is.EqualTo(expectedIds[2]));
        });
    }

    [TestCase(0, 20)]
    [TestCase(-1, 20)]
    [TestCase(1, 0)]
    [TestCase(1, 51)]
    public async Task ExecuteAsync_LandlordReceipts_InvalidPaging_ThrowsValidationFailed(
        int pageNumber,
        int pageSize)
    {
        var exception = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _listLandlordReceipts.ExecuteAsync(
                new ListLandlordDepositReceiptsQuery(LandlordId, pageNumber, pageSize)));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task ExecuteAsync_LandlordReceipts_BlankLandlordId_ThrowsValidationFailed(string landlordUserId)
    {
        var exception = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _listLandlordReceipts.ExecuteAsync(
                new ListLandlordDepositReceiptsQuery(landlordUserId, 1, 20)));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [Test]
    public async Task ExecuteAsync_AdminList_ReturnsAllOrdersNewestFirstWithSummaryFields()
    {
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        await SeedUserAsync("student-1", UserRole.Student);
        await SeedUserAsync("student-2", UserRole.Student);
        await SeedUserAsync("student-3", UserRole.Student);

        var oldestRoom = await SeedRoomAsync(LandlordId, "Phòng trọ số 1", 500_000);
        var middleRoom = await SeedRoomAsync(LandlordId, "Phòng trọ số 2", 600_000);
        var newestRoom = await SeedRoomAsync(LandlordId, "Phòng trọ số 3", 700_000);

        var oldestOrder = await SeedOrderAsync(
            "student-1", oldestRoom.Id, FixedNow.AddMinutes(-30),
            PaymentOrderStatus.Created, amountVnd: 500_000);
        var middleOrder = await SeedOrderAsync(
            "student-2", middleRoom.Id, FixedNow.AddMinutes(-20),
            PaymentOrderStatus.RequiresReview, amountVnd: 600_000);
        var newestOrder = await SeedOrderAsync(
            "student-3", newestRoom.Id, FixedNow.AddMinutes(-5),
            PaymentOrderStatus.Succeeded, succeededAtUtc: FixedNow.AddMinutes(-3), amountVnd: 700_000);

        var result = await _listAdminOrders.ExecuteAsync(
            new ListAdminPaymentOrdersQuery(null, 1, 20));

        Assert.Multiple(() =>
        {
            Assert.That(result.TotalCount, Is.EqualTo(3));
            Assert.That(result.PageNumber, Is.EqualTo(1));
            Assert.That(result.PageSize, Is.EqualTo(20));
            Assert.That(
                result.Items.Select(item => item.PaymentOrderId),
                Is.EqualTo(new[] { newestOrder.Id, middleOrder.Id, oldestOrder.Id }));
            Assert.That(result.Items[0].PayerUserId, Is.EqualTo("student-3"));
            Assert.That(result.Items[0].RoomId, Is.EqualTo(newestRoom.Id));
            Assert.That(result.Items[0].PurposeType, Is.EqualTo(PaymentPurposeType.RoomDeposit));
            Assert.That(result.Items[0].AmountVnd, Is.EqualTo(700_000));
            Assert.That(result.Items[0].Currency, Is.EqualTo(PaymentCurrency.VND));
            Assert.That(result.Items[0].Provider, Is.EqualTo(PaymentProvider.SepayGateway));
            Assert.That(result.Items[0].Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(result.Items[0].AttemptCount, Is.EqualTo(1));
            Assert.That(result.Items[0].CreatedAtUtc, Is.EqualTo(FixedNow.AddMinutes(-5)));
            Assert.That(result.Items[0].ExpiresAtUtc, Is.EqualTo(FixedNow.AddMinutes(10)));
            Assert.That(result.Items[0].SucceededAtUtc, Is.EqualTo(FixedNow.AddMinutes(-3)));
            Assert.That(result.Items[0].ReviewReasonCode, Is.Null);
            Assert.That(result.Items[1].Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(result.Items[1].ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.RoomUnavailable));
            Assert.That(result.Items[2].Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(result.Items[2].SucceededAtUtc, Is.Null);
        });
    }

    [Test]
    public async Task ExecuteAsync_AdminList_StatusFilter_ReturnsOnlyMatchingOrders()
    {
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        await SeedUserAsync("student-1", UserRole.Student);
        await SeedUserAsync("student-2", UserRole.Student);
        await SeedUserAsync("student-3", UserRole.Student);

        var createdRoom = await SeedRoomAsync(LandlordId, "Phòng trọ số 1");
        var succeededRoom = await SeedRoomAsync(LandlordId, "Phòng trọ số 2");
        var reviewRoom = await SeedRoomAsync(LandlordId, "Phòng trọ số 3");

        var createdOrder = await SeedOrderAsync(
            "student-1", createdRoom.Id, FixedNow.AddMinutes(-20), PaymentOrderStatus.Created);
        var succeededOrder = await SeedOrderAsync(
            "student-2", succeededRoom.Id, FixedNow.AddMinutes(-10),
            PaymentOrderStatus.Succeeded, succeededAtUtc: FixedNow.AddMinutes(-8));
        var reviewOrder = await SeedOrderAsync(
            "student-3", reviewRoom.Id, FixedNow.AddMinutes(-5), PaymentOrderStatus.RequiresReview);

        var reviewPage = await _listAdminOrders.ExecuteAsync(
            new ListAdminPaymentOrdersQuery(PaymentOrderStatus.RequiresReview, 1, 20));
        var succeededPage = await _listAdminOrders.ExecuteAsync(
            new ListAdminPaymentOrdersQuery(PaymentOrderStatus.Succeeded, 1, 20));
        var createdPage = await _listAdminOrders.ExecuteAsync(
            new ListAdminPaymentOrdersQuery(PaymentOrderStatus.Created, 1, 20));

        Assert.Multiple(() =>
        {
            Assert.That(reviewPage.TotalCount, Is.EqualTo(1));
            Assert.That(reviewPage.Items, Has.Count.EqualTo(1));
            Assert.That(reviewPage.Items[0].PaymentOrderId, Is.EqualTo(reviewOrder.Id));
            Assert.That(reviewPage.Items[0].Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(reviewPage.Items[0].ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.RoomUnavailable));
            Assert.That(succeededPage.TotalCount, Is.EqualTo(1));
            Assert.That(succeededPage.Items, Has.Count.EqualTo(1));
            Assert.That(succeededPage.Items[0].PaymentOrderId, Is.EqualTo(succeededOrder.Id));
            Assert.That(succeededPage.Items[0].Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(createdPage.TotalCount, Is.EqualTo(1));
            Assert.That(createdPage.Items, Has.Count.EqualTo(1));
            Assert.That(createdPage.Items[0].PaymentOrderId, Is.EqualTo(createdOrder.Id));
        });
    }

    [Test]
    public async Task ExecuteAsync_AdminList_UndefinedStatusCast_ThrowsValidationFailed()
    {
        var exception = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _listAdminOrders.ExecuteAsync(
                new ListAdminPaymentOrdersQuery((PaymentOrderStatus)999, 1, 20)));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [Test]
    public async Task ExecuteAsync_AdminList_PaginatesWithTotalCount()
    {
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        await SeedUserAsync("student-1", UserRole.Student);
        await SeedUserAsync("student-2", UserRole.Student);
        await SeedUserAsync("student-3", UserRole.Student);

        var oldestRoom = await SeedRoomAsync(LandlordId, "Phòng trọ số 1");
        var middleRoom = await SeedRoomAsync(LandlordId, "Phòng trọ số 2");
        var newestRoom = await SeedRoomAsync(LandlordId, "Phòng trọ số 3");

        var oldestOrder = await SeedOrderAsync(
            "student-1", oldestRoom.Id, FixedNow.AddMinutes(-30),
            PaymentOrderStatus.Succeeded, succeededAtUtc: FixedNow.AddMinutes(-25));
        var middleOrder = await SeedOrderAsync(
            "student-2", middleRoom.Id, FixedNow.AddMinutes(-20),
            PaymentOrderStatus.Succeeded, succeededAtUtc: FixedNow.AddMinutes(-15));
        var newestOrder = await SeedOrderAsync(
            "student-3", newestRoom.Id, FixedNow.AddMinutes(-10),
            PaymentOrderStatus.Succeeded, succeededAtUtc: FixedNow.AddMinutes(-5));

        var firstPage = await _listAdminOrders.ExecuteAsync(
            new ListAdminPaymentOrdersQuery(null, 1, 2));
        var secondPage = await _listAdminOrders.ExecuteAsync(
            new ListAdminPaymentOrdersQuery(null, 2, 2));

        Assert.Multiple(() =>
        {
            Assert.That(firstPage.TotalCount, Is.EqualTo(3));
            Assert.That(firstPage.PageNumber, Is.EqualTo(1));
            Assert.That(firstPage.PageSize, Is.EqualTo(2));
            Assert.That(firstPage.Items, Has.Count.EqualTo(2));
            Assert.That(firstPage.Items[0].PaymentOrderId, Is.EqualTo(newestOrder.Id));
            Assert.That(firstPage.Items[1].PaymentOrderId, Is.EqualTo(middleOrder.Id));
            Assert.That(secondPage.TotalCount, Is.EqualTo(3));
            Assert.That(secondPage.PageNumber, Is.EqualTo(2));
            Assert.That(secondPage.PageSize, Is.EqualTo(2));
            Assert.That(secondPage.Items, Has.Count.EqualTo(1));
            Assert.That(secondPage.Items[0].PaymentOrderId, Is.EqualTo(oldestOrder.Id));
        });
    }

    [TestCase(0, 20)]
    [TestCase(1, 0)]
    [TestCase(1, 51)]
    public async Task ExecuteAsync_AdminList_InvalidPaging_ThrowsValidationFailed(int pageNumber, int pageSize)
    {
        var exception = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _listAdminOrders.ExecuteAsync(
                new ListAdminPaymentOrdersQuery(null, pageNumber, pageSize)));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [Test]
    public async Task ExecuteAsync_AdminGet_UnknownOrder_ThrowsNotFound()
    {
        var exception = Assert.ThrowsAsync<EntityNotFoundException>(async () =>
            await _getAdminOrder.ExecuteAsync(new GetAdminPaymentOrderQuery("missing-order-id")));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.NotFound));
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task ExecuteAsync_AdminGet_BlankOrderId_ThrowsValidationFailed(string paymentOrderId)
    {
        var exception = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _getAdminOrder.ExecuteAsync(new GetAdminPaymentOrderQuery(paymentOrderId)));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [Test]
    public async Task ExecuteAsync_AdminGet_ReturnsVersionedDetailWithAttemptsAndOrderedWebhookEvents()
    {
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        await SeedUserAsync(PayerId, UserRole.Student);
        var room = await SeedRoomAsync(LandlordId, "Phòng trọ gần ICTU", 600_000);
        var order = await SeedReviewOrderWithTwoAttemptsAsync(PayerId, room.Id, amountVnd: 600_000);

        var earlierEvent = NewAcceptedEvent(
            order, "evt-order-earlier", "TX-EARLIER",
            PaymentWebhookProcessingStatus.Applied, FixedNow.AddMinutes(1));
        var laterEvent = NewAcceptedEvent(
            order, "evt-order-later", "TX-LATER",
            PaymentWebhookProcessingStatus.NeedsReview, FixedNow.AddMinutes(2), noteCode: "AmountMismatch");
        var rejectedEvent = PaymentWebhookEvent.CreateRejectedAuth(
            Guid.NewGuid().ToString("N"), PaymentProvider.SepayGateway, UniqueSha256Hex(), FixedNow);
        Assert.That(await _webhooks.TryAppendAsync(laterEvent), Is.True);
        Assert.That(await _webhooks.TryAppendAsync(earlierEvent), Is.True);
        Assert.That(await _webhooks.TryAppendAsync(rejectedEvent), Is.True);

        var result = await _getAdminOrder.ExecuteAsync(new GetAdminPaymentOrderQuery(order.Id));
        var data = result.Data;

        Assert.Multiple(() =>
        {
            Assert.That(result.Version, Is.EqualTo(order.Version));
            Assert.That(result.Version, Is.EqualTo(3));
            Assert.That(data.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(data.PayerUserId, Is.EqualTo(PayerId));
            Assert.That(data.RoomId, Is.EqualTo(room.Id));
            Assert.That(data.PurposeType, Is.EqualTo(PaymentPurposeType.RoomDeposit));
            Assert.That(data.AmountVnd, Is.EqualTo(600_000));
            Assert.That(data.Currency, Is.EqualTo(PaymentCurrency.VND));
            Assert.That(data.Provider, Is.EqualTo(PaymentProvider.SepayGateway));
            Assert.That(data.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(data.AttemptCount, Is.EqualTo(2));
            Assert.That(data.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.LatePayment));
            Assert.That(data.CreatedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(data.UpdatedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(data.ExpiresAtUtc, Is.EqualTo(FixedNow.AddMinutes(15)));
            Assert.That(data.Attempts, Has.Count.EqualTo(2));
            Assert.That(data.Attempts[0].Id, Is.EqualTo(order.Attempts[0].Id));
            Assert.That(data.Attempts[0].AttemptNumber, Is.EqualTo(1));
            Assert.That(data.Attempts[0].ProviderOrderRef, Is.EqualTo($"RTR-{order.Id[..12]}-A1"));
            Assert.That(data.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(data.Attempts[1].Id, Is.EqualTo(order.Attempts[1].Id));
            Assert.That(data.Attempts[1].AttemptNumber, Is.EqualTo(2));
            Assert.That(data.Attempts[1].ProviderOrderRef, Is.EqualTo($"RTR-{order.Id[..12]}-A2"));
            Assert.That(
                typeof(AdminPaymentAttemptDto).GetProperties().Select(property => property.Name),
                Does.Not.Contain("LaunchTokenHash"));
            Assert.That(data.WebhookEvents, Has.Count.EqualTo(2));
            Assert.That(data.WebhookEvents[0].Id, Is.EqualTo(earlierEvent.Id));
            Assert.That(data.WebhookEvents[0].AuthenticationResult, Is.EqualTo(PaymentWebhookAuthenticationResult.Accepted));
            Assert.That(data.WebhookEvents[0].ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.Applied));
            Assert.That(data.WebhookEvents[0].ProviderEventKey, Is.EqualTo("evt-order-earlier"));
            Assert.That(data.WebhookEvents[0].PayloadSha256, Is.EqualTo(earlierEvent.PayloadSha256));
            Assert.That(data.WebhookEvents[0].ProviderOrderInvoiceNumber, Is.EqualTo(order.Attempts[0].ProviderOrderRef));
            Assert.That(data.WebhookEvents[0].ProviderTransactionRef, Is.EqualTo("TX-EARLIER"));
            Assert.That(data.WebhookEvents[0].ReportedAmountRaw, Is.EqualTo("600000"));
            Assert.That(data.WebhookEvents[0].ReportedCurrency, Is.EqualTo("VND"));
            Assert.That(data.WebhookEvents[0].NoteCode, Is.Null);
            Assert.That(data.WebhookEvents[0].ReceivedAtUtc, Is.EqualTo(FixedNow.AddMinutes(1)));
            Assert.That(data.WebhookEvents[0].ProcessedAtUtc, Is.EqualTo(FixedNow.AddMinutes(1).AddSeconds(30)));
            Assert.That(data.WebhookEvents[1].Id, Is.EqualTo(laterEvent.Id));
            Assert.That(data.WebhookEvents[1].ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(data.WebhookEvents[1].ProviderEventKey, Is.EqualTo("evt-order-later"));
            Assert.That(data.WebhookEvents[1].ProviderTransactionRef, Is.EqualTo("TX-LATER"));
            Assert.That(data.WebhookEvents[1].NoteCode, Is.EqualTo("AmountMismatch"));
            Assert.That(data.WebhookEvents[1].ReceivedAtUtc, Is.EqualTo(FixedNow.AddMinutes(2)));
            Assert.That(data.WebhookEvents.Select(webhookEvent => webhookEvent.Id), Does.Not.Contain(rejectedEvent.Id));
        });
    }

    private async Task<User> SeedUserAsync(string id, UserRole role)
    {
        var isLandlord = role == UserRole.Landlord;
        var user = User.Reconstitute(
            id: id,
            email: $"{id}@ictu.edu.vn",
            fullName: $"Test {id}",
            passwordHash: "hash",
            role: role,
            authProvider: AuthProvider.Local,
            ssoSubjectId: null,
            phoneNumber: isLandlord ? "0912345678" : null,
            studentCode: null,
            isVerified: true,
            failedLoginCount: 0,
            lockoutEndUtc: null,
            createdAtUtc: FixedNow,
            updatedAtUtc: FixedNow,
            selectedCampusId: User.DefaultSelectedCampusId,
            preferredLanguage: User.DefaultPreferredLanguage,
            version: 1,
            termsAcceptedAtUtc: FixedNow,
            termsVersion: User.CurrentTermsVersion,
            landlordVerificationStatus: isLandlord ? LandlordVerificationStatus.Approved : null,
            isLockedByAdmin: false,
            adminLockReason: null,
            adminLockedAtUtc: null,
            emailVerifiedAtUtc: FixedNow);
        await _users.AddAsync(user);
        return user;
    }

    private async Task<Room> SeedRoomAsync(string landlordId, string title, long depositVnd = 2_000_000)
    {
        var room = Room.Create(
            landlordId: landlordId,
            title: title,
            roomType: RoomType.BoardingRoom,
            monthlyRentVnd: 2_000_000,
            depositVnd: depositVnd,
            areaM2: 20,
            addressLine: "12 Z115",
            ward: "Quyết Thắng",
            district: "TP. Thái Nguyên",
            latitude: 21.5855,
            longitude: 105.8070,
            utcNow: FixedNow);
        await _rooms.AddAsync(room);
        return room;
    }

    private async Task<PaymentOrder> SeedOrderAsync(
        string payerUserId,
        string roomId,
        DateTime createdAtUtc,
        PaymentOrderStatus status = PaymentOrderStatus.Created,
        DateTime? succeededAtUtc = null,
        long amountVnd = 2_000_000)
    {
        var order = PaymentOrder.CreateRoomDeposit(
            id: Guid.NewGuid().ToString("N"),
            payerUserId: payerUserId,
            roomId: roomId,
            amountVnd: amountVnd,
            provider: PaymentProvider.SepayGateway,
            idempotencyKey: Guid.NewGuid().ToString("N"),
            requestFingerprint: PaymentLaunchTokenService.ComputeRequestFingerprint(
                PaymentPurposeType.RoomDeposit,
                roomId),
            firstAttemptId: Guid.NewGuid().ToString("N"),
            launchTokenHash: UniqueSha256Hex(),
            launchTokenExpiresAtUtc: createdAtUtc.AddMinutes(5),
            utcNow: createdAtUtc);

        switch (status)
        {
            case PaymentOrderStatus.Created:
                break;
            case PaymentOrderStatus.Pending:
                order.MarkAttemptLaunched(order.Attempts[0].Id, createdAtUtc.AddSeconds(1));
                break;
            case PaymentOrderStatus.Succeeded:
                order.ApplyVerifiedSuccess(
                    order.Attempts[0].Id,
                    $"TX-{order.Id}",
                    null,
                    succeededAtUtc ?? createdAtUtc.AddMinutes(1));
                break;
            case PaymentOrderStatus.RequiresReview:
                order.FlagRequiresReview(PaymentReviewReasonCode.RoomUnavailable, createdAtUtc.AddSeconds(1));
                break;
            default:
                throw new NotSupportedException($"Seeding status {status} is not used by these read tests.");
        }

        await _orders.AddAsync(order);
        return order;
    }

    private async Task<PaymentOrder> SeedReviewOrderWithTwoAttemptsAsync(
        string payerUserId,
        string roomId,
        long amountVnd)
    {
        var order = PaymentOrder.CreateRoomDeposit(
            id: Guid.NewGuid().ToString("N"),
            payerUserId: payerUserId,
            roomId: roomId,
            amountVnd: amountVnd,
            provider: PaymentProvider.SepayGateway,
            idempotencyKey: "idem-detail-review",
            requestFingerprint: PaymentLaunchTokenService.ComputeRequestFingerprint(
                PaymentPurposeType.RoomDeposit,
                roomId),
            firstAttemptId: Guid.NewGuid().ToString("N"),
            launchTokenHash: UniqueSha256Hex(),
            launchTokenExpiresAtUtc: FixedNow.AddMinutes(5),
            utcNow: FixedNow);
        order.CreateNextAttempt(
            Guid.NewGuid().ToString("N"),
            UniqueSha256Hex(),
            FixedNow.AddMinutes(5),
            FixedNow);
        order.FlagRequiresReview(PaymentReviewReasonCode.LatePayment, FixedNow);
        await _orders.AddAsync(order);
        return order;
    }

    private static PaymentWebhookEvent NewAcceptedEvent(
        PaymentOrder order,
        string providerEventKey,
        string? providerTransactionRef,
        PaymentWebhookProcessingStatus processingStatus,
        DateTime receivedAtUtc,
        string? noteCode = null) =>
        PaymentWebhookEvent.CreateAccepted(
            id: Guid.NewGuid().ToString("N"),
            provider: PaymentProvider.SepayGateway,
            providerEventKey: providerEventKey,
            payloadSha256: UniqueSha256Hex(),
            paymentOrderId: order.Id,
            paymentAttemptId: order.Attempts[0].Id,
            processingStatus: processingStatus,
            providerNotificationType: "ORDER_PAID",
            providerOrderInvoiceNumber: order.Attempts[0].ProviderOrderRef,
            providerTransactionRef: providerTransactionRef,
            providerOrderStatus: "CAPTURED",
            providerTransactionStatus: "APPROVED",
            reportedAmountRaw: order.AmountVnd.ToString(CultureInfo.InvariantCulture),
            reportedCurrency: "VND",
            noteCode: noteCode,
            receivedAtUtc: receivedAtUtc,
            processedAtUtc: receivedAtUtc.AddSeconds(30));

    private static string Sha256Hex(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static string UniqueSha256Hex() => Sha256Hex(Guid.NewGuid().ToString("N"));
}
