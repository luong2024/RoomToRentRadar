using System.Text.Json.Serialization;

namespace RoomToRentRadar.Shared.Chat;

public enum ChatSenderRole
{
    [JsonStringEnumMemberName("student")]
    Student,

    [JsonStringEnumMemberName("ai_assistant")]
    AiAssistant,

    [JsonStringEnumMemberName("landlord")]
    Landlord,

    [JsonStringEnumMemberName("system")]
    System
}
