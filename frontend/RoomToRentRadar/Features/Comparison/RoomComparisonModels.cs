using RoomToRentRadar.Models;

namespace RoomToRentRadar.Features.Comparison
{
    /// <summary>
    /// T11.1 (Lâm Minh Hiếu — US11 AC2):
    /// One row in the side-by-side comparison matrix (comparing up to 3 rooms).
    /// </summary>
    public sealed class ComparisonMetricRow
    {
        public string Label { get; init; } = string.Empty;
        public string Value1 { get; init; } = "—";
        public string Value2 { get; init; } = "—";
        public string Value3 { get; init; } = "—";
        public bool HasColumn1 { get; init; }
        public bool HasColumn2 { get; init; }
        public bool HasColumn3 { get; init; }

        public static List<ComparisonMetricRow> BuildMatrix(IReadOnlyList<RoomListing> rooms)
        {
            var r1 = rooms.ElementAtOrDefault(0);
            var r2 = rooms.ElementAtOrDefault(1);
            var r3 = rooms.ElementAtOrDefault(2);

            return
            [
                new ComparisonMetricRow
                {
                    Label = "Giá thuê / tháng",
                    Value1 = r1 is null ? "—" : $"{r1.MonthlyRent:N0} đ",
                    Value2 = r2 is null ? "—" : $"{r2.MonthlyRent:N0} đ",
                    Value3 = r3 is null ? "—" : $"{r3.MonthlyRent:N0} đ",
                    HasColumn1 = r1 is not null,
                    HasColumn2 = r2 is not null,
                    HasColumn3 = r3 is not null
                },
                new ComparisonMetricRow
                {
                    Label = "Tiền cọc",
                    Value1 = r1 is null ? "—" : $"{r1.Deposit:N0} đ",
                    Value2 = r2 is null ? "—" : $"{r2.Deposit:N0} đ",
                    Value3 = r3 is null ? "—" : $"{r3.Deposit:N0} đ",
                    HasColumn1 = r1 is not null,
                    HasColumn2 = r2 is not null,
                    HasColumn3 = r3 is not null
                },
                new ComparisonMetricRow
                {
                    Label = "Diện tích",
                    Value1 = r1 is null ? "—" : $"{r1.Area:F0} m²",
                    Value2 = r2 is null ? "—" : $"{r2.Area:F0} m²",
                    Value3 = r3 is null ? "—" : $"{r3.Area:F0} m²",
                    HasColumn1 = r1 is not null,
                    HasColumn2 = r2 is not null,
                    HasColumn3 = r3 is not null
                },
                new ComparisonMetricRow
                {
                    Label = "Khoảng cách tới ICTU",
                    Value1 = r1 is null ? "—" : $"{r1.DistanceToCampusKm:F1} km",
                    Value2 = r2 is null ? "—" : $"{r2.DistanceToCampusKm:F1} km",
                    Value3 = r3 is null ? "—" : $"{r3.DistanceToCampusKm:F1} km",
                    HasColumn1 = r1 is not null,
                    HasColumn2 = r2 is not null,
                    HasColumn3 = r3 is not null
                },
                new ComparisonMetricRow
                {
                    Label = "Điểm an ninh",
                    Value1 = r1 is null ? "—" : $"{r1.SecurityScore:F1} / 5.0",
                    Value2 = r2 is null ? "—" : $"{r2.SecurityScore:F1} / 5.0",
                    Value3 = r3 is null ? "—" : $"{r3.SecurityScore:F1} / 5.0",
                    HasColumn1 = r1 is not null,
                    HasColumn2 = r2 is not null,
                    HasColumn3 = r3 is not null
                },
                new ComparisonMetricRow
                {
                    Label = "Tiện ích",
                    Value1 = r1 is null ? "—" : FormatAmenities(r1.AmenitiesCsv),
                    Value2 = r2 is null ? "—" : FormatAmenities(r2.AmenitiesCsv),
                    Value3 = r3 is null ? "—" : FormatAmenities(r3.AmenitiesCsv),
                    HasColumn1 = r1 is not null,
                    HasColumn2 = r2 is not null,
                    HasColumn3 = r3 is not null
                }
            ];
        }

        private static string FormatAmenities(string csv) =>
            string.IsNullOrWhiteSpace(csv) ? "Cơ bản" : csv.Replace(",", ", ");
    }
}
