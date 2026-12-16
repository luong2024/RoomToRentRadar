using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace RoomToRentRadar.Utilities;

public sealed record ListingAutoModerationResult(
    bool IsApproved,
    string DecisionStatus,
    string Category,
    int RiskScore,
    string SummaryMessage,
    IReadOnlyList<string> Reasons);

/// <summary>
/// Bộ kiểm tra tự động chống Spam, từ ngữ nhạy cảm và nội dung phản động trước khi cho phép đăng công khai (US08 / T08.1).
/// </summary>
public static partial class ListingContentModerationGuard
{
    private static readonly (string Phrase, string Label)[] SpamPhrases =
    [
        ("vay tien nhanh", "Quảng cáo cho vay tài chính"),
        ("cho vay nang lai", "Quảng cáo tín dụng đen"),
        ("ca do bong da", "Quảng cáo cá độ"),
        ("tai xiu", "Quảng cáo cờ bạc / tài xỉu"),
        ("slot no hu", "Quảng cáo trò chơi đổi thưởng"),
        ("nha cai uy tin", "Quảng cáo nhà cái"),
        ("viec nhe luong cao", "Tin tuyển dụng lừa đảo"),
        ("tuyen ctv luong cao", "Tin tuyển dụng spam"),
        ("kiem tien online", "Quảng cáo kiếm tiền online rác"),
        ("mua ban hoa don", "Giao dịch hóa đơn trái phép"),
        ("ban sim so dep", "Quảng cáo sim rác")
    ];

    private static readonly (string Phrase, bool CheckCompact, string Label)[] SensitivePhrases =
    [
        ("gai goi", true, "Nội dung 18+ / mại dâm"),
        ("kich duc", true, "Nội dung nhạy cảm / kích dục"),
        ("mai dam", true, "Nội dung mại dâm"),
        ("phim sex", true, "Nội dung khiêu dâm"),
        ("web sex", true, "Liên kết / nội dung khiêu dâm"),
        ("ma tuy", true, "Chất cấm / ma túy"),
        ("can sa", true, "Chất cấm / cần sa"),
        ("hang da", true, "Chất cấm / hàng đá"),
        ("mua ban vu khi", true, "Mua bán vũ khí trái phép"),
        ("sung dan", false, "Từ ngữ liên quan vũ khí"),
        ("bom min", false, "Từ ngữ liên quan vật liệu nổ"),
        ("khung bo", true, "Nội dung đe dọa / khủng bố"),
        ("lua dao chiem doat", true, "Dấu hiệu lừa đảo chiếm đoạt"),
        ("du ma", false, "Ngôn từ thô tục, xúc phạm"),
        ("dit me", true, "Ngôn từ thô tục, xúc phạm"),
        ("dmm", false, "Ngôn từ thô tục, xúc phạm"),
        ("vcl", false, "Ngôn từ thô tục, xúc phạm")
    ];

    private static readonly (string Phrase, string Label)[] ReactionaryPhrases =
    [
        ("phan dong", "Nội dung mang tính phản động"),
        ("lat do chinh quyen", "Kích động lật đổ chính quyền"),
        ("chong pha nha nuoc", "Nội dung chống phá Nhà nước"),
        ("bieu tinh bao loan", "Kích động biểu tình bạo loạn"),
        ("kich dong bao loan", "Kích động bạo loạn, gây rối"),
        ("xuyen tac lich su", "Xuyên tạc lịch sử, chống phá"),
        ("chia re dan toc", "Kích động chia rẽ khối đại đoàn kết"),
        ("viet tan", "Liên quan tổ chức phản động"),
        ("ba que", "Ngôn từ chống phá / phản động"),
        ("tuyen truyen chong pha", "Tuyên truyền chống phá Nhà nước")
    ];

    [GeneratedRegex(@"(https?://|www\.|bit\.ly|tinyurl\.com|t\.me/|zalo\.me/)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlPattern();

    [GeneratedRegex(@"([^\s\d])\1{5,}", RegexOptions.CultureInvariant)]
    private static partial Regex CharFloodPattern();

    [GeneratedRegex(@"\b0\d{9}\b", RegexOptions.CultureInvariant)]
    private static partial Regex PhonePattern();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex MultiSpacePattern();

    public static (string SpacedNormalized, string CompactNormalized) NormalizeForMatching(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return (string.Empty, string.Empty);
        }

        var lower = input.Trim().ToLowerInvariant().Replace('đ', 'd');
        var decomposed = lower.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);

        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            sb.Append(ch switch
            {
                '@' => 'a',
                '0' => 'o',
                '1' => 'i',
                '3' => 'e',
                '$' => 's',
                _ => ch
            });
        }

        var normalized = sb.ToString().Normalize(NormalizationForm.FormC);
        var spaceBuilder = new StringBuilder(normalized.Length);
        var compactBuilder = new StringBuilder(normalized.Length);

        foreach (var ch in normalized)
        {
            if (char.IsLetterOrDigit(ch))
            {
                spaceBuilder.Append(ch);
                compactBuilder.Append(ch);
            }
            else
            {
                spaceBuilder.Append(' ');
            }
        }

        var spaced = MultiSpacePattern().Replace(spaceBuilder.ToString(), " ").Trim();
        return (spaced, compactBuilder.ToString());
    }

    public static ListingAutoModerationResult Evaluate(
        string? title,
        string? description,
        string? address,
        string? landlordName,
        string? houseRulesText = null)
    {
        var combinedRaw = string.Join(
            " ",
            new[] { title, description, address, landlordName, houseRulesText }
                .Where(s => !string.IsNullOrWhiteSpace(s)));

        var (spaced, compact) = NormalizeForMatching(combinedRaw);
        var paddedSpaced = $" {spaced} ";

        var categories = new List<string>();
        var reasons = new List<string>();
        var riskScore = 0;

        // 1. Spam Checks
        var spamTriggered = false;
        if (UrlPattern().IsMatch(combinedRaw))
        {
            spamTriggered = true;
            reasons.Add("Spam: Chứa liên kết ngoài hoặc link chuyển hướng không hợp lệ.");
        }

        if (CharFloodPattern().IsMatch(combinedRaw))
        {
            spamTriggered = true;
            reasons.Add("Spam: Ký tự lặp lại bất thường (>= 6 ký tự liên tiếp).");
        }

        var letterCount = combinedRaw.Count(char.IsLetter);
        var upperCount = combinedRaw.Count(c => char.IsLetter(c) && char.IsUpper(c));
        if (letterCount >= 20 && (double)upperCount / letterCount >= 0.75)
        {
            spamTriggered = true;
            reasons.Add("Spam: Viết hoa quá nhiều (>= 75% chữ in hoa toàn bài).");
        }

        var tokens = spaced.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (HasRepeatedWordBurst(tokens, threshold: 4))
        {
            spamTriggered = true;
            reasons.Add("Spam: Lặp từ khóa liên tục bất thường.");
        }

        var distinctPhones = PhonePattern().Matches(combinedRaw).Select(m => m.Value).Distinct().Count();
        if (distinctPhones >= 3)
        {
            spamTriggered = true;
            reasons.Add("Spam: Nhồi nhét quá nhiều số điện thoại trong nội dung.");
        }

        foreach (var (phrase, label) in SpamPhrases)
        {
            if (ContainsPhrase(paddedSpaced, compact, phrase, checkCompact: true))
            {
                spamTriggered = true;
                reasons.Add($"Spam: {label} (\"{phrase}\").");
            }
        }

        if (spamTriggered)
        {
            categories.Add("Spam");
            riskScore += 45;
        }

        // 2. Sensitive / Illegal / Profanity Checks
        var sensitiveTriggered = false;
        foreach (var (phrase, checkCompact, label) in SensitivePhrases)
        {
            if (ContainsPhrase(paddedSpaced, compact, phrase, checkCompact))
            {
                sensitiveTriggered = true;
                reasons.Add($"Từ ngữ nhạy cảm: {label}.");
            }
        }

        if (sensitiveTriggered)
        {
            categories.Add("Nhạy cảm");
            riskScore += 65;
        }

        // 3. Reactionary / Anti-State Checks
        var reactionaryTriggered = false;
        foreach (var (phrase, label) in ReactionaryPhrases)
        {
            if (ContainsPhrase(paddedSpaced, compact, phrase, checkCompact: true))
            {
                reactionaryTriggered = true;
                reasons.Add($"Phản động: {label}.");
            }
        }

        if (reactionaryTriggered)
        {
            categories.Add("Phản động");
            riskScore += 80;
        }

        if (reasons.Count == 0)
        {
            return new ListingAutoModerationResult(
                IsApproved: true,
                DecisionStatus: "Published",
                Category: "An toàn",
                RiskScore: 0,
                SummaryMessage: "Bài đăng đã vượt qua bộ kiểm tra tự động (không spam, không từ ngữ nhạy cảm, không nội dung phản động) và được đăng công khai ngay.",
                Reasons:
                [
                    "Không phát hiện spam hoặc liên kết rác",
                    "Không chứa từ ngữ nhạy cảm / vi phạm pháp luật",
                    "Không chứa nội dung phản động / kích động"
                ]);
        }

        var cappedRisk = Math.Min(100, riskScore);
        var categorySummary = string.Join(", ", categories);
        return new ListingAutoModerationResult(
            IsApproved: false,
            DecisionStatus: "Blocked",
            Category: categorySummary,
            RiskScore: cappedRisk,
            SummaryMessage: $"Bài đăng bị từ chối tự động ({categorySummary} • Rủi ro {cappedRisk}/100). Vui lòng chỉnh sửa nội dung trước khi đăng.",
            Reasons: reasons.Distinct().ToArray());
    }

    private static bool ContainsPhrase(string paddedSpaced, string compact, string phrase, bool checkCompact)
    {
        if (paddedSpaced.Contains($" {phrase} ", StringComparison.Ordinal))
        {
            return true;
        }

        if (!checkCompact) return false;
        var compactPhrase = phrase.Replace(" ", string.Empty, StringComparison.Ordinal);
        return compactPhrase.Length >= 6 && compact.Contains(compactPhrase, StringComparison.Ordinal);
    }

    private static bool HasRepeatedWordBurst(string[] tokens, int threshold)
    {
        if (tokens.Length < threshold) return false;
        var run = 1;
        for (var i = 1; i < tokens.Length; i++)
        {
            if (string.Equals(tokens[i], tokens[i - 1], StringComparison.Ordinal))
            {
                run++;
                if (run >= threshold) return true;
            }
            else
            {
                run = 1;
            }
        }
        return false;
    }
}
