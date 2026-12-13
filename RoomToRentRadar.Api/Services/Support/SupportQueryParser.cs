using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Services.Support;

/// <summary>
/// US15 / T15.1 — đọc tiêu chí thuê phòng từ câu hỏi tự do tiếng Việt (có hoặc không dấu):
/// ngân sách ("dưới 2 triệu", "1tr5", "1.800.000đ", "1800k"), khoảng cách ("dưới 800m", "1km", "gần trường")
/// và loại phòng ("studio", "khép kín"). Thuần C#, không gọi LLM, để kết quả tìm phòng luôn kiểm chứng được.
/// </summary>
public static partial class SupportQueryParser
{
    /// <summary>"gần trường" không kèm số được hiểu là trong bán kính 1 km.</summary>
    public const double NearCampusMeters = 1000;

    private static readonly (string Keyword, string RoomType)[] RoomTypeKeywords =
    [
        ("studio", "Studio"),
        ("khep kin", "Khép kín"),
        ("chung cu mini", "Chung cư mini"),
        ("gac lung", "Gác lửng"),
        ("ky tuc", "Ký túc xá")
    ];

    [GeneratedRegex(@"(\d+(?:[.,]\d+)?)\s*(?:tr|trieu|cu)\s*(\d)?(?![a-z])")]
    private static partial Regex MillionPattern();

    [GeneratedRegex(@"(\d+)\s*k(?![a-z])")]
    private static partial Regex ThousandPattern();

    [GeneratedRegex(@"(\d{1,3}(?:[.,]\d{3})+|\d{6,})\s*(?:d|vnd|dong)?(?![a-z0-9])")]
    private static partial Regex FullAmountPattern();

    [GeneratedRegex(@"(\d+(?:[.,]\d+)?)\s*(km|m|met)(?![a-z])")]
    private static partial Regex DistancePattern();

    [GeneratedRegex(@"(?:tren|tu|hon|it nhat|toi thieu|>)\s*$")]
    private static partial Regex LowerBoundPrefix();

    public static SupportChatCriteriaDto Parse(string? message)
    {
        var text = Normalize(message);
        var criteria = new SupportChatCriteriaDto();
        if (text.Length == 0)
        {
            return criteria;
        }

        var amounts = ExtractAmounts(text);
        if (amounts.Count >= 2)
        {
            criteria.MinRent = amounts.Min(a => a.Value);
            criteria.MaxRent = amounts.Max(a => a.Value);
        }
        else if (amounts.Count == 1)
        {
            if (amounts[0].IsLowerBound)
            {
                criteria.MinRent = amounts[0].Value;
            }
            else
            {
                criteria.MaxRent = amounts[0].Value;
            }
        }

        var distanceMeters = DistancePattern()
            .Matches(text)
            .Select(m => m.Groups[2].Value == "km" ? ParseNumber(m.Groups[1].Value) * 1000 : ParseNumber(m.Groups[1].Value))
            .Where(meters => meters >= 50) // "2m" thường là "2 triệu" viết tắt, không phải 2 mét.
            .Cast<double?>()
            .FirstOrDefault();
        if (distanceMeters is not null)
        {
            criteria.MaxDistanceMeters = distanceMeters;
        }
        else if (text.Contains("gan truong") || text.Contains("gan ictu") || text.Contains("di bo"))
        {
            criteria.MaxDistanceMeters = NearCampusMeters;
        }

        criteria.RoomType = RoomTypeKeywords
            .Where(k => text.Contains(k.Keyword))
            .Select(k => k.RoomType)
            .FirstOrDefault();

        return criteria;
    }

    /// <summary>Chữ thường, bỏ dấu tiếng Việt (đ → d), gộp khoảng trắng.</summary>
    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var decomposed = value.Trim().ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(char.IsWhiteSpace(c) ? ' ' : c);
            }
        }

        return Regex.Replace(sb.ToString().Normalize(NormalizationForm.FormC), " {2,}", " ");
    }

    private static List<(decimal Value, bool IsLowerBound)> ExtractAmounts(string text)
    {
        var found = new List<(int Index, decimal Value)>();

        foreach (Match m in MillionPattern().Matches(text))
        {
            // "1tr5" = 1,5 triệu.
            var value = ParseNumber(m.Groups[1].Value) + (m.Groups[2].Success ? int.Parse(m.Groups[2].Value) / 10.0 : 0);
            found.Add((m.Index, (decimal)value * 1_000_000m));
        }

        foreach (Match m in ThousandPattern().Matches(text))
        {
            found.Add((m.Index, int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 1000m));
        }

        foreach (Match m in FullAmountPattern().Matches(text))
        {
            var digits = m.Groups[1].Value.Replace(".", string.Empty).Replace(",", string.Empty);
            found.Add((m.Index, decimal.Parse(digits, CultureInfo.InvariantCulture)));
        }

        // Giá thuê hợp lý cho sinh viên: 300.000 đ – 20.000.000 đ; bỏ các số khác (năm, số phòng...).
        return found
            .Where(f => f.Value is >= 300_000m and <= 20_000_000m)
            .GroupBy(f => f.Index)
            .Select(g => g.First())
            .OrderBy(f => f.Index)
            .Select(f => (Math.Round(f.Value / 1000m) * 1000m, LowerBoundPrefix().IsMatch(text[..f.Index])))
            .ToList();
    }

    private static double ParseNumber(string raw) =>
        double.Parse(raw.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture);
}
