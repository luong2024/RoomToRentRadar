using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.Moderation;
using RoomToRentRadar.Application.UseCases.Reports;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.Tests;

[TestFixture]
public class ListingReportUseCasesTests
{
    private FakeRoomRepository _roomRepo = null!;
    private FakeListingReportRepository _reportRepo = null!;

    [SetUp]
    public void SetUp()
    {
        _roomRepo = new FakeRoomRepository();
        _reportRepo = new FakeListingReportRepository();
    }

    [Test]
    public async Task SubmitReport_WhenValid_CreatesPendingReportWithRoomSnapshot()
    {
        var landlordId = Guid.NewGuid();
        var studentId = Guid.NewGuid();
        _roomRepo.Upsert(new Room
        {
            Id = "room-1",
            Title = "Phòng trọ khép kín",
            LandlordId = landlordId
        });

        var useCase = CreateSubmitUseCase();
        var result = await useCase.ExecuteAsync(new SubmitListingReportCommand(
            "room-1",
            studentId,
            ReportReason.InaccurateInfo,
            "Sai diện tích"));

        var saved = await _reportRepo.GetByIdAsync(result.ReportId, "room-1");
        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ReportStatus.Pending));
            Assert.That(saved, Is.Not.Null);
            Assert.That(saved!.RoomTitleSnapshot, Is.EqualTo("Phòng trọ khép kín"));
            Assert.That(saved.RoomLandlordId, Is.EqualTo(landlordId));
        });
    }

    [Test]
    public void SubmitReport_WhenRoomMissing_ThrowsNotFoundException()
    {
        var useCase = CreateSubmitUseCase();
        Assert.ThrowsAsync<NotFoundException>(() => useCase.ExecuteAsync(
            new SubmitListingReportCommand("missing-room", Guid.NewGuid(), ReportReason.SuspectedScam, null)));
    }

    [Test]
    public void SubmitReport_WhenReporterIsRoomLandlord_ThrowsReportDomainException()
    {
        var landlordId = Guid.NewGuid();
        _roomRepo.Upsert(new Room { Id = "room-1", Title = "Phòng 1", LandlordId = landlordId });

        var useCase = CreateSubmitUseCase();
        Assert.ThrowsAsync<ReportDomainException>(() => useCase.ExecuteAsync(
            new SubmitListingReportCommand("room-1", landlordId, ReportReason.Other, "Test")));
    }

    [Test]
    public async Task SubmitReport_WhenActiveReportExists_ThrowsDuplicateReportException()
    {
        var studentId = Guid.NewGuid();
        _roomRepo.Upsert(new Room { Id = "room-1", Title = "Phòng 1", LandlordId = Guid.NewGuid() });
        var useCase = CreateSubmitUseCase();

        await useCase.ExecuteAsync(new SubmitListingReportCommand("room-1", studentId, ReportReason.AlreadyRented, null));

        Assert.ThrowsAsync<DuplicateReportException>(() => useCase.ExecuteAsync(
            new SubmitListingReportCommand("room-1", studentId, ReportReason.InaccurateInfo, null)));
    }

    [Test]
    public void SubmitReport_WhenCustomOcpRuleAdded_EvaluatesNewRuleWithoutModifyingUseCase()
    {
        _roomRepo.Upsert(new Room { Id = "room-1", Title = "Phòng 1", LandlordId = Guid.NewGuid() });
        var customRule = new RejectBlockedReporterRule();
        var useCase = new SubmitListingReportUseCase(
            _roomRepo,
            _reportRepo,
            [new PreventSelfReportRule(), new PreventDuplicateActiveReportRule(_reportRepo), customRule],
            TimeProvider.System);

        Assert.ThrowsAsync<ReportDomainException>(() => useCase.ExecuteAsync(
            new SubmitListingReportCommand("room-1", Guid.NewGuid(), ReportReason.SuspectedScam, null)));
    }

    [Test]
    public async Task ReviewReport_WhenETagMismatches_ThrowsConcurrencyConflictException()
    {
        var report = ListingReport.Rehydrate(
            "report:1",
            "room-1",
            "Phòng 1",
            null,
            Guid.NewGuid(),
            ReportReason.SuspectedScam,
            null,
            ReportStatus.Pending,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            null,
            null,
            null,
            etag: "etag-1");
        await _reportRepo.AddAsync(report);

        var reviewUseCase = new ReviewListingReportUseCase(_reportRepo, TimeProvider.System);
        Assert.ThrowsAsync<ConcurrencyConflictException>(() => reviewUseCase.ExecuteAsync(
            new ReviewListingReportCommand("report:1", "room-1", Guid.NewGuid(), ReportStatus.Dismissed, "OK", "stale-etag")));
    }

    [Test]
    public async Task GetModerationQueue_WhenTotalExceedsPageSize_ReturnsAccuratePagePageSizeAndTotalCount()
    {
        var baseTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < 37; i++)
        {
            var report = ListingReport.Create(
                roomId: $"room-{i:D2}",
                roomTitleSnapshot: $"Room {i:D2}",
                roomLandlordId: null,
                reporterUserId: Guid.NewGuid(),
                reason: ReportReason.InaccurateInfo,
                note: null,
                utcNow: baseTime.AddMinutes(i));
            await _reportRepo.AddAsync(report);
        }

        var useCase = new GetModerationQueueUseCase(_reportRepo);
        var result = await useCase.ExecuteAsync(new GetModerationQueueQuery(ReportStatus.Pending, Page: 2, PageSize: 20));

        Assert.Multiple(() =>
        {
            Assert.That(result.Page, Is.EqualTo(2));
            Assert.That(result.PageSize, Is.EqualTo(20));
            Assert.That(result.TotalCount, Is.EqualTo(37));
            Assert.That(result.Items, Has.Count.EqualTo(17));
        });
    }

    [Test]
    public async Task SubmitReport_WhenRoomRemovedConcurrentlyBeforeAddCompletes_ImmediatelyClosesReportAsResolved()
    {
        var adminId = Guid.NewGuid();
        var removedAtUtc = new DateTimeOffset(2026, 5, 10, 9, 0, 0, TimeSpan.Zero);
        const string removalReason = "Tin đăng giả mạo bị admin gỡ đồng thời";

        var room = new Room
        {
            Id = "room-toctou",
            CampusId = "campus-ictu",
            Title = "Phòng đang bị báo cáo",
            LandlordId = Guid.NewGuid(),
            Status = RoomToRentRadar.Domain.Entities.RoomStatus.Available,
            IsVerified = true,
            IsPublished = true,
            ModerationStatus = ModerationStatus.Approved
        };
        _roomRepo.Upsert(room);

        _reportRepo.OnBeforeAddAsync = () =>
        {
            var concurrent = _roomRepo.GetSnapshot("room-toctou")!;
            concurrent.RemoveByAdmin(adminId, removalReason, removedAtUtc);
            _roomRepo.Upsert(concurrent);
            return Task.CompletedTask;
        };

        var useCase = CreateSubmitUseCase(new FixedTimeProvider(removedAtUtc.AddMinutes(-1)));
        var result = await useCase.ExecuteAsync(new SubmitListingReportCommand(
            "room-toctou",
            Guid.NewGuid(),
            ReportReason.SuspectedScam,
            "Lừa đảo"));

        var saved = await _reportRepo.GetByIdAsync(result.ReportId, "room-toctou");
        var openReports = await _reportRepo.GetOpenReportsByRoomIdAsync("room-toctou");

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ReportStatus.Resolved));
            Assert.That(saved, Is.Not.Null);
            Assert.That(saved!.Status, Is.EqualTo(ReportStatus.Resolved));
            Assert.That(saved.ReviewedByUserId, Is.EqualTo(adminId));
            Assert.That(saved.ReviewedAtUtc, Is.EqualTo(removedAtUtc));
            Assert.That(saved.ResolutionNote, Does.Contain(removalReason));
            Assert.That(openReports, Is.Empty);
        });
    }

    [Test]
    public async Task SubmitReport_WhenAdminDismissesBetweenCreateAndReadBackWhileRoomRemoved_PreservesDismissedDecisionAndMetadata()
    {
        var dismissAdminId = Guid.NewGuid();
        var removeAdminId = Guid.NewGuid();
        var baseTime = new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);
        const string dismissNote = "Báo cáo không chính xác - Admin đã bác bỏ";

        var room = new Room
        {
            Id = "room-dismiss-race",
            CampusId = "campus-ictu",
            Title = "Phòng kiểm duyệt đồng thời",
            LandlordId = Guid.NewGuid(),
            Status = RoomToRentRadar.Domain.Entities.RoomStatus.Available,
            IsVerified = true,
            IsPublished = true,
            ModerationStatus = ModerationStatus.Approved
        };
        _roomRepo.Upsert(room);

        // Simulate CosmosListingReportRepository.AddAsync read-back copying the new ETag onto the stale
        // in-memory Pending report AFTER Admin already transitioned the persisted report to Dismissed
        // and concurrently removed the room.
        _reportRepo.OnAfterAddSimulateConcurrentDismissAsync = persisted =>
        {
            var dismissed = ListingReport.Rehydrate(
                persisted.Id,
                persisted.RoomId,
                persisted.RoomTitleSnapshot,
                persisted.RoomLandlordId,
                persisted.ReporterUserId,
                persisted.Reason,
                persisted.Note,
                ReportStatus.Dismissed,
                persisted.CreatedAtUtc,
                baseTime.AddSeconds(5),
                dismissAdminId,
                baseTime.AddSeconds(5),
                dismissNote,
                "etag-after-admin-dismiss");

            var removedRoom = _roomRepo.GetSnapshot("room-dismiss-race")!;
            removedRoom.RemoveByAdmin(removeAdminId, "Gỡ tin đăng sau đó", baseTime.AddSeconds(10));
            _roomRepo.Upsert(removedRoom);

            return Task.FromResult(dismissed);
        };

        var useCase = CreateSubmitUseCase(new FixedTimeProvider(baseTime));
        var result = await useCase.ExecuteAsync(new SubmitListingReportCommand(
            "room-dismiss-race",
            Guid.NewGuid(),
            ReportReason.SuspectedScam,
            "Nghi ngờ lừa đảo"));

        var saved = await _reportRepo.GetByIdAsync(result.ReportId, "room-dismiss-race");
        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ReportStatus.Dismissed));
            Assert.That(saved, Is.Not.Null);
            Assert.That(saved!.Status, Is.EqualTo(ReportStatus.Dismissed));
            Assert.That(saved.ReviewedByUserId, Is.EqualTo(dismissAdminId));
            Assert.That(saved.ResolutionNote, Is.EqualTo(dismissNote));
        });
    }

    [Test]
    public async Task SubmitReport_WhenReportCreatedAfterRoomRemovedAtUtc_ClampsReviewedAtUtcToAtLeastCreatedAndUpdatedAtUtc()
    {
        var adminId = Guid.NewGuid();
        var removedAtUtc = new DateTimeOffset(2026, 6, 1, 9, 0, 0, TimeSpan.Zero);
        var reportCreatedAtUtc = removedAtUtc.AddMinutes(5);

        var room = new Room
        {
            Id = "room-timestamp-clamp",
            CampusId = "campus-ictu",
            Title = "Phòng gỡ sớm hơn timestamp report",
            LandlordId = Guid.NewGuid(),
            Status = RoomToRentRadar.Domain.Entities.RoomStatus.Available,
            IsVerified = true,
            IsPublished = true,
            ModerationStatus = ModerationStatus.Approved
        };
        _roomRepo.Upsert(room);

        _reportRepo.OnBeforeAddAsync = () =>
        {
            var concurrent = _roomRepo.GetSnapshot("room-timestamp-clamp")!;
            concurrent.RemoveByAdmin(adminId, "Vi phạm quy định", removedAtUtc);
            _roomRepo.Upsert(concurrent);
            return Task.CompletedTask;
        };

        var useCase = CreateSubmitUseCase(new FixedTimeProvider(reportCreatedAtUtc));
        var result = await useCase.ExecuteAsync(new SubmitListingReportCommand(
            "room-timestamp-clamp",
            Guid.NewGuid(),
            ReportReason.InaccurateInfo,
            "Sai thông tin"));

        var saved = await _reportRepo.GetByIdAsync(result.ReportId, "room-timestamp-clamp");
        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ReportStatus.Resolved));
            Assert.That(saved, Is.Not.Null);
            Assert.That(saved!.Status, Is.EqualTo(ReportStatus.Resolved));
            Assert.That(saved.ReviewedAtUtc, Is.GreaterThanOrEqualTo(saved.CreatedAtUtc));
            Assert.That(saved.ReviewedAtUtc, Is.EqualTo(reportCreatedAtUtc));
            Assert.That(saved.UpdatedAtUtc, Is.GreaterThanOrEqualTo(saved.CreatedAtUtc));
            Assert.That(saved.ReviewedAtUtc, Is.GreaterThanOrEqualTo(saved.UpdatedAtUtc));
        });
    }

    [Test]
    public async Task SubmitReport_And_RemoveReportedListing_ConcurrentBarrierLoops_NeverLeavesPendingReport()
    {
        var adminId = Guid.NewGuid();
        var submitUseCase = CreateSubmitUseCase();
        var modRepo = new FakeModerationRepository(_roomRepo);
        var removeUseCase = new RemoveReportedListingUseCase(
            modRepo,
            new NoOpProjectionSynchronizer(),
            new NoOpCacheInvalidator(),
            _reportRepo,
            TimeProvider.System);

        for (var round = 0; round < 20; round++)
        {
            var roomId = $"room-concurrent-loop-{round}";
            _roomRepo.Upsert(new Room
            {
                Id = roomId,
                CampusId = "campus-ictu",
                Title = $"Phòng race {round}",
                LandlordId = Guid.NewGuid(),
                Status = RoomToRentRadar.Domain.Entities.RoomStatus.Available,
                IsVerified = true,
                IsPublished = true,
                ModerationStatus = ModerationStatus.Approved
            });

            using var barrier = new Barrier(2);
            var reporterId = Guid.NewGuid();

            var submitTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                try
                {
                    await submitUseCase.ExecuteAsync(new SubmitListingReportCommand(
                        roomId,
                        reporterId,
                        ReportReason.SuspectedScam,
                        $"Race round {round}"));
                }
                catch (NotFoundException)
                {
                    // Expected when removal won before the initial room read.
                }
            });

            var removeTask = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                await removeUseCase.ExecuteAsync(new RemoveReportedListingCommand(
                    roomId,
                    adminId,
                    $"Vi phạm nghiêm trọng vòng {round}"));
            });

            await Task.WhenAll(submitTask, removeTask);

            var openReports = await _reportRepo.GetOpenReportsByRoomIdAsync(roomId);
            Assert.That(openReports, Is.Empty, $"Round {round} left an open Pending/InReview report on removed room '{roomId}'.");
        }
    }

    private SubmitListingReportUseCase CreateSubmitUseCase(TimeProvider? timeProvider = null) =>
        new(
            _roomRepo,
            _reportRepo,
            [new PreventSelfReportRule(), new PreventDuplicateActiveReportRule(_reportRepo)],
            timeProvider ?? TimeProvider.System);

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class RejectBlockedReporterRule : IReportSubmissionRule
    {
        public Task ValidateAsync(Room room, SubmitListingReportCommand command, CancellationToken cancellationToken = default) =>
            throw new ReportDomainException("Reporter is blocked.");
    }

    private sealed class FakeRoomRepository : IRoomRepository
    {
        private readonly Dictionary<string, Room> _rooms = new(StringComparer.OrdinalIgnoreCase);
        private readonly object _lock = new();

        public void Upsert(Room room)
        {
            lock (_lock)
            {
                _rooms[room.Id] = CloneRoom(room);
            }
        }

        public Room? GetSnapshot(string id)
        {
            lock (_lock)
            {
                return _rooms.TryGetValue(id, out var room) ? CloneRoom(room) : null;
            }
        }

        public Task<Room?> GetByIdAsync(string id, CancellationToken cancellationToken = default) =>
            Task.FromResult(GetSnapshot(id));

        public Task<IReadOnlyList<Room>> GetSimilarRoomsAsync(string roomId, decimal price, double area, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Room>>([]);

        public Task<(IReadOnlyList<Room> Items, int TotalCount)> SearchAsync(SearchRoomsQuery query, CancellationToken ct = default) =>
            Task.FromResult<(IReadOnlyList<Room>, int)>(([], 0));

        private static Room CloneRoom(Room source) =>
            new()
            {
                Id = source.Id,
                CampusId = source.CampusId,
                Title = source.Title,
                LandlordId = source.LandlordId,
                Status = source.Status,
                IsVerified = source.IsVerified,
                IsPublished = source.IsPublished,
                ModerationStatus = source.ModerationStatus,
                ModeratedBy = source.ModeratedBy,
                ModeratedAt = source.ModeratedAt,
                RejectionReason = source.RejectionReason,
                RemovalReason = source.RemovalReason,
                RemovedByAdminId = source.RemovedByAdminId,
                RemovedAtUtc = source.RemovedAtUtc,
                ConcurrencyToken = source.ConcurrencyToken,
                PendingSyncId = source.PendingSyncId
            };
    }

    private sealed class FakeModerationRepository : IRoomModerationRepository
    {
        private readonly FakeRoomRepository _roomRepo;

        public FakeModerationRepository(FakeRoomRepository roomRepo) => _roomRepo = roomRepo;

        public Task<(IReadOnlyList<Room> Items, int TotalCount)> GetPendingAsync(string? campusId, int page, int pageSize, bool descending, CancellationToken cancellationToken = default) =>
            Task.FromResult<(IReadOnlyList<Room>, int)>(([], 0));

        public Task<Room?> GetByIdForModerationAsync(string roomId, CancellationToken cancellationToken = default) =>
            _roomRepo.GetByIdAsync(roomId, cancellationToken);

        public Task SaveModerationAsync(Room room, CancellationToken cancellationToken = default)
        {
            room.PendingSyncId = Guid.NewGuid();
            _roomRepo.Upsert(room);
            return Task.CompletedTask;
        }
    }

    private sealed class NoOpProjectionSynchronizer : IRoomModerationProjectionSynchronizer
    {
        public Task<IReadOnlyList<string>> PublishApprovedAsync(Room room, Guid? syncId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task<IReadOnlyList<string>> HideRejectedAsync(Room room, Guid? syncId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task<IReadOnlyList<string>> HideRemovedAsync(Room room, Guid? syncId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task CompleteSyncAsync(string roomId, Guid? syncId, bool isPublication, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class NoOpCacheInvalidator : IRoomListingCacheInvalidator
    {
        public Task InvalidateCampusAsync(string campusId, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class FakeListingReportRepository : IListingReportRepository
    {
        private readonly List<ListingReport> _items = [];
        private readonly object _lock = new();

        public Func<Task>? OnBeforeAddAsync { get; set; }
        public Func<ListingReport, Task<ListingReport>>? OnAfterAddSimulateConcurrentDismissAsync { get; set; }

        public Task<ListingReport?> GetByIdAsync(string reportId, string roomId, CancellationToken cancellationToken = default)
        {
            lock (_lock)
            {
                var match = _items.FirstOrDefault(r => r.Id == reportId && r.RoomId == roomId);
                return Task.FromResult(match is null ? null : CloneReport(match));
            }
        }

        public Task<bool> HasActiveReportByUserAsync(string roomId, Guid reporterUserId, CancellationToken cancellationToken = default)
        {
            lock (_lock)
            {
                return Task.FromResult(_items.Any(r =>
                    r.RoomId == roomId &&
                    r.ReporterUserId == reporterUserId &&
                    r.Status is ReportStatus.Pending or ReportStatus.InReview));
            }
        }

        public async Task AddAsync(ListingReport report, CancellationToken cancellationToken = default)
        {
            if (OnBeforeAddAsync is not null)
            {
                await OnBeforeAddAsync();
            }

            lock (_lock)
            {
                report.UpdateETag(Guid.NewGuid().ToString("N"));
                _items.Add(CloneReport(report));
            }

            if (OnAfterAddSimulateConcurrentDismissAsync is not null)
            {
                var concurrentlyUpdated = await OnAfterAddSimulateConcurrentDismissAsync(CloneReport(report));
                lock (_lock)
                {
                    var idx = _items.FindIndex(r => r.Id == report.Id && r.RoomId == report.RoomId);
                    if (idx >= 0)
                    {
                        _items[idx] = CloneReport(concurrentlyUpdated);
                    }
                }

                // Mirror CosmosListingReportRepository.AddAsync read-back: copy only the new ETag onto
                // the stale in-memory Pending report instance.
                report.UpdateETag(concurrentlyUpdated.ETag);
            }
        }

        public Task UpdateAsync(ListingReport report, CancellationToken cancellationToken = default)
        {
            lock (_lock)
            {
                var idx = _items.FindIndex(r => r.Id == report.Id && r.RoomId == report.RoomId);
                if (idx >= 0)
                {
                    if (!string.IsNullOrEmpty(report.ETag) &&
                        !string.Equals(_items[idx].ETag, report.ETag, StringComparison.Ordinal))
                    {
                        throw new ConcurrencyConflictException("Concurrent report update.");
                    }

                    report.UpdateETag(Guid.NewGuid().ToString("N"));
                    _items[idx] = CloneReport(report);
                }
            }

            return Task.CompletedTask;
        }

        public Task<(IReadOnlyList<ListingReport> Items, int TotalCount)> GetModerationQueueAsync(
            ReportStatus? status,
            int page,
            int pageSize,
            CancellationToken cancellationToken = default)
        {
            lock (_lock)
            {
                var filtered = _items
                    .Where(r => !status.HasValue || r.Status == status.Value)
                    .OrderBy(r => r.CreatedAtUtc)
                    .Select(CloneReport)
                    .ToList();

                var paged = filtered.Skip((page - 1) * pageSize).Take(pageSize).ToList();
                return Task.FromResult<(IReadOnlyList<ListingReport>, int)>((paged, filtered.Count));
            }
        }

        public Task<IReadOnlyList<ListingReport>> GetOpenReportsByRoomIdAsync(
            string roomId,
            CancellationToken cancellationToken = default)
        {
            lock (_lock)
            {
                IReadOnlyList<ListingReport> open = _items
                    .Where(r => r.RoomId == roomId && r.Status is ReportStatus.Pending or ReportStatus.InReview)
                    .Select(CloneReport)
                    .ToList();
                return Task.FromResult(open);
            }
        }

        public Task<IReadOnlyList<string>> GetRoomIdsWithOpenReportsAsync(CancellationToken cancellationToken = default)
        {
            lock (_lock)
            {
                IReadOnlyList<string> roomIds = _items
                    .Where(r => r.Status is ReportStatus.Pending or ReportStatus.InReview)
                    .Select(r => r.RoomId)
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
                return Task.FromResult(roomIds);
            }
        }

        private static ListingReport CloneReport(ListingReport source) =>
            ListingReport.Rehydrate(
                source.Id,
                source.RoomId,
                source.RoomTitleSnapshot,
                source.RoomLandlordId,
                source.ReporterUserId,
                source.Reason,
                source.Note,
                source.Status,
                source.CreatedAtUtc,
                source.UpdatedAtUtc,
                source.ReviewedByUserId,
                source.ReviewedAtUtc,
                source.ResolutionNote,
                source.ETag);
    }
}
