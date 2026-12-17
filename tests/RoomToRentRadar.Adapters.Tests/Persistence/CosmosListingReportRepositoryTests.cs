using System.Net;
using Microsoft.Azure.Cosmos;
using Moq;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Adapters.Tests.Persistence;

[TestFixture]
public class CosmosListingReportRepositoryTests
{
    [Test]
    public async Task HasActiveReportByUserAsync_UsesCosmosReadQueryWithPartitionKey()
    {
        var containerMock = new Mock<ICosmosContainer<ListingReportDocument>>(MockBehavior.Strict);
        var dbContextMock = new Mock<ICosmosDbContext>();
        dbContextMock.SetupGet(x => x.ListingReports).Returns(containerMock.Object);

        CosmosReadQuery<ListingReportDocument>? capturedQuery = null;
        containerMock
            .Setup(c => c.QueryAsync(It.IsAny<CosmosReadQuery<ListingReportDocument>>(), It.IsAny<CancellationToken>()))
            .Callback<CosmosReadQuery<ListingReportDocument>, CancellationToken>((q, _) => capturedQuery = q)
            .ReturnsAsync([new ListingReportDocument { Id = "report:1", RoomId = "room-1" }]);

        var repo = new CosmosListingReportRepository(dbContextMock.Object);
        var exists = await repo.HasActiveReportByUserAsync("room-1", Guid.NewGuid());

        Assert.Multiple(() =>
        {
            Assert.That(exists, Is.True);
            Assert.That(capturedQuery, Is.Not.Null);
            Assert.That(capturedQuery!.PartitionKey, Is.EqualTo("room-1"));
            Assert.That(capturedQuery.Definition.QueryText, Does.Contain("c.roomId = @roomId"));
            Assert.That(capturedQuery.Definition.QueryText, Does.Contain("c.reporterUserId = @reporterUserId"));
        });
    }

    [Test]
    public async Task GetModerationQueueAsync_UsesCountAndOffsetPaginationAndOrdersFifo()
    {
        using var dbContext = CosmosDbContext.CreateInMemory();
        var repo = new CosmosListingReportRepository(dbContext);
        var baseTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        var r3 = ListingReport.Create("room-3", "Phòng 3", null, Guid.NewGuid(), ReportReason.SuspectedScam, null, baseTime.AddMinutes(3));
        var r1 = ListingReport.Create("room-1", "Phòng 1", null, Guid.NewGuid(), ReportReason.InaccurateInfo, null, baseTime.AddMinutes(1));
        var r2 = ListingReport.Create("room-2", "Phòng 2", null, Guid.NewGuid(), ReportReason.AlreadyRented, null, baseTime.AddMinutes(2));

        // Insert out of chronological order
        await repo.AddAsync(r3);
        await repo.AddAsync(r1);
        await repo.AddAsync(r2);

        var (page1, total1) = await repo.GetModerationQueueAsync(ReportStatus.Pending, page: 1, pageSize: 2);
        var (page2, total2) = await repo.GetModerationQueueAsync(ReportStatus.Pending, page: 2, pageSize: 2);
        var (pageEmpty, total3) = await repo.GetModerationQueueAsync(ReportStatus.Pending, page: int.MaxValue, pageSize: 20);

        Assert.Multiple(() =>
        {
            Assert.That(total1, Is.EqualTo(3));
            Assert.That(page1.Select(i => i.Id), Is.EqualTo(new[] { r1.Id, r2.Id }));
            Assert.That(total2, Is.EqualTo(3));
            Assert.That(page2.Select(i => i.Id), Is.EqualTo(new[] { r3.Id }));
            Assert.That(total3, Is.EqualTo(3));
            Assert.That(pageEmpty, Is.Empty);
        });
    }

    [Test]
    public void UpdateAsync_WhenBatchThrowsPreconditionFailed_ThrowsConcurrencyConflictException()
    {
        var containerMock = new Mock<ICosmosContainer<ListingReportDocument>>();
        var dbContextMock = new Mock<ICosmosDbContext>();
        dbContextMock.SetupGet(x => x.ListingReports).Returns(containerMock.Object);

        containerMock
            .Setup(c => c.ExecuteTransactionalBatchAsync(
                It.IsAny<string>(),
                It.IsAny<IReadOnlyList<CosmosBatchOperation<ListingReportDocument>>>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CosmosException("Precondition failed", HttpStatusCode.PreconditionFailed, 0, "act", 1.0));

        var report = ListingReport.Rehydrate(
            "report:1",
            "room-1",
            "Phòng 1",
            null,
            Guid.NewGuid(),
            ReportReason.AlreadyRented,
            null,
            ReportStatus.Resolved,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            "Đã xử lý",
            "etag-1");

        var repo = new CosmosListingReportRepository(dbContextMock.Object);
        Assert.ThrowsAsync<ConcurrencyConflictException>(() => repo.UpdateAsync(report));
    }

    [Test]
    public void UpdateAsync_WhenBatchThrowsNotFound_ThrowsNotFoundException()
    {
        var containerMock = new Mock<ICosmosContainer<ListingReportDocument>>();
        var dbContextMock = new Mock<ICosmosDbContext>();
        dbContextMock.SetupGet(x => x.ListingReports).Returns(containerMock.Object);

        containerMock
            .Setup(c => c.ExecuteTransactionalBatchAsync(
                It.IsAny<string>(),
                It.IsAny<IReadOnlyList<CosmosBatchOperation<ListingReportDocument>>>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CosmosException("Not found", HttpStatusCode.NotFound, 0, "act", 1.0));

        var report = ListingReport.Rehydrate(
            "report:missing",
            "room-1",
            "Phòng 1",
            null,
            Guid.NewGuid(),
            ReportReason.AlreadyRented,
            null,
            ReportStatus.Resolved,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            "Đã xử lý",
            "etag-1");

        var repo = new CosmosListingReportRepository(dbContextMock.Object);
        Assert.ThrowsAsync<NotFoundException>(() => repo.UpdateAsync(report));
    }

    [Test]
    public async Task UpdateAsync_WhenSucceeds_SyncsNewETagToReport()
    {
        var containerMock = new Mock<ICosmosContainer<ListingReportDocument>>();
        var dbContextMock = new Mock<ICosmosDbContext>();
        dbContextMock.SetupGet(x => x.ListingReports).Returns(containerMock.Object);

        containerMock
            .Setup(c => c.ExecuteTransactionalBatchAsync(
                It.IsAny<string>(),
                It.IsAny<IReadOnlyList<CosmosBatchOperation<ListingReportDocument>>>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        containerMock
            .Setup(c => c.ReadItemAsync("report:1", "room-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ListingReportDocument { Id = "report:1", RoomId = "room-1", ETag = "etag-2" });

        var report = ListingReport.Rehydrate(
            "report:1",
            "room-1",
            "Phòng 1",
            null,
            Guid.NewGuid(),
            ReportReason.AlreadyRented,
            null,
            ReportStatus.InReview,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            null,
            "etag-1");

        var repo = new CosmosListingReportRepository(dbContextMock.Object);
        await repo.UpdateAsync(report);

        Assert.That(report.ETag, Is.EqualTo("etag-2"));
    }

    [Test]
    public async Task AddAsync_WhenConcurrentDuplicateActiveReport_ThrowsDuplicateReportException_AndAllowsResubmitAfterClose()
    {
        using var dbContext = CosmosDbContext.CreateInMemory();
        var repo = new CosmosListingReportRepository(dbContext);
        var reporterId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        var first = ListingReport.Create("room-concurrent", "Room C", null, reporterId, ReportReason.InaccurateInfo, null, now);
        var duplicate = ListingReport.Create("room-concurrent", "Room C", null, reporterId, ReportReason.SuspectedScam, null, now);

        await repo.AddAsync(first);
        Assert.ThrowsAsync<DuplicateReportException>(() => repo.AddAsync(duplicate));

        // Transition first report to Resolved -> active lock must be deleted atomically
        first.ApplyReviewDecision(ReportStatus.Resolved, Guid.NewGuid(), "Handled", now.AddMinutes(5));
        await repo.UpdateAsync(first);

        // Same reporter can now submit a new report for the same room
        var second = ListingReport.Create("room-concurrent", "Room C", null, reporterId, ReportReason.AlreadyRented, null, now.AddMinutes(10));
        await repo.AddAsync(second);

        var (items, totalCount) = await repo.GetModerationQueueAsync(null, page: 1, pageSize: 10);
        Assert.Multiple(() =>
        {
            Assert.That(totalCount, Is.EqualTo(2));
            Assert.That(items.Select(i => i.Id), Is.EquivalentTo(new[] { first.Id, second.Id }));
        });
    }

    [Test]
    public async Task GetOpenReportsByRoomIdAsync_ReturnsOnlyPendingAndInReviewReportsForTargetRoomPartition()
    {
        using var dbContext = CosmosDbContext.CreateInMemory();
        var repo = new CosmosListingReportRepository(dbContext);
        var now = DateTimeOffset.UtcNow;

        var pending = ListingReport.Create("room-target", "Target", null, Guid.NewGuid(), ReportReason.SuspectedScam, "Scam", now);
        var inReview = ListingReport.Create("room-target", "Target", null, Guid.NewGuid(), ReportReason.InaccurateInfo, "Price", now.AddMinutes(1));
        inReview.ApplyReviewDecision(ReportStatus.InReview, Guid.NewGuid(), "Reviewing", now.AddMinutes(2));

        var resolved = ListingReport.Create("room-target", "Target", null, Guid.NewGuid(), ReportReason.AlreadyRented, null, now.AddMinutes(3));
        resolved.ApplyReviewDecision(ReportStatus.Resolved, Guid.NewGuid(), "Done", now.AddMinutes(4));

        var otherRoomPending = ListingReport.Create("room-other", "Other", null, Guid.NewGuid(), ReportReason.SuspectedScam, "Other", now);

        await repo.AddAsync(pending);
        await repo.AddAsync(inReview);
        await repo.AddAsync(resolved);
        await repo.AddAsync(otherRoomPending);

        var open = await repo.GetOpenReportsByRoomIdAsync("room-target");

        Assert.That(open.Select(r => r.Id), Is.EquivalentTo(new[] { pending.Id, inReview.Id }));
    }

    [Test]
    public async Task GetRoomIdsWithOpenReportsAsync_ReturnsDistinctRoomIdsWithPendingOrInReviewReportsOnly()
    {
        using var dbContext = CosmosDbContext.CreateInMemory();
        var repo = new CosmosListingReportRepository(dbContext);
        var now = DateTimeOffset.UtcNow;

        var pendingA1 = ListingReport.Create("room-a", "Room A", null, Guid.NewGuid(), ReportReason.SuspectedScam, "Scam", now);
        var pendingA2 = ListingReport.Create("room-a", "Room A", null, Guid.NewGuid(), ReportReason.InaccurateInfo, "Price", now.AddMinutes(1));
        var inReviewB = ListingReport.Create("room-b", "Room B", null, Guid.NewGuid(), ReportReason.InaccurateInfo, "Review", now.AddMinutes(2));
        inReviewB.ApplyReviewDecision(ReportStatus.InReview, Guid.NewGuid(), "Reviewing", now.AddMinutes(3));
        var resolvedC = ListingReport.Create("room-c", "Room C", null, Guid.NewGuid(), ReportReason.AlreadyRented, null, now.AddMinutes(4));
        resolvedC.ApplyReviewDecision(ReportStatus.Resolved, Guid.NewGuid(), "Done", now.AddMinutes(5));
        var dismissedD = ListingReport.Create("room-d", "Room D", null, Guid.NewGuid(), ReportReason.Other, "Note", now.AddMinutes(6));
        dismissedD.ApplyReviewDecision(ReportStatus.Dismissed, Guid.NewGuid(), "Dismissed", now.AddMinutes(7));

        await repo.AddAsync(pendingA1);
        await repo.AddAsync(pendingA2);
        await repo.AddAsync(inReviewB);
        await repo.AddAsync(resolvedC);
        await repo.AddAsync(dismissedD);

        var openRoomIds = await repo.GetRoomIdsWithOpenReportsAsync();

        Assert.That(openRoomIds, Is.EquivalentTo(new[] { "room-a", "room-b" }));
    }
}
