using RoomToRentRadar.Ports.Contracts.Responses.Chat;

namespace RoomToRentRadar.Services.Chat.Core;

/// <summary>A message pushed by the hub, flagged when it is the echo of my own send.</summary>
public sealed record ChatMessageEvent(MessageDto Message, bool IsMine);
