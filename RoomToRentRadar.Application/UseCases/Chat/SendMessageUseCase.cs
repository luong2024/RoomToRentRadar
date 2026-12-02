using System.Diagnostics;
using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Chat;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;
using RoomToRentRadar.Ports.Inbound.UseCases.Chat;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;

namespace RoomToRentRadar.Application.UseCases.Chat;

/// <summary>
/// Persists a text message idempotently and dispatches realtime/push notifications
/// (US14 AC2, UC-17, BR-CHT-02..07, <c>operationId: sendMessage</c>).
/// </summary>
public sealed class SendMessageUseCase : ISendMessageUseCase
{
    private readonly IConversationRepository _conversationRepository;
    private readonly IRoomRepository _roomRepository;
    private readonly IUserRepository _userRepository;
    private readonly IMessageRepository _messageRepository;
    private readonly IRealtimeNotifierPort _realtimeNotifier;
    private readonly IPushNotificationPort _pushNotifier;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IClock _clock;

    public SendMessageUseCase(
        IConversationRepository conversationRepository,
        IRoomRepository roomRepository,
        IUserRepository userRepository,
        IMessageRepository messageRepository,
        IRealtimeNotifierPort realtimeNotifier,
        IPushNotificationPort pushNotifier,
        IUnitOfWork unitOfWork,
        IClock clock)
    {
        _conversationRepository = conversationRepository ?? throw new ArgumentNullException(nameof(conversationRepository));
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _messageRepository = messageRepository ?? throw new ArgumentNullException(nameof(messageRepository));
        _realtimeNotifier = realtimeNotifier ?? throw new ArgumentNullException(nameof(realtimeNotifier));
        _pushNotifier = pushNotifier ?? throw new ArgumentNullException(nameof(pushNotifier));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<MessageDto> ExecuteAsync(
        string senderId,
        string conversationId,
        SendMessageRequest request,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(senderId);
        if (request is null)
        {
            throw new DomainValidationException("Message payload is required.", ProblemCodes.ValidationFailed);
        }

        var normalizedSenderId = senderId.Trim();
        var conversation = await ChatRulesHelper
            .GetParticipantConversationOrThrowAsync(_conversationRepository, conversationId, normalizedSenderId, ct)
            .ConfigureAwait(false);

        var now = _clock.UtcNow;
        var room = await _roomRepository.GetByIdAsync(conversation.RoomId, ct).ConfigureAwait(false);
        if (room is null || !Conversation.CanSendMessages(room.Status, room.LastUpdatedAtUtc, now))
        {
            throw new InvalidStateTransitionException(
                "Room is no longer available.",
                ProblemCodes.ListingNotAvailable);
        }

        var candidate = Message.Create(
            conversationId: conversation.Id,
            senderId: normalizedSenderId,
            clientMessageId: request.ClientMessageId,
            body: request.Body,
            utcNow: now);

        MessageInsertResult? insertResult = null;
        string? preview = null;

        await _unitOfWork.ExecuteAsync(async innerCt =>
        {
            insertResult = await _messageRepository.AddIdempotentAsync(candidate, innerCt).ConfigureAwait(false);
            if (!insertResult.Inserted)
            {
                if (!string.Equals(insertResult.Message.ConversationId, conversation.Id, StringComparison.Ordinal))
                {
                    throw new DomainValidationException(
                        "ClientMessageId was already used in another conversation.",
                        ProblemCodes.ValidationFailed);
                }

                return;
            }

            preview = Conversation.BuildPreview(insertResult.Message.Body);
            await _conversationRepository
                .UpdateLastMessageAsync(conversation.Id, preview, insertResult.Message.SentAtUtc, innerCt)
                .ConfigureAwait(false);
            await _conversationRepository
                .UpsertLastReadAtAsync(conversation.Id, normalizedSenderId, insertResult.Message.SentAtUtc, innerCt)
                .ConfigureAwait(false);
        }, ct).ConfigureAwait(false);

        var dto = ChatMapper.ToDto(insertResult!.Message);
        if (insertResult.Inserted)
        {
            await DispatchNotificationsBestEffortAsync(
                conversation,
                normalizedSenderId,
                dto,
                preview!,
                ct).ConfigureAwait(false);
        }

        return dto;
    }

    private async Task DispatchNotificationsBestEffortAsync(
        Conversation conversation,
        string senderId,
        MessageDto messageDto,
        string preview,
        CancellationToken ct)
    {
        var recipientId = conversation.GetOtherParticipantId(senderId);

        try
        {
            await _realtimeNotifier
                .NotifyMessageReceivedAsync(recipientId, messageDto, ct)
                .ConfigureAwait(false);

            var sender = await _userRepository.GetByIdAsync(senderId, ct).ConfigureAwait(false);
            var senderDisplayName = sender?.FullName ?? "User";

            await _pushNotifier
                .NotifyNewMessageAsync(recipientId, senderDisplayName, conversation.Id, preview, ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"[CHAT_NOTIFY_ERROR] Conversation '{conversation.Id}': {ex.Message}");
        }
    }
}
