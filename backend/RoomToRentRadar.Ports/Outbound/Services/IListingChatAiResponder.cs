using RoomToRentRadar.Ports.Models.Chat;

namespace RoomToRentRadar.Ports.Outbound.Services;

public interface IListingChatAiResponder
{
    Task<AiChatReply> GenerateReplyAsync(
        ListingChatContext context,
        string userMessage,
        CancellationToken cancellationToken);
}
