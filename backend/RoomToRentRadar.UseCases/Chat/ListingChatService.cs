using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Inbound;
using RoomToRentRadar.Ports.Models.Chat;
using RoomToRentRadar.Ports.Models.Common;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Services;
using RoomToRentRadar.Shared.Chat;
using RoomToRentRadar.Shared.Listings;
using RoomToRentRadar.Shared.Pagination;

namespace RoomToRentRadar.UseCases.Chat;

public sealed class ListingChatService(
    IChatRepository chatRepository,
    IUnitOfWork unitOfWork,
    IListingChatQueryService queryService,
    IListingChatAiOrchestrator aiOrchestrator,
    IChatRealtimeNotifier realtimeNotifier) : IChatUseCase
{
    public async Task<UseCaseResult<ChatConversationDto>> GetOrCreateListingConversationAsync(
        Guid listingId,
        Guid studentId,
        string studentName,
        CancellationToken cancellationToken)
    {
        var listing = await chatRepository.GetListingForChatAsync(listingId, cancellationToken);
        if (listing is null)
        {
            return UseCaseResult<ChatConversationDto>.Failure(
                new ApplicationError(ChatErrorCodes.ListingNotFound, "Listing was not found."));
        }

        if (listing.OwnerId == studentId)
        {
            return UseCaseResult<ChatConversationDto>.Failure(
                new ApplicationError(ChatErrorCodes.CannotChatOwnListing, "Owners cannot start a student chat on their own listing."));
        }

        var existing = await chatRepository.GetConversationByListingAndStudentAsync(listingId, studentId, cancellationToken);
        if (existing is not null)
        {
            return UseCaseResult<ChatConversationDto>.Success(ChatDtoMapper.MapConversation(existing));
        }

        if (listing.Status != ListingStatus.Published)
        {
            return UseCaseResult<ChatConversationDto>.Failure(
                new ApplicationError(ChatErrorCodes.ListingUnavailable, "Listing is not available for chat."));
        }

        var now = DateTime.UtcNow;
        var conversation = new ChatConversation
        {
            Id = Guid.NewGuid(),
            ListingId = listing.Id,
            StudentId = studentId,
            LandlordId = listing.OwnerId,
            Status = ChatConversationStatus.AiActive,
            LastMessageAt = now,
            CreatedAt = now,
            UpdatedAt = now
        };

        var welcomeMessage = new ChatMessage
        {
            Id = Guid.NewGuid(),
            ConversationId = conversation.Id,
            SenderRole = ChatSenderRole.AiAssistant,
            SenderUserId = null,
            SenderName = ChatTextSanitizer.AiDisplayName,
            Content = ChatTextSanitizer.BuildWelcomeMessage(studentName, listing),
            SuggestedHandoff = false,
            CreatedAt = now
        };

        var created = await chatRepository.TryCreateConversationAsync(conversation, welcomeMessage, cancellationToken);
        if (!created)
        {
            var racedExisting = await chatRepository.GetConversationByListingAndStudentAsync(
                listingId,
                studentId,
                cancellationToken);
            if (racedExisting is not null)
            {
                return UseCaseResult<ChatConversationDto>.Success(ChatDtoMapper.MapConversation(racedExisting));
            }

            return UseCaseResult<ChatConversationDto>.Failure(
                new ApplicationError(ChatErrorCodes.ConversationNotFound, "Conversation could not be created or reloaded."));
        }

        var reloaded = await chatRepository.GetConversationByIdAsync(conversation.Id, cancellationToken);
        var conversationDto = ChatDtoMapper.MapConversation(reloaded ?? conversation);
        await realtimeNotifier.NotifyConversationUpdatedAsync(conversationDto, cancellationToken);

        return UseCaseResult<ChatConversationDto>.Success(conversationDto);
    }

    public Task<UseCaseResult<ChatConversationDto>> GetConversationAsync(
        Guid conversationId,
        Guid userId,
        CancellationToken cancellationToken)
        => queryService.GetConversationAsync(conversationId, userId, cancellationToken);

    public Task<UseCaseResult<PagedResult<ChatConversationSummaryDto>>> GetConversationsAsync(
        Guid userId,
        bool asLandlord,
        ChatConversationStatus? status,
        Guid? listingId,
        string? cursor,
        int limit,
        CancellationToken cancellationToken)
        => queryService.GetConversationsAsync(userId, asLandlord, status, listingId, cursor, limit, cancellationToken);

    public Task<UseCaseResult<PagedResult<ChatMessageDto>>> GetMessagesAsync(
        Guid conversationId,
        Guid userId,
        string? cursor,
        int limit,
        CancellationToken cancellationToken)
        => queryService.GetMessagesAsync(conversationId, userId, cursor, limit, cancellationToken);

    public async Task<UseCaseResult<SendChatMessageResponse>> SendMessageAsync(
        Guid conversationId,
        Guid userId,
        string userDisplayName,
        string content,
        CancellationToken cancellationToken)
    {
        var trimmed = content?.Trim() ?? string.Empty;
        if (trimmed.Length == 0 || trimmed.Length > ChatRules.MaxMessageLength)
        {
            return UseCaseResult<SendChatMessageResponse>.Failure(
                new ApplicationError(
                    ChatErrorCodes.InvalidMessage,
                    $"Message content must be between 1 and {ChatRules.MaxMessageLength} characters."));
        }

        var conversation = await chatRepository.GetConversationByIdAsync(conversationId, cancellationToken);
        if (conversation is null)
        {
            return UseCaseResult<SendChatMessageResponse>.Failure(
                new ApplicationError(ChatErrorCodes.ConversationNotFound, "Conversation was not found."));
        }

        if (!ChatDtoMapper.IsParticipant(conversation, userId))
        {
            return UseCaseResult<SendChatMessageResponse>.Failure(
                new ApplicationError(ChatErrorCodes.ConversationForbidden, "You do not have access to this conversation."));
        }

        if (conversation.Status == ChatConversationStatus.Closed)
        {
            return UseCaseResult<SendChatMessageResponse>.Failure(
                new ApplicationError(ChatErrorCodes.ConversationClosed, "This conversation is closed."));
        }

        var isLandlord = conversation.LandlordId == userId;
        var now = DateTime.UtcNow;
        var senderName = ChatTextSanitizer.NormalizeSenderName(
            userDisplayName,
            isLandlord ? "Chủ nhà" : "Sinh viên");

        var userMessage = new ChatMessage
        {
            Id = Guid.NewGuid(),
            ConversationId = conversation.Id,
            SenderRole = isLandlord ? ChatSenderRole.Landlord : ChatSenderRole.Student,
            SenderUserId = userId,
            SenderName = senderName,
            Content = trimmed,
            SuggestedHandoff = false,
            CreatedAt = now
        };

        chatRepository.AddMessage(userMessage);
        conversation.LastMessageAt = now;
        conversation.UpdatedAt = now;

        if (isLandlord && conversation.Status != ChatConversationStatus.LandlordActive)
        {
            conversation.Status = ChatConversationStatus.LandlordActive;
        }

        ChatMessage? aiReplyEntity = null;
        if (aiOrchestrator.ShouldTriggerAi(conversation, isLandlord, trimmed))
        {
            aiReplyEntity = await aiOrchestrator.TryGenerateReplyAsync(
                conversation,
                trimmed,
                now,
                cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        var conversationDto = ChatDtoMapper.MapConversation(conversation);
        var userMessageDto = ChatDtoMapper.MapMessage(userMessage);
        var aiMessageDto = aiReplyEntity is null ? null : ChatDtoMapper.MapMessage(aiReplyEntity);

        await realtimeNotifier.NotifyMessageAsync(conversationDto, userMessageDto, cancellationToken);
        if (aiMessageDto is not null)
        {
            await realtimeNotifier.NotifyMessageAsync(conversationDto, aiMessageDto, cancellationToken);
        }

        // Every message updates LastMessageAt and inbox previews, not only status transitions.
        await realtimeNotifier.NotifyConversationUpdatedAsync(conversationDto, cancellationToken);

        return UseCaseResult<SendChatMessageResponse>.Success(
            new SendChatMessageResponse(conversationDto, userMessageDto, aiMessageDto));
    }

    public async Task<UseCaseResult<ChatConversationDto>> RequestHandoffAsync(
        Guid conversationId,
        Guid userId,
        string? reason,
        CancellationToken cancellationToken)
    {
        var trimmedReason = reason?.Trim();
        if (trimmedReason is { Length: > ChatRules.MaxHandoffReasonLength })
        {
            return UseCaseResult<ChatConversationDto>.Failure(
                new ApplicationError(
                    ChatErrorCodes.InvalidHandoffReason,
                    $"Handoff reason must not exceed {ChatRules.MaxHandoffReasonLength} characters."));
        }

        var conversation = await chatRepository.GetConversationByIdAsync(conversationId, cancellationToken);
        if (conversation is null)
        {
            return UseCaseResult<ChatConversationDto>.Failure(
                new ApplicationError(ChatErrorCodes.ConversationNotFound, "Conversation was not found."));
        }

        if (conversation.StudentId != userId)
        {
            return UseCaseResult<ChatConversationDto>.Failure(
                new ApplicationError(ChatErrorCodes.ConversationForbidden, "Only the student in this conversation can request landlord handoff."));
        }

        if (conversation.Status == ChatConversationStatus.Closed)
        {
            return UseCaseResult<ChatConversationDto>.Failure(
                new ApplicationError(ChatErrorCodes.ConversationClosed, "This conversation is closed."));
        }

        if (conversation.Status is ChatConversationStatus.HandoffPending or ChatConversationStatus.LandlordActive)
        {
            return UseCaseResult<ChatConversationDto>.Success(ChatDtoMapper.MapConversation(conversation));
        }

        var now = DateTime.UtcNow;
        conversation.Status = ChatConversationStatus.HandoffPending;
        conversation.HandoffRequestedAt = now;
        conversation.HandoffReason = ChatTextSanitizer.NormalizeHandoffReason(
            trimmedReason,
            ChatTextSanitizer.DefaultStudentHandoffReason);
        conversation.LastMessageAt = now;
        conversation.UpdatedAt = now;

        var systemMessage = new ChatMessage
        {
            Id = Guid.NewGuid(),
            ConversationId = conversation.Id,
            SenderRole = ChatSenderRole.System,
            SenderUserId = null,
            SenderName = ChatTextSanitizer.SystemDisplayName,
            Content = "Đã gửi yêu cầu kết nối đến chủ nhà. Chủ nhà sẽ sớm tham gia cuộc trò chuyện.",
            SuggestedHandoff = false,
            CreatedAt = now
        };

        chatRepository.AddMessage(systemMessage);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var conversationDto = ChatDtoMapper.MapConversation(conversation);
        await realtimeNotifier.NotifyMessageAsync(conversationDto, ChatDtoMapper.MapMessage(systemMessage), cancellationToken);
        await realtimeNotifier.NotifyConversationUpdatedAsync(conversationDto, cancellationToken);

        return UseCaseResult<ChatConversationDto>.Success(conversationDto);
    }

    public async Task<UseCaseResult<ChatConversationDto>> CloseConversationAsync(
        Guid conversationId,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var conversation = await chatRepository.GetConversationByIdAsync(conversationId, cancellationToken);
        if (conversation is null)
        {
            return UseCaseResult<ChatConversationDto>.Failure(
                new ApplicationError(ChatErrorCodes.ConversationNotFound, "Conversation was not found."));
        }

        if (!ChatDtoMapper.IsParticipant(conversation, userId))
        {
            return UseCaseResult<ChatConversationDto>.Failure(
                new ApplicationError(ChatErrorCodes.ConversationForbidden, "You do not have access to this conversation."));
        }

        if (conversation.Status == ChatConversationStatus.Closed)
        {
            return UseCaseResult<ChatConversationDto>.Success(ChatDtoMapper.MapConversation(conversation));
        }

        var now = DateTime.UtcNow;
        conversation.Status = ChatConversationStatus.Closed;
        conversation.LastMessageAt = now;
        conversation.UpdatedAt = now;

        var systemMessage = new ChatMessage
        {
            Id = Guid.NewGuid(),
            ConversationId = conversation.Id,
            SenderRole = ChatSenderRole.System,
            SenderUserId = null,
            SenderName = ChatTextSanitizer.SystemDisplayName,
            Content = "Cuộc trò chuyện đã được đóng.",
            SuggestedHandoff = false,
            CreatedAt = now
        };

        chatRepository.AddMessage(systemMessage);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var conversationDto = ChatDtoMapper.MapConversation(conversation);
        await realtimeNotifier.NotifyMessageAsync(conversationDto, ChatDtoMapper.MapMessage(systemMessage), cancellationToken);
        await realtimeNotifier.NotifyConversationUpdatedAsync(conversationDto, cancellationToken);

        return UseCaseResult<ChatConversationDto>.Success(conversationDto);
    }
}
