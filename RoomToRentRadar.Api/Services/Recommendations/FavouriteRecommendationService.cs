using System.Globalization;
using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Api.Repositories;
using RoomToRentRadar.Api.Services.Mapping;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Services.Recommendations;

public interface IFavouriteRecommendationService
{
    Task<FavouriteRecommendationsResponse> GetRecommendationsAsync(
        string userId,
        int? limit = null,
        string? campusId = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// US13 / T13.2 — gợi ý 2–4 phòng đã xác minh, còn trống, khớp hồ sơ giá/khoảng cách suy ra từ các phòng
/// sinh viên đã lưu (US06). Chưa lưu phòng nào thì gợi ý các phòng gần trường nhất.
/// </summary>
public sealed class FavouriteRecommendationService(
    IFavouriteRepository favouriteRepository,
    IListingRepository listingRepository) : IFavouriteRecommendationService
{
    /// <summary>Nới khoảng giá ±15% quanh giá thấp nhất/cao nhất đã lưu.</summary>
    private const decimal RentTolerance = 0.15m;

    /// <summary>Nới khoảng cách thêm 25% so với phòng xa nhất đã lưu, tối thiểu 500 m.</summary>
    private const double DistanceTolerance = 1.25;
    private const double MinProfileDistanceMeters = 500;

    private const double PriceWeight = 45;
    private const double DistanceWeight = 35;
    private const double RoomTypeWeight = 20;

    public async Task<FavouriteRecommendationsResponse> GetRecommendationsAsync(
        string userId,
        int? limit = null,
        string? campusId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            throw RequestValidationException.For("userId", "UserId không được để trống.");
        }

        var normalizedUserId = userId.Trim();
        var take = RecommendationRules.ClampLimit(limit);

        var saved = await LoadSavedListingsAsync(normalizedUserId, cancellationToken);
        if (saved.Count == 0)
        {
            return await BuildColdStartAsync(normalizedUserId, take, CampusIds.OrDefault(campusId), cancellationToken);
        }

        var profile = BuildProfile(saved, campusId);
        var savedIds = saved.Select(s => s.Listing.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var candidates = await listingRepository.GetPublicListingsAsync(profile.CampusId, cancellationToken);

        var items = candidates
            .Where(l => !savedIds.Contains(l.Id))
            .Select(l => Score(l, profile))
            .OrderByDescending(r => r.MatchesProfile)
            .ThenByDescending(r => r.MatchScore)
            .ThenBy(r => r.Listing.DistanceMeters)
            .Take(take)
            .ToList();

        return new FavouriteRecommendationsResponse
        {
            UserId = normalizedUserId,
            BasedOnFavourites = true,
            SavedCount = saved.Count,
            Profile = profile,
            Items = items,
            Message = items.Count == 0
                ? "Chưa có phòng mới nào phù hợp với các phòng bạn đã lưu."
                : $"Gợi ý dựa trên {saved.Count} phòng bạn đã lưu."
        };
    }

    private async Task<List<(ListingDocument Listing, decimal SavedRent)>> LoadSavedListingsAsync(
        string userId,
        CancellationToken cancellationToken)
    {
        var doc = await favouriteRepository.GetByUserIdAsync(userId, cancellationToken);
        if (doc is null || doc.Items.Count == 0)
        {
            return [];
        }

        var result = new List<(ListingDocument, decimal)>(doc.Items.Count);
        foreach (var item in doc.Items)
        {
            var listing = await listingRepository.GetByIdAsync(item.ListingId, cancellationToken);
            if (listing is not null)
            {
                // Giá lúc lưu phản ánh mức sinh viên sẵn sàng trả; fallback giá hiện tại nếu bản ghi cũ chưa có.
                result.Add((listing, item.SavedRent > 0 ? item.SavedRent : listing.Rent));
            }
        }

        return result;
    }

    private async Task<FavouriteRecommendationsResponse> BuildColdStartAsync(
        string userId,
        int take,
        string campusId,
        CancellationToken cancellationToken)
    {
        var candidates = await listingRepository.GetPublicListingsAsync(campusId, cancellationToken);
        var items = candidates
            .OrderBy(l => l.DistanceMeters)
            .ThenBy(l => l.Rent)
            .Take(take)
            .Select(l => new RecommendedListingDto
            {
                Listing = ListingCardMapper.ToCard(l),
                MatchScore = 0,
                MatchesProfile = false,
                Reasons = [$"Gần trường ({FormatDistance(l.DistanceMeters)})"]
            })
            .ToList();

        return new FavouriteRecommendationsResponse
        {
            UserId = userId,
            BasedOnFavourites = false,
            SavedCount = 0,
            Profile = null,
            Items = items,
            Message = "Bạn chưa lưu phòng nào — đây là các phòng gần trường nhất."
        };
    }

    private static RecommendationProfileDto BuildProfile(
        IReadOnlyList<(ListingDocument Listing, decimal SavedRent)> saved,
        string? requestedCampusId)
    {
        var rents = saved.Select(s => s.SavedRent).ToList();
        var campus = string.IsNullOrWhiteSpace(requestedCampusId)
            ? saved
                .GroupBy(s => s.Listing.CampusId, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Count())
                .Select(g => g.Key)
                .First()
            : requestedCampusId.Trim();

        return new RecommendationProfileDto
        {
            CampusId = campus,
            MinRent = RoundToThousand(rents.Min() * (1 - RentTolerance)),
            MaxRent = RoundToThousand(rents.Max() * (1 + RentTolerance)),
            TargetRent = RoundToThousand(rents.Average()),
            MaxDistanceMeters = Math.Max(
                MinProfileDistanceMeters,
                Math.Round(saved.Max(s => s.Listing.DistanceMeters) * DistanceTolerance)),
            RoomTypes = saved
                .Select(s => s.Listing.RoomType)
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList()
        };
    }

    /// <summary>Điểm 0–100: giá gần mức trung bình đã lưu (45) + gần trường trong ngưỡng (35) + cùng loại phòng (20).</summary>
    private static RecommendedListingDto Score(ListingDocument listing, RecommendationProfileDto profile)
    {
        var reasons = new List<string>();

        var inRentRange = listing.Rent >= profile.MinRent && listing.Rent <= profile.MaxRent;
        var rentGap = (double)Math.Abs(listing.Rent - profile.TargetRent);
        var rentSpan = Math.Max(1, (double)(profile.MaxRent - profile.MinRent));
        var priceScore = PriceWeight * Math.Max(0, 1 - (rentGap / rentSpan));
        if (inRentRange)
        {
            reasons.Add($"Giá {FormatVnd(listing.Rent)} nằm trong khoảng bạn hay lưu ({FormatVnd(profile.MinRent)} – {FormatVnd(profile.MaxRent)})");
        }

        var withinDistance = listing.DistanceMeters <= profile.MaxDistanceMeters;
        var distanceRatio = listing.DistanceMeters / profile.MaxDistanceMeters;
        var distanceScore = withinDistance
            ? DistanceWeight * (1 - (0.5 * distanceRatio))
            : DistanceWeight * 0.5 * Math.Max(0, 2 - distanceRatio);
        if (withinDistance)
        {
            reasons.Add($"Cách trường {FormatDistance(listing.DistanceMeters)} (trong phạm vi {FormatDistance(profile.MaxDistanceMeters)})");
        }

        var sameRoomType = profile.RoomTypes.Contains(listing.RoomType, StringComparer.OrdinalIgnoreCase);
        if (sameRoomType)
        {
            reasons.Add($"Cùng loại phòng {listing.RoomType} bạn đã lưu");
        }

        return new RecommendedListingDto
        {
            Listing = ListingCardMapper.ToCard(listing),
            MatchScore = Math.Round(priceScore + distanceScore + (sameRoomType ? RoomTypeWeight : 0), 1),
            MatchesProfile = inRentRange || withinDistance,
            Reasons = reasons
        };
    }

    private static decimal RoundToThousand(decimal value) => Math.Round(value / 1000m) * 1000m;

    private static string FormatVnd(decimal value) =>
        value.ToString("#,0", CultureInfo.InvariantCulture).Replace(',', '.') + " đ";

    private static string FormatDistance(double meters) =>
        meters >= 1000
            ? (meters / 1000).ToString("0.#", CultureInfo.InvariantCulture).Replace('.', ',') + " km"
            : $"{Math.Round(meters).ToString(CultureInfo.InvariantCulture)} m";
}
