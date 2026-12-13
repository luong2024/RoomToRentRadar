using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace RoomToRentRadar.Models.Contracts;

public sealed class SupportChatRequestContract
{
    [JsonPropertyName("question")]
    public string Question { get; set; } = string.Empty;

    [JsonPropertyName("campusId")]
    public string CampusId { get; set; } = "ictu-main";
}

public sealed class SupportChatResponseContract
{
    [JsonPropertyName("reply")]
    public string Reply { get; set; } = string.Empty;

    [JsonPropertyName("suggestedRoomIds")]
    public List<string> SuggestedRoomIds { get; set; } = [];
}

public sealed class SupportFeedbackRequestContract
{
    [JsonPropertyName("email")]
    public string Email { get; set; } = string.Empty;

    [JsonPropertyName("content")]
    public string Content { get; set; } = string.Empty;

    [JsonPropertyName("recipient")]
    public string Recipient { get; set; } = "roomtorentradar.g3@gmail.com";
}

public sealed class SupportFeedbackResponseContract
{
    [JsonPropertyName("ticketId")]
    public string TicketId { get; set; } = string.Empty;

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;
}

public sealed class SupportFaqItemContract
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("question")]
    public string Question { get; set; } = string.Empty;

    [JsonPropertyName("answer")]
    public string Answer { get; set; } = string.Empty;
}

public sealed class SupportChatMessageModel
{
    public string SenderLabel { get; set; } = "AI RoomRadar";
    public string Text { get; set; } = string.Empty;
    public bool IsUser { get; set; }

    public string BubbleBgHex => IsUser ? "#0F172A" : "#EFF6FF";
    public string BubbleBorderHex => IsUser ? "#0F172A" : "#DBEAFE";
    public string SenderTextColorHex => IsUser ? "#CBD5E1" : "#1D4ED8";
    public string MessageTextColorHex => IsUser ? "#FFFFFF" : "#0F172A";
    public string BubbleMarginString => IsUser ? "36,0,0,0" : "0,0,28,0";
}
