using System.Globalization;

namespace RoomToRentRadar.Api.Services.Mapping;

/// <summary>
/// Định dạng số liệu trong câu chữ tiếng Việt do server sinh ra (tóm tắt so sánh T14.1, chatbot T15.1).
/// Dùng InvariantCulture rồi đổi dấu để không phụ thuộc ICU/culture của máy chủ.
/// </summary>
public static class VietnameseFormat
{
    /// <summary>1800000 → "1.800.000 đ".</summary>
    public static string Vnd(decimal value) =>
        value.ToString("#,0", CultureInfo.InvariantCulture).Replace(',', '.') + " đ";

    /// <summary>450 → "450 m"; 1250 → "1,3 km".</summary>
    public static string Distance(double meters) =>
        meters >= 1000
            ? Decimal1(meters / 1000) + " km"
            : $"{Math.Round(meters).ToString(CultureInfo.InvariantCulture)} m";

    /// <summary>8.3 → "8,3".</summary>
    public static string Score(double score) =>
        score.ToString("0.0", CultureInfo.InvariantCulture).Replace('.', ',');

    /// <summary>20.5 → "20,5"; 20 → "20".</summary>
    public static string Decimal1(double value) =>
        value.ToString("0.#", CultureInfo.InvariantCulture).Replace('.', ',');
}
