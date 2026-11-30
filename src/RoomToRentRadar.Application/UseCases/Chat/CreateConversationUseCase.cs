using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.UseCases.Chat;

public sealed class CreateConversationUseCase : ICreateConversationUseCase
{
    private readonly IConversationRepository _conversationRepository;
    private readonly IRoomReader _roomReader;
    private readonly TimeProvider _timeProvider;

    public CreateConversationUseCase(IConversationRepository conversationRepository, IRoomReader roomReader, TimeProvider timeProvider)
    {
        _conversationRepository = conversationRepository ?? throw new ArgumentNullException(nameof(conversationRepository));
        _roomReader = roomReader ?? throw new ArgumentNullException(nameof(roomReader));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<ConversationResponse> ExecuteAsync(Guid tenantId, string roomId, CancellationToken cancellationToken = default)
    {
        if (tenantId == Guid.Empty)
        {
            throw new RequestValidationException("userId", "User identifier is required.");
        }

        var room = await _roomReader.GetByIdAsync(roomId, cancellationToken)
            ?? throw new NotFoundException("Room was not found.");
        if (!room.IsDisplayable || room.LandlordId is not Guid landlordId || landlordId == Guid.Empty)
        {
            throw new ConcurrencyConflictException("A conversation cannot be created for a room that is no longer available.");
        }

        var conversation = Conversation.Create(room.Id, tenantId, landlordId, _timeProvider.GetUtcNow());
        var saved = await _conversationRepository.CreateIfNotExistsAsync(conversation, cancellationToken);
        return ChatDtoMapper.ToResponse(saved);
    }
}
