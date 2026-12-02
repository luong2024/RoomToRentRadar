using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Chat;

/// <summary>Lists conversations of the authenticated participant ordered by latest activity (US14 AC3, <c>operationId: listMyConversations</c>).</summary>
public interface IListMyConversationsUseCase
{
    Task<PagedResult<ConversationDto>> ExecuteAsync(string userId, int pageNumber = 1, int pageSize = 20, CancellationToken ct = default);
}
