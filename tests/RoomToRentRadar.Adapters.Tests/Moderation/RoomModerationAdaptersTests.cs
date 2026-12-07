using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RoomToRentRadar.Adapters.Inbound.WebApi.Authorization;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Adapters.Inbound.WebApi.Controllers;
using RoomToRentRadar.Adapters.Inbound.WebApi.Middleware;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Mappings;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Adapters.Outbound.Persistence.InMemory;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;
using DetailRoomStatus = RoomToRentRadar.Domain.Entities.RoomStatus;
using ListingRoomStatus = RoomToRentRadar.Domain.Enums.RoomStatus;

namespace RoomToRentRadar.Adapters.Tests.Moderation;

[TestFixture]
public class RoomModerationAdaptersTests
{
    private static readonly Guid ModeratorId = Guid.Parse("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee");
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 6, 15, 0, 0, TimeSpan.Zero);

    [Test]
    public void AdminRoomModerationController_RequiresAdminOnlyPolicy()
    {
        var attribute = typeof(AdminRoomModerationController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>()
            .Single();

        Assert.That(attribute.Policy, Is.EqualTo(AuthorizationPolicies.AdminOnly));
    }

    [Test]
    public async Task AdminRoomModerationController_ApproveAndReject_MissingClaimReturns401WithoutCallingUseCase()
    {
        var getPending = new Mock<IGetPendingRoomListingsUseCase>(MockBehavior.Strict);
        var approve = new Mock<IApproveRoomListingUseCase>(MockBehavior.Strict);
        var reject = new Mock<IRejectRoomListingUseCase>(MockBehavior.Strict);

        var controller = CreateController(getPending.Object, approve.Object, reject.Object, moderatorId: null);

        var approveResult = await controller.ApproveRoomAsync("room-1", CancellationToken.None);
        var rejectResult = await controller.RejectRoomAsync("room-1", new RejectRoomModerationRequest("Lý do hợp lệ"), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(approveResult, Is.TypeOf<UnauthorizedObjectResult>());
            Assert.That(rejectResult, Is.TypeOf<UnauthorizedObjectResult>());
        });

        approve.VerifyNoOtherCalls();
        reject.VerifyNoOtherCalls();
    }

    [Test]
    public async Task AdminRoomModerationController_GetPendingApproveAndReject_ForwardCommandsAndReturn200Ok()
    {
        var expectedPage = new PagedResult<PendingRoomModerationDto>([], 1, 20, 0);
        var approvedDto = new RoomModerationDecisionDto(
            "room-1", "campus-ictu", "Phòng 1", "Available", ModerationStatus.Approved, true, ModeratorId, FixedNow, null);
        var rejectedDto = new RoomModerationDecisionDto(
            "room-2", "campus-ictu", "Phòng 2", "Pending", ModerationStatus.Rejected, false, ModeratorId, FixedNow, "Sai thông tin giá");

        var getPending = new Mock<IGetPendingRoomListingsUseCase>();
        getPending
            .Setup(u => u.ExecuteAsync(
                It.Is<GetPendingRoomModerationQuery>(q => q.CampusId == "campus-ictu" && q.Page == 2 && q.PageSize == 15 && q.SortOrder == "desc"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedPage);

        var approve = new Mock<IApproveRoomListingUseCase>();
        approve
            .Setup(u => u.ExecuteAsync(
                It.Is<ApproveRoomModerationCommand>(c => c.RoomId == "room-1" && c.ModeratorId == ModeratorId),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(approvedDto);

        var reject = new Mock<IRejectRoomListingUseCase>();
        reject
            .Setup(u => u.ExecuteAsync(
                It.Is<RejectRoomModerationCommand>(c => c.RoomId == "room-2" && c.ModeratorId == ModeratorId && c.Reason == "Sai thông tin giá"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(rejectedDto);

        var controller = CreateController(getPending.Object, approve.Object, reject.Object, ModeratorId);

        var pendingResult = await controller.GetPendingRoomsAsync(
            new GetPendingRoomsRequest { CampusId = "campus-ictu", Page = 2, PageSize = 15, SortOrder = "desc" },
            CancellationToken.None);
        var approveResult = await controller.ApproveRoomAsync("room-1", CancellationToken.None);
        var rejectResult = await controller.RejectRoomAsync("room-2", new RejectRoomModerationRequest("Sai thông tin giá"), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That((pendingResult as OkObjectResult)?.Value, Is.SameAs(expectedPage));
            Assert.That((approveResult as OkObjectResult)?.Value, Is.EqualTo(approvedDto));
            Assert.That((rejectResult as OkObjectResult)?.Value, Is.EqualTo(rejectedDto));
            Assert.ThrowsAsync<RequestValidationException>(() =>
                controller.RejectRoomAsync("room-2", null, CancellationToken.None));
        });
    }

    [Test]
    public async Task GlobalExceptionHandler_MapsInvalidTransitionTo409AndModerationDomainErrorTo400()
    {
        var handler = new GlobalExceptionHandler(NullLogger<GlobalExceptionHandler>.Instance);

        var conflictContext = new DefaultHttpContext();
        conflictContext.Response.Body = new MemoryStream();
        await handler.TryHandleAsync(
            conflictContext,
            new InvalidRoomModerationTransitionException("Already moderated."),
            CancellationToken.None);

        var badRequestContext = new DefaultHttpContext();
        badRequestContext.Response.Body = new MemoryStream();
        await handler.TryHandleAsync(
            badRequestContext,
            new RoomModerationDomainException("Reason is required."),
            CancellationToken.None);

        conflictContext.Response.Body.Position = 0;
        var conflictProblem = await JsonSerializer.DeserializeAsync<ProblemDetails>(
            conflictContext.Response.Body,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        badRequestContext.Response.Body.Position = 0;
        var badRequestProblem = await JsonSerializer.DeserializeAsync<ProblemDetails>(
            badRequestContext.Response.Body,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        Assert.Multiple(() =>
        {
            Assert.That(conflictContext.Response.StatusCode, Is.EqualTo(StatusCodes.Status409Conflict));
            Assert.That(conflictProblem!.Status, Is.EqualTo(StatusCodes.Status409Conflict));
            Assert.That(badRequestContext.Response.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));
            Assert.That(badRequestProblem!.Status, Is.EqualTo(StatusCodes.Status400BadRequest));
        });
    }

    [Test]
    public void RoomDocument_And_CosmosMappingExtensions_RoundTripModerationAuditAndLegacyDocuments()
    {
        var rejectedRoom = new Room
        {
            Id = "room-rejected-doc",
            CampusId = "campus-ictu",
            Title = "Phòng trọ",
            Status = DetailRoomStatus.Pending,
            IsVerified = false
        };
        rejectedRoom.Reject(ModeratorId, "Địa chỉ không rõ ràng", FixedNow);

        var roundTrippedRoom = RoomDocument.FromDomain(rejectedRoom).ToDomain();
        var legacyPendingRoom = new RoomDocument { Id = "legacy-pending", Status = (int)DetailRoomStatus.Pending, IsVerified = false }.ToDomain();
        var legacyApprovedRoom = new RoomDocument { Id = "legacy-approved", Status = (int)DetailRoomStatus.Available, IsVerified = true }.ToDomain();

        var listing = new RoomListing(
            "listing-1",
            "Phòng A",
            "Mô tả",
            new Money(2_000_000m, "VND"),
            24,
            "Z115",
            new GeoLocation(21.585, 105.807),
            ListingRoomStatus.Available,
            VerificationStatus.Verified,
            "campus-ictu",
            landlordId: Guid.NewGuid(),
            moderatedBy: ModeratorId,
            moderatedAt: FixedNow,
            roomType: "MiniApartment",
            amenities: ["Wifi", "AirConditioner", "Balcony"]);
        var roundTrippedListing = listing.ToDocument().ToDomain();

        Assert.Multiple(() =>
        {
            Assert.That(roundTrippedRoom.ModerationStatus, Is.EqualTo(ModerationStatus.Rejected));
            Assert.That(roundTrippedRoom.ModeratedBy, Is.EqualTo(ModeratorId));
            Assert.That(roundTrippedRoom.ModeratedAt, Is.EqualTo(FixedNow));
            Assert.That(roundTrippedRoom.RejectionReason, Is.EqualTo("Địa chỉ không rõ ràng"));

            Assert.That(legacyPendingRoom.ModerationStatus, Is.EqualTo(ModerationStatus.Pending));
            Assert.That(legacyPendingRoom.IsPendingModeration, Is.True);
            Assert.That(legacyApprovedRoom.ModerationStatus, Is.EqualTo(ModerationStatus.Approved));

            Assert.That(roundTrippedListing.ModeratedBy, Is.EqualTo(ModeratorId));
            Assert.That(roundTrippedListing.ModeratedAt, Is.EqualTo(FixedNow));
            Assert.That(roundTrippedListing.LandlordId, Is.EqualTo(listing.LandlordId));
            Assert.That(roundTrippedListing.RoomType, Is.EqualTo("MiniApartment"));
            Assert.That(roundTrippedListing.Amenities, Is.EqualTo(new[] { "Wifi", "AirConditioner", "Balcony" }));
        });
    }

    [Test]
    public async Task InMemoryRoomModerationRepository_GetPendingAndSave_SupportsCampusFilterSortingAndPagination()
    {
        var r1 = new Room
        {
            Id = "r-1",
            CampusId = "campus-ictu",
            Status = DetailRoomStatus.Pending,
            IsVerified = false,
            CreatedAt = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc)
        };
        var r2 = new Room
        {
            Id = "r-2",
            CampusId = "campus-ictu",
            Status = DetailRoomStatus.Pending,
            IsVerified = false,
            CreatedAt = new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc)
        };
        var rOtherCampus = new Room
        {
            Id = "r-other",
            CampusId = "campus-tnut",
            Status = DetailRoomStatus.Pending,
            IsVerified = false,
            CreatedAt = new DateTime(2026, 12, 3, 10, 0, 0, DateTimeKind.Utc)
        };
        var rApproved = new Room
        {
            Id = "r-approved",
            CampusId = "campus-ictu",
            Status = DetailRoomStatus.Available,
            IsVerified = true,
            ModerationStatus = ModerationStatus.Approved
        };

        var roomRepo = new InMemoryRoomRepository([r1, r2, rOtherCampus, rApproved]);
        var moderationRepo = new InMemoryRoomModerationRepository(roomRepo);

        var (ascPage, ascTotal) = await moderationRepo.GetPendingAsync("campus-ictu", page: 1, pageSize: 1, descending: false);
        var (descPage, descTotal) = await moderationRepo.GetPendingAsync("campus-ictu", page: 1, pageSize: 2, descending: true);

        r1.Approve(ModeratorId, FixedNow);
        await moderationRepo.SaveModerationAsync(r1);
        var (_, remainingTotal) = await moderationRepo.GetPendingAsync("campus-ictu", page: 1, pageSize: 10, descending: false);

        Assert.Multiple(() =>
        {
            Assert.That(ascTotal, Is.EqualTo(2));
            Assert.That(ascPage.Select(x => x.Id), Is.EqualTo(new[] { "r-1" }));
            Assert.That(descTotal, Is.EqualTo(2));
            Assert.That(descPage.Select(x => x.Id), Is.EqualTo(new[] { "r-2", "r-1" }));
            Assert.That(remainingTotal, Is.EqualTo(1));
        });
    }

    [TestCase(false, "ORDER BY c.createdAt ASC, c.id ASC")]
    [TestCase(true, "ORDER BY c.createdAt DESC, c.id DESC")]
    public async Task CosmosRoomModerationRepository_GetPendingAsync_BuildsBackwardCompatibleQueryAndSortDirection(
        bool descending,
        string expectedOrderBy)
    {
        var container = new Mock<Container>();
        QueryDefinition? capturedCountQuery = null;
        QueryDefinition? capturedItemsQuery = null;

        container
            .Setup(c => c.GetItemQueryIterator<int>(It.IsAny<QueryDefinition>(), null, It.IsAny<QueryRequestOptions>()))
            .Callback<QueryDefinition, string, QueryRequestOptions>((q, _, _) => capturedCountQuery = q)
            .Returns(CreateFeed([1]));

        var pendingDoc = new RoomDocument
        {
            Id = "cosmos-pending-1",
            CampusId = "campus-ictu",
            Title = "Phòng chờ duyệt",
            Status = (int)DetailRoomStatus.Pending,
            IsVerified = false
        };

        container
            .Setup(c => c.GetItemQueryIterator<RoomDocument>(It.IsAny<QueryDefinition>(), null, It.IsAny<QueryRequestOptions>()))
            .Callback<QueryDefinition, string, QueryRequestOptions>((q, _, _) => capturedItemsQuery = q)
            .Returns(CreateFeed([pendingDoc]));

        var repo = new CosmosRoomModerationRepository(container.Object);
        var (items, totalCount) = await repo.GetPendingAsync("campus-ictu", page: 1, pageSize: 20, descending: descending);

        Assert.Multiple(() =>
        {
            Assert.That(totalCount, Is.EqualTo(1));
            Assert.That(items, Has.Count.EqualTo(1));
            Assert.That(items[0].Id, Is.EqualTo("cosmos-pending-1"));
            Assert.That(capturedCountQuery!.QueryText, Does.Contain("c.isVerified = false"));
            Assert.That(capturedCountQuery.QueryText, Does.Contain("c.campusId = @campusId"));
            Assert.That(capturedItemsQuery!.QueryText, Does.Contain(expectedOrderBy));
        });
    }

    [Test]
    public async Task CosmosRoomModerationRepository_SaveModerationAsync_PreservesProjectionVersionStampsSyncIdAndMapsPreconditionFailedTo409()
    {
        var container = new Mock<Container>();
        var existing = new RoomDocument
        {
            Id = "room-cosmos-1",
            CampusId = "campus-ictu",
            Status = (int)DetailRoomStatus.Pending,
            IsVerified = false,
            ProjectionVersion = 7,
            Latitude = 21.585,
            Longitude = 105.807,
            ETag = "etag-v7"
        };

        var readResponse = new Mock<ItemResponse<RoomDocument>>();
        readResponse.SetupGet(r => r.Resource).Returns(existing);
        readResponse.SetupGet(r => r.ETag).Returns("etag-v7");

        container
            .Setup(c => c.ReadItemAsync<RoomDocument>(
                "room-cosmos-1", It.IsAny<PartitionKey>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(readResponse.Object);

        RoomDocument? savedDoc = null;
        ItemRequestOptions? savedOptions = null;
        var replaceResponse = new Mock<ItemResponse<RoomDocument>>();
        replaceResponse.SetupGet(r => r.ETag).Returns("etag-v8");

        container
            .Setup(c => c.ReplaceItemAsync(
                It.IsAny<RoomDocument>(),
                "room-cosmos-1",
                It.IsAny<PartitionKey?>(),
                It.IsAny<ItemRequestOptions>(),
                It.IsAny<CancellationToken>()))
            .Callback<RoomDocument, string, PartitionKey?, ItemRequestOptions, CancellationToken>((doc, _, _, opt, _) =>
            {
                savedDoc = doc;
                savedOptions = opt;
            })
            .ReturnsAsync(replaceResponse.Object);

        var repo = new CosmosRoomModerationRepository(container.Object);
        var room = (await repo.GetByIdForModerationAsync("room-cosmos-1"))!;
        room.Approve(ModeratorId, FixedNow);

        await repo.SaveModerationAsync(room);

        Assert.Multiple(() =>
        {
            Assert.That(savedDoc, Is.Not.Null);
            Assert.That(savedDoc!.ProjectionVersion, Is.EqualTo(7), "ProjectionVersion must remain owned by the outbox sequence.");
            Assert.That(savedDoc.ModerationStatus, Is.EqualTo((int)ModerationStatus.Approved));
            Assert.That(savedDoc.IsVerified, Is.True);
            Assert.That(savedDoc.PendingPublicationSyncId, Is.Not.Null);
            Assert.That(savedDoc.PendingVisibilitySyncId, Is.Null);
            Assert.That(room.PendingSyncId, Is.EqualTo(savedDoc.PendingPublicationSyncId));
            Assert.That(savedOptions!.IfMatchEtag, Is.EqualTo("etag-v7"));
            Assert.That(room.ConcurrencyToken, Is.EqualTo("etag-v8"));
        });

        container
            .Setup(c => c.ReplaceItemAsync(
                It.IsAny<RoomDocument>(),
                "room-cosmos-1",
                It.IsAny<PartitionKey?>(),
                It.IsAny<ItemRequestOptions>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CosmosException("Precondition failed", HttpStatusCode.PreconditionFailed, 0, "act", 0));

        Assert.ThrowsAsync<ConcurrencyConflictException>(() => repo.SaveModerationAsync(room));
    }

    [Test]
    public async Task CosmosRoomListingRepository_PublishApprovedRoomAsync_AbortsWhenLandlordUpdatedRoomToPendingBeforePublish()
    {
        var listings = new Mock<Container>(MockBehavior.Strict);
        var rooms = new Mock<Container>();
        var outbox = new Mock<Container>(MockBehavior.Strict);

        var approveSyncId = Guid.NewGuid();
        var updatedByLandlord = new RoomDocument
        {
            Id = "room-race-1",
            CampusId = "campus-ictu",
            Title = "Updated by landlord",
            Price = 2_000_000m,
            Area = 25,
            Address = "Z115",
            Latitude = 21.585,
            Longitude = 105.807,
            Status = (int)DetailRoomStatus.Pending,
            IsVerified = false,
            ModerationStatus = (int)ModerationStatus.Pending,
            PendingPublicationSyncId = null,
            PendingVisibilitySyncId = Guid.NewGuid()
        };

        var readResp = new Mock<ItemResponse<RoomDocument>>();
        readResp.SetupGet(r => r.Resource).Returns(updatedByLandlord);
        rooms.Setup(c => c.ReadItemAsync<RoomDocument>(
                "room-race-1", new PartitionKey("room-race-1"), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(readResp.Object);

        var staleApprovedSnapshot = new Room
        {
            Id = "room-race-1",
            CampusId = "campus-ictu",
            Title = "Old title",
            Price = 1_800_000m,
            Area = 20,
            Address = "Z115",
            Latitude = 21.585,
            Longitude = 105.807,
            Status = DetailRoomStatus.Available,
            IsVerified = true,
            ModerationStatus = ModerationStatus.Approved
        };

        var repo = new CosmosRoomListingRepository(listings.Object, rooms.Object, outbox.Object);
        var campuses = await repo.PublishApprovedRoomAsync(staleApprovedSnapshot, approveSyncId);

        Assert.That(campuses, Is.Empty);
        listings.VerifyNoOtherCalls();
        outbox.VerifyNoOtherCalls();
    }

    [Test]
    public async Task CosmosRoomListingRepository_PublishApprovedRoomAsync_CompensatesByHidingWhenLandlordUpdatesDuringPublish()
    {
        var listings = new Mock<Container>();
        var rooms = new Mock<Container>();
        var outbox = new Mock<Container>();

        var approveSyncId = Guid.NewGuid();
        var approvedDoc = new RoomDocument
        {
            Id = "room-race-2",
            CampusId = "campus-ictu",
            Title = "Phòng trọ mới",
            Price = 2_000_000m,
            Area = 24,
            Address = "Z115",
            RoomType = "MiniApartment",
            Amenities = ["Wifi", "AirConditioner"],
            Latitude = 21.585,
            Longitude = 105.807,
            Status = (int)DetailRoomStatus.Available,
            IsVerified = true,
            ModerationStatus = (int)ModerationStatus.Approved,
            PendingPublicationSyncId = approveSyncId
        };

        var readRoomResp = new Mock<ItemResponse<RoomDocument>>();
        readRoomResp.SetupGet(r => r.Resource).Returns(approvedDoc);
        rooms.Setup(c => c.ReadItemAsync<RoomDocument>(
                "room-race-2", new PartitionKey("room-race-2"), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(readRoomResp.Object);

        // Outbox intent creation (sequence = 1)
        outbox.Setup(c => c.ReadItemAsync<RoomProjectionSyncDocument>(
                "room-race-2", new PartitionKey("room-race-2"), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CosmosException("Not found", HttpStatusCode.NotFound, 0, "act", 0));
        var createdIntentResp = new Mock<ItemResponse<RoomProjectionSyncDocument>>();
        createdIntentResp.SetupGet(r => r.ETag).Returns("etag-intent-1");
        outbox.Setup(c => c.CreateItemAsync(
                It.IsAny<RoomProjectionSyncDocument>(), new PartitionKey("room-race-2"), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(createdIntentResp.Object);
        outbox.Setup(c => c.ReplaceItemAsync(
                It.IsAny<RoomProjectionSyncDocument>(), "room-race-2", new PartitionKey("room-race-2"), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Mock<ItemResponse<RoomProjectionSyncDocument>>().Object);

        // Listings write succeeds initially (preserving RoomType & Amenities)
        RoomListingDocument? writtenListing = null;
        listings.Setup(c => c.ReadItemAsync<RoomListingDocument>(
                "room-race-2", new PartitionKey("campus-ictu"), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CosmosException("Not found", HttpStatusCode.NotFound, 0, "act", 0));
        listings.Setup(c => c.CreateItemAsync(
                It.IsAny<RoomListingDocument>(), new PartitionKey("campus-ictu"), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Callback<RoomListingDocument, PartitionKey?, ItemRequestOptions, CancellationToken>((doc, _, _, _) => writtenListing = doc)
            .ReturnsAsync(new Mock<ItemResponse<RoomListingDocument>>().Object);

        // Conditional patch on Rooms fails with PreconditionFailed (landlord edited mid-publish!)
        rooms.Setup(c => c.PatchItemAsync<RoomDocument>(
                "room-race-2", new PartitionKey("room-race-2"),
                It.IsAny<IReadOnlyList<PatchOperation>>(),
                It.Is<PatchItemRequestOptions>(o => o.FilterPredicate!.Contains(approveSyncId.ToString("D"))),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CosmosException("Superseded", HttpStatusCode.PreconditionFailed, 0, "act", 0));

        // Compensation: HideAsync queries campuses and patches listing back to Hidden + Unverified
        listings.Setup(c => c.GetItemQueryIterator<string>(It.IsAny<QueryDefinition>(), null, null))
            .Returns(CreateFeed(["campus-ictu"]));
        listings.Setup(c => c.PatchItemAsync<RoomListingDocument>(
                "room-race-2", new PartitionKey("campus-ictu"),
                It.Is<IReadOnlyList<PatchOperation>>(ops => ops.Any(op => op.Path == "/status") && ops.Any(op => op.Path == "/verificationStatus")),
                It.IsAny<PatchItemRequestOptions>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Mock<ItemResponse<RoomListingDocument>>().Object);

        var repo = new CosmosRoomListingRepository(listings.Object, rooms.Object, outbox.Object);
        var campuses = await repo.PublishApprovedRoomAsync(approvedDoc.ToDomain(), approveSyncId);

        Assert.Multiple(() =>
        {
            Assert.That(campuses, Is.EquivalentTo(new[] { "campus-ictu" }));
            Assert.That(writtenListing, Is.Not.Null);
            Assert.That(writtenListing!.RoomType, Is.EqualTo("MiniApartment"));
            Assert.That(writtenListing.Amenities, Is.EqualTo(new[] { "Wifi", "AirConditioner" }));
        });

        listings.Verify(c => c.PatchItemAsync<RoomListingDocument>(
            "room-race-2", new PartitionKey("campus-ictu"),
            It.IsAny<IReadOnlyList<PatchOperation>>(),
            It.Is<PatchItemRequestOptions>(o => o.FilterPredicate!.Contains("c.projectionVersion <= 1")),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task CosmosRoomListingRepository_ReconcilePendingPublicationsAsync_ReplaysAfterTransientCacheFailure()
    {
        var listings = new Mock<Container>();
        var rooms = new Mock<Container>();
        var outbox = new Mock<Container>();

        var syncId = Guid.NewGuid();
        var pendingPubDoc = new RoomDocument
        {
            Id = "room-reconcile-pub",
            CampusId = "campus-ictu",
            Title = "Phòng duyệt cần đồng bộ",
            Price = 1_900_000m,
            Area = 22,
            Address = "Z115",
            RoomType = "BoardingRoom",
            Amenities = ["Wifi", "Parking"],
            Latitude = 21.585,
            Longitude = 105.807,
            Status = (int)DetailRoomStatus.Available,
            IsVerified = true,
            ModerationStatus = (int)ModerationStatus.Approved,
            PendingPublicationSyncId = syncId
        };

        rooms.Setup(c => c.GetItemQueryIterator<RoomDocument>(
                It.Is<QueryDefinition>(q => q.QueryText.Contains("IS_STRING(c.pendingPublicationSyncId)")),
                null, It.IsAny<QueryRequestOptions>()))
            .Returns(() => CreateFeed([pendingPubDoc]));

        var readRoomResp = new Mock<ItemResponse<RoomDocument>>();
        readRoomResp.SetupGet(r => r.Resource).Returns(pendingPubDoc);
        rooms.Setup(c => c.ReadItemAsync<RoomDocument>(
                pendingPubDoc.Id, new PartitionKey(pendingPubDoc.Id), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(readRoomResp.Object);

        long sequence = 0;
        outbox.Setup(c => c.ReadItemAsync<RoomProjectionSyncDocument>(
                pendingPubDoc.Id, new PartitionKey(pendingPubDoc.Id), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CosmosException("Not found", HttpStatusCode.NotFound, 0, "act", 0));
        outbox.Setup(c => c.CreateItemAsync(
                It.IsAny<RoomProjectionSyncDocument>(), new PartitionKey(pendingPubDoc.Id), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Callback<RoomProjectionSyncDocument, PartitionKey?, ItemRequestOptions, CancellationToken>((intent, _, _, _) => sequence = intent.Sequence)
            .ReturnsAsync(new Mock<ItemResponse<RoomProjectionSyncDocument>>().Object);
        outbox.Setup(c => c.ReplaceItemAsync(
                It.IsAny<RoomProjectionSyncDocument>(), pendingPubDoc.Id, new PartitionKey(pendingPubDoc.Id), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Mock<ItemResponse<RoomProjectionSyncDocument>>().Object);

        listings.Setup(c => c.ReadItemAsync<RoomListingDocument>(
                pendingPubDoc.Id, new PartitionKey("campus-ictu"), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CosmosException("Not found", HttpStatusCode.NotFound, 0, "act", 0));
        listings.Setup(c => c.CreateItemAsync(
                It.IsAny<RoomListingDocument>(), new PartitionKey("campus-ictu"), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Mock<ItemResponse<RoomListingDocument>>().Object);

        rooms.Setup(c => c.PatchItemAsync<RoomDocument>(
                pendingPubDoc.Id, new PartitionKey(pendingPubDoc.Id),
                It.Is<IReadOnlyList<PatchOperation>>(ops => ops.Single().Path == "/projectionVersion"),
                It.IsAny<PatchItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Mock<ItemResponse<RoomDocument>>().Object);

        rooms.Setup(c => c.PatchItemAsync<RoomDocument>(
                pendingPubDoc.Id, new PartitionKey(pendingPubDoc.Id),
                It.Is<IReadOnlyList<PatchOperation>>(ops => ops.Single().Path == "/pendingPublicationSyncId"),
                It.Is<PatchItemRequestOptions>(o => o.FilterPredicate!.Contains(syncId.ToString("D"))),
                It.IsAny<CancellationToken>()))
            .Callback(() => pendingPubDoc.PendingPublicationSyncId = null)
            .ReturnsAsync(new Mock<ItemResponse<RoomDocument>>().Object);

        var cacheFailing = true;
        var invalidated = new List<string>();
        var cacheInvalidator = new Mock<RoomToRentRadar.Application.Ports.Outbound.IRoomListingCacheInvalidator>();
        cacheInvalidator.Setup(c => c.InvalidateCampusAsync("campus-ictu", It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                if (cacheFailing)
                {
                    return Task.FromException(new IOException("Transient cache outage"));
                }
                invalidated.Add("campus-ictu");
                return Task.CompletedTask;
            });

        var repo = new CosmosRoomListingRepository(listings.Object, rooms.Object, outbox.Object);

        // Pass 1: cache fails -> PendingPublicationSyncId MUST remain set for retry
        await repo.ReconcilePendingPublicationsAsync(cacheInvalidator.Object);
        Assert.That(pendingPubDoc.PendingPublicationSyncId, Is.EqualTo(syncId));
        Assert.That(invalidated, Is.Empty);

        // Pass 2: cache recovers -> reconciliation completes and clears PendingPublicationSyncId
        cacheFailing = false;
        await repo.ReconcilePendingPublicationsAsync(cacheInvalidator.Object);
        Assert.Multiple(() =>
        {
            Assert.That(pendingPubDoc.PendingPublicationSyncId, Is.Null);
            Assert.That(invalidated, Is.EqualTo(new[] { "campus-ictu" }));
            Assert.That(sequence, Is.GreaterThan(0));
        });
    }

    [Test]
    public async Task CosmosRoomListingRepository_RejectResubmitApproveReconcile_MaintainsMonotonicOutboxSequenceAndFinalApprovedProjection()
    {
        // End-to-end Cosmos state simulation: Reject -> Landlord Resubmit -> Approve -> Reconciliation
        var roomStore = new Dictionary<string, RoomDocument>(StringComparer.Ordinal);
        var listingStore = new Dictionary<(string Id, string CampusId), RoomListingDocument>();
        var outboxStore = new Dictionary<string, RoomProjectionSyncDocument>(StringComparer.Ordinal);
        var etagCounter = 0;

        string NextEtag() => $"etag-{++etagCounter}";

        var roomsContainer = new Mock<Container>();
        roomsContainer.Setup(c => c.ReadItemAsync<RoomDocument>(
                It.IsAny<string>(), It.IsAny<PartitionKey>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Returns((string id, PartitionKey _, ItemRequestOptions _, CancellationToken _) =>
            {
                if (!roomStore.TryGetValue(id, out var doc))
                {
                    return Task.FromException<ItemResponse<RoomDocument>>(new CosmosException("Not found", HttpStatusCode.NotFound, 0, "a", 0));
                }

                var resp = new Mock<ItemResponse<RoomDocument>>();
                resp.SetupGet(r => r.Resource).Returns(doc);
                resp.SetupGet(r => r.ETag).Returns(doc.ETag ?? string.Empty);
                return Task.FromResult(resp.Object);
            });
        roomsContainer.Setup(c => c.ReplaceItemAsync(
                It.IsAny<RoomDocument>(), It.IsAny<string>(), It.IsAny<PartitionKey?>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Returns((RoomDocument doc, string id, PartitionKey? _, ItemRequestOptions? opt, CancellationToken _) =>
            {
                if (roomStore.TryGetValue(id, out var current) && opt?.IfMatchEtag is not null && current.ETag != opt.IfMatchEtag)
                {
                    return Task.FromException<ItemResponse<RoomDocument>>(new CosmosException("ETag mismatch", HttpStatusCode.PreconditionFailed, 0, "a", 0));
                }

                doc.ETag = NextEtag();
                roomStore[id] = doc;
                var resp = new Mock<ItemResponse<RoomDocument>>();
                resp.SetupGet(r => r.Resource).Returns(doc);
                resp.SetupGet(r => r.ETag).Returns(doc.ETag ?? string.Empty);
                return Task.FromResult(resp.Object);
            });
        roomsContainer.Setup(c => c.PatchItemAsync<RoomDocument>(
                It.IsAny<string>(), It.IsAny<PartitionKey>(), It.IsAny<IReadOnlyList<PatchOperation>>(), It.IsAny<PatchItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Returns((string id, PartitionKey _, IReadOnlyList<PatchOperation> ops, PatchItemRequestOptions? _, CancellationToken _) =>
            {
                var doc = roomStore[id];
                foreach (var op in ops)
                {
                    if (op.Path == "/projectionVersion")
                    {
                        var valProp = op.GetType().GetProperty("Value");
                        doc.ProjectionVersion = Convert.ToInt64(valProp!.GetValue(op));
                    }
                    else if (op.Path == "/pendingPublicationSyncId")
                    {
                        doc.PendingPublicationSyncId = null;
                    }
                    else if (op.Path == "/pendingVisibilitySyncId")
                    {
                        doc.PendingVisibilitySyncId = null;
                    }
                }
                doc.ETag = NextEtag();
                return Task.FromResult(new Mock<ItemResponse<RoomDocument>>().Object);
            });
        roomsContainer.Setup(c => c.GetItemQueryIterator<RoomDocument>(
                It.Is<QueryDefinition>(q => q.QueryText.Contains("IS_STRING(c.pendingPublicationSyncId)")),
                null, It.IsAny<QueryRequestOptions>()))
            .Returns(() => CreateFeed(roomStore.Values.Where(d => d.PendingPublicationSyncId.HasValue && d.IsVerified && d.Status == (int)DetailRoomStatus.Available).ToArray()));

        var listingsContainer = new Mock<Container>();
        listingsContainer.Setup(c => c.ReadItemAsync<RoomListingDocument>(
                It.IsAny<string>(), It.IsAny<PartitionKey>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Returns((string id, PartitionKey pk, ItemRequestOptions _, CancellationToken _) =>
            {
                var campus = pk.ToString().Trim('[', ']', '"');
                if (!listingStore.TryGetValue((id, campus), out var doc))
                {
                    return Task.FromException<ItemResponse<RoomListingDocument>>(new CosmosException("Not found", HttpStatusCode.NotFound, 0, "a", 0));
                }

                var resp = new Mock<ItemResponse<RoomListingDocument>>();
                resp.SetupGet(r => r.Resource).Returns(doc);
                resp.SetupGet(r => r.ETag).Returns(doc.ETag ?? string.Empty);
                return Task.FromResult(resp.Object);
            });
        listingsContainer.Setup(c => c.CreateItemAsync(
                It.IsAny<RoomListingDocument>(), It.IsAny<PartitionKey?>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Returns((RoomListingDocument doc, PartitionKey? _, ItemRequestOptions _, CancellationToken _) =>
            {
                doc.ETag = NextEtag();
                listingStore[(doc.Id, doc.CampusId)] = doc;
                return Task.FromResult(new Mock<ItemResponse<RoomListingDocument>>().Object);
            });
        listingsContainer.Setup(c => c.ReplaceItemAsync(
                It.IsAny<RoomListingDocument>(), It.IsAny<string>(), It.IsAny<PartitionKey?>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Returns((RoomListingDocument doc, string _, PartitionKey? _, ItemRequestOptions _, CancellationToken _) =>
            {
                doc.ETag = NextEtag();
                listingStore[(doc.Id, doc.CampusId)] = doc;
                return Task.FromResult(new Mock<ItemResponse<RoomListingDocument>>().Object);
            });
        listingsContainer.Setup(c => c.GetItemQueryIterator<string>(It.IsAny<QueryDefinition>(), null, null))
            .Returns(() => CreateFeed(listingStore.Keys.Select(k => k.CampusId).Distinct().ToArray()));

        var outboxContainer = new Mock<Container>();
        outboxContainer.Setup(c => c.ReadItemAsync<RoomProjectionSyncDocument>(
                It.IsAny<string>(), It.IsAny<PartitionKey>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Returns((string id, PartitionKey _, ItemRequestOptions _, CancellationToken _) =>
            {
                if (!outboxStore.TryGetValue(id, out var doc))
                {
                    return Task.FromException<ItemResponse<RoomProjectionSyncDocument>>(new CosmosException("Not found", HttpStatusCode.NotFound, 0, "a", 0));
                }

                var resp = new Mock<ItemResponse<RoomProjectionSyncDocument>>();
                resp.SetupGet(r => r.Resource).Returns(doc);
                resp.SetupGet(r => r.ETag).Returns(doc.ETag ?? string.Empty);
                return Task.FromResult(resp.Object);
            });
        outboxContainer.Setup(c => c.CreateItemAsync(
                It.IsAny<RoomProjectionSyncDocument>(), It.IsAny<PartitionKey?>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Returns((RoomProjectionSyncDocument doc, PartitionKey? _, ItemRequestOptions _, CancellationToken _) =>
            {
                doc.ETag = NextEtag();
                outboxStore[doc.Id] = doc;
                var resp = new Mock<ItemResponse<RoomProjectionSyncDocument>>();
                resp.SetupGet(r => r.ETag).Returns(doc.ETag ?? string.Empty);
                return Task.FromResult(resp.Object);
            });
        outboxContainer.Setup(c => c.ReplaceItemAsync(
                It.IsAny<RoomProjectionSyncDocument>(), It.IsAny<string>(), It.IsAny<PartitionKey?>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Returns((RoomProjectionSyncDocument doc, string id, PartitionKey? _, ItemRequestOptions _, CancellationToken _) =>
            {
                doc.ETag = NextEtag();
                outboxStore[id] = doc;
                return Task.FromResult(new Mock<ItemResponse<RoomProjectionSyncDocument>>().Object);
            });

        var landlordId = Guid.NewGuid();
        roomStore["room-cycle-1"] = new RoomDocument
        {
            Id = "room-cycle-1",
            CampusId = "campus-ictu",
            LandlordId = landlordId,
            Title = "Phòng trọ vòng đời đầy đủ",
            Price = 2_200_000m,
            Area = 25,
            Address = "Ngõ 89 Z115",
            RoomType = "MiniApartment",
            Amenities = ["Wifi", "AirConditioner"],
            Latitude = 21.585,
            Longitude = 105.807,
            Status = (int)DetailRoomStatus.Pending,
            IsVerified = false,
            ModerationStatus = (int)ModerationStatus.Pending,
            ProjectionVersion = 0,
            ETag = NextEtag()
        };

        var modRepo = new CosmosRoomModerationRepository(roomsContainer.Object);
        var roomRepo = new CosmosRoomRepository(roomsContainer.Object);
        var listingRepo = new CosmosRoomListingRepository(listingsContainer.Object, roomsContainer.Object, outboxContainer.Object);
        var cacheInvalidator = new Mock<RoomToRentRadar.Application.Ports.Outbound.IRoomListingCacheInvalidator>();

        // 1. Reject
        var toReject = (await modRepo.GetByIdForModerationAsync("room-cycle-1"))!;
        toReject.Reject(ModeratorId, "Thiếu thông tin chi tiết phòng", FixedNow);
        await modRepo.SaveModerationAsync(toReject);
        Assert.That(roomStore["room-cycle-1"].ProjectionVersion, Is.EqualTo(0));

        // 2. Landlord Resubmit
        var toResubmit = (await roomRepo.GetByIdAsync("room-cycle-1"))!;
        toResubmit.Title = "Phòng trọ đã bổ sung đầy đủ thông tin";
        toResubmit.ResetModerationForResubmission(FixedNow.AddMinutes(10));
        await roomRepo.UpdateAsync(toResubmit);
        Assert.That(roomStore["room-cycle-1"].ProjectionVersion, Is.EqualTo(0));

        // 3. Approve (simulate immediate sync skipped / reconciled by background job)
        var toApprove = (await modRepo.GetByIdForModerationAsync("room-cycle-1"))!;
        toApprove.Approve(ModeratorId, FixedNow.AddMinutes(20));
        await modRepo.SaveModerationAsync(toApprove);
        Assert.That(roomStore["room-cycle-1"].PendingPublicationSyncId, Is.Not.Null);

        // 4. Background Reconciliation runs and publishes listing projection at sequence 1
        await listingRepo.ReconcilePendingPublicationsAsync(cacheInvalidator.Object);

        var finalRoom = roomStore["room-cycle-1"];
        var finalListing = listingStore[("room-cycle-1", "campus-ictu")];
        Assert.Multiple(() =>
        {
            Assert.That(finalRoom.ProjectionVersion, Is.EqualTo(1));
            Assert.That(finalRoom.PendingPublicationSyncId, Is.Null);
            Assert.That(finalListing.ProjectionVersion, Is.EqualTo(1));
            Assert.That(finalListing.Status, Is.EqualTo((int)ListingRoomStatus.Available));
            Assert.That(finalListing.VerificationStatus, Is.EqualTo((int)VerificationStatus.Verified));
            Assert.That(finalListing.Title, Is.EqualTo("Phòng trọ đã bổ sung đầy đủ thông tin"));
            Assert.That(finalListing.RoomType, Is.EqualTo("MiniApartment"));
            Assert.That(finalListing.Amenities, Is.EqualTo(new[] { "Wifi", "AirConditioner" }));
        });
    }

    [TestCase("InMemory")]
    [TestCase("Cosmos")]
    public async Task RepositoryContractParity_InMemoryAndCosmos_IsolateUnsavedMutationsAndRejectConcurrentStaleSavesWith409(string provider)
    {
        RoomToRentRadar.Application.Ports.Outbound.IRoomModerationRepository repo;
        if (provider == "InMemory")
        {
            var roomRepo = new InMemoryRoomRepository([
                new Room
                {
                    Id = "room-parity-1",
                    CampusId = "campus-ictu",
                    Title = "Original Title",
                    Status = DetailRoomStatus.Pending,
                    IsVerified = false,
                    ModerationStatus = ModerationStatus.Pending
                }
            ]);
            repo = new InMemoryRoomModerationRepository(roomRepo);
        }
        else
        {
            var stored = new RoomDocument
            {
                Id = "room-parity-1",
                CampusId = "campus-ictu",
                Title = "Original Title",
                Status = (int)DetailRoomStatus.Pending,
                IsVerified = false,
                ModerationStatus = (int)ModerationStatus.Pending,
                ETag = "etag-1"
            };
            var container = new Mock<Container>();
            container.Setup(c => c.ReadItemAsync<RoomDocument>(
                    "room-parity-1", new PartitionKey("room-parity-1"), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
                .Returns(() =>
                {
                    var clone = RoomDocument.FromDomain(stored.ToDomain());
                    clone.ETag = stored.ETag;
                    var resp = new Mock<ItemResponse<RoomDocument>>();
                    resp.SetupGet(r => r.Resource).Returns(clone);
                    resp.SetupGet(r => r.ETag).Returns(clone.ETag);
                    return Task.FromResult(resp.Object);
                });
            container.Setup(c => c.ReplaceItemAsync(
                    It.IsAny<RoomDocument>(), "room-parity-1", It.IsAny<PartitionKey?>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
                .Returns((RoomDocument doc, string _, PartitionKey? _, ItemRequestOptions? opt, CancellationToken _) =>
                {
                    if (opt?.IfMatchEtag != stored.ETag)
                    {
                        return Task.FromException<ItemResponse<RoomDocument>>(new CosmosException("ETag conflict", HttpStatusCode.PreconditionFailed, 0, "a", 0));
                    }

                    doc.ETag = "etag-2";
                    stored = doc;
                    var resp = new Mock<ItemResponse<RoomDocument>>();
                    resp.SetupGet(r => r.Resource).Returns(doc);
                    resp.SetupGet(r => r.ETag).Returns(doc.ETag ?? string.Empty);
                    return Task.FromResult(resp.Object);
                });
            repo = new CosmosRoomModerationRepository(container.Object);
        }

        // 1. Unsaved mutation on loaded snapshot must NOT mutate the repository store
        var snapshotA = (await repo.GetByIdForModerationAsync("room-parity-1"))!;
        var snapshotB = (await repo.GetByIdForModerationAsync("room-parity-1"))!;
        snapshotA.Title = "Mutated Without Save";

        var freshBeforeSave = (await repo.GetByIdForModerationAsync("room-parity-1"))!;
        Assert.That(freshBeforeSave.Title, Is.EqualTo("Original Title"));

        // 2. Concurrent save on two snapshots: first succeeds, second throws ConcurrencyConflictException (409)
        snapshotA.Approve(ModeratorId, FixedNow);
        await repo.SaveModerationAsync(snapshotA);

        snapshotB.Reject(ModeratorId, "Lý do từ chối đồng thời", FixedNow);
        Assert.ThrowsAsync<ConcurrencyConflictException>(() => repo.SaveModerationAsync(snapshotB));
    }

    [TestCase(DetailRoomStatus.Available, true)]
    [TestCase(DetailRoomStatus.Available, false)]
    [TestCase(DetailRoomStatus.Pending, false)]
    [TestCase(DetailRoomStatus.Rented, true)]
    public async Task InMemoryRoomRepository_And_Moderation_HandleNullCollectionsGracefully(
        DetailRoomStatus status,
        bool isVerified)
    {
        var room = new Room
        {
            Id = "room-null-collections",
            Status = status,
            IsVerified = isVerified,
            ImageUrls = null!,
            Amenities = null!,
            HouseRules = null!
        };

        var inMemory = new InMemoryRoomRepository([room]);
        var moderationRepo = new InMemoryRoomModerationRepository(inMemory);

        var stored = await inMemory.GetByIdAsync("room-null-collections");
        var moderationSnapshot = await moderationRepo.GetByIdForModerationAsync("room-null-collections");
        var doc = RoomDocument.FromDomain(room);

        Assert.Multiple(() =>
        {
            Assert.That(stored, Is.Not.Null);
            Assert.That(stored!.ImageUrls, Is.Empty);
            Assert.That(stored.Amenities, Is.Empty);
            Assert.That(stored.HouseRules, Is.Empty);

            Assert.That(moderationSnapshot, Is.Not.Null);
            Assert.That(moderationSnapshot!.ImageUrls, Is.Empty);
            Assert.That(moderationSnapshot.Amenities, Is.Empty);
            Assert.That(moderationSnapshot.HouseRules, Is.Empty);

            Assert.That(doc.ImageUrls, Is.Empty);
            Assert.That(doc.Amenities, Is.Empty);
            Assert.That(doc.HouseRules, Is.Empty);
        });
    }

    [Test]
    public async Task CosmosRoomListingRepository_FailedPublishThenLandlordUpdate_ReconcilePendingAsyncNeverOverwritesPendingRoomOrPublishesStaleProjection()
    {
        var syncId = Guid.NewGuid();
        var landlordUpdatedRoom = new RoomDocument
        {
            Id = "room-replay-guard",
            CampusId = "campus-ictu",
            Title = "Chủ trọ đã sửa lại nội dung mới",
            Price = 2_400_000m,
            Area = 26,
            Address = "Z115",
            Status = (int)DetailRoomStatus.Pending,
            IsVerified = false,
            ModerationStatus = (int)ModerationStatus.Pending,
            PendingPublicationSyncId = null,
            PendingVisibilitySyncId = Guid.NewGuid(),
            ProjectionVersion = 1,
            ETag = "etag-landlord"
        };

        var staleOutboxIntent = new RoomProjectionSyncDocument
        {
            Id = "room-replay-guard",
            RoomId = "room-replay-guard",
            CampusId = "campus-ictu",
            Operation = CosmosRoomListingRepository.ModerationPublishOperation,
            Sequence = 1,
            SyncId = syncId,
            State = RoomProjectionSyncDocument.PendingState,
            ETag = "etag-intent-1",
            Listing = new RoomListingDocument
            {
                Id = "room-replay-guard",
                CampusId = "campus-ictu",
                Title = "Snapshot cũ đã duyệt trước khi chủ trọ sửa",
                Status = (int)ListingRoomStatus.Available,
                VerificationStatus = (int)VerificationStatus.Verified
            }
        };

        var rooms = new Mock<Container>();
        var readRoomResp = new Mock<ItemResponse<RoomDocument>>();
        readRoomResp.SetupGet(r => r.Resource).Returns(landlordUpdatedRoom);
        rooms.Setup(c => c.ReadItemAsync<RoomDocument>(
                "room-replay-guard", new PartitionKey("room-replay-guard"), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(readRoomResp.Object);

        var listings = new Mock<Container>();
        listings.Setup(c => c.GetItemQueryIterator<string>(It.IsAny<QueryDefinition>(), null, null))
            .Returns(CreateFeed(["campus-ictu"]));
        listings.Setup(c => c.PatchItemAsync<RoomListingDocument>(
                "room-replay-guard", new PartitionKey("campus-ictu"),
                It.IsAny<IReadOnlyList<PatchOperation>>(),
                It.IsAny<PatchItemRequestOptions>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Mock<ItemResponse<RoomListingDocument>>().Object);

        var outbox = new Mock<Container>();
        outbox.Setup(c => c.GetItemQueryIterator<RoomProjectionSyncDocument>(It.IsAny<QueryDefinition>(), null, null))
            .Returns(CreateFeed([staleOutboxIntent]));
        var savedOutboxStates = new List<(string Operation, string State)>();
        var outboxEtagSeq = 1;
        outbox.Setup(c => c.ReplaceItemAsync(
                It.IsAny<RoomProjectionSyncDocument>(), "room-replay-guard", new PartitionKey("room-replay-guard"),
                It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Returns((RoomProjectionSyncDocument doc, string _, PartitionKey? _, ItemRequestOptions _, CancellationToken _) =>
            {
                savedOutboxStates.Add((doc.Operation, doc.State));
                var resp = new Mock<ItemResponse<RoomProjectionSyncDocument>>();
                resp.SetupGet(r => r.ETag).Returns($"etag-intent-{++outboxEtagSeq}");
                return Task.FromResult(resp.Object);
            });

        var repo = new CosmosRoomListingRepository(listings.Object, rooms.Object, outbox.Object);
        await repo.ReconcilePendingAsync();

        Assert.Multiple(() =>
        {
            Assert.That(landlordUpdatedRoom.Status, Is.EqualTo((int)DetailRoomStatus.Pending));
            Assert.That(landlordUpdatedRoom.IsVerified, Is.False);
            Assert.That(landlordUpdatedRoom.Title, Is.EqualTo("Chủ trọ đã sửa lại nội dung mới"));
            Assert.That(savedOutboxStates, Is.EqualTo(new[]
            {
                (CosmosRoomListingRepository.HideOperation, RoomProjectionSyncDocument.PendingState),
                (CosmosRoomListingRepository.HideOperation, RoomProjectionSyncDocument.CompletedState)
            }));
        });

        // Must NEVER write stale Approved snapshot to Rooms or Listings
        rooms.Verify(c => c.ReplaceItemAsync(
            It.IsAny<RoomDocument>(), It.IsAny<string>(), It.IsAny<PartitionKey?>(),
            It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()), Times.Never);
        listings.Verify(c => c.CreateItemAsync(
            It.IsAny<RoomListingDocument>(), It.IsAny<PartitionKey?>(),
            It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()), Times.Never);
        listings.Verify(c => c.ReplaceItemAsync(
            It.IsAny<RoomListingDocument>(), It.IsAny<string>(), It.IsAny<PartitionKey?>(),
            It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task CosmosRoomListingRepository_SupersededPublishCompensationHideFailure_RetriesViaReconcilePendingAsyncBeforeCompleting()
    {
        var syncId = Guid.NewGuid();
        var approvedBeforeRace = new RoomDocument
        {
            Id = "room-comp-retry",
            CampusId = "campus-ictu",
            Title = "Phòng trọ mới duyệt",
            Price = 2_000_000m,
            Area = 22,
            Address = "Z115",
            Latitude = 21.585,
            Longitude = 105.807,
            Status = (int)DetailRoomStatus.Available,
            IsVerified = true,
            ModerationStatus = (int)ModerationStatus.Approved,
            PendingPublicationSyncId = syncId
        };
        var landlordEditedDuringPublish = new RoomDocument
        {
            Id = "room-comp-retry",
            CampusId = "campus-ictu",
            Title = "Chủ trọ vừa sửa",
            Status = (int)DetailRoomStatus.Pending,
            IsVerified = false,
            ModerationStatus = (int)ModerationStatus.Pending,
            PendingPublicationSyncId = null
        };

        var rooms = new Mock<Container>();
        var readCall = 0;
        rooms.Setup(c => c.ReadItemAsync<RoomDocument>(
                "room-comp-retry", new PartitionKey("room-comp-retry"), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                var doc = ++readCall == 1 ? approvedBeforeRace : landlordEditedDuringPublish;
                var resp = new Mock<ItemResponse<RoomDocument>>();
                resp.SetupGet(r => r.Resource).Returns(doc);
                return Task.FromResult(resp.Object);
            });
        rooms.Setup(c => c.PatchItemAsync<RoomDocument>(
                "room-comp-retry", new PartitionKey("room-comp-retry"),
                It.IsAny<IReadOnlyList<PatchOperation>>(), It.IsAny<PatchItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CosmosException("Superseded", HttpStatusCode.PreconditionFailed, 0, "a", 0));

        RoomProjectionSyncDocument? storedIntent = null;
        var outboxEtag = 0;
        var outbox = new Mock<Container>();
        outbox.Setup(c => c.ReadItemAsync<RoomProjectionSyncDocument>(
                "room-comp-retry", new PartitionKey("room-comp-retry"), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                if (storedIntent is null)
                {
                    return Task.FromException<ItemResponse<RoomProjectionSyncDocument>>(new CosmosException("Not found", HttpStatusCode.NotFound, 0, "a", 0));
                }
                var resp = new Mock<ItemResponse<RoomProjectionSyncDocument>>();
                resp.SetupGet(r => r.Resource).Returns(storedIntent);
                resp.SetupGet(r => r.ETag).Returns(storedIntent.ETag ?? string.Empty);
                return Task.FromResult(resp.Object);
            });
        outbox.Setup(c => c.CreateItemAsync(
                It.IsAny<RoomProjectionSyncDocument>(), new PartitionKey("room-comp-retry"), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Returns((RoomProjectionSyncDocument doc, PartitionKey? _, ItemRequestOptions _, CancellationToken _) =>
            {
                doc.ETag = $"etag-{++outboxEtag}";
                storedIntent = doc;
                var resp = new Mock<ItemResponse<RoomProjectionSyncDocument>>();
                resp.SetupGet(r => r.ETag).Returns(doc.ETag);
                return Task.FromResult(resp.Object);
            });
        outbox.Setup(c => c.ReplaceItemAsync(
                It.IsAny<RoomProjectionSyncDocument>(), "room-comp-retry", new PartitionKey("room-comp-retry"),
                It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Returns((RoomProjectionSyncDocument doc, string _, PartitionKey? _, ItemRequestOptions _, CancellationToken _) =>
            {
                doc.ETag = $"etag-{++outboxEtag}";
                storedIntent = doc;
                var resp = new Mock<ItemResponse<RoomProjectionSyncDocument>>();
                resp.SetupGet(r => r.ETag).Returns(doc.ETag);
                return Task.FromResult(resp.Object);
            });
        outbox.Setup(c => c.GetItemQueryIterator<RoomProjectionSyncDocument>(It.IsAny<QueryDefinition>(), null, null))
            .Returns(() => CreateFeed<RoomProjectionSyncDocument>(storedIntent is { State: RoomProjectionSyncDocument.PendingState } ? [storedIntent] : []));

        var hideFailing = true;
        var hideSucceeded = false;
        var listings = new Mock<Container>();
        listings.Setup(c => c.ReadItemAsync<RoomListingDocument>(
                "room-comp-retry", new PartitionKey("campus-ictu"), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CosmosException("Not found", HttpStatusCode.NotFound, 0, "a", 0));
        listings.Setup(c => c.CreateItemAsync(
                It.IsAny<RoomListingDocument>(), new PartitionKey("campus-ictu"), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Mock<ItemResponse<RoomListingDocument>>().Object);
        listings.Setup(c => c.GetItemQueryIterator<string>(It.IsAny<QueryDefinition>(), null, null))
            .Returns(() => CreateFeed(["campus-ictu"]));
        listings.Setup(c => c.PatchItemAsync<RoomListingDocument>(
                "room-comp-retry", new PartitionKey("campus-ictu"),
                It.IsAny<IReadOnlyList<PatchOperation>>(), It.IsAny<PatchItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                if (hideFailing)
                {
                    return Task.FromException<ItemResponse<RoomListingDocument>>(
                        new CosmosException("Transient outage", HttpStatusCode.ServiceUnavailable, 0, "a", 0));
                }
                hideSucceeded = true;
                return Task.FromResult(new Mock<ItemResponse<RoomListingDocument>>().Object);
            });

        var repo = new CosmosRoomListingRepository(listings.Object, rooms.Object, outbox.Object);

        // Pass 1: Publish detects supersede, persists durable HideOperation, then HideAsync fails -> intent MUST remain Pending
        Assert.ThrowsAsync<CosmosException>(() => repo.PublishApprovedRoomAsync(approvedBeforeRace.ToDomain(), syncId));
        Assert.Multiple(() =>
        {
            Assert.That(storedIntent, Is.Not.Null);
            Assert.That(storedIntent!.Operation, Is.EqualTo(CosmosRoomListingRepository.HideOperation));
            Assert.That(storedIntent.State, Is.EqualTo(RoomProjectionSyncDocument.PendingState));
            Assert.That(hideSucceeded, Is.False);
        });

        // Pass 2: HideAsync recovers -> ReconcilePendingAsync retries HideOperation and marks Completed ONLY after success
        hideFailing = false;
        await repo.ReconcilePendingAsync();
        Assert.Multiple(() =>
        {
            Assert.That(hideSucceeded, Is.True);
            Assert.That(storedIntent!.Operation, Is.EqualTo(CosmosRoomListingRepository.HideOperation));
            Assert.That(storedIntent.State, Is.EqualTo(RoomProjectionSyncDocument.CompletedState));
        });
    }

    [Test]
    public async Task CosmosRoomListingRepository_DelayedHideRejected_AfterResubmitAndApprove_IsNoOpAndPreservesNewApproval()
    {
        var staleRejectSyncId = Guid.NewGuid();
        var approvedDoc = new RoomDocument
        {
            Id = "room-delayed-reject",
            CampusId = "campus-ictu",
            Status = (int)DetailRoomStatus.Available,
            IsVerified = true,
            ModerationStatus = (int)ModerationStatus.Approved,
            PendingVisibilitySyncId = null,
            ProjectionVersion = 5
        };

        var rooms = new Mock<Container>();
        var readResp = new Mock<ItemResponse<RoomDocument>>();
        readResp.SetupGet(r => r.Resource).Returns(approvedDoc);
        rooms.Setup(c => c.ReadItemAsync<RoomDocument>(
                "room-delayed-reject", new PartitionKey("room-delayed-reject"), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(readResp.Object);

        var listings = new Mock<Container>(MockBehavior.Strict);
        var outbox = new Mock<Container>(MockBehavior.Strict);
        var repo = new CosmosRoomListingRepository(listings.Object, rooms.Object, outbox.Object);
        var synchronizer = new CosmosRoomModerationProjectionSynchronizer(repo);

        var staleRejectedRoom = new Room
        {
            Id = "room-delayed-reject",
            CampusId = "campus-ictu",
            Status = DetailRoomStatus.Pending,
            IsVerified = false,
            ModerationStatus = ModerationStatus.Rejected
        };

        var campuses = await synchronizer.HideRejectedAsync(staleRejectedRoom, staleRejectSyncId);

        Assert.That(campuses, Is.Empty);
        listings.VerifyNoOtherCalls();
        outbox.VerifyNoOtherCalls();
    }

    [Test]
    public async Task CosmosRoomListingRepository_ConcurrentPublishAndReconcile_SameSyncId_IsIdempotentAndEnforcesMonotonicVersionGuard()
    {
        var syncId = Guid.NewGuid();
        var roomDoc = new RoomDocument
        {
            Id = "room-idempotent-sync",
            CampusId = "campus-ictu",
            Title = "Phòng trọ song song",
            Price = 1_800_000m,
            Area = 20,
            Address = "Z115",
            Latitude = 21.585,
            Longitude = 105.807,
            Status = (int)DetailRoomStatus.Available,
            IsVerified = true,
            ModerationStatus = (int)ModerationStatus.Approved,
            PendingPublicationSyncId = syncId,
            ProjectionVersion = 3
        };

        RoomProjectionSyncDocument? storedIntent = new RoomProjectionSyncDocument
        {
            Id = "room-idempotent-sync",
            RoomId = "room-idempotent-sync",
            CampusId = "campus-ictu",
            Operation = CosmosRoomListingRepository.ModerationPublishOperation,
            Sequence = 3,
            SyncId = null, // prior completed intent at seq 3
            State = RoomProjectionSyncDocument.CompletedState,
            ETag = "etag-old"
        };
        var outboxCreateOrReplaceCount = 0;
        var outboxLock = new object();

        var rooms = new Mock<Container>();
        rooms.Setup(c => c.ReadItemAsync<RoomDocument>(
                "room-idempotent-sync", new PartitionKey("room-idempotent-sync"), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                var resp = new Mock<ItemResponse<RoomDocument>>();
                resp.SetupGet(r => r.Resource).Returns(roomDoc);
                return Task.FromResult(resp.Object);
            });

        var capturedFilterPredicates = new List<string>();
        rooms.Setup(c => c.PatchItemAsync<RoomDocument>(
                "room-idempotent-sync", new PartitionKey("room-idempotent-sync"),
                It.IsAny<IReadOnlyList<PatchOperation>>(), It.IsAny<PatchItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Callback<string, PartitionKey, IReadOnlyList<PatchOperation>, PatchItemRequestOptions, CancellationToken>((_, _, ops, opt, _) =>
            {
                capturedFilterPredicates.Add(opt.FilterPredicate ?? string.Empty);
                var val = Convert.ToInt64(ops.Single().GetType().GetProperty("Value")!.GetValue(ops.Single()));
                if (val >= roomDoc.ProjectionVersion)
                {
                    roomDoc.ProjectionVersion = val;
                }
            })
            .ReturnsAsync(new Mock<ItemResponse<RoomDocument>>().Object);

        var outbox = new Mock<Container>();
        outbox.Setup(c => c.ReadItemAsync<RoomProjectionSyncDocument>(
                "room-idempotent-sync", new PartitionKey("room-idempotent-sync"), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                lock (outboxLock)
                {
                    var clone = new RoomProjectionSyncDocument
                    {
                        Id = storedIntent!.Id,
                        RoomId = storedIntent.RoomId,
                        CampusId = storedIntent.CampusId,
                        Operation = storedIntent.Operation,
                        Listing = storedIntent.Listing,
                        Sequence = storedIntent.Sequence,
                        SyncId = storedIntent.SyncId,
                        State = storedIntent.State,
                        ETag = storedIntent.ETag
                    };
                    var resp = new Mock<ItemResponse<RoomProjectionSyncDocument>>();
                    resp.SetupGet(r => r.Resource).Returns(clone);
                    resp.SetupGet(r => r.ETag).Returns(clone.ETag ?? string.Empty);
                    return Task.FromResult(resp.Object);
                }
            });
        outbox.Setup(c => c.ReplaceItemAsync(
                It.IsAny<RoomProjectionSyncDocument>(), "room-idempotent-sync", new PartitionKey("room-idempotent-sync"),
                It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Returns((RoomProjectionSyncDocument doc, string _, PartitionKey? _, ItemRequestOptions? opt, CancellationToken _) =>
            {
                lock (outboxLock)
                {
                    if (opt?.IfMatchEtag != storedIntent!.ETag)
                    {
                        return Task.FromException<ItemResponse<RoomProjectionSyncDocument>>(
                            new CosmosException("ETag mismatch", HttpStatusCode.PreconditionFailed, 0, "a", 0));
                    }

                    if (doc.State == RoomProjectionSyncDocument.PendingState)
                    {
                        outboxCreateOrReplaceCount++;
                    }

                    doc.ETag = $"etag-{Guid.NewGuid():N}";
                    storedIntent = doc;
                    var resp = new Mock<ItemResponse<RoomProjectionSyncDocument>>();
                    resp.SetupGet(r => r.ETag).Returns(doc.ETag);
                    return Task.FromResult(resp.Object);
                }
            });

        var listingVersionsWritten = new List<long>();
        var listings = new Mock<Container>();
        listings.Setup(c => c.ReadItemAsync<RoomListingDocument>(
                "room-idempotent-sync", new PartitionKey("campus-ictu"), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CosmosException("Not found", HttpStatusCode.NotFound, 0, "a", 0));
        listings.Setup(c => c.CreateItemAsync(
                It.IsAny<RoomListingDocument>(), new PartitionKey("campus-ictu"), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Callback<RoomListingDocument, PartitionKey?, ItemRequestOptions, CancellationToken>((d, _, _, _) => listingVersionsWritten.Add(d.ProjectionVersion))
            .ReturnsAsync(new Mock<ItemResponse<RoomListingDocument>>().Object);

        var repo = new CosmosRoomListingRepository(listings.Object, rooms.Object, outbox.Object);

        // Run approval request and reconciliation worker concurrently on the exact same syncId
        await Task.WhenAll(
            repo.PublishApprovedRoomAsync(roomDoc.ToDomain(), syncId),
            repo.PublishApprovedRoomAsync(roomDoc.ToDomain(), syncId));

        Assert.Multiple(() =>
        {
            Assert.That(outboxCreateOrReplaceCount, Is.EqualTo(1), "Same (RoomId, SyncId) must allocate only one outbox intent.");
            Assert.That(storedIntent!.Sequence, Is.EqualTo(4), "Sequence must advance once from 3 to 4.");
            Assert.That(roomDoc.ProjectionVersion, Is.EqualTo(4));
            Assert.That(listingVersionsWritten, Is.All.EqualTo(4));
            Assert.That(capturedFilterPredicates, Is.Not.Empty);
            Assert.That(capturedFilterPredicates, Has.All.Contains("c.projectionVersion <= 4"));
        });
    }

    private static AdminRoomModerationController CreateController(
        IGetPendingRoomListingsUseCase getPending,
        IApproveRoomListingUseCase approve,
        IRejectRoomListingUseCase reject,
        Guid? moderatorId)
    {
        var controller = new AdminRoomModerationController(
            getPending,
            approve,
            reject,
            NullLogger<AdminRoomModerationController>.Instance);

        var claims = moderatorId.HasValue
            ? new[] { new Claim(ClaimTypes.NameIdentifier, moderatorId.Value.ToString("D")) }
            : Array.Empty<Claim>();

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"))
            }
        };

        return controller;
    }

    private static FeedIterator<T> CreateFeed<T>(T[] items)
    {
        var page = new Mock<FeedResponse<T>>();
        page.Setup(p => p.GetEnumerator()).Returns(() => ((IEnumerable<T>)items).GetEnumerator());

        var iterator = new Mock<FeedIterator<T>>();
        iterator.SetupSequence(i => i.HasMoreResults).Returns(true).Returns(false);
        iterator.Setup(i => i.ReadNextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(page.Object);
        return iterator.Object;
    }
}
