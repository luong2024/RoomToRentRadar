using System.Net;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Abstractions.Rooms;
using RoomToRentRadar.Client.Adapters.Mocks.SampleData;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Campuses;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadar.Client.Adapters.Mocks;

/// <summary>
/// Deterministic in-memory <see cref="IRoomGateway"/> for Debug builds (PLAN Q6/Q11, AC-4).
/// SearchRoomsAsync mirrors SearchRoomsUseCase (validation, campus resolution, filters, the four
/// sorts with Id tie-break, paging) over the seed-mirroring SampleRooms, so mock and real API
/// results are identical — guarded by MockSeedDriftTests and MockVsRealApiParityTests.
/// </summary>
public sealed class MockRoomGateway :
    IRoomGateway,
    IRoomSearchGateway,
    IRoomDetailGateway,
    IRoomComparisonGateway,
    IRoomTravelTimesGateway
{

    // Mirrors the Rented demo seed row (seed-da-thue in RoomSeedData) for SCR-ROOM-01-UNAVAILABLE preview without polluting SampleRooms.All.
    private static readonly SampleRoom RentedSeedRoom = new(
        "seed-da-thue", "Nhà trọ đã thuê",
        "Phòng đã cho thuê, chủ nhà chưa cập nhật trạng thái.",
        RoomType.BoardingRoom, 1_400_000L, 1_400_000L, 17d, 2, Furnishing.Basic, new DateOnly(2026, 11, 1),
        "Tổ 9", "Quyết Thắng", "TP. Thái Nguyên", 21.5862, 105.8072,
        3_500L, 50_000L, WaterPriceUnit.PerPerson, 100_000L, 50_000L, null,
        true, new DateTime(2026, 11, 1, 8, 36, 0, DateTimeKind.Utc), new DateTime(2026, 11, 1, 8, 6, 0, DateTimeKind.Utc));

    public Task<PagedResult<RoomCardDto>> SearchRoomsAsync(RoomSearchRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var sort = NormalizeSort(request.Sort);
        ValidateFilters(request.MinRentVnd, request.MaxRentVnd, request.MinAreaM2, request.MaxAreaM2, request.MaxDistanceKm);
        var campus = ResolveCampus(request.CampusId);
        var pageNumber = request.PageNumber < 1 ? 1 : request.PageNumber;
        var pageSize = Math.Clamp(request.PageSize, 1, RoomSearchRequest.MaxPageSize);

        var ranked = RankRooms(campus, request, sort);
        var items = BuildPage(ranked, pageNumber, pageSize);
        return Task.FromResult(new PagedResult<RoomCardDto>(items, ranked.Count, pageNumber, pageSize));
    }

    public Task<AreaSearchResultDto> SearchRoomsInAreaAsync(AreaSearchRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var sort = NormalizeSort(request.Sort);
        ValidateFilters(request.MinRentVnd, request.MaxRentVnd, request.MinAreaM2, request.MaxAreaM2, request.MaxDistanceKm);
        var campus = ResolveCampus(request.CampusId);
        var criteria = new RoomSearchRequest(
            request.CampusId, request.MinRentVnd, request.MaxRentVnd, request.MinAreaM2, request.MaxAreaM2,
            request.RoomTypes, request.MaxDistanceKm, sort);
        var items = RankRooms(campus, criteria, sort)
            .Where(match => Contains(request.Polygon, match.Room.Latitude, match.Room.Longitude))
            .Select(ToCard)
            .ToList();
        return Task.FromResult(new AreaSearchResultDto(items, items.Count, false));
    }

    public Task<ComparisonDto> CompareRoomsAsync(IReadOnlyList<string> roomIds, string? campusId = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(roomIds);
        if (roomIds.Count is < 2 or > 3)
        {
            throw new ApiException(
                "Comparison requires between 2 and 3 room IDs.",
                HttpStatusCode.BadRequest,
                ProblemCodes.ValidationFailed);
        }

        var normalized = new List<string>(roomIds.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rawId in roomIds)
        {
            if (string.IsNullOrWhiteSpace(rawId))
            {
                throw new ApiException(
                    "Room IDs cannot be empty or whitespace.",
                    HttpStatusCode.BadRequest,
                    ProblemCodes.ValidationFailed);
            }

            var trimmed = rawId.Trim();
            if (!seen.Add(trimmed))
            {
                throw new ApiException(
                    $"Duplicate room ID '{trimmed}' is not allowed in comparison.",
                    HttpStatusCode.BadRequest,
                    ProblemCodes.ValidationFailed);
            }

            normalized.Add(trimmed);
        }

        var campus = ResolveCampus(campusId);
        var rooms = normalized.Select(id =>
        {
            var (room, status) = FindDetailRoom(id);
            // BR-CPR-04: the same pure domain calculator as the API, so the additive value metrics mirror
            // the real endpoint exactly (RentedSeedRoom included).
            var metrics = RoomValueMetricsCalculator.Calculate(
                room.MonthlyRentVnd,
                room.DepositVnd,
                room.AreaM2,
                room.ElectricityPriceVndPerKwh,
                room.WaterPriceVnd,
                room.WaterPriceUnit,
                room.InternetFeeVnd,
                room.ParkingFeeVnd,
                room.OtherFeesNote);
            return new CompareRoomDto(
                room.Id, room.Title, PhotosFor(room).FirstOrDefault()?.ThumbUrl, status, room.MonthlyRentVnd, room.DepositVnd,
                room.AreaM2, room.RoomType, Distance(campus, room), AmenitiesFor(room),
                SafetyScore(room), room.IsSafetyVerified, metrics.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd,
                ToCompareRoomValueMetricsDto(metrics));
        }).ToList();
        return Task.FromResult(new ComparisonDto(campus.Id, rooms));
    }

    public Task<RoomDetailDto> GetRoomDetailAsync(string roomId, string? campusId = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        var (room, status) = FindDetailRoom(roomId);
        var campus = ResolveCampus(campusId);
        var detail = new RoomDetailDto(
            room.Id, room.Title, room.Description, room.RoomType, status, true,
            room.MonthlyRentVnd, room.DepositVnd, room.AreaM2, room.MaxOccupants, room.Furnishing, room.AvailableFrom,
            new AddressDto(room.AddressLine, room.Ward, room.District),
            new GeoPointDto(room.Latitude, room.Longitude),
            Distance(campus, room),
            new UtilitiesView(
                room.ElectricityPriceVndPerKwh, room.WaterPriceVnd, room.WaterPriceUnit,
                room.InternetFeeVnd, room.ParkingFeeVnd, room.OtherFeesNote, EstimatedMonthlyTotal(room)),
            AmenitiesFor(room),
            new SafetyDto(
                SafetyScore(room),
                room.IsSafetyVerified,
                SafetyFeaturesFor(room)),
            HouseRulesFor(room),
            PhotosFor(room),
            new LandlordContactDto("seed-landlord", "Seed Landlord", true,
                new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc), null, null),
            false,
            room.PublishedAtUtc,
            room.LastUpdatedAtUtc);
        return Task.FromResult(detail);
    }

    public Task<IReadOnlyList<RoomCardDto>> GetSimilarRoomsAsync(string roomId, string? campusId = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        var (room, _) = FindDetailRoom(roomId);
        var campus = ResolveCampus(campusId);
        var similar = SampleRooms.All
            .Where(candidate => candidate.Id != room.Id)
            .Select(candidate => new RankedRoom(candidate, Distance(campus, candidate)))
            .OrderBy(match => match.Room.RoomType == room.RoomType ? 0 : 1)
            .ThenBy(match => match.DistanceKm)
            .ThenBy(match => match.Room.Id, StringComparer.Ordinal)
            .Take(4)
            .Select(ToCard)
            .ToList();
        return Task.FromResult<IReadOnlyList<RoomCardDto>>(similar);
    }

    public Task<TravelTimesDto> GetRoomTravelTimesAsync(string roomId, string? campusId = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        var (room, _) = FindDetailRoom(roomId);
        var campus = ResolveCampus(campusId);
        var straightKm = Distance(campus, room);
        var (drivingMeters, drivingSeconds, walkingMeters, walkingSeconds) =
            TravelTimeEstimator.EstimateRoadLegs(straightKm);
        var busSeconds = TravelTimeEstimator.EstimateBusDurationSeconds(drivingSeconds);

        var items = new List<TravelTimeItemDto>
        {
            new(TravelMode.Motorbike, drivingMeters, drivingSeconds, IsEstimate: false),
            new(TravelMode.Bus, drivingMeters, busSeconds, IsEstimate: true),
            new(TravelMode.Walking, walkingMeters, walkingSeconds, IsEstimate: false)
        };
        return Task.FromResult(new TravelTimesDto(campus.Id, straightKm, IsFallback: false, items));
    }

    private static List<RankedRoom> RankRooms(CampusDto campus, RoomSearchRequest request, string sort)
    {
        var matches = new List<RankedRoom>();
        foreach (var room in SampleRooms.All)
        {
            if (request.MinRentVnd is { } minRent && room.MonthlyRentVnd < minRent)
            {
                continue;
            }

            if (request.MaxRentVnd is { } maxRent && room.MonthlyRentVnd > maxRent)
            {
                continue;
            }

            if (request.MinAreaM2 is { } minArea && room.AreaM2 < minArea)
            {
                continue;
            }

            if (request.MaxAreaM2 is { } maxArea && room.AreaM2 > maxArea)
            {
                continue;
            }

            if (request.RoomTypes is { Count: > 0 } roomTypes && !roomTypes.Contains(room.RoomType))
            {
                continue;
            }

            var distanceKm = Distance(campus, room);
            if (!double.IsFinite(distanceKm))
            {
                continue;
            }

            if (request.MaxDistanceKm is { } maxDistance && distanceKm > maxDistance)
            {
                continue;
            }

            matches.Add(new RankedRoom(room, distanceKm));
        }

        IOrderedEnumerable<RankedRoom> ordered = sort switch
        {
            "price_asc" => matches.OrderBy(match => match.Room.MonthlyRentVnd),
            "price_desc" => matches.OrderByDescending(match => match.Room.MonthlyRentVnd),
            "newest" => matches.OrderByDescending(match => match.Room.PublishedAtUtc),
            _ => matches.OrderBy(match => match.DistanceKm)
        };
        return ordered.ThenBy(match => match.Room.Id, StringComparer.Ordinal).ToList();
    }

    private static IReadOnlyList<RoomCardDto> BuildPage(List<RankedRoom> ordered, int pageNumber, int pageSize)
    {
        var skip = (long)(pageNumber - 1) * pageSize;
        if (skip >= ordered.Count)
        {
            return Array.Empty<RoomCardDto>();
        }

        return ordered.Skip((int)skip).Take(pageSize).Select(ToCard).ToList();
    }

    private static RoomCardDto ToCard(RankedRoom match) => new(
        match.Room.Id, match.Room.Title, match.Room.MonthlyRentVnd, match.Room.AreaM2, match.Room.RoomType,
        match.DistanceKm, true, ListingStatus.Available, null, match.Room.Latitude, match.Room.Longitude,
        match.Room.PublishedAtUtc, false, match.Room.Furnishing);

    // Ruling 21: only null means the default sort; "" / blanks / wrong case are INVALID_SORT_OPTION.
    private static string NormalizeSort(string? sort)
    {
        if (sort is null)
        {
            return RoomSearchRequest.DefaultSort;
        }

        var normalized = sort.Trim();
        if (!RoomSearchRequest.AllowedSorts.Contains(normalized, StringComparer.Ordinal))
        {
            throw new ApiException(
                "Invalid sort option. Allowed values: distance, price_asc, price_desc, newest.",
                HttpStatusCode.BadRequest, ProblemCodes.InvalidSortOption);
        }

        return normalized;
    }

    private static void ValidateFilters(long? minRent, long? maxRent, double? minArea, double? maxArea, double? maxDistance)
    {
        if (minRent is < 0 || maxRent is < 0)
        {
            throw new ApiException("Rent filters cannot be negative.", HttpStatusCode.BadRequest, ProblemCodes.InvalidPriceRange);
        }

        if (minRent.HasValue && maxRent.HasValue && minRent.Value > maxRent.Value)
        {
            throw new ApiException("MinRentVnd cannot be greater than MaxRentVnd.", HttpStatusCode.BadRequest, ProblemCodes.InvalidPriceRange);
        }

        if ((minArea.HasValue && (!double.IsFinite(minArea.Value) || minArea.Value < 0))
            || (maxArea.HasValue && (!double.IsFinite(maxArea.Value) || maxArea.Value < 0)))
        {
            throw new ApiException("Area filters must be finite numbers greater than or equal to 0.", HttpStatusCode.BadRequest, ProblemCodes.InvalidAreaRange);
        }

        if (minArea.HasValue && maxArea.HasValue && minArea.Value > maxArea.Value)
        {
            throw new ApiException("MinAreaM2 cannot be greater than MaxAreaM2.", HttpStatusCode.BadRequest, ProblemCodes.InvalidAreaRange);
        }

        if (maxDistance.HasValue
            && (!double.IsFinite(maxDistance.Value)
                || maxDistance.Value < RoomSearchRequest.MinDistanceKm
                || maxDistance.Value > RoomSearchRequest.MaxDistanceKmAllowed))
        {
            throw new ApiException(
                $"MaxDistanceKm must be between {RoomSearchRequest.MinDistanceKm} and {RoomSearchRequest.MaxDistanceKmAllowed} km.",
                HttpStatusCode.BadRequest, ProblemCodes.InvalidDistanceRange);
        }
    }

    private static CampusDto ResolveCampus(string? campusId)
    {
        if (string.IsNullOrWhiteSpace(campusId))
        {
            return SampleCampuses.Default;
        }

        var trimmed = campusId.Trim();
        return SampleCampuses.Find(trimmed)
            ?? throw new ApiException($"Campus with ID '{trimmed}' not found.", HttpStatusCode.BadRequest, ProblemCodes.CampusNotFound);
    }

    private static SampleRoom FindRoom(string roomId) =>
        SampleRooms.Find(roomId)
            ?? throw new ApiException($"Room with ID '{roomId}' not found.", HttpStatusCode.NotFound, ProblemCodes.RoomNotFound);

    private static (SampleRoom Room, ListingStatus Status) FindDetailRoom(string roomId) =>
        string.Equals(roomId.Trim(), RentedSeedRoom.Id, StringComparison.Ordinal)
            ? (RentedSeedRoom, ListingStatus.Rented)
            : (FindRoom(roomId), ListingStatus.Available);

    private static double Distance(CampusDto campus, SampleRoom room) =>
        HaversineDistanceCalculator.CalculateDistanceKm(campus.Latitude, campus.Longitude, room.Latitude, room.Longitude);

    private static IReadOnlyList<Amenity> AmenitiesFor(SampleRoom room)
    {
        var amenities = new List<Amenity>
        {
            Amenity.Wifi, Amenity.Bed, Amenity.Wardrobe, Amenity.Desk, Amenity.Window, Amenity.MotorbikeParking
        };
        if (room.Furnishing == Furnishing.Full)
        {
            amenities.AddRange([Amenity.AirConditioner, Amenity.WaterHeater, Amenity.Fridge]);
        }

        return amenities;
    }

    private static IReadOnlyList<SafetyFeature> SafetyFeaturesFor(SampleRoom room) => room.IsSafetyVerified
        ? [SafetyFeature.Cctv, SafetyFeature.SecureEntrance, SafetyFeature.WellLitAccess]
        : [SafetyFeature.SecureEntrance];

    private static int SafetyScore(SampleRoom room) => SafetyFeaturesFor(room).Count;

    private static HouseRulesDto HouseRulesFor(SampleRoom room) => new(
        QuietHoursStart: "22:00",
        QuietHoursEnd: "06:00",
        CurfewTime: "23:00",
        GuestPolicy: GuestPolicy.DaytimeOnly,
        GuestPolicyNote: "Báo trước cho chủ nhà khi có khách",
        CookingPolicy: room.RoomType == RoomType.Dormitory ? CookingPolicy.SharedKitchenOnly : CookingPolicy.Allowed,
        ParkingAvailable: true,
        ParkingRules: "Khu vực để xe tầng 1 có camera giám sát",
        PetsAllowed: false,
        SmokingAllowed: false,
        OtherRules: "Giữ vệ sinh chung",
        VersionNumber: 1,
        UpdatedAtUtc: room.PublishedAtUtc
    );

    private static IReadOnlyList<PhotoDto> PhotosFor(SampleRoom room) =>
    [
        new(
            $"{room.Id}-photo-1",
            PhotoKind.Standard,
            "https://images.unsplash.com/photo-1522708323590-d24dbb6b0267?auto=format&fit=crop&w=400&q=70",
            "https://images.unsplash.com/photo-1522708323590-d24dbb6b0267?auto=format&fit=crop&w=800&q=80",
            "https://images.unsplash.com/photo-1522708323590-d24dbb6b0267?auto=format&fit=crop&w=1600&q=85",
            1600, 1200, 0),
        new(
            $"{room.Id}-photo-2",
            PhotoKind.Standard,
            "https://images.unsplash.com/photo-1502672260266-1c1ef2d93688?auto=format&fit=crop&w=400&q=70",
            "https://images.unsplash.com/photo-1502672260266-1c1ef2d93688?auto=format&fit=crop&w=800&q=80",
            "https://images.unsplash.com/photo-1502672260266-1c1ef2d93688?auto=format&fit=crop&w=1600&q=85",
            1600, 1200, 1),
        new(
            $"{room.Id}-photo-3",
            PhotoKind.Panorama,
            "https://images.unsplash.com/photo-1560448204-e02f11c3d0e2?auto=format&fit=crop&w=400&q=70",
            "https://images.unsplash.com/photo-1560448204-e02f11c3d0e2?auto=format&fit=crop&w=800&q=80",
            "https://images.unsplash.com/photo-1560448204-e02f11c3d0e2?auto=format&fit=crop&w=1600&q=85",
            2048, 1024, 2)
    ];

    // BR-LST-03: estimated monthly total = rent + 100 kWh electricity + water (4 m³, 1 × per person, or 0 if included) + internet + parking.
    private static long EstimatedMonthlyTotal(SampleRoom room) =>
        MonthlyCostCalculator.EstimateMonthlyTotalVnd(
            room.MonthlyRentVnd,
            room.ElectricityPriceVndPerKwh,
            room.WaterPriceVnd,
            room.WaterPriceUnit,
            room.InternetFeeVnd,
            room.ParkingFeeVnd);

    // BR-CPR-04: Client.Adapters cannot reference Application.Mappers, so this tiny field-by-field
    // mapping mirrors RoomMapper.ToCompareRoomValueMetricsDto on purpose.
    private static CompareRoomValueMetricsDto ToCompareRoomValueMetricsDto(RoomValueMetrics metrics)
    {
        var breakdown = metrics.MonthlyCostBreakdown;

        return new CompareRoomValueMetricsDto(
            RentPerM2Vnd: metrics.RentPerM2Vnd,
            EstimatedMonthlyCostPerM2Vnd: metrics.EstimatedMonthlyCostPerM2Vnd,
            EstimatedMoveInCostVnd: metrics.EstimatedMoveInCostVnd,
            MonthlyCostBreakdown: new MonthlyCostBreakdownDto(
                MonthlyRentVnd: breakdown.MonthlyRentVnd,
                ElectricityPriceVndPerKwh: breakdown.ElectricityPriceVndPerKwh,
                AssumedElectricityKwh: breakdown.AssumedElectricityKwh,
                EstimatedElectricityVnd: breakdown.EstimatedElectricityVnd,
                WaterPriceVnd: breakdown.WaterPriceVnd,
                WaterPriceUnit: breakdown.WaterPriceUnit,
                AssumedWaterCubicMeters: breakdown.AssumedWaterCubicMeters,
                EstimatedWaterVnd: breakdown.EstimatedWaterVnd,
                InternetFeeVnd: breakdown.InternetFeeVnd,
                ParkingFeeVnd: breakdown.ParkingFeeVnd,
                OtherFeesNote: breakdown.OtherFeesNote,
                HasOtherFeesNote: breakdown.HasOtherFeesNote,
                IsUtilityPricingComplete: breakdown.IsUtilityPricingComplete,
                EstimatedMonthlyTotalVnd: breakdown.EstimatedMonthlyTotalVnd));
    }

    private static bool Contains(IReadOnlyList<GeoPointDto> polygon, double latitude, double longitude)
    {
        if (polygon.Count < 3)
        {
            return false;
        }

        var inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            var current = polygon[i];
            var previous = polygon[j];
            if (current.Longitude > longitude != previous.Longitude > longitude
                && latitude < (previous.Latitude - current.Latitude) * (longitude - current.Longitude)
                    / (previous.Longitude - current.Longitude) + current.Latitude)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    private readonly record struct RankedRoom(SampleRoom Room, double DistanceKm);
}