using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Application.UseCases.Chat;

public sealed class GetConversationDetailUseCase : IGetConversationDetailUseCase
{
    private readonly IConversationRepository _conversationRepository;

    public GetConversationDetailUseCase(IConversationRepository conversationRepository) =>
        _conversationRepository = conversationRepository ?? throw new ArgumentNullException(nameof(conversationRepository));

    public async Task<ConversationResponse> ExecuteAsync(Guid userId, string conversationId, CancellationToken cancellationToken = default) =>
        ChatDtoMapper.ToResponse(await ChatConversationAccess.GetForParticipantAsync(_conversationRepository, userId, conversationId, cancellationToken), userId);
}
