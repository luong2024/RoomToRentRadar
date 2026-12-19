using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace RoomToRentRadar.Models.Contracts;

/// <summary>Giới hạn đầu vào chatbot khớp 1-1 với <c>SupportChatLimits</c> của Backend T15.1.</summary>
public static class SupportChatLimitsContract
{
    public const int MaxMessageLength = 500;
    public const int MaxHistoryTurnLength = 1000;
    public const int MaxHistoryTurns = 8;
    public const string RoleUser = "user";
    public const string RoleAssistant = "assistant";

    public static SupportChatRequestContract BuildBoundedRequest(
        string message,
        IReadOnlyList<SupportChatTurnContract>? history,
        string campusId = "ictu-main")
    {
        var safeMessage = (message ?? string.Empty).Trim();
        if (safeMessage.Length > MaxMessageLength)
        {
            safeMessage = safeMessage[..MaxMessageLength];
        }

        var boundedHistory = (history ?? [])
            .Where(t => !string.IsNullOrWhiteSpace(t.Text))
            .TakeLast(MaxHistoryTurns)
            .Select(t => new SupportChatTurnContract
            {
                Role = string.Equals(t.Role, RoleAssistant, StringComparison.OrdinalIgnoreCase)
                    ? RoleAssistant
                    : RoleUser,
                Text = t.Text.Length > MaxHistoryTurnLength
                    ? t.Text[..MaxHistoryTurnLength]
                    : t.Text
            })
            .ToList();

        return new SupportChatRequestContract
        {
            Message = safeMessage,
            History = boundedHistory,
            CampusId = campusId
        };
    }
}

/// <summary>Body gửi lên <c>POST /api/v1/support/chat</c> khớp <c>SupportChatRequest</c> (T15.1).</summary>
public sealed class SupportChatRequestContract
{
    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;

    [JsonPropertyName("history")]
    public List<SupportChatTurnContract> History { get; set; } = [];

    [JsonPropertyName("campusId")]
    public string? CampusId { get; set; } = "ictu-main";
}

public sealed class SupportChatTurnContract
{
    [JsonPropertyName("role")]
    public string Role { get; set; } = SupportChatLimitsContract.RoleUser;

    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;
}

/// <summary>Response trả về từ <c>POST /api/v1/support/chat</c> khớp <c>SupportChatResponse</c> (T15.1).</summary>
public sealed class SupportChatResponseContract
{
    [JsonPropertyName("reply")]
    public string Reply { get; set; } = string.Empty;

    [JsonPropertyName("replySource")]
    public string ReplySource { get; set; } = "rule";

    [JsonPropertyName("suggestedListings")]
    public List<ListingCardDto> SuggestedListings { get; set; } = [];

    [JsonPropertyName("criteria")]
    public SupportChatCriteriaContract Criteria { get; set; } = new();

    [JsonPropertyName("quickPrompts")]
    public List<string> QuickPrompts { get; set; } = [];

    [JsonPropertyName("generatedAt")]
    public DateTimeOffset GeneratedAt { get; set; }
}

public sealed class SupportChatCriteriaContract
{
    [JsonPropertyName("minRent")]
    public decimal? MinRent { get; set; }

    [JsonPropertyName("maxRent")]
    public decimal? MaxRent { get; set; }

    [JsonPropertyName("maxDistanceMeters")]
    public double? MaxDistanceMeters { get; set; }

    [JsonPropertyName("roomType")]
    public string? RoomType { get; set; }
}

public static class SupportFeedbackLimitsContract
{
    public const int MinContentLength = 10;
    public const int MaxContentLength = 2000;
    public const int MaxEmailLength = 254;
}

public sealed class SupportFeedbackRequestContract
{
    [JsonPropertyName("email")]
    public string Email { get; set; } = string.Empty;

    [JsonPropertyName("content")]
    public string Content { get; set; } = string.Empty;
}

public sealed class SupportFeedbackResponseContract
{
    [JsonPropertyName("ticketId")]
    public string TicketId { get; set; } = string.Empty;

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = "Received";

    [JsonPropertyName("createdAt")]
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class SupportFaqItemContract
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("category")]
    public string Category { get; set; } = string.Empty;

    [JsonPropertyName("question")]
    public string Question { get; set; } = string.Empty;

    [JsonPropertyName("answer")]
    public string Answer { get; set; } = string.Empty;
}

public sealed class SupportContactInfoContract
{
    [JsonPropertyName("hotline")]
    public string Hotline { get; set; } = string.Empty;

    [JsonPropertyName("hotlineHours")]
    public string HotlineHours { get; set; } = string.Empty;

    [JsonPropertyName("zalo")]
    public string Zalo { get; set; } = string.Empty;

    [JsonPropertyName("supportEmail")]
    public string SupportEmail { get; set; } = string.Empty;

    [JsonPropertyName("reportListingPath")]
    public string ReportListingPath { get; set; } = "/api/v1/listings/{listingId}/reports";
}

public sealed class SupportFeedbackSubmissionException : Exception
{
    public int StatusCode { get; }

    public string UserMessage { get; }

    public SupportFeedbackSubmissionException(
        int statusCode,
        string userMessage,
        Exception? innerException = null)
        : base(userMessage, innerException)
    {
        StatusCode = statusCode;
        UserMessage = userMessage;
    }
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
