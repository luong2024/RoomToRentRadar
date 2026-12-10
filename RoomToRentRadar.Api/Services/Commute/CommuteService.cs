using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Api.Repositories;
using RoomToRentRadar.Api.Services.Landlord;
using RoomToRentRadar.Api.Services.Mapping;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Services.Commute;

public interface ICommuteService
{
    /// <summary>Thời gian di chuyển xe máy / xe buýt / đi bộ từ phòng tới campus.</summary>
    /// <returns>null nếu không tìm thấy tin đăng hoặc tin không hiển thị công khai (chưa duyệt / đã xóa).</returns>
    /// <exception cref="RequestValidationException">campusId không hợp lệ hoặc tin chưa có tọa độ.</exception>
    Task<CommuteEstimateDto?> GetEstimateAsync(string listingId, string? campusId, CancellationToken cancellationToken = default);
}

/// <summary>
/// US09 / T09.1 — AC1: thời gian xe máy, xe buýt, đi bộ tới campus đã chọn;
/// AC2: đổi campus bằng <c>campusId</c>; AC3: dịch vụ định tuyến lỗi =&gt; ước tính theo đường chim bay (Haversine).
/// </summary>
public sealed class CommuteService(
    IListingRepository listingRepository,
    IRoutingService routingService,
    ILogger<CommuteService> logger) : ICommuteService
{
    public async Task<CommuteEstimateDto?> GetEstimateAsync(
        string listingId,
        string? campusId,
        CancellationToken cancellationToken = default)
    {
        var campus = ResolveCampus(campusId);
        var listing = await listingRepository.GetByIdAsync(listingId, cancellationToken);
        if (listing is null || !listing.IsDetailVisible())
        {
            return null;
        }

        var roomPoint = ResolveRoomPoint(listing);
        var straightLineKm = Math.Round(CampusLocations.HaversineMeters(roomPoint, campus.Point) / 1000.0, 2);
        var route = await TryGetRouteAsync(listing.Id, roomPoint, campus, cancellationToken);

        return route is null
            ? BuildFallback(listing.Id, campus, straightLineKm)
            : BuildFromRoute(listing.Id, campus, route, straightLineKm);
    }

    private static CampusLocation ResolveCampus(string? campusId) =>
        CampusLocations.TryFind(CampusIds.OrDefault(campusId), out var campus)
            ? campus
            : throw RequestValidationException.For(
                "campusId",
                $"Không hỗ trợ cơ sở '{campusId}'. Chọn một trong: {string.Join(", ", CampusLocations.All.Select(c => c.Id))}.");

    private static double[] ResolveRoomPoint(ListingDocument listing) =>
        listing.Location.Coordinates is { Length: >= 2 } point
            ? point
            : throw RequestValidationException.For("listingId", "Tin đăng chưa có tọa độ để tính đường đi.");

    /// <summary>Lỗi mạng / quota / timeout từ nhà cung cấp không làm hỏng request — chuyển sang fallback.</summary>
    private async Task<RouteEstimate?> TryGetRouteAsync(
        string listingId,
        double[] roomPoint,
        CampusLocation campus,
        CancellationToken cancellationToken)
    {
        try
        {
            return await routingService.GetRouteAsync(
                GeoCoordinate.FromGeoJson(roomPoint),
                GeoCoordinate.FromGeoJson(campus.Point),
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Định tuyến lỗi cho {ListingId} -> {CampusId}; dùng khoảng cách đường chim bay.", listingId, campus.Id);
            return null;
        }
    }

    private static CommuteEstimateDto BuildFromRoute(string listingId, CampusLocation campus, RouteEstimate route, double straightLineKm) => new()
    {
        ListingId = listingId,
        CampusId = campus.Id,
        CampusName = campus.Name,
        MotorbikeMinutes = route.MotorbikeMinutes,
        BusMinutes = route.BusMinutes,
        WalkMinutes = route.WalkMinutes,
        RouteDistanceKm = route.RoadDistanceKm,
        IsFallbackStraightLine = false,
        StraightLineKm = straightLineKm
    };

    private static CommuteEstimateDto BuildFallback(string listingId, CampusLocation campus, double straightLineKm) => new()
    {
        ListingId = listingId,
        CampusId = campus.Id,
        CampusName = campus.Name,
        MotorbikeMinutes = TravelTimeEstimator.MotorbikeMinutes(straightLineKm),
        BusMinutes = TravelTimeEstimator.BusMinutes(straightLineKm),
        WalkMinutes = TravelTimeEstimator.WalkMinutes(straightLineKm),
        RouteDistanceKm = straightLineKm,
        IsFallbackStraightLine = true,
        StraightLineKm = straightLineKm
    };
}
