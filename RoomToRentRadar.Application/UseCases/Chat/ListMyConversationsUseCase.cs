using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;
using RoomToRentRadar.Ports.Inbound.UseCases.Chat;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Chat;

/// <summary>
/// Lists conversations of the current participant ordered by latest activity
/// (US14 AC3, UC-17, <c>operationId: listMyConversations</c>).
/// </summary>
public sealed class ListMyConversationsUseCase : IListMyConversationsUseCase
{
    private readonly IConversationRepository _conversationRepository;
    private readonly IPhotoStoragePort _photoStorage;
    private readonly IClock _clock;

    public ListMyConversationsUseCase(
        IConversationRepository conversationRepository,
        IPhotoStoragePort photoStorage,
        IClock clock)
    {
        _conversationRepository = conversationRepository ?? throw new ArgumentNullException(nameof(conversationRepository));
        _photoStorage = photoStorage ?? throw new ArgumentNullException(nameof(photoStorage));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<PagedResult<ConversationDto>> ExecuteAsync(
        string userId,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        var page = PageRequest.Normalize(pageNumber, pageSize);
        var rows = await _conversationRepository
            .ListByParticipantAsync(userId.Trim(), page.PageNumber, page.PageSize, ct)
            .ConfigureAwait(false);

        var now = _clock.UtcNow;
        var items = rows.Items
            .Select(row => ChatMapper.ToDto(row, _photoStorage, now))
            .ToList();

        return PagedResultFactory.Create(items, rows.TotalCount, page);
    }
}
