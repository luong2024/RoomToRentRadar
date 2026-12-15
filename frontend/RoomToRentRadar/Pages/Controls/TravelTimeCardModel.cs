using System.Globalization;
using RoomToRentRadar.Services;

namespace RoomToRentRadar.Pages.Controls
{
    /// <summary>
    /// US10 / T10.2: what the travel time card shows for one room. Plain C# (no MAUI types).
    /// AC1: distance and minutes by motorbike, bus and walking.
    /// AC3: when the figures are a straight-line estimate (<see cref="IsFallback"/>), the straight-line
    /// distance is shown together with <see cref="Note"/>.
    /// </summary>
    public sealed record TravelTimeCardModel(
        string DistanceText,
        string MotorbikeText,
        string BusText,
        string WalkText,
        bool IsFallback,
        string Note,
        bool HasData)
    {
        public const string FallbackNote = "Ước lượng theo đường chim bay, chưa có dữ liệu chỉ đường.";
        public const string NoDataNote = "Chưa có thông tin quãng đường cho phòng này.";

        private static readonly TravelTimeService Service = new();

        public static TravelTimeCardModel From(RoomListing? room)
        {
            if (room is null)
            {
                return NoData();
            }

            // A room without map coordinates (0, 0) cannot be measured; use the figures stored with it, if any.
            if (room.Latitude == 0 && room.Longitude == 0)
            {
                return room.DistanceToCampusKm > 0
                    ? Build(room.DistanceToCampusKm, room.MotorbikeMinutes, room.BusMinutes, room.WalkMinutes, isFallback: true)
                    : NoData();
            }

            var estimate = Service.EstimateTravelTime(room.Latitude, room.Longitude);
            if (estimate.DistanceKm <= 0)
            {
                // The room is at the campus itself: nothing to travel, nothing to estimate.
                return new("Ngay tại ICTU", "0 phút", "0 phút", "0 phút", IsFallback: false, Note: string.Empty, HasData: true);
            }

            return Build(estimate.DistanceKm, estimate.MotorbikeMinutes, estimate.BusMinutes, estimate.WalkMinutes, estimate.IsFallback);
        }

        public static string FormatMinutes(int minutes) => minutes switch
        {
            <= 0 => "—",
            < 60 => $"{minutes} phút",
            _ when minutes % 60 == 0 => $"{minutes / 60} giờ",
            _ => $"{minutes / 60} giờ {minutes % 60} phút",
        };

        private static TravelTimeCardModel Build(double km, int motorbike, int bus, int walk, bool isFallback) => new(
            string.Create(CultureInfo.CurrentCulture, $"{km:0.0} km tới ICTU"),
            FormatMinutes(motorbike),
            FormatMinutes(bus),
            FormatMinutes(walk),
            isFallback,
            isFallback ? FallbackNote : string.Empty,
            HasData: true);

        private static TravelTimeCardModel NoData() => new("—", "—", "—", "—", false, NoDataNote, HasData: false);
    }
}
