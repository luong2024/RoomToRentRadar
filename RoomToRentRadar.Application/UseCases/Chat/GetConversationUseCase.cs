using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;
using RoomToRentRadar.Ports.Inbound.UseCases.Chat;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Chat;

/// <summary>
/// Returns one conversation header scoped to its two participants
/// (US14, BR-CHT-02, <c>operationId: getConversation</c>).
/// </summary>
public sealed class GetConversationUseCase : IGetConversationUseCase
{
    private readonly IConversationRepository _conversationRepository;
    private readonly IPhotoStoragePort _photoStorage;
    private readonly IClock _clock;

    public GetConversationUseCase(
        IConversationRepository conversationRepository,
        IPhotoStoragePort photoStorage,
        IClock clock)
    {
        _conversationRepository = conversationRepository ?? throw new ArgumentNullException(nameof(conversationRepository));
        _photoStorage = photoStorage ?? throw new ArgumentNullException(nameof(photoStorage));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<ConversationDto> ExecuteAsync(string userId, string conversationId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        if (string.IsNullOrWhiteSpace(conversationId))
        {
            throw new EntityNotFoundException(ProblemCodes.NotFound, "Conversation was not found.");
        }

        var summary = await _conversationRepository
            .GetSummaryForParticipantAsync(conversationId.Trim(), userId.Trim(), ct)
            .ConfigureAwait(false)
            ?? throw new EntityNotFoundException(ProblemCodes.NotFound, "Conversation was not found.");

        return ChatMapper.ToDto(summary, _photoStorage, _clock.UtcNow);
    }
}
