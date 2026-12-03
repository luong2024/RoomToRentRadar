using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using RoomToRentRadar.Shared.Chat;

namespace RoomToRentRadar.SqliteDataAccess.Converters;

public sealed class ChatConversationStatusConverter()
    : ValueConverter<ChatConversationStatus, string>(
        v => ToWire(v),
        v => FromWire(v))
{
    private static string ToWire(ChatConversationStatus status) => status switch
    {
        ChatConversationStatus.AiActive => "ai_active",
        ChatConversationStatus.HandoffPending => "handoff_pending",
        ChatConversationStatus.LandlordActive => "landlord_active",
        ChatConversationStatus.Closed => "closed",
        _ => "ai_active"
    };

    private static ChatConversationStatus FromWire(string value) => value switch
    {
        "ai_active" => ChatConversationStatus.AiActive,
        "handoff_pending" => ChatConversationStatus.HandoffPending,
        "landlord_active" => ChatConversationStatus.LandlordActive,
        "closed" => ChatConversationStatus.Closed,
        _ => ChatConversationStatus.AiActive
    };
}

public sealed class ChatSenderRoleConverter()
    : ValueConverter<ChatSenderRole, string>(
        v => ToWire(v),
        v => FromWire(v))
{
    private static string ToWire(ChatSenderRole role) => role switch
    {
        ChatSenderRole.Student => "student",
        ChatSenderRole.AiAssistant => "ai_assistant",
        ChatSenderRole.Landlord => "landlord",
        ChatSenderRole.System => "system",
        _ => "student"
    };

    private static ChatSenderRole FromWire(string value) => value switch
    {
        "student" => ChatSenderRole.Student,
        "ai_assistant" => ChatSenderRole.AiAssistant,
        "landlord" => ChatSenderRole.Landlord,
        "system" => ChatSenderRole.System,
        _ => ChatSenderRole.Student
    };
}
