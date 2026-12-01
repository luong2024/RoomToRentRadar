using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Inbound.UseCases.Rooms;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Rooms;

/// <summary>
/// Computes turn-by-turn directions from an origin coordinate to a viewable room (US05, UC-18, BR-DIR-01..03, BR-LOC-02).
/// </summary>
public sealed class GetRoomDirectionsUseCase : IGetRoomDirectionsUseCase
{
    private const double MaxRoutingDistanceKm = 50.0;

    private readonly IRoomRepository _roomRepository;
    private readonly ICurrentUserContextPort _currentUserContext;
    private readonly IDirectionsPort _directionsPort;

    public GetRoomDirectionsUseCase(
        IRoomRepository roomRepository,
        ICurrentUserContextPort currentUserContext,
        IDirectionsPort directionsPort)
    {
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
        _currentUserContext = currentUserContext ?? throw new ArgumentNullException(nameof(currentUserContext));
        _directionsPort = directionsPort ?? throw new ArgumentNullException(nameof(directionsPort));
    }

    public async Task<DirectionsDto> ExecuteAsync(
        string roomId,
        DirectionsRequest request,
        CancellationToken ct = default)
    {
        if (request is null || request.Origin is null)
        {
            throw new DomainValidationException("Origin is required.", ProblemCodes.ValidationFailed);
        }

        // BR-LOC-02: never echo origin coordinates in error messages or logs.
        if (!IsValidLatitude(request.Origin.Latitude) || !IsValidLongitude(request.Origin.Longitude))
        {
            throw new DomainValidationException("Origin coordinates are out of range.", ProblemCodes.ValidationFailed);
        }

        // GUARDRAILS 1.5.1 / ADR-007: explicit whitelist for Motorbike and Walking only.
        if (request.Mode is not (TravelMode.Motorbike or TravelMode.Walking))
        {
            throw new DomainValidationException("Directions mode must be Motorbike or Walking.", ProblemCodes.ValidationFailed);
        }

        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new EntityNotFoundException(ProblemCodes.RoomNotFound, "Room ID is required.");
        }

        var room = await _roomRepository.GetByIdAsync(roomId.Trim(), ct).ConfigureAwait(false)
            ?? throw new EntityNotFoundException(ProblemCodes.RoomNotFound, $"Room with ID '{roomId}' was not found.");

        RoomQueryHelper.EnsureViewable(room, roomId, _currentUserContext);

        var straightLineKm = HaversineDistanceCalculator.CalculateDistanceKm(
            request.Origin.Latitude, request.Origin.Longitude, room.Latitude, room.Longitude);
        var straightLineMeters = Math.Max(
            0,
            (int)Math.Round(straightLineKm * 1000.0, MidpointRounding.AwayFromZero));

        // BR-DIR-03: skip routing service when straight-line distance exceeds 50 km.
        if (straightLineKm > MaxRoutingDistanceKm)
        {
            return Fallback(request.Mode, straightLineMeters);
        }

        var routed = await _directionsPort.GetDirectionsAsync(
            request.Origin.Latitude,
            request.Origin.Longitude,
            room.Latitude,
            room.Longitude,
            request.Mode,
            ct).ConfigureAwait(false);

        if (routed is null)
        {
            return Fallback(request.Mode, straightLineMeters);
        }

        var path = routed.Path
            .Select(point => new GeoPointDto(point.Latitude, point.Longitude))
            .ToList();
        var steps = routed.Steps
            .Select(step => new DirectionStepDto(
                step.Maneuver,
                step.StreetName,
                step.DistanceMeters,
                step.DurationSeconds,
                step.PathStartIndex,
                step.PathEndIndex,
                step.RoundaboutExit))
            .ToList();

        return new DirectionsDto(
            Mode: request.Mode,
            IsFallback: false,
            StraightLineMeters: straightLineMeters,
            DistanceMeters: routed.DistanceMeters,
            DurationSeconds: routed.DurationSeconds,
            Path: path,
            Steps: steps);
    }

    private static DirectionsDto Fallback(TravelMode mode, int straightLineMeters) =>
        new(
            Mode: mode,
            IsFallback: true,
            StraightLineMeters: straightLineMeters,
            DistanceMeters: 0,
            DurationSeconds: 0,
            Path: Array.Empty<GeoPointDto>(),
            Steps: Array.Empty<DirectionStepDto>());

    private static bool IsValidLatitude(double latitude) =>
        double.IsFinite(latitude) && latitude is >= -90.0 and <= 90.0;

    private static bool IsValidLongitude(double longitude) =>
        double.IsFinite(longitude) && longitude is >= -180.0 and <= 180.0;
}
