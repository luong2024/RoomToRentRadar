using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Api.Repositories;
using RoomToRentRadar.Api.Services.Concurrency;
using RoomToRentRadar.Api.Services.Mapping;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Services.Favourites;

/// <summary>
/// US06 / T06.1 — Quản lý danh sách yêu thích và đồng bộ theo tài khoản.
/// </summary>
public sealed class FavouriteService(
    IFavouriteRepository favouriteRepository,
    IListingRepository listingRepository) : IFavouriteService
{
    public async Task<ToggleFavouriteResponse> ToggleAsync(
        string userId,
        ToggleFavouriteRequest request,
        CancellationToken cancellationToken = default)
    {
        var normalizedUserId = NormalizeUserId(userId);
        if (request is null || string.IsNullOrWhiteSpace(request.ListingId))
        {
            throw new FavouriteValidationException("Mã phòng (listingId) không được để trống.");
        }

        var listingId = request.ListingId.Trim();
        var action = NormalizeAction(request.Action);

        return await WithUserLockAsync(normalizedUserId, async () =>
        {
            var doc = await LoadOrCreateDocumentAsync(normalizedUserId, cancellationToken);
            var existingIndex = FindIndex(doc.Items, listingId);
            var shouldBeFavourited = action switch
            {
                "add" => true,
                "remove" => false,
                _ => existingIndex < 0
            };

            return shouldBeFavourited
                ? await ApplyAddAsync(doc, listingId, existingIndex, cancellationToken)
                : await ApplyRemoveAsync(doc, listingId, existingIndex, cancellationToken);
        }, cancellationToken);
    }

    public async Task<FavouritesListResponse> GetFavouritesAsync(
        string userId,
        bool includeUnavailable = true,
        CancellationToken cancellationToken = default)
    {
        var normalizedUserId = NormalizeUserId(userId);
        var doc = await LoadOrCreateDocumentAsync(normalizedUserId, cancellationToken);
        var items = await HydrateItemsAsync(doc.Items, includeUnavailable, cancellationToken);

        return new FavouritesListResponse
        {
            UserId = doc.UserId,
            TotalCount = items.Count,
            SyncVersion = doc.SyncVersion,
            SyncedAt = doc.UpdatedAt,
            Items = items
        };
    }

    public async Task<SyncFavouritesResponse> SyncAsync(
        string userId,
        SyncFavouritesRequest request,
        CancellationToken cancellationToken = default)
    {
        var normalizedUserId = NormalizeUserId(userId);
        if (request is null)
        {
            throw new FavouriteValidationException("Dữ liệu đồng bộ không được để trống.");
        }

        var removedSet = request.RemovedListingIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var candidateIds = request.ListingIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Where(id => !removedSet.Contains(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return await WithUserLockAsync(normalizedUserId, async () =>
        {
            var doc = await LoadOrCreateDocumentAsync(normalizedUserId, cancellationToken);
            var removedCount = removedSet.Count > 0
                ? doc.Items.RemoveAll(item => removedSet.Contains(item.ListingId))
                : 0;

            var addedCount = 0;
            var skippedListingIds = new List<string>();
            var now = DateTimeOffset.UtcNow;

            foreach (var candidateId in candidateIds.Where(id => FindIndex(doc.Items, id) < 0))
            {
                var listing = await listingRepository.GetByIdAsync(candidateId, cancellationToken);
                if (listing is null)
                {
                    skippedListingIds.Add(candidateId);
                    continue;
                }

                if (FindIndex(doc.Items, listing.Id) >= 0)
                {
                    continue;
                }

                doc.Items.Add(new FavouriteRecord
                {
                    ListingId = listing.Id,
                    SavedRent = listing.Rent,
                    SavedAt = now
                });
                addedCount++;
            }

            if (addedCount > 0 || removedCount > 0)
            {
                doc.SyncVersion++;
                doc.UpdatedAt = now;
                doc = await favouriteRepository.SaveAsync(doc, cancellationToken);
            }

            var items = await HydrateItemsAsync(doc.Items, includeUnavailable: true, cancellationToken);
            return new SyncFavouritesResponse
            {
                UserId = doc.UserId,
                TotalCount = items.Count,
                AddedCount = addedCount,
                RemovedCount = removedCount,
                SkippedListingIds = skippedListingIds,
                SyncVersion = doc.SyncVersion,
                SyncedAt = doc.UpdatedAt,
                Items = items
            };
        }, cancellationToken);
    }

    private async Task<ToggleFavouriteResponse> ApplyAddAsync(
        UserFavouritesDocument doc,
        string listingId,
        int existingIndex,
        CancellationToken cancellationToken)
    {
        if (existingIndex >= 0)
        {
            var existingRecord = doc.Items[existingIndex];
            var existingListing = await listingRepository.GetByIdAsync(existingRecord.ListingId, cancellationToken);
            return FavouriteMapper.ToToggleResponse(
                doc,
                existingRecord.ListingId,
                isFavourited: true,
                actionApplied: "NoChange",
                existingListing?.Rent ?? existingRecord.SavedRent,
                existingListing?.Status ?? "Unavailable",
                FavouriteMapper.ToItemDto(existingRecord, existingListing));
        }

        var listing = await listingRepository.GetByIdAsync(listingId, cancellationToken)
            ?? throw new FavouriteListingNotFoundException(listingId);

        // Tránh trùng nếu người dùng gửi alias ID khác cho cùng phòng đã lưu.
        var canonicalIndex = FindIndex(doc.Items, listing.Id);
        if (canonicalIndex >= 0)
        {
            var existingRecord = doc.Items[canonicalIndex];
            return FavouriteMapper.ToToggleResponse(
                doc,
                existingRecord.ListingId,
                isFavourited: true,
                actionApplied: "NoChange",
                listing.Rent,
                listing.Status,
                FavouriteMapper.ToItemDto(existingRecord, listing));
        }

        var now = DateTimeOffset.UtcNow;
        var newRecord = new FavouriteRecord
        {
            ListingId = listing.Id,
            SavedRent = listing.Rent,
            SavedAt = now
        };

        doc.Items.Add(newRecord);
        doc.SyncVersion++;
        doc.UpdatedAt = now;
        var saved = await favouriteRepository.SaveAsync(doc, cancellationToken);

        return FavouriteMapper.ToToggleResponse(
            saved,
            newRecord.ListingId,
            isFavourited: true,
            actionApplied: "Added",
            listing.Rent,
            listing.Status,
            FavouriteMapper.ToItemDto(newRecord, listing));
    }

    private async Task<ToggleFavouriteResponse> ApplyRemoveAsync(
        UserFavouritesDocument doc,
        string listingId,
        int existingIndex,
        CancellationToken cancellationToken)
    {
        var liveListing = await listingRepository.GetByIdAsync(listingId, cancellationToken);
        if (existingIndex < 0 && liveListing is not null)
        {
            existingIndex = FindIndex(doc.Items, liveListing.Id);
        }

        if (existingIndex < 0)
        {
            return FavouriteMapper.ToToggleResponse(
                doc,
                liveListing?.Id ?? listingId,
                isFavourited: false,
                actionApplied: "NoChange",
                liveListing?.Rent,
                liveListing?.Status,
                item: null);
        }

        var removedId = doc.Items[existingIndex].ListingId;
        doc.Items.RemoveAt(existingIndex);
        doc.SyncVersion++;
        doc.UpdatedAt = DateTimeOffset.UtcNow;
        var saved = await favouriteRepository.SaveAsync(doc, cancellationToken);

        return FavouriteMapper.ToToggleResponse(
            saved,
            removedId,
            isFavourited: false,
            actionApplied: "Removed",
            liveListing?.Rent,
            liveListing?.Status,
            item: null);
    }

    private async Task<T> WithUserLockAsync<T>(string userId, Func<Task<T>> action, CancellationToken cancellationToken)
    {
        var gate = KeyedAsyncLock<IFavouriteRepository>.GetLock(favouriteRepository, userId);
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

    private async Task<UserFavouritesDocument> LoadOrCreateDocumentAsync(
        string normalizedUserId,
        CancellationToken cancellationToken) =>
        await favouriteRepository.GetByUserIdAsync(normalizedUserId, cancellationToken)
        ?? FavouriteMapper.CreateEmptyDocument(normalizedUserId, DateTimeOffset.UtcNow);

    private async Task<List<FavouriteItemDto>> HydrateItemsAsync(
        IEnumerable<FavouriteRecord> records,
        bool includeUnavailable,
        CancellationToken cancellationToken)
    {
        var hydrated = await Task.WhenAll(records
            .OrderByDescending(r => r.SavedAt)
            .Select(async record => FavouriteMapper.ToItemDto(
                record,
                await listingRepository.GetByIdAsync(record.ListingId, cancellationToken))));

        return hydrated
            .Where(dto => includeUnavailable || dto.IsAvailable)
            .ToList();
    }

    private static int FindIndex(List<FavouriteRecord> items, string listingId) =>
        items.FindIndex(item => string.Equals(item.ListingId, listingId, StringComparison.OrdinalIgnoreCase));

    private static string NormalizeUserId(string userId)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new FavouriteValidationException("UserId không được để trống.");
        }

        var trimmed = userId.Trim();
        return trimmed.Length > 100
            ? throw new FavouriteValidationException("UserId vượt quá độ dài cho phép (100 ký tự).")
            : trimmed;
    }

    private static string NormalizeAction(string? action) =>
        string.IsNullOrWhiteSpace(action)
            ? "toggle"
            : action.Trim().ToLowerInvariant() switch
            {
                "add" => "add",
                "remove" => "remove",
                "toggle" => "toggle",
                _ => throw new FavouriteValidationException(
                    $"Hành động '{action}' không hợp lệ. Chỉ chấp nhận 'Add', 'Remove' hoặc 'Toggle'.")
            };
}
