using System.Text.Json.Serialization;

namespace RoomToRentRadar.Models.Contracts;

public sealed class SupportFaqItemContract
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("question")]
    public string Question { get; set; } = string.Empty;

    [JsonPropertyName("answer")]
    public string Answer { get; set; } = string.Empty;
}
