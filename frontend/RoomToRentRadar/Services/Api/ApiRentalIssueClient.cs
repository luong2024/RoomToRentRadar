using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RoomToRentRadar.Services.Api;

public sealed class ApiRentalIssueClient(HttpClient http)
{
    private const string Endpoint = "api/maps/rental-issues";

    public async Task SubmitAsync(int roomId, string reason)
    {
        using var response = await http.PostAsJsonAsync(Endpoint, new RentalIssueRequest(roomId, reason),
            RentalIssueJsonContext.Default.RentalIssueRequest);
        response.EnsureSuccessStatusCode();
    }

    public async Task<IReadOnlyList<RentalIssueNotice>> ListAsync() =>
        await http.GetFromJsonAsync(Endpoint, RentalIssueJsonContext.Default.ListRentalIssueNotice) ?? [];
}

public sealed record RentalIssueNotice(int Id, int RoomId, string Reason, string Status, string CreatedAt)
{
    public string StatusLabel => Status switch
    {
        "Pending" => "Chờ xử lý",
        "Reviewed" => "Đã xem",
        "Resolved" => "Đã xử lý",
        _ => Status
    };
}

internal sealed record RentalIssueRequest(int RoomId, string Reason);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(RentalIssueRequest))]
[JsonSerializable(typeof(List<RentalIssueNotice>))]
internal partial class RentalIssueJsonContext : JsonSerializerContext;
