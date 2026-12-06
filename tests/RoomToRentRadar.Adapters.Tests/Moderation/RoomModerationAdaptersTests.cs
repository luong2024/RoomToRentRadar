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
            moderatedAt: FixedNow);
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
    public async Task CosmosRoomModerationRepository_SaveModerationAsync_IncrementsProjectionVersionAndMapsPreconditionFailedTo409()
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
            Assert.That(savedDoc!.ProjectionVersion, Is.EqualTo(8));
            Assert.That(savedDoc.ModerationStatus, Is.EqualTo((int)ModerationStatus.Approved));
            Assert.That(savedDoc.IsVerified, Is.True);
            Assert.That(savedDoc.PendingVisibilitySyncId, Is.Null);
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
