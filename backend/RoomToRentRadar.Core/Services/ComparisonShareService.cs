using System.Globalization;
using System.Text;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Services
{
    /// <summary>One line of the comparison table: a metric and its value for each compared room (same order as the rooms).</summary>
    public sealed record ComparisonRow(string Label, IReadOnlyList<string> Cells);

    /// <summary>The side-by-side comparison of up to three rooms (US11 AC2).</summary>
    public sealed record ComparisonTable(IReadOnlyList<string> RoomTitles, IReadOnlyList<ComparisonRow> Rows);

    /// <summary>
    /// TASK OWNER: T11.2 (US11 — test the comparison table and the share view).
    /// Builds the comparison table and the text that goes with the shared picture. It is plain .NET on purpose:
    /// the screen (T11.1) cannot be reached from unit tests, so everything that can be checked without a screen lives here.
    /// AC1: at most <see cref="ComparisonBasketService.MaxComparisonRooms"/> rooms.
    /// AC2: rent, deposit, area, distance to ICTU, amenities and security score.
    /// AC3: <see cref="BuildShareText"/> and <see cref="BuildImageFileName"/> for sharing the table as an image.
    /// </summary>
    public class ComparisonShareService
    {
        public const string BasicAmenities = "Cơ bản";

        // Vietnamese style (1.500.000) without depending on the machine's culture data.
        private static readonly NumberFormatInfo Vietnamese = new()
        {
            NumberGroupSeparator = ".",
            NumberDecimalSeparator = ",",
            NumberGroupSizes = [3],
        };

        /// <summary>The metrics of AC2, in the order the table shows them.</summary>
        public static readonly IReadOnlyList<string> MetricLabels =
        [
            "Giá thuê / tháng",
            "Tiền cọc",
            "Diện tích",
            "Khoảng cách tới ICTU",
            "Tiện ích",
            "Điểm an ninh",
        ];

        public virtual ComparisonTable BuildTable(IReadOnlyList<RoomListing> rooms)
        {
            ArgumentNullException.ThrowIfNull(rooms);
            if (rooms.Count > ComparisonBasketService.MaxComparisonRooms)
            {
                throw new ArgumentException(
                    $"Chỉ được so sánh tối đa {ComparisonBasketService.MaxComparisonRooms} phòng cùng lúc.", nameof(rooms));
            }

            var titles = rooms
                .Select((room, index) => string.IsNullOrWhiteSpace(room.Title) ? $"Phòng {index + 1}" : room.Title.Trim())
                .ToList();

            var rows = new List<ComparisonRow>
            {
                Row(MetricLabels[0], rooms, r => Money(r.MonthlyRent)),
                Row(MetricLabels[1], rooms, r => Money(r.Deposit)),
                Row(MetricLabels[2], rooms, r => $"{r.Area.ToString("N0", Vietnamese)} m²"),
                Row(MetricLabels[3], rooms, r => $"{r.DistanceToCampusKm.ToString("N1", Vietnamese)} km"),
                Row(MetricLabels[4], rooms, r => Amenities(r.AmenitiesCsv)),
                Row(MetricLabels[5], rooms, r => $"{r.SecurityScore.ToString("N1", Vietnamese)} / 5,0"),
            };
            return new ComparisonTable(titles, rows);
        }

        /// <summary>The caption shared with the picture of the table: one line per room, then one line per metric.</summary>
        public virtual string BuildShareText(ComparisonTable table)
        {
            ArgumentNullException.ThrowIfNull(table);

            var text = new StringBuilder("So sánh phòng trọ quanh ICTU (RoomToRentRadar)");
            for (var i = 0; i < table.RoomTitles.Count; i++)
            {
                text.Append('\n').Append(i + 1).Append(") ").Append(table.RoomTitles[i]);
            }

            foreach (var row in table.Rows)
            {
                text.Append('\n').Append(row.Label).Append(": ").Append(string.Join(" | ", row.Cells));
            }

            return text.ToString();
        }

        /// <summary>File name for the shared picture, safe on every platform: <c>so-sanh-phong-yyyyMMdd-HHmm.png</c>.</summary>
        public virtual string BuildImageFileName(DateTime when) =>
            $"so-sanh-phong-{when.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture)}.png";

        private static ComparisonRow Row(string label, IReadOnlyList<RoomListing> rooms, Func<RoomListing, string> value) =>
            new(label, rooms.Select(value).ToList());

        private static string Money(decimal amount) => $"{amount.ToString("N0", Vietnamese)} đ";

        private static string Amenities(string? csv) => string.IsNullOrWhiteSpace(csv)
            ? BasicAmenities
            : string.Join(", ", csv.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
    }
}
