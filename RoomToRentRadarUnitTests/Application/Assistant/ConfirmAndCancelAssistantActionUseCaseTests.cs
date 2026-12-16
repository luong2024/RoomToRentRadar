using NSubstitute;
using RoomToRentRadar.Application.Assistant;
using RoomToRentRadar.Application.UseCases.Assistant;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Requests.Assistant;
using RoomToRentRadar.Ports.Contracts.Requests.Landlord;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Inbound.UseCases.Admin;
using RoomToRentRadar.Ports.Inbound.UseCases.Landlord;
using RoomToRentRadar.Ports.Inbound.UseCases.Reports;
using RoomToRentRadar.Ports.Inbound.UseCases.Rooms;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;

namespace RoomToRentRadarUnitTests.Application.Assistant;

[TestFixture]
public sealed class ConfirmAndCancelAssistantActionUseCaseTests
{
    private static readonly DateTime BaseUtc = new(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);

    private IAssistantPendingActionRepository _pendingActions = null!;
    private IMarkListingRentedUseCase _markRented = null!;
    private IRepublishListingUseCase _republishListing = null!;
    private IUnitOfWork _unitOfWork = null!;
    private IAuditLogRepository _auditLogs = null!;
    private IClock _clock = null!;
    private ConfirmAssistantActionUseCase _confirmSut = null!;
    private CancelAssistantActionUseCase _cancelSut = null!;

    [SetUp]
    public void SetUp()
    {
        _pendingActions = Substitute.For<IAssistantPendingActionRepository>();
        _markRented = Substitute.For<IMarkListingRentedUseCase>();
        _republishListing = Substitute.For<IRepublishListingUseCase>();
        _unitOfWork = Substitute.For<IUnitOfWork>();
        _auditLogs = Substitute.For<IAuditLogRepository>();
        _clock = Substitute.For<IClock>();
        _clock.UtcNow.Returns(BaseUtc.AddMinutes(1));
        _unitOfWork.ExecuteAsync(Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(ci => ci.Arg<Func<CancellationToken, Task>>()(ci.Arg<CancellationToken>()));

        var registry = new AiToolRegistry();
        var executor = new AiToolExecutor(
            registry,
            Substitute.For<ISearchRoomsUseCase>(),
            Substitute.For<IGetRoomDetailUseCase>(),
            Substitute.For<ICompareRoomsUseCase>(),
            Substitute.For<IListMyListingsUseCase>(),
            Substitute.For<IGetMyListingUseCase>(),
            Substitute.For<IMarkListingAvailableUseCase>(),
            _markRented,
            Substitute.For<IUnpublishListingUseCase>(),
            _republishListing,
            Substitute.For<IGetAdminDashboardSummaryUseCase>(),
            Substitute.For<IListPendingLandlordsUseCase>(),
            Substitute.For<IListReportsUseCase>(),
            _clock);

        var audit = new AiAuditHelper(_auditLogs, _clock);
        _confirmSut = new ConfirmAssistantActionUseCase(_pendingActions, registry, executor, _unitOfWork, audit, _clock);
        _cancelSut = new CancelAssistantActionUseCase(_pendingActions, audit, _clock);
    }

    [Test]
    public async Task Confirm_ValidLandlordOwner_ExecutesTransitionWithIfMatchAndLogsAudit()
    {
        var pending = CreatePendingAction("ll-1", "room-1", "Rented", "4");
        _pendingActions.GetByIdAsync("act-1", Arg.Any<CancellationToken>()).Returns(pending);
        _pendingActions.TryUpdateAsync(pending, 1, Arg.Any<CancellationToken>()).Returns(true);
        _markRented.ExecuteAsync(
                Arg.Is<TransitionMyListingCommand>(c => c.LandlordId == "ll-1" && c.RoomId == "room-1" && c.IfMatch == "\"4\""),
                Arg.Any<CancellationToken>())
            .Returns(CreateUpdatedListing("room-1", "Phòng A", ListingStatus.Rented));

        var result = await _confirmSut.ExecuteAsync(
            new ConfirmAssistantActionCommand("act-1", "ll-1", AssistantEffectiveRole.Landlord, true, "vi"));

        Assert.That(result.Status, Is.EqualTo(AssistantPendingActionStatus.Confirmed));
        Assert.That(result.ClientActions, Has.Count.EqualTo(1));
        await _auditLogs.Received(1).InsertAsync(
            Arg.Is<AuditLogEntry>(e => e.Action == "AI_ACTION_CONFIRMED" && e.IsSuccess),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Confirm_ExpiredAction_MarksExpiredAndThrowsAiActionExpiredException()
    {
        var pending = CreatePendingAction("ll-1", "room-1", "Rented", "4");
        _clock.UtcNow.Returns(BaseUtc.AddMinutes(6));
        _pendingActions.GetByIdAsync("act-1", Arg.Any<CancellationToken>()).Returns(pending);

        Assert.ThrowsAsync<AiActionExpiredException>(async () =>
            await _confirmSut.ExecuteAsync(
                new ConfirmAssistantActionCommand("act-1", "ll-1", AssistantEffectiveRole.Landlord, true, "en")));

        await _pendingActions.Received(1).TryUpdateAsync(
            Arg.Is<AssistantPendingAction>(a => a.Status == AssistantPendingActionStatus.Expired),
            1,
            Arg.Any<CancellationToken>());
        await _markRented.DidNotReceive().ExecuteAsync(Arg.Any<TransitionMyListingCommand>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Confirm_DifferentUser_ThrowsAiToolForbiddenException()
    {
        var pending = CreatePendingAction("ll-1", "room-1", "Rented", "4");
        _pendingActions.GetByIdAsync("act-1", Arg.Any<CancellationToken>()).Returns(pending);

        Assert.ThrowsAsync<AiToolForbiddenException>(async () =>
            await _confirmSut.ExecuteAsync(
                new ConfirmAssistantActionCommand("act-1", "ll-attacker", AssistantEffectiveRole.Landlord, true, "en")));

        await _markRented.DidNotReceive().ExecuteAsync(Arg.Any<TransitionMyListingCommand>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Confirm_MissingAction_ThrowsAiActionNotFoundException()
    {
        _pendingActions.GetByIdAsync("missing", Arg.Any<CancellationToken>()).Returns((AssistantPendingAction?)null);

        Assert.ThrowsAsync<AiActionNotFoundException>(async () =>
            await _confirmSut.ExecuteAsync(
                new ConfirmAssistantActionCommand("missing", "ll-1", AssistantEffectiveRole.Landlord, true, "en")));
    }

    [Test]
    public async Task Confirm_ConcurrentReplay_ThrowsAlreadyResolvedWithoutMutatingListing()
    {
        var pending = CreatePendingAction("ll-1", "room-1", "Rented", "4");
        _pendingActions.GetByIdAsync("act-1", Arg.Any<CancellationToken>()).Returns(pending);
        _pendingActions.TryUpdateAsync(pending, 1, Arg.Any<CancellationToken>()).Returns(false);

        Assert.ThrowsAsync<AiActionAlreadyResolvedException>(async () =>
            await _confirmSut.ExecuteAsync(
                new ConfirmAssistantActionCommand("act-1", "ll-1", AssistantEffectiveRole.Landlord, true, "en")));

        await _markRented.DidNotReceive().ExecuteAsync(Arg.Any<TransitionMyListingCommand>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Confirm_EtagMismatchOnListing_PropagatesEtagMismatchException()
    {
        var pending = CreatePendingAction("ll-1", "room-1", "Rented", "4");
        _pendingActions.GetByIdAsync("act-1", Arg.Any<CancellationToken>()).Returns(pending);
        _pendingActions.TryUpdateAsync(pending, 1, Arg.Any<CancellationToken>()).Returns(true);
        _markRented.ExecuteAsync(Arg.Any<TransitionMyListingCommand>(), Arg.Any<CancellationToken>())
            .Returns<MyListingDetailDto>(_ => throw new EtagMismatchException("Stale ETag."));

        Assert.ThrowsAsync<EtagMismatchException>(async () =>
            await _confirmSut.ExecuteAsync(
                new ConfirmAssistantActionCommand("act-1", "ll-1", AssistantEffectiveRole.Landlord, true, "en")));
    }

    [Test]
    public async Task Confirm_UnpublishedToAvailable_CallsRepublishListingUseCase()
    {
        var pending = AssistantPendingAction.Create(
            "act-repub",
            "conv-1",
            "ll-1",
            AssistantEffectiveRole.Landlord,
            AiToolNames.ChangeListingStatus,
            "{\"roomId\":\"room-1\",\"fromStatus\":\"Unpublished\",\"targetStatus\":\"Available\"}",
            "Đổi trạng thái",
            "Mở lại phòng",
            "[]",
            "room-1",
            "4",
            new DateTimeOffset(BaseUtc, TimeSpan.Zero));
        _pendingActions.GetByIdAsync("act-repub", Arg.Any<CancellationToken>()).Returns(pending);
        _pendingActions.TryUpdateAsync(pending, 1, Arg.Any<CancellationToken>()).Returns(true);
        _republishListing.ExecuteAsync(
                Arg.Is<TransitionMyListingCommand>(c => c.LandlordId == "ll-1" && c.RoomId == "room-1" && c.IfMatch == "\"4\""),
                Arg.Any<CancellationToken>())
            .Returns(CreateUpdatedListing("room-1", "Phòng A", ListingStatus.Available));

        var result = await _confirmSut.ExecuteAsync(
            new ConfirmAssistantActionCommand("act-repub", "ll-1", AssistantEffectiveRole.Landlord, true, "vi"));

        Assert.That(result.Status, Is.EqualTo(AssistantPendingActionStatus.Confirmed));
        await _republishListing.Received(1).ExecuteAsync(Arg.Any<TransitionMyListingCommand>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Cancel_MissingAction_ThrowsAiActionNotFoundException()
    {
        _pendingActions.GetByIdAsync("missing", Arg.Any<CancellationToken>()).Returns((AssistantPendingAction?)null);

        Assert.ThrowsAsync<AiActionNotFoundException>(async () =>
            await _cancelSut.ExecuteAsync(new CancelAssistantActionCommand("missing", "ll-1", AssistantEffectiveRole.Landlord, "vi")));
    }

    [Test]
    public async Task Cancel_ValidOwner_CancelsWithoutExecutingWrite()
    {
        var pending = CreatePendingAction("ll-1", "room-1", "Rented", "4");
        _pendingActions.GetByIdAsync("act-1", Arg.Any<CancellationToken>()).Returns(pending);
        _pendingActions.TryUpdateAsync(pending, 1, Arg.Any<CancellationToken>()).Returns(true);

        var result = await _cancelSut.ExecuteAsync(new CancelAssistantActionCommand("act-1", "ll-1", AssistantEffectiveRole.Landlord, "vi"));

        Assert.That(result.Status, Is.EqualTo(AssistantPendingActionStatus.Cancelled));
        await _markRented.DidNotReceive().ExecuteAsync(Arg.Any<TransitionMyListingCommand>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Confirm_RoleDowngradedAfterPropose_ThrowsAiToolForbiddenAndLogsAudit()
    {
        // BR-AI-01: Phase 2 role re-validation failure must log AI_ACTION_FORBIDDEN to AuditLogs
        var pending = CreatePendingAction("ll-1", "room-1", "Rented", "4");
        _pendingActions.GetByIdAsync("act-1", Arg.Any<CancellationToken>()).Returns(pending);

        Assert.ThrowsAsync<AiToolForbiddenException>(async () =>
            await _confirmSut.ExecuteAsync(
                new ConfirmAssistantActionCommand("act-1", "ll-1", AssistantEffectiveRole.Student, false, "en")));

        await _markRented.DidNotReceive().ExecuteAsync(Arg.Any<TransitionMyListingCommand>(), Arg.Any<CancellationToken>());
        await _auditLogs.Received(1).InsertAsync(
            Arg.Is<AuditLogEntry>(e => e.Action == "AI_ACTION_FORBIDDEN" && !e.IsSuccess && e.EntityId == "act-1"),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Cancel_DifferentUser_ThrowsAiToolForbiddenAndLogsAudit()
    {
        // UC-51 E1 / BR-AI-01: cross-user cancel must fail with 403 and log AI_ACTION_FORBIDDEN
        var pending = CreatePendingAction("ll-1", "room-1", "Rented", "4");
        _pendingActions.GetByIdAsync("act-1", Arg.Any<CancellationToken>()).Returns(pending);

        Assert.ThrowsAsync<AiToolForbiddenException>(async () =>
            await _cancelSut.ExecuteAsync(new CancelAssistantActionCommand("act-1", "stu-attacker", AssistantEffectiveRole.Student, "en")));

        await _pendingActions.DidNotReceive().TryUpdateAsync(
            Arg.Any<AssistantPendingAction>(),
            Arg.Any<int>(),
            Arg.Any<CancellationToken>());
        await _auditLogs.Received(1).InsertAsync(
            Arg.Is<AuditLogEntry>(e =>
                e.Action == "AI_ACTION_FORBIDDEN" &&
                !e.IsSuccess &&
                e.EntityId == "act-1" &&
                e.UserId == "stu-attacker" &&
                e.Role == nameof(AssistantEffectiveRole.Student)),
            Arg.Any<CancellationToken>());
    }

    private static AssistantPendingAction CreatePendingAction(string userId, string roomId, string targetStatus, string etag) =>
        AssistantPendingAction.Create(
            "act-1",
            "conv-1",
            userId,
            AssistantEffectiveRole.Landlord,
            AiToolNames.ChangeListingStatus,
            $"{{\"roomId\":\"{roomId}\",\"targetStatus\":\"{targetStatus}\"}}",
            "Đổi trạng thái",
            "Đổi phòng sang Rented",
            "[]",
            roomId,
            etag,
            new DateTimeOffset(BaseUtc, TimeSpan.Zero));

    private static MyListingDetailDto CreateUpdatedListing(string id, string title, ListingStatus status) =>
        new(
            id,
            status,
            null,
            false,
            true,
            false,
            5,
            new UpsertListingRequest(
                title, "Desc", RoomType.BoardingRoom, 1800000, 1800000, 20, 2, Furnishing.Basic, null,
                new AddressDto("123", "Quyet Thang", "Thai Nguyen"),
                new GeoPointDto(21.58, 105.80),
                null,
                [],
                [],
                [],
                null),
            [],
            null,
            BaseUtc,
            BaseUtc,
            BaseUtc);
}
