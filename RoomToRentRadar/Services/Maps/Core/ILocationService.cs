using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Services.Maps.Core;

public sealed record LocationReading(
    GeoPoint? Position,
    bool ServicesOff = false,
    double? AccuracyMeters = null,
    double? CourseDegrees = null);

public interface ILocationService
{
    Task<bool> IsGrantedAsync();

    Task<bool> IsPreciseGrantedAsync();

    Task<bool> RequestAsync();

    bool ShouldShowRationale();

    Task<LocationReading> GetCurrentAsync(CancellationToken ct = default);

    event EventHandler<GeoPoint>? PositionChanged;

    event EventHandler<LocationReading>? ReadingChanged;

    Task StartWatchingAsync(bool highAccuracy = false);

    void StopWatching();

    void OpenSettings(bool deviceLocation);
}
