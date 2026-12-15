using RoomToRentRadar.Models;

namespace RoomToRentRadar.Services
{
    /// <summary>
    /// Result of a distance and travel time estimate (US10 AC1: motorbike, bus, walking).
    /// <see cref="IsFallback"/> is true when the figures are a straight-line estimate because the routing
    /// service could not be used (US10 AC3); <see cref="DistanceKm"/> is then the straight-line distance.
    /// </summary>
    public class TravelEstimateResult
    {
        public double DistanceKm { get; set; }
        public int MotorbikeMinutes { get; set; }
        public int BusMinutes { get; set; }
        public int WalkMinutes { get; set; }
        public bool IsFallback { get; set; } = true;
        public string DestinationName { get; set; } = Constants.IctuCampusName;
        public double DestinationLatitude { get; set; } = Constants.IctuLatitude;
        public double DestinationLongitude { get; set; } = Constants.IctuLongitude;
        public string RouteSummary { get; set; } = string.Empty;
    }

    /// <summary>
    /// What a routing (directions) service knows about one route. Only the distance is required;
    /// a mode the service cannot time (<c>null</c>) is estimated from the road distance.
    /// </summary>
    public sealed record RouteInfo(
        double DistanceKm, int? MotorbikeMinutes = null, int? BusMinutes = null, int? WalkMinutes = null);

    /// <summary>
    /// A directions service (for example OSRM) used by <see cref="TravelTimeService"/>.
    /// Return <c>null</c> when there is no route; throw or time out when the service is down.
    /// Implement it outside Core so Core stays free of network code.
    /// </summary>
    public interface IRoutingProvider
    {
        Task<RouteInfo?> GetRouteAsync(
            double fromLat, double fromLon, double toLat, double toLon, CancellationToken cancellationToken);
    }

    /// <summary>
    /// Contract for the distance and estimated travel time service.
    /// AC1: distance and travel time by motorbike, bus and walking.
    /// AC2: the destination is the ICTU campus unless another one is given.
    /// AC3: if the routing service does not work, the straight-line distance is returned and marked as fallback.
    /// </summary>
    public interface ITravelTimeService
    {
        /// <summary>Straight-line estimate only (always <see cref="TravelEstimateResult.IsFallback"/>); never calls a routing service.</summary>
        TravelEstimateResult EstimateTravelTime(
            double sourceLat, double sourceLon,
            double? destLat = null, double? destLon = null,
            string? destinationName = null);

        /// <summary>Uses the routing service when there is one and it answers; otherwise returns the fallback estimate (AC3).</summary>
        Task<TravelEstimateResult> EstimateTravelTimeAsync(
            double sourceLat, double sourceLon,
            double? destLat = null, double? destLon = null,
            string? destinationName = null,
            CancellationToken cancellationToken = default);

        double CalculateStraightLineDistanceKm(double lat1, double lon1, double lat2, double lon2);

        void PopulateListingEstimates(RoomListing listing, double? destLat = null, double? destLon = null);

        void PopulateListingsEstimates(IEnumerable<RoomListing> listings, double? destLat = null, double? destLon = null);
    }

    /// <summary>
    /// TASK OWNER: T10.1 (US10 — distance and estimated travel time).
    /// Haversine distance plus Thai Nguyen urban speed profiles; an optional <see cref="IRoutingProvider"/>
    /// gives real road figures, and any failure of it falls back to the straight-line estimate.
    /// </summary>
    public class TravelTimeService : ITravelTimeService
    {
        // Thai Nguyen urban benchmarks
        protected const double RoadWindingFactor = 1.25;       // road distance / straight-line distance
        protected const double WalkSpeedKmH = 4.5;
        protected const double MotorbikeSpeedKmH = 28.0;
        protected const double BusSpeedKmH = 18.0;
        protected const int MotorbikePrepMinutes = 1;          // starting the bike and parking
        protected const int BusWaitMinutes = 8;                // waiting at the stop

        /// <summary>How long the routing service may take before the fallback is used.</summary>
        public static readonly TimeSpan DefaultRoutingTimeout = TimeSpan.FromSeconds(3);

        private readonly IRoutingProvider? _routing;
        private readonly TimeSpan _routingTimeout;

        public TravelTimeService() : this(null)
        {
        }

        public TravelTimeService(IRoutingProvider? routing, TimeSpan? routingTimeout = null)
        {
            _routing = routing;
            _routingTimeout = routingTimeout is { } timeout && timeout > TimeSpan.Zero ? timeout : DefaultRoutingTimeout;
        }

        public virtual TravelEstimateResult EstimateTravelTime(
            double sourceLat, double sourceLon,
            double? destLat = null, double? destLon = null,
            string? destinationName = null)
        {
            var (targetLat, targetLon, targetName) = ResolveDestination(destLat, destLon, destinationName);
            sourceLat = Math.Clamp(sourceLat, -90.0, 90.0);
            sourceLon = Math.Clamp(sourceLon, -180.0, 180.0);

            var straightLineKm = CalculateStraightLineDistanceKm(sourceLat, sourceLon, targetLat, targetLon);

            // Same place: nothing to travel.
            if (straightLineKm <= 0.0)
            {
                return new TravelEstimateResult
                {
                    DistanceKm = 0.0,
                    IsFallback = true,
                    DestinationName = targetName,
                    DestinationLatitude = targetLat,
                    DestinationLongitude = targetLon,
                    RouteSummary = $"Tại điểm đến: {targetName}"
                };
            }

            var roadDistanceKm = Math.Round(straightLineKm * RoadWindingFactor, 2);
            return new TravelEstimateResult
            {
                DistanceKm = straightLineKm,
                MotorbikeMinutes = MotorbikeMinutesFor(roadDistanceKm),
                BusMinutes = BusMinutesFor(roadDistanceKm, shortTrip: straightLineKm < 0.6),
                WalkMinutes = WalkMinutesFor(roadDistanceKm),
                IsFallback = true,
                DestinationName = targetName,
                DestinationLatitude = targetLat,
                DestinationLongitude = targetLon,
                RouteSummary = $"Khoảng cách: {straightLineKm:F1} km tới {targetName} (Ước lượng dự phòng)"
            };
        }

        public virtual async Task<TravelEstimateResult> EstimateTravelTimeAsync(
            double sourceLat, double sourceLon,
            double? destLat = null, double? destLon = null,
            string? destinationName = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var fallback = EstimateTravelTime(sourceLat, sourceLon, destLat, destLon, destinationName);
            if (_routing is null || fallback.DistanceKm <= 0.0)
            {
                return fallback;
            }

            // AC3: a slow, failing or useless routing service never breaks the estimate.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_routingTimeout);
            RouteInfo? route;
            try
            {
                route = await _routing.GetRouteAsync(
                    Math.Clamp(sourceLat, -90.0, 90.0), Math.Clamp(sourceLon, -180.0, 180.0),
                    fallback.DestinationLatitude, fallback.DestinationLongitude, timeout.Token);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw; // the caller gave up: not a routing failure
            }
            catch (Exception)
            {
                return fallback;
            }

            if (route is null || !double.IsFinite(route.DistanceKm) || route.DistanceKm <= 0.0)
            {
                return fallback;
            }

            var roadKm = Math.Round(route.DistanceKm, 2);
            return new TravelEstimateResult
            {
                DistanceKm = roadKm,
                MotorbikeMinutes = Valid(route.MotorbikeMinutes) ?? MotorbikeMinutesFor(roadKm),
                BusMinutes = Valid(route.BusMinutes) ?? BusMinutesFor(roadKm, shortTrip: fallback.DistanceKm < 0.6),
                WalkMinutes = Valid(route.WalkMinutes) ?? WalkMinutesFor(roadKm),
                IsFallback = false,
                DestinationName = fallback.DestinationName,
                DestinationLatitude = fallback.DestinationLatitude,
                DestinationLongitude = fallback.DestinationLongitude,
                RouteSummary = $"Khoảng cách: {roadKm:F1} km tới {fallback.DestinationName}"
            };
        }

        public virtual double CalculateStraightLineDistanceKm(double lat1, double lon1, double lat2, double lon2)
        {
            if (Math.Abs(lat1 - lat2) < 0.000001 && Math.Abs(lon1 - lon2) < 0.000001)
            {
                return 0.0;
            }

            const double earthRadiusKm = 6371.0;
            var dLat = (lat2 - lat1) * Math.PI / 180.0;
            var dLon = (lon2 - lon1) * Math.PI / 180.0;

            var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                    Math.Cos(lat1 * Math.PI / 180.0) * Math.Cos(lat2 * Math.PI / 180.0) *
                    Math.Sin(dLon / 2) * Math.Sin(dLon / 2);

            var c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
            return Math.Round(earthRadiusKm * c, 2);
        }

        public virtual void PopulateListingEstimates(RoomListing listing, double? destLat = null, double? destLon = null)
        {
            if (listing is null) return;

            var estimate = EstimateTravelTime(listing.Latitude, listing.Longitude, destLat, destLon);
            listing.DistanceToCampusKm = estimate.DistanceKm;
            listing.MotorbikeMinutes = estimate.MotorbikeMinutes;
            listing.BusMinutes = estimate.BusMinutes;
            listing.WalkMinutes = estimate.WalkMinutes;
        }

        public virtual void PopulateListingsEstimates(IEnumerable<RoomListing> listings, double? destLat = null, double? destLon = null)
        {
            if (listings is null) return;

            foreach (var listing in listings)
            {
                PopulateListingEstimates(listing, destLat, destLon);
            }
        }

        private static (double Lat, double Lon, string Name) ResolveDestination(double? lat, double? lon, string? name) => (
            Math.Clamp(lat ?? Constants.IctuLatitude, -90.0, 90.0),
            Math.Clamp(lon ?? Constants.IctuLongitude, -180.0, 180.0),
            string.IsNullOrWhiteSpace(name) ? Constants.IctuCampusName : name.Trim());

        private static int WalkMinutesFor(double roadKm) =>
            Math.Max(1, (int)Math.Ceiling(roadKm / WalkSpeedKmH * 60.0));

        private static int MotorbikeMinutesFor(double roadKm) =>
            Math.Max(1, (int)Math.Ceiling(roadKm / MotorbikeSpeedKmH * 60.0) + MotorbikePrepMinutes);

        // Under about 600 m walking beats waiting for a bus.
        private static int BusMinutesFor(double roadKm, bool shortTrip) => shortTrip
            ? WalkMinutesFor(roadKm)
            : Math.Max(BusWaitMinutes, (int)Math.Ceiling(BusWaitMinutes + roadKm / BusSpeedKmH * 60.0));

        private static int? Valid(int? minutes) => minutes is > 0 ? minutes : null;
    }
}
