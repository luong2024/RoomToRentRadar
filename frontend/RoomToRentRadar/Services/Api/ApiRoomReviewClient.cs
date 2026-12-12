using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RoomToRentRadar.Services.Api;

public sealed class ApiRoomReviewClient(HttpClient http)
{
    public async Task<IReadOnlyList<RoomRating>> GetSummariesAsync(IEnumerable<int> roomIds)
    {
        var summaries = new List<RoomRating>();
        foreach (var batch in roomIds.Distinct().Chunk(100))
        {
            var query = string.Join("&", batch.Select(id =>
                "roomId=" + id.ToString(CultureInfo.InvariantCulture)));
            var ratings = await http.GetFromJsonAsync(
                $"api/rooms/reviews?{query}", RoomReviewJsonContext.Default.ListRoomRating);
            summaries.AddRange(ratings ?? []);
        }
        return summaries;
    }

    public async Task<RoomReviewText?> GetLatestAsync(int roomId)
    {
        var uri = string.Create(CultureInfo.InvariantCulture, $"api/rooms/reviews/{roomId}/latest");
        using var response = await http.GetAsync(uri);
        response.EnsureSuccessStatusCode();
        return response.StatusCode == System.Net.HttpStatusCode.NoContent
            ? null
            : await response.Content.ReadFromJsonAsync(RoomReviewJsonContext.Default.RoomReviewText);
    }

    public async Task<RoomRating> SaveAsync(int roomId, int stars, string comment)
    {
        var uri = string.Create(CultureInfo.InvariantCulture, $"api/rooms/reviews/{roomId}");
        using var response = await http.PutAsJsonAsync(
            uri, new RoomReviewSubmission(stars, true, comment), RoomReviewJsonContext.Default.RoomReviewSubmission);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync(RoomReviewJsonContext.Default.RoomRating)
            ?? throw new InvalidOperationException("The room review response was empty.");
    }
}

public sealed record RoomRating(int RoomId, double Average, int Count);
public sealed record RoomReviewText(int Stars, string Comment);

internal sealed record RoomReviewSubmission(int Stars, bool ConfirmStayed, string Comment);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(List<RoomRating>))]
[JsonSerializable(typeof(RoomRating))]
[JsonSerializable(typeof(RoomReviewText))]
[JsonSerializable(typeof(RoomReviewSubmission))]
internal sealed partial class RoomReviewJsonContext : JsonSerializerContext;
