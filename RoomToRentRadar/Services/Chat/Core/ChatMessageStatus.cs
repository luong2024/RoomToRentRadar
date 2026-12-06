namespace RoomToRentRadar.Services.Chat.Core;

/// <summary>Delivery state of one of my own messages (UC-17 A1, SCR-CHAT-02).</summary>
public enum ChatMessageStatus
{
    Sending,
    Sent,
    NotSent
}
