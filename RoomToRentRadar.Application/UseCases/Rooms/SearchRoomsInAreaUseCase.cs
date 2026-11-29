using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Inbound.UseCases.Rooms;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Rooms;

/// <summary>
/// UC-06 (Draw an area on the map) / <c>operationId: searchRoomsInArea</c> / BR-SRCH-01, -03, -04, -07,
/// BR-LST-06. Order: validate → resolve campus → bounding box query → exact polygon and distance
/// filter → keep the 200 nearest → sort → map.
/// </summary>
public sealed class SearchRoomsInAreaUseCase : ISearchRoomsInAreaUseCase
{
    /// <summary>BR-SRCH-07: a map search returns at most this many cards.</summary>
    private const int MaxResults = 200;

    // About 1 cm. Rounding must never push a room on the border out of the SQL prefilter.
    private const double BoundingBoxPaddingDegrees = 1e-7;

    // BR-SRCH-04: "newest" is not offered inside a drawn area (US05 AC2).
    private static readonly string[] AllowedSorts = ["distance", "price_asc", "price_desc"];

    private readonly ICampusRepository _campusRepository;
    private readonly IRoomSearchReadModel _readModel;
    private readonly IPhotoStoragePort _photoStorage;

    public SearchRoomsInAreaUseCase(
        ICampusRepository campusRepository,
        IRoomSearchReadModel readModel,
        IPhotoStoragePort photoStorage)
    {
        ArgumentNullException.ThrowIfNull(campusRepository);
        ArgumentNullException.ThrowIfNull(readModel);
        ArgumentNullException.ThrowIfNull(photoStorage);
        _campusRepository = campusRepository;
        _readModel = readModel;
        _photoStorage = photoStorage;
    }

    public async Task<AreaSearchResultDto> ExecuteAsync(AreaSearchRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Every input rule runs before the first repository call.
        var sort = NormalizeSort(request.Sort);
        var roomTypes = NormalizeRoomTypes(request.RoomTypes);
        RoomSearchFilterRules.Validate(
            request.MinRentVnd,
            request.MaxRentVnd,
            request.MinAreaM2,
            request.MaxAreaM2,
            request.MaxDistanceKm);
        var polygon = ToPolygon(request.Polygon);

        var campus = await ResolveCampusAsync(request.CampusId, ct).ConfigureAwait(false);

        var filter = new RoomSearchQueryFilter(
            request.MinRentVnd,
            request.MaxRentVnd,
            request.MinAreaM2,
            request.MaxAreaM2,
            roomTypes,
            polygon.MinLatitude - BoundingBoxPaddingDegrees,
            polygon.MaxLatitude + BoundingBoxPaddingDegrees,
            polygon.MinLongitude - BoundingBoxPaddingDegrees,
            polygon.MaxLongitude + BoundingBoxPaddingDegrees);
        var candidates = await _readModel.QueryCandidatesAsync(filter, ct).ConfigureAwait(false) ?? [];

        var matches = new List<RankedRoom>();
        foreach (var candidate in candidates)
        {
            // Defence in depth (BR-LST-06): never trust the prefilter with visibility.
            if (candidate is null || candidate.Status != ListingStatus.Available || !candidate.IsVerified)
            {
                continue;
            }

            if (roomTypes is not null && !roomTypes.Contains(candidate.RoomType))
            {
                continue;
            }

            if (!PolygonContainment.Contains(polygon, candidate.Latitude, candidate.Longitude))
            {
                continue;
            }

            // BR-SRCH-03: distance is measured from the campus, not from the drawn area.
            var distanceKm = HaversineDistanceCalculator.CalculateDistanceKm(
                campus.Latitude, campus.Longitude, candidate.Latitude, candidate.Longitude);
            if (request.MaxDistanceKm.HasValue && distanceKm > request.MaxDistanceKm.Value)
            {
                continue;
            }

            matches.Add(new RankedRoom(candidate, distanceKm));
        }

        // UC-06 E2: the limit keeps the nearest rooms; the selected order applies to those.
        var nearest = matches
            .OrderBy(match => match.DistanceKm)
            .ThenBy(match => match.Candidate.Id, StringComparer.Ordinal)
            .Take(MaxResults);

        var items = Sort(nearest, sort)
            .Select(match => RoomMapper.ToCardDto(match.Candidate, campus, _photoStorage))
            .ToList();

        return new AreaSearchResultDto(items, matches.Count, Truncated: matches.Count > MaxResults);
    }

    /// <summary>Trimmed, then matched exactly and case-sensitively, like <c>searchRooms</c>.</summary>
    private static string NormalizeSort(string? sort)
    {
        var normalized = sort?.Trim();
        if (normalized is null || !AllowedSorts.Contains(normalized, StringComparer.Ordinal))
        {
            throw new DomainValidationException(
                "Invalid sort option. Allowed values for an area search: distance, price_asc, price_desc.",
                ProblemCodes.InvalidSortOption);
        }

        return normalized;
    }

    /// <summary>
    /// A JSON body can carry numbers that are no room type, and any number of repeats; each entry would
    /// become one SQL parameter, so the list is checked and de-duplicated. <c>null</c> means no filter.
    /// </summary>
    private static RoomType[]? NormalizeRoomTypes(IReadOnlyList<RoomType>? roomTypes)
    {
        if (roomTypes is not { Count: > 0 })
        {
            return null;
        }

        if (roomTypes.Any(type => !Enum.IsDefined(type)))
        {
            throw new DomainValidationException("Unknown room type.", ProblemCodes.ValidationFailed);
        }

        return roomTypes.Distinct().ToArray();
    }

    private static GeoPolygon ToPolygon(IReadOnlyList<GeoPointDto>? points)
    {
        // BR-SRCH-07: the count is checked first so an oversized list is never converted.
        if (points is null || points.Count is < GeoPolygon.MinVertices or > GeoPolygon.MaxVertices)
        {
            throw new DomainValidationException(
                $"A search area needs between {GeoPolygon.MinVertices} and {GeoPolygon.MaxVertices} points.",
                ProblemCodes.ValidationFailed);
        }

        if (points.Any(point => point is null))
        {
            throw new DomainValidationException(
                "A point of the search area is missing.", ProblemCodes.ValidationFailed);
        }

        return new GeoPolygon(points.Select(point => new GeoPoint(point.Latitude, point.Longitude)).ToArray());
    }

    private async Task<Campus> ResolveCampusAsync(string? campusId, CancellationToken ct)
    {
        // The contract requires campusId here, so there is no default campus.
        var trimmedId = campusId?.Trim();
        var campus = string.IsNullOrEmpty(trimmedId)
            ? null
            : await _campusRepository.GetByIdAsync(trimmedId, ct).ConfigureAwait(false);

        // The id is not echoed: the audit log stores this message and the body has no useful size limit.
        return campus ?? throw new DomainValidationException("Campus not found.", ProblemCodes.CampusNotFound);
    }

    /// <summary>BR-SRCH-04: primary key per sort option, ties always broken by <c>Id</c> (ordinal).</summary>
    private static IEnumerable<RankedRoom> Sort(IEnumerable<RankedRoom> matches, string sort)
    {
        var ordered = sort switch
        {
            "price_asc" => matches.OrderBy(match => match.Candidate.MonthlyRentVnd),
            "price_desc" => matches.OrderByDescending(match => match.Candidate.MonthlyRentVnd),
            _ => matches.OrderBy(match => match.DistanceKm)
        };

        return ordered.ThenBy(match => match.Candidate.Id, StringComparer.Ordinal);
    }

    private readonly record struct RankedRoom(RoomSearchCandidate Candidate, double DistanceKm);
}
