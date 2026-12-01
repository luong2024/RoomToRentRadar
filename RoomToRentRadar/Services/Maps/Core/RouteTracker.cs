using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadar.Services.Maps.Core;

/// <summary>Snapshot produced by <see cref="RouteTracker"/> for the active guidance UI and map overlay.</summary>
public sealed record RouteProgress(
    GeoPoint SnappedPosition,
    int SegmentIndex,
    int RemainingDistanceMeters,
    int RemainingDurationSeconds,
    DirectionStepDto? CurrentTurnStep,
    int DistanceToNextTurnMeters,
    DirectionStepDto? FollowingStep,
    int FollowingStepDistanceMeters,
    bool IsOffRoute,
    bool HasArrived,
    bool IsReadingIgnored);

/// <summary>
/// Pure-C# route matcher and progress tracker enforcing BR-DIR-04:
/// 50 m accuracy gate, 50 m off-route x 3 readings, 30 m arrival, and loop-safe forward matching.
/// </summary>
public sealed class RouteTracker
{
    public const double ArrivedDistanceMeters = 30.0;
    public const double OffRouteDistanceMeters = 50.0;
    public const double MaxAccuracyMeters = 50.0;
    public const int OffRouteConsecutiveReadings = 3;

    private const double MetersPerDegreeLatitude = 110_574.0;
    private const double MetersPerDegreeLongitudeAtEquator = 111_320.0;
    private const double NearWindowMeters = 80.0;
    private const double MediumWindowMeters = 300.0;

    private readonly DirectionsDto _route;
    private readonly GeoPoint _destination;
    private readonly GeoPoint[] _path;
    private readonly double[] _cumulativeMeters;
    private readonly double _totalGeomMeters;
    private readonly double _distanceScale;

    private int _currentSegmentIndex;
    private double _lastAlongMeters;
    private int _offRouteStreak;
    private RouteProgress _lastProgress;

    public RouteTracker(DirectionsDto route, GeoPoint destination)
    {
        _route = route ?? throw new ArgumentNullException(nameof(route));
        _destination = destination;
        _path = route.Path.Count > 0
            ? route.Path.Select(p => new GeoPoint(p.Latitude, p.Longitude)).ToArray()
            : [destination];

        _cumulativeMeters = new double[_path.Length];
        for (var i = 1; i < _path.Length; i++)
        {
            _cumulativeMeters[i] = _cumulativeMeters[i - 1] + MapGeometry.DistanceMeters(_path[i - 1], _path[i]);
        }

        _totalGeomMeters = _cumulativeMeters[^1];
        _distanceScale = _totalGeomMeters > 0 ? route.DistanceMeters / _totalGeomMeters : 1.0;
        _lastProgress = BuildProgress(
            _path[0],
            segmentIndex: 0,
            alongMeters: 0,
            isOffRoute: false,
            hasArrived: false,
            isIgnored: false);
    }

    public RouteProgress Current => _lastProgress;

    public RouteProgress Update(GeoPoint position, double? accuracyMeters = null)
    {
        if (accuracyMeters is > MaxAccuracyMeters)
        {
            return _lastProgress with { IsReadingIgnored = true };
        }

        if (MapGeometry.DistanceMeters(position, _destination) <= ArrivedDistanceMeters)
        {
            _offRouteStreak = 0;
            _currentSegmentIndex = Math.Max(0, _path.Length - 2);
            _lastAlongMeters = _totalGeomMeters;
            var arriveStep = _route.Steps.LastOrDefault(s => s.Maneuver == ManeuverType.Arrive)
                ?? _route.Steps.LastOrDefault();
            _lastProgress = new RouteProgress(
                _destination,
                _currentSegmentIndex,
                RemainingDistanceMeters: 0,
                RemainingDurationSeconds: 0,
                CurrentTurnStep: arriveStep,
                DistanceToNextTurnMeters: 0,
                FollowingStep: null,
                FollowingStepDistanceMeters: 0,
                IsOffRoute: false,
                HasArrived: true,
                IsReadingIgnored: false);
            return _lastProgress;
        }

        if (_path.Length < 2)
        {
            var straight = (int)Math.Round(MapGeometry.DistanceMeters(position, _destination));
            _offRouteStreak = straight > OffRouteDistanceMeters ? _offRouteStreak + 1 : 0;
            _lastProgress = _lastProgress with
            {
                SnappedPosition = position,
                RemainingDistanceMeters = straight,
                IsOffRoute = _offRouteStreak >= OffRouteConsecutiveReadings,
                HasArrived = false,
                IsReadingIgnored = false
            };
            return _lastProgress;
        }

        var match = FindBestMatch(position);
        if (match.DistanceMeters > OffRouteDistanceMeters)
        {
            _offRouteStreak++;
            _lastProgress = _lastProgress with
            {
                IsOffRoute = _offRouteStreak >= OffRouteConsecutiveReadings,
                HasArrived = false,
                IsReadingIgnored = false
            };
            return _lastProgress;
        }

        _offRouteStreak = 0;
        _currentSegmentIndex = Math.Max(_currentSegmentIndex, match.SegmentIndex);
        _lastAlongMeters = Math.Max(_lastAlongMeters, match.AlongMeters);

        _lastProgress = BuildProgress(
            match.ProjectedPoint,
            _currentSegmentIndex,
            _lastAlongMeters,
            isOffRoute: false,
            hasArrived: false,
            isIgnored: false);
        return _lastProgress;
    }

    private SegmentMatch FindBestMatch(GeoPoint position)
    {
        var near = BestInRange(position, _currentSegmentIndex, _lastAlongMeters + NearWindowMeters);
        if (near is { DistanceMeters: <= OffRouteDistanceMeters })
        {
            return near.Value;
        }

        var medium = BestInRange(position, _currentSegmentIndex, _lastAlongMeters + MediumWindowMeters);
        if (medium is { DistanceMeters: <= OffRouteDistanceMeters })
        {
            return medium.Value;
        }

        return BestInRange(position, _currentSegmentIndex, double.PositiveInfinity)
            ?? new SegmentMatch(_currentSegmentIndex, _path[_currentSegmentIndex], double.MaxValue, _lastAlongMeters);
    }

    private SegmentMatch? BestInRange(GeoPoint position, int startSegment, double maxStartAlongMeters)
    {
        SegmentMatch? best = null;
        var lastSegment = _path.Length - 2;

        for (var i = startSegment; i <= lastSegment; i++)
        {
            if (_cumulativeMeters[i] > maxStartAlongMeters)
            {
                break;
            }

            var (projected, dist, alongOnSeg) = ProjectOntoSegment(position, _path[i], _path[i + 1]);
            if (best is null || dist < best.Value.DistanceMeters)
            {
                best = new SegmentMatch(i, projected, dist, _cumulativeMeters[i] + alongOnSeg);
            }
        }

        return best;
    }

    private RouteProgress BuildProgress(
        GeoPoint snapped,
        int segmentIndex,
        double alongMeters,
        bool isOffRoute,
        bool hasArrived,
        bool isIgnored)
    {
        var geomRemaining = Math.Max(0.0, _totalGeomMeters - alongMeters);
        var remainingMeters = Math.Max(0, (int)Math.Round(geomRemaining * _distanceScale));

        var steps = _route.Steps;
        if (steps.Count == 0)
        {
            return new RouteProgress(
                snapped, segmentIndex, remainingMeters, _route.DurationSeconds,
                null, remainingMeters, null, 0, isOffRoute, hasArrived, isIgnored);
        }

        var stepIdx = FindStepIndex(steps, segmentIndex);
        var currentStep = steps[stepIdx];

        var stepEndIdx = Math.Clamp(currentStep.PathEndIndex, 0, _cumulativeMeters.Length - 1);
        var stepStartIdx = Math.Clamp(currentStep.PathStartIndex, 0, stepEndIdx);
        var stepGeomTotal = Math.Max(0.0, _cumulativeMeters[stepEndIdx] - _cumulativeMeters[stepStartIdx]);
        var stepGeomRemaining = Math.Max(0.0, _cumulativeMeters[stepEndIdx] - alongMeters);
        var stepRatio = stepGeomTotal > 0 ? Math.Clamp(stepGeomRemaining / stepGeomTotal, 0.0, 1.0) : 0.0;

        var remainingSeconds = (int)Math.Round(currentStep.DurationSeconds * stepRatio);
        for (var i = stepIdx + 1; i < steps.Count; i++)
        {
            remainingSeconds += steps[i].DurationSeconds;
        }

        var nextTurn = stepIdx + 1 < steps.Count ? steps[stepIdx + 1] : currentStep;
        var distanceToTurn = steps.Count == 1
            ? remainingMeters
            : stepGeomTotal > 0
                ? Math.Max(0, (int)Math.Round(currentStep.DistanceMeters * stepRatio))
                : 0;

        var following = stepIdx + 2 < steps.Count ? steps[stepIdx + 2] : null;
        var followingDistance = following is not null ? steps[stepIdx + 1].DistanceMeters : 0;

        return new RouteProgress(
            snapped,
            segmentIndex,
            remainingMeters,
            Math.Max(0, remainingSeconds),
            nextTurn,
            distanceToTurn,
            following,
            followingDistance,
            isOffRoute,
            hasArrived,
            isIgnored);
    }

    private static int FindStepIndex(IReadOnlyList<DirectionStepDto> steps, int segmentIndex)
    {
        for (var i = 0; i < steps.Count; i++)
        {
            if (segmentIndex >= steps[i].PathStartIndex && segmentIndex < steps[i].PathEndIndex)
            {
                return i;
            }
        }

        for (var i = steps.Count - 1; i >= 0; i--)
        {
            if (steps[i].PathStartIndex <= segmentIndex && steps[i].Maneuver != ManeuverType.Arrive)
            {
                return i;
            }
        }

        return 0;
    }

    private static (GeoPoint Projected, double DistanceMeters, double AlongOnSegmentMeters) ProjectOntoSegment(
        GeoPoint p,
        GeoPoint a,
        GeoPoint b)
    {
        var meanLat = (a.Latitude + b.Latitude) / 2.0;
        var mPerLon = MetersPerDegreeLongitudeAtEquator * Math.Cos(meanLat * Math.PI / 180.0);

        var abX = (b.Longitude - a.Longitude) * mPerLon;
        var abY = (b.Latitude - a.Latitude) * MetersPerDegreeLatitude;
        var apX = (p.Longitude - a.Longitude) * mPerLon;
        var apY = (p.Latitude - a.Latitude) * MetersPerDegreeLatitude;

        var abLenSq = abX * abX + abY * abY;
        var t = abLenSq > 1e-9 ? Math.Clamp((apX * abX + apY * abY) / abLenSq, 0.0, 1.0) : 0.0;

        var projX = abX * t;
        var projY = abY * t;
        var distance = double.Hypot(apX - projX, apY - projY);
        var along = Math.Sqrt(abLenSq) * t;
        var projected = new GeoPoint(
            a.Latitude + (b.Latitude - a.Latitude) * t,
            a.Longitude + (b.Longitude - a.Longitude) * t);
        return (projected, distance, along);
    }

    private readonly record struct SegmentMatch(
        int SegmentIndex,
        GeoPoint ProjectedPoint,
        double DistanceMeters,
        double AlongMeters);
}
