using System.Text.Json.Serialization;

namespace RoomToRentRadar.Shared.Chat;

public enum ChatConversationStatus
{
    [JsonStringEnumMemberName("ai_active")]
    AiActive,

    [JsonStringEnumMemberName("handoff_pending")]
    HandoffPending,

    [JsonStringEnumMemberName("landlord_active")]
    LandlordActive,

    [JsonStringEnumMemberName("closed")]
    Closed
}
