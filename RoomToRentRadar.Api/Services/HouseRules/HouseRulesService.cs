using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Api.Repositories;
using RoomToRentRadar.Api.Services.Concurrency;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Services.HouseRules;

/// <summary>
/// US11 / T11.1 — Quản lý và đánh phiên bản nội quy phòng trọ (Version &amp; UpdatedAt).
/// </summary>
public sealed class HouseRulesService(
    IListingRepository listingRepository,
    IHouseRulesHistoryRepository historyRepository,
    TimeProvider timeProvider) : IHouseRulesService
{
    public const int MaxRuleLength = 500;

    public async Task<HouseRulesResponseDto> GetByListingIdAsync(
        string listingId,
        CancellationToken cancellationToken = default)
    {
        var normalizedId = RequireNonEmpty(listingId, "Mã phòng (listingId) không được để trống.");
        var listing = await listingRepository.GetByIdAsync(normalizedId, cancellationToken)
            ?? throw new HouseRulesNotFoundException(normalizedId);

        var history = await historyRepository.GetByListingIdAsync(listing.Id, cancellationToken);
        return ToResponse(listing.Id, listing.HouseRules, history);
    }

    public async Task<HouseRulesResponseDto> UpdateHouseRulesAsync(
        string listingId,
        string landlordId,
        UpdateHouseRulesRequestDto request,
        CancellationToken cancellationToken = default)
    {
        var normalizedId = RequireNonEmpty(listingId, "Mã phòng (listingId) không được để trống.");
        var normalizedLandlordId = RequireNonEmpty(landlordId, "Mã chủ trọ (landlordId) không được để trống.");
        var validated = ValidateRequest(request);

        var gate = KeyedAsyncLock<IListingRepository>.GetLock(listingRepository, normalizedId);
        await gate.WaitAsync(cancellationToken);
        try
        {
            var listing = await listingRepository.GetByIdAsync(normalizedId, cancellationToken)
                ?? throw new HouseRulesNotFoundException(normalizedId);

            if (!string.Equals(listing.Landlord.Id, normalizedLandlordId, StringComparison.OrdinalIgnoreCase))
            {
                throw new HouseRulesForbiddenException(
                    $"Bạn không có quyền cập nhật nội quy cho tin đăng '{listing.Id}'.");
            }

            if (string.Equals(listing.Status, ListingAvailabilityStatus.Archived, StringComparison.OrdinalIgnoreCase))
            {
                throw new HouseRulesValidationException("Tin đăng đã bị lưu trữ (Archived), không thể cập nhật nội quy.");
            }

            var current = listing.HouseRules ?? new HouseRulesDocument();
            if (HasAnyRuleContent(current))
            {
                await historyRepository.AppendSnapshotAsync(listing.Id, current, cancellationToken);
            }

            var now = timeProvider.GetUtcNow();
            listing.HouseRules = new HouseRulesDocument
            {
                Version = Math.Max(1, current.Version) + 1,
                UpdatedAt = now,
                QuietHours = validated.QuietHours,
                GuestPolicy = validated.GuestPolicy,
                CookingRules = validated.CookingRules,
                ParkingRules = validated.ParkingRules
            };
            listing.UpdatedAt = now;

            await listingRepository.UpsertAsync(listing, cancellationToken);

            var history = await historyRepository.GetByListingIdAsync(listing.Id, cancellationToken);
            return ToResponse(listing.Id, listing.HouseRules, history);
        }
        finally
        {
            gate.Release();
        }
    }

    private static (string QuietHours, string GuestPolicy, string CookingRules, string ParkingRules) ValidateRequest(
        UpdateHouseRulesRequestDto? request)
    {
        if (request is null)
        {
            throw new HouseRulesValidationException("Dữ liệu nội quy không được để trống.");
        }

        var quietHours = NormalizeRule(request.QuietHours, "Giờ yên tĩnh (quietHours)");
        var guestPolicy = NormalizeRule(request.GuestPolicy, "Quy định tiếp khách (guestPolicy)");
        var cookingRules = NormalizeRule(request.CookingRules, "Quy định nấu ăn (cookingRules)");
        var parkingRules = NormalizeRule(request.ParkingRules, "Quy định để xe (parkingRules)");

        var fields = new[] { quietHours, guestPolicy, cookingRules, parkingRules };
        if (fields.All(string.IsNullOrWhiteSpace))
        {
            throw new HouseRulesValidationException("Cần nhập ít nhất một mục nội quy phòng trọ.");
        }

        return (quietHours, guestPolicy, cookingRules, parkingRules);
    }

    private static string NormalizeRule(string? value, string fieldLabel)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        return trimmed.Length > MaxRuleLength
            ? throw new HouseRulesValidationException($"{fieldLabel} không được vượt quá {MaxRuleLength} ký tự.")
            : trimmed;
    }

    private static bool HasAnyRuleContent(HouseRulesDocument rules) =>
        new[] { rules.QuietHours, rules.GuestPolicy, rules.CookingRules, rules.ParkingRules }
            .Any(x => !string.IsNullOrWhiteSpace(x));

    private static string RequireNonEmpty(string? value, string message) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new HouseRulesValidationException(message)
            : value.Trim();

    private static HouseRulesResponseDto ToResponse(
        string listingId,
        HouseRulesDocument current,
        IReadOnlyList<HouseRulesDocument> history) => new()
        {
            ListingId = listingId,
            Version = current.Version,
            UpdatedAt = current.UpdatedAt,
            QuietHours = current.QuietHours,
            GuestPolicy = current.GuestPolicy,
            CookingRules = current.CookingRules,
            ParkingRules = current.ParkingRules,
            History = history
                .OrderByDescending(h => h.Version)
                .Select(h => new HouseRulesVersionSnapshotDto
                {
                    Version = h.Version,
                    UpdatedAt = h.UpdatedAt,
                    QuietHours = h.QuietHours,
                    GuestPolicy = h.GuestPolicy,
                    CookingRules = h.CookingRules,
                    ParkingRules = h.ParkingRules
                })
                .ToList()
        };
}
