using System.Text;
using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Api.Repositories;
using RoomToRentRadar.Api.Services.Ai;
using RoomToRentRadar.Api.Services.Mapping;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Services.Compare;

public interface IRoomComparisonService
{
    Task<CompareAiSummaryResponse> CompareAsync(
        CompareAiSummaryRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>Không tìm thấy phòng, hoặc phòng chưa duyệt / đã xóa nên không được so sánh công khai.</summary>
public sealed class CompareRoomNotFoundException(string listingId)
    : Exception($"Không tìm thấy phòng '{listingId}' hoặc phòng chưa được duyệt.")
{
    public string ListingId { get; } = listingId;
}

/// <summary>
/// US14 / T14.1 — so sánh 2 phòng: chấm 3 trục /10 (chi phí, khoảng cách ICTU, không gian &amp; tiện ích),
/// chọn phòng nên thuê theo điểm tổng, rồi nhờ LLM viết đoạn tóm tắt dựa trên đúng các số liệu đó.
/// LLM tắt hoặc lỗi thì dùng tóm tắt sinh theo luật (cùng kết luận).
/// </summary>
public sealed class RoomComparisonService(
    IListingRepository listingRepository,
    IAiTextGenerator aiTextGenerator,
    TimeProvider timeProvider) : IRoomComparisonService
{
    private const string SystemPrompt =
        """
        Bạn là trợ lý tư vấn thuê phòng trọ cho sinh viên Trường ĐH CNTT&TT Thái Nguyên (ICTU).
        Người dùng gửi số liệu so sánh 2 phòng đã được hệ thống chấm điểm sẵn trên thang 10.
        Viết đoạn "Tóm tắt & Đánh giá" bằng tiếng Việt, tối đa 4 câu, giọng thân thiện, không dùng markdown.
        Chỉ dùng số liệu được cung cấp, không bịa thêm tiện ích, giá hay địa điểm.
        Kết luận phải trùng với "Phòng nên chọn" trong dữ liệu; nếu ngang điểm thì gợi ý chọn theo tiêu chí ưu tiên.
        """;

    public async Task<CompareAiSummaryResponse> CompareAsync(
        CompareAiSummaryRequest request,
        CancellationToken cancellationToken = default)
    {
        var (roomAId, roomBId) = Validate(request);
        var roomA = await LoadComparableAsync(roomAId, cancellationToken);
        var roomB = await LoadComparableAsync(roomBId, cancellationToken);

        var a = ToScoredRoom(roomA);
        var b = ToScoredRoom(roomB);
        var axes = new List<CompareAxisDto>
        {
            Axis(CompareAxisKeys.Cost, "Chi phí", a.CostScore, b.CostScore),
            Axis(CompareAxisKeys.Distance, "Khoảng cách tới ICTU", a.DistanceScore, b.DistanceScore),
            Axis(CompareAxisKeys.Space, "Không gian & tiện ích", a.SpaceScore, b.SpaceScore)
        };

        var winner = RoomComparisonScorer.WinnerOf(a.OverallScore, b.OverallScore);
        var highlights = BuildHighlights(a, b, axes, winner);
        var aiSummary = await aiTextGenerator.GenerateAsync(
            SystemPrompt,
            [new AiChatTurn(IsUser: true, BuildAiFacts(a, b, axes, winner))],
            cancellationToken);

        return new CompareAiSummaryResponse
        {
            RoomA = a,
            RoomB = b,
            Axes = axes,
            Winner = winner,
            RecommendedRoomId = winner switch
            {
                CompareWinner.A => a.Id,
                CompareWinner.B => b.Id,
                _ => null
            },
            Summary = string.IsNullOrWhiteSpace(aiSummary) ? string.Join(" ", highlights) : aiSummary.Trim(),
            SummarySource = string.IsNullOrWhiteSpace(aiSummary) ? CompareSummarySource.Rule : CompareSummarySource.Ai,
            Highlights = highlights,
            GeneratedAt = timeProvider.GetUtcNow()
        };
    }

    private static (string RoomAId, string RoomBId) Validate(CompareAiSummaryRequest? request)
    {
        var errors = new Dictionary<string, string[]>();
        var roomAId = request?.RoomAId?.Trim() ?? string.Empty;
        var roomBId = request?.RoomBId?.Trim() ?? string.Empty;

        if (roomAId.Length == 0)
        {
            errors[nameof(CompareAiSummaryRequest.RoomAId)] = ["Chưa chọn Phòng A."];
        }

        if (roomBId.Length == 0)
        {
            errors[nameof(CompareAiSummaryRequest.RoomBId)] = ["Chưa chọn Phòng B."];
        }

        if (errors.Count == 0 && string.Equals(roomAId, roomBId, StringComparison.OrdinalIgnoreCase))
        {
            errors[nameof(CompareAiSummaryRequest.RoomBId)] = ["Phòng B phải khác Phòng A."];
        }

        return errors.Count > 0 ? throw new RequestValidationException(errors) : (roomAId, roomBId);
    }

    private async Task<ListingDocument> LoadComparableAsync(string listingId, CancellationToken cancellationToken)
    {
        var listing = await listingRepository.GetByIdAsync(listingId, cancellationToken);
        return listing is not null && listing.IsDetailVisible()
            ? listing
            : throw new CompareRoomNotFoundException(listingId);
    }

    private static ComparedRoomDto ToScoredRoom(ListingDocument listing)
    {
        var amenities = listing.Amenities.Count(a => !string.IsNullOrWhiteSpace(a));
        var cost = RoomComparisonScorer.CostScore(listing.Rent);
        var distance = RoomComparisonScorer.DistanceScore(listing.DistanceMeters);
        var space = RoomComparisonScorer.SpaceScore(listing.Area, amenities);

        return new ComparedRoomDto
        {
            Id = listing.Id,
            Title = listing.Title,
            Rent = listing.Rent,
            Area = listing.Area,
            DistanceMeters = listing.DistanceMeters,
            AmenitiesCount = amenities,
            ThumbnailUrl = listing.CoverPhotoUrl(),
            CostScore = cost,
            DistanceScore = distance,
            SpaceScore = space,
            OverallScore = RoomComparisonScorer.Overall(cost, distance, space)
        };
    }

    private static CompareAxisDto Axis(string key, string label, double scoreA, double scoreB) => new()
    {
        Key = key,
        Label = label,
        ScoreA = scoreA,
        ScoreB = scoreB,
        Winner = RoomComparisonScorer.WinnerOf(scoreA, scoreB)
    };

    private static List<string> BuildHighlights(
        ComparedRoomDto a,
        ComparedRoomDto b,
        IReadOnlyList<CompareAxisDto> axes,
        string winner)
    {
        var highlights = new List<string>();

        var rentGap = Math.Abs(a.Rent - b.Rent);
        highlights.Add(rentGap == 0
            ? "Chi phí: hai phòng cùng giá thuê."
            : $"Chi phí: {Label(a.Rent < b.Rent)} rẻ hơn {FormatVnd(rentGap)}/tháng.");

        var distanceGap = Math.Abs(a.DistanceMeters - b.DistanceMeters);
        highlights.Add(distanceGap < 1
            ? "Đi lại: hai phòng cách ICTU như nhau."
            : $"Đi lại: {Label(a.DistanceMeters < b.DistanceMeters)} gần ICTU hơn {FormatDistance(distanceGap)}.");

        highlights.Add(SpaceHighlight(a, b));

        var strengths = axes
            .Where(x => x.Winner != CompareWinner.Tie)
            .GroupBy(x => x.Winner)
            .ToDictionary(g => g.Key, g => string.Join(" và ", g.Select(x => StrengthPhrase(x.Key))));

        highlights.Add(winner switch
        {
            CompareWinner.Tie =>
                $"Kết luận: hai phòng ngang điểm ({FormatScore(a.OverallScore)} và {FormatScore(b.OverallScore)}/10), hãy chọn theo tiêu chí bạn ưu tiên.",
            _ => Conclusion(winner, winner == CompareWinner.A ? a : b, strengths)
        });

        return highlights;
    }

    private static string SpaceHighlight(ComparedRoomDto a, ComparedRoomDto b)
    {
        var areaGap = Math.Abs(a.Area - b.Area);
        var amenityGap = Math.Abs(a.AmenitiesCount - b.AmenitiesCount);
        if (areaGap < 0.5 && amenityGap == 0)
        {
            return "Không gian: hai phòng tương đương về diện tích và tiện ích.";
        }

        var parts = new List<string>();
        if (areaGap >= 0.5)
        {
            parts.Add($"{Label(a.Area > b.Area)} rộng hơn {VietnameseFormat.Decimal1(areaGap)} m²");
        }

        if (amenityGap > 0)
        {
            parts.Add($"{Label(a.AmenitiesCount > b.AmenitiesCount)} có thêm {amenityGap} tiện ích");
        }

        return $"Không gian: {string.Join(", ", parts)}.";
    }

    private static string Conclusion(
        string winner,
        ComparedRoomDto winnerRoom,
        IReadOnlyDictionary<string, string> strengths)
    {
        var loser = winner == CompareWinner.A ? CompareWinner.B : CompareWinner.A;
        var sentence = $"Kết luận: nên chọn Phòng {winner} ({FormatScore(winnerRoom.OverallScore)}/10)";
        if (strengths.TryGetValue(winner, out var winnerStrength))
        {
            sentence += $" nhờ ưu thế {winnerStrength}";
        }

        return strengths.TryGetValue(loser, out var loserStrength)
            ? $"{sentence}; Phòng {loser} hợp hơn nếu bạn ưu tiên {loserStrength}."
            : $"{sentence}.";
    }

    private static string BuildAiFacts(
        ComparedRoomDto a,
        ComparedRoomDto b,
        IReadOnlyList<CompareAxisDto> axes,
        string winner)
    {
        var sb = new StringBuilder();
        AppendRoom(sb, "Phòng A", a);
        AppendRoom(sb, "Phòng B", b);
        sb.AppendLine("Điểm từng tiêu chí (A / B, thang 10):");
        foreach (var axis in axes)
        {
            sb.AppendLine($"- {axis.Label}: {FormatScore(axis.ScoreA)} / {FormatScore(axis.ScoreB)} (hơn: {axis.Winner})");
        }

        sb.AppendLine($"Điểm tổng: A {FormatScore(a.OverallScore)}, B {FormatScore(b.OverallScore)}.");
        sb.AppendLine(winner == CompareWinner.Tie ? "Phòng nên chọn: ngang điểm." : $"Phòng nên chọn: Phòng {winner}.");
        return sb.ToString();
    }

    private static void AppendRoom(StringBuilder sb, string label, ComparedRoomDto room) =>
        sb.AppendLine(
            $"{label}: \"{room.Title}\", giá {FormatVnd(room.Rent)}/tháng, {VietnameseFormat.Decimal1(room.Area)} m², " +
            $"cách ICTU {FormatDistance(room.DistanceMeters)}, {room.AmenitiesCount} tiện ích.");

    private static string StrengthPhrase(string axisKey) => axisKey switch
    {
        CompareAxisKeys.Cost => "giá thuê",
        CompareAxisKeys.Distance => "khoảng cách tới ICTU",
        _ => "không gian và tiện ích"
    };

    private static string Label(bool isA) => isA ? "Phòng A" : "Phòng B";

    private static string FormatScore(double score) => VietnameseFormat.Score(score);

    private static string FormatVnd(decimal value) => VietnameseFormat.Vnd(value);

    private static string FormatDistance(double meters) => VietnameseFormat.Distance(meters);
}
