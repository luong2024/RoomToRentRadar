using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Api.Repositories;
using RoomToRentRadar.Api.Services.Concurrency;
using RoomToRentRadar.Api.Services.Mapping;
using RoomToRentRadar.Api.Services.Notifications;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Services.Moderation;

/// <summary>
/// US08 / T08.3 — Kiểm duyệt tin đăng và quản lý trạng thái tin của chủ trọ.
/// </summary>
public sealed class ListingModerationService(
    IListingRepository listingRepository,
    IModerationAuditRepository auditRepository,
    IVerifiedListingAlertQueue? alertQueue = null) : IListingModerationService
{
    private const string DefaultApprovalNote = "Đã kiểm duyệt và xác minh thông tin phòng trọ.";

    public async Task<ModerationQueueResponse> GetModerationQueueAsync(
        string? moderationStatus = null,
        string? campusId = null,
        CancellationToken cancellationToken = default)
    {
        var filter = NormalizeModerationFilter(moderationStatus);
        var activeListings = (await listingRepository.GetAllCanonicalAsync(cancellationToken))
            .Where(l => !IsStatus(l.Status, ListingAvailabilityStatus.Archived))
            .Where(l => string.IsNullOrWhiteSpace(campusId) || IsStatus(l.CampusId, campusId.Trim()))
            .ToList();

        var modCounts = CountByKey(activeListings, l => l.ModerationStatus);

        var filtered = string.Equals(filter, "All", StringComparison.OrdinalIgnoreCase)
            ? activeListings
            : activeListings.Where(l => IsStatus(l.ModerationStatus, filter));

        var ordered = (IsStatus(filter, ListingModerationStatus.PendingReview)
                ? filtered.OrderBy(l => l.UpdatedAt)
                : filtered.OrderByDescending(l => l.UpdatedAt))
            .ToList();

        var latestAudits = await auditRepository.GetLatestByListingIdsAsync(ordered.Select(l => l.Id), cancellationToken);

        return new ModerationQueueResponse
        {
            ModerationStatusFilter = filter,
            TotalCount = ordered.Count,
            PendingCount = modCounts.GetValueOrDefault(ListingModerationStatus.PendingReview),
            ApprovedCount = modCounts.GetValueOrDefault(ListingModerationStatus.Approved),
            RejectedCount = modCounts.GetValueOrDefault(ListingModerationStatus.Rejected),
            Items = ordered.Select(l => ModerationMapper.ToModerationItem(l, latestAudits.GetValueOrDefault(l.Id)?.Note)).ToList()
        };
    }

    public async Task<ModerationDecisionResponse> ModerateListingAsync(
        string listingId,
        string moderatorId,
        ModerationDecisionRequest request,
        CancellationToken cancellationToken = default)
    {
        var normalizedId = RequireNonEmpty(listingId, "Mã phòng (listingId) không được để trống.");
        var normalizedModeratorId = RequireNonEmpty(moderatorId, "Thiếu mã người kiểm duyệt.");
        if (request is null)
        {
            throw new ListingManagementValidationException("Dữ liệu kiểm duyệt không được để trống.");
        }

        var isApprove = ParseDecision(request.Decision);
        var note = request.Note?.Trim() ?? string.Empty;
        if (!isApprove && string.IsNullOrWhiteSpace(note))
        {
            throw new ListingManagementValidationException("Bắt buộc nhập lý do (note) khi từ chối tin đăng.");
        }

        return await WithListingLockAsync(normalizedId, async () =>
        {
            var listing = await RequireListingAsync(normalizedId, cancellationToken);
            if (IsStatus(listing.Status, ListingAvailabilityStatus.Archived))
            {
                throw new ListingManagementValidationException("Không thể kiểm duyệt tin đăng đã bị lưu trữ (Archived).");
            }

            var prevModStatus = listing.ModerationStatus;
            var prevStatus = listing.Status;
            var now = DateTimeOffset.UtcNow;

            if (isApprove)
            {
                listing.ModerationStatus = ListingModerationStatus.Approved;
                listing.IsVerified = true;
                if (IsStatus(listing.Status, ListingAvailabilityStatus.PendingReview)
                    || IsStatus(listing.Status, ListingAvailabilityStatus.Rejected))
                {
                    listing.Status = ListingAvailabilityStatus.Available;
                }

                if (string.IsNullOrWhiteSpace(note))
                {
                    note = DefaultApprovalNote;
                }
            }
            else
            {
                listing.ModerationStatus = ListingModerationStatus.Rejected;
                listing.IsVerified = false;
                listing.Status = ListingAvailabilityStatus.Rejected;
            }

            listing.UpdatedAt = now;
            await listingRepository.UpsertAsync(listing, cancellationToken);

            if (isApprove && alertQueue is not null)
            {
                await alertQueue.EnqueueVerifiedListingAsync(listing.Id, cancellationToken);
            }

            var auditEntry = new ModerationAuditDocument
            {
                Id = Guid.NewGuid().ToString("N"),
                ListingId = listing.Id,
                ModeratorId = normalizedModeratorId,
                Action = isApprove ? "Approve" : "Reject",
                PreviousModerationStatus = prevModStatus,
                NewModerationStatus = listing.ModerationStatus,
                PreviousStatus = prevStatus,
                NewStatus = listing.Status,
                Note = note,
                CreatedAt = now
            };
            await auditRepository.AddAsync(auditEntry, cancellationToken);

            return new ModerationDecisionResponse
            {
                ListingId = listing.Id,
                PreviousModerationStatus = prevModStatus,
                ModerationStatus = listing.ModerationStatus,
                Status = listing.Status,
                IsVerified = listing.IsVerified,
                Note = note,
                ModeratedAt = now,
                AuditLog = ModerationMapper.ToAuditDto(auditEntry)
            };
        }, cancellationToken);
    }

    public async Task<IReadOnlyList<ModerationAuditLogDto>> GetModerationHistoryAsync(
        string listingId,
        CancellationToken cancellationToken = default)
    {
        var normalizedId = RequireNonEmpty(listingId, "Mã phòng (listingId) không được để trống.");
        var listing = await RequireListingAsync(normalizedId, cancellationToken);
        var logs = await auditRepository.GetByListingIdAsync(listing.Id, cancellationToken);
        return logs.Select(ModerationMapper.ToAuditDto).ToList();
    }

    public async Task<LandlordListingsResponse> GetLandlordListingsAsync(
        string landlordId,
        string? status = null,
        string? moderationStatus = null,
        CancellationToken cancellationToken = default)
    {
        var normalizedLandlordId = RequireNonEmpty(landlordId, "Mã chủ trọ (landlordId) không được để trống.");
        var ownListings = (await listingRepository.GetAllCanonicalAsync(cancellationToken))
            .Where(l => IsStatus(l.Landlord.Id, normalizedLandlordId))
            .Where(l => !IsStatus(l.Status, ListingAvailabilityStatus.Archived))
            .ToList();

        var statusCounts = CountByKey(ownListings, l => l.Status);

        var ordered = ownListings
            .Where(l => string.IsNullOrWhiteSpace(status) || IsStatus(l.Status, status.Trim()))
            .Where(l => string.IsNullOrWhiteSpace(moderationStatus) || IsStatus(l.ModerationStatus, moderationStatus.Trim()))
            .OrderByDescending(l => l.UpdatedAt)
            .ToList();

        var latestAudits = await auditRepository.GetLatestByListingIdsAsync(ordered.Select(l => l.Id), cancellationToken);

        return new LandlordListingsResponse
        {
            LandlordId = normalizedLandlordId,
            TotalCount = ordered.Count,
            PendingReviewCount = statusCounts.GetValueOrDefault(ListingAvailabilityStatus.PendingReview),
            AvailableCount = statusCounts.GetValueOrDefault(ListingAvailabilityStatus.Available),
            RentedCount = statusCounts.GetValueOrDefault(ListingAvailabilityStatus.Rented),
            HiddenCount = statusCounts.GetValueOrDefault(ListingAvailabilityStatus.Hidden),
            RejectedCount = statusCounts.GetValueOrDefault(ListingAvailabilityStatus.Rejected),
            Items = ordered.Select(l => ModerationMapper.ToModerationItem(l, latestAudits.GetValueOrDefault(l.Id)?.Note)).ToList()
        };
    }

    public async Task<UpdateListingAvailabilityResponse> UpdateLandlordAvailabilityAsync(
        string listingId,
        string landlordId,
        UpdateListingAvailabilityRequest request,
        CancellationToken cancellationToken = default)
    {
        var normalizedId = RequireNonEmpty(listingId, "Mã phòng (listingId) không được để trống.");
        var normalizedLandlordId = RequireNonEmpty(landlordId, "Mã chủ trọ (landlordId) không được để trống.");
        if (request is null || string.IsNullOrWhiteSpace(request.Status))
        {
            throw new ListingManagementValidationException("Trạng thái mới (status) không được để trống.");
        }

        var targetStatus = NormalizeLandlordTargetStatus(request.Status);

        return await WithListingLockAsync(normalizedId, async () =>
        {
            var listing = await RequireOwnedListingAsync(normalizedId, normalizedLandlordId, "chỉnh sửa", cancellationToken);
            if (IsStatus(listing.Status, ListingAvailabilityStatus.Archived))
            {
                throw new ListingManagementValidationException("Tin đăng đã bị xóa/lưu trữ, không thể đổi trạng thái.");
            }

            // US08 AC2: Chủ trọ không được tự chuyển phòng chưa duyệt sang Available.
            if (IsStatus(targetStatus, ListingAvailabilityStatus.Available)
                && (!listing.IsVerified || !IsStatus(listing.ModerationStatus, ListingModerationStatus.Approved)))
            {
                throw new ListingManagementValidationException(
                    "Phòng chưa được kiểm duyệt (Approved) nên chưa thể chuyển sang trạng thái Available.");
            }

            var prevStatus = listing.Status;
            listing.Status = targetStatus;
            listing.UpdatedAt = DateTimeOffset.UtcNow;
            await listingRepository.UpsertAsync(listing, cancellationToken);

            return new UpdateListingAvailabilityResponse
            {
                ListingId = listing.Id,
                LandlordId = listing.Landlord.Id,
                PreviousStatus = prevStatus,
                Status = listing.Status,
                ModerationStatus = listing.ModerationStatus,
                IsVerified = listing.IsVerified,
                UpdatedAt = listing.UpdatedAt
            };
        }, cancellationToken);
    }

    public async Task<ArchiveListingResponse> ArchiveLandlordListingAsync(
        string listingId,
        string landlordId,
        CancellationToken cancellationToken = default)
    {
        var normalizedId = RequireNonEmpty(listingId, "Mã phòng (listingId) không được để trống.");
        var normalizedLandlordId = RequireNonEmpty(landlordId, "Mã chủ trọ (landlordId) không được để trống.");

        return await WithListingLockAsync(normalizedId, async () =>
        {
            var listing = await RequireOwnedListingAsync(normalizedId, normalizedLandlordId, "xóa", cancellationToken);
            listing.Status = ListingAvailabilityStatus.Archived;
            listing.IsVerified = false;
            listing.UpdatedAt = DateTimeOffset.UtcNow;
            await listingRepository.UpsertAsync(listing, cancellationToken);

            return new ArchiveListingResponse
            {
                ListingId = listing.Id,
                LandlordId = listing.Landlord.Id,
                Status = listing.Status,
                IsVerified = listing.IsVerified,
                ArchivedAt = listing.UpdatedAt
            };
        }, cancellationToken);
    }

    private async Task<T> WithListingLockAsync<T>(string listingId, Func<Task<T>> action, CancellationToken cancellationToken)
    {
        var gate = KeyedAsyncLock<IListingRepository>.GetLock(listingRepository, listingId);
        await gate.WaitAsync(cancellationToken);
        try
        {
            return await action();
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<ListingDocument> RequireListingAsync(string listingId, CancellationToken cancellationToken) =>
        await listingRepository.GetByIdAsync(listingId, cancellationToken)
            ?? throw new ListingManagementNotFoundException(listingId);

    private async Task<ListingDocument> RequireOwnedListingAsync(
        string listingId,
        string landlordId,
        string actionName,
        CancellationToken cancellationToken)
    {
        var listing = await RequireListingAsync(listingId, cancellationToken);
        if (!IsStatus(listing.Landlord.Id, landlordId))
        {
            throw new ListingManagementForbiddenException($"Bạn không có quyền {actionName} tin đăng '{listing.Id}'.");
        }

        return listing;
    }

    private static Dictionary<string, int> CountByKey(IEnumerable<ListingDocument> listings, Func<ListingDocument, string> selector) =>
        listings.GroupBy(selector, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

    private static bool IsStatus(string? left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static string RequireNonEmpty(string? value, string errorMessage) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new ListingManagementValidationException(errorMessage)
            : value.Trim();

    private static string NormalizeModerationFilter(string? moderationStatus) =>
        string.IsNullOrWhiteSpace(moderationStatus)
            ? ListingModerationStatus.PendingReview
            : moderationStatus.Trim().ToLowerInvariant() switch
            {
                "pending" or "pendingreview" => ListingModerationStatus.PendingReview,
                "approved" => ListingModerationStatus.Approved,
                "rejected" => ListingModerationStatus.Rejected,
                "all" => "All",
                _ => throw new ListingManagementValidationException(
                    $"Trạng thái lọc kiểm duyệt '{moderationStatus}' không hợp lệ. Chỉ chấp nhận PendingReview, Approved, Rejected hoặc All.")
            };

    private static bool ParseDecision(string? decision) =>
        string.IsNullOrWhiteSpace(decision)
            ? throw new ListingManagementValidationException("Quyết định kiểm duyệt (decision) không được để trống.")
            : decision.Trim().ToLowerInvariant() switch
            {
                "approve" or "approved" => true,
                "reject" or "rejected" => false,
                _ => throw new ListingManagementValidationException(
                    $"Quyết định '{decision}' không hợp lệ. Chỉ chấp nhận 'Approve' hoặc 'Reject'.")
            };

    private static string NormalizeLandlordTargetStatus(string status) =>
        status.Trim().ToLowerInvariant() switch
        {
            "available" => ListingAvailabilityStatus.Available,
            "rented" => ListingAvailabilityStatus.Rented,
            "hidden" => ListingAvailabilityStatus.Hidden,
            _ => throw new ListingManagementValidationException(
                $"Trạng thái '{status}' không hợp lệ. Chủ trọ chỉ được chuyển sang Available, Rented hoặc Hidden.")
        };
}
