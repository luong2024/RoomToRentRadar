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
    IListingChatAiResponder aiResponder,
    IChatRealtimeNotifier realtimeNotifier,
    ChatAiOptions aiOptions) : IChatUseCase
{
    private const string AiDisplayName = "Trợ lý AI RoomRadar";
    private const string SystemDisplayName = "Hệ thống";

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
            return UseCaseResult<ChatConversationDto>.Success(MapConversation(existing));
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
            SenderName = AiDisplayName,
            Content = $"Xin chào {studentName}! Mình là trợ lý AI của RoomRadar. Mình đã nắm thông tin phòng \"{listing.Title}\" ({listing.Price:N0} đ/tháng tại {listing.Address}). Bạn cứ hỏi về giá, tiền cọc, tiện ích hoặc nội quy nhé — nếu cần thương lượng hay hẹn xem phòng, mình sẽ chuyển tiếp cho chủ nhà ngay!",
            SuggestedHandoff = false,
            CreatedAt = now
        };

        chatRepository.AddConversation(conversation);
        chatRepository.AddMessage(welcomeMessage);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var reloaded = await chatRepository.GetConversationByIdAsync(conversation.Id, cancellationToken);
        return UseCaseResult<ChatConversationDto>.Success(MapConversation(reloaded ?? conversation));
    }

    public async Task<UseCaseResult<ChatConversationDto>> GetConversationAsync(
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

        if (!IsParticipant(conversation, userId))
        {
            return UseCaseResult<ChatConversationDto>.Failure(
                new ApplicationError(ChatErrorCodes.ConversationForbidden, "You do not have access to this conversation."));
        }

        return UseCaseResult<ChatConversationDto>.Success(MapConversation(conversation));
    }

    public async Task<UseCaseResult<PagedResult<ChatConversationSummaryDto>>> GetConversationsAsync(
        Guid userId,
        bool asLandlord,
        ChatConversationStatus? status,
        Guid? listingId,
        string? cursor,
        int limit,
        CancellationToken cancellationToken)
    {
        var clampedLimit = Math.Clamp(limit, 1, ChatRules.MaxPageSize);
        var page = await chatRepository.GetConversationsForUserAsync(
            userId,
            asLandlord,
            status,
            listingId,
            cursor,
            clampedLimit,
            cancellationToken);

        return UseCaseResult<PagedResult<ChatConversationSummaryDto>>.Success(page);
    }

    public async Task<UseCaseResult<PagedResult<ChatMessageDto>>> GetMessagesAsync(
        Guid conversationId,
        Guid userId,
        string? cursor,
        int limit,
        CancellationToken cancellationToken)
    {
        var conversation = await chatRepository.GetConversationByIdAsync(conversationId, cancellationToken);
        if (conversation is null)
        {
            return UseCaseResult<PagedResult<ChatMessageDto>>.Failure(
                new ApplicationError(ChatErrorCodes.ConversationNotFound, "Conversation was not found."));
        }

        if (!IsParticipant(conversation, userId))
        {
            return UseCaseResult<PagedResult<ChatMessageDto>>.Failure(
                new ApplicationError(ChatErrorCodes.ConversationForbidden, "You do not have access to this conversation."));
        }

        var clampedLimit = Math.Clamp(limit, 1, ChatRules.MaxPageSize);
        var page = await chatRepository.GetMessagesAsync(conversationId, cursor, clampedLimit, cancellationToken);
        return UseCaseResult<PagedResult<ChatMessageDto>>.Success(page);
    }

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

        if (!IsParticipant(conversation, userId))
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
        var senderName = string.IsNullOrWhiteSpace(userDisplayName)
            ? (isLandlord ? "Chủ nhà" : "Sinh viên")
            : userDisplayName.Trim();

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

        var statusChanged = false;
        if (isLandlord && conversation.Status != ChatConversationStatus.LandlordActive)
        {
            conversation.Status = ChatConversationStatus.LandlordActive;
            statusChanged = true;
        }

        ChatMessage? aiReplyEntity = null;
        var mentionsAi = trimmed.Contains("@ai", StringComparison.OrdinalIgnoreCase);
        var shouldTriggerAi = !isLandlord &&
            (conversation.Status is ChatConversationStatus.AiActive or ChatConversationStatus.HandoffPending ||
             mentionsAi);

        if (shouldTriggerAi)
        {
            var listing = await chatRepository.GetListingForChatAsync(conversation.ListingId, cancellationToken);
            if (listing is not null)
            {
                var recentMessages = await chatRepository.GetRecentMessagesAsync(
                    conversation.Id,
                    aiOptions.HistoryMessageLimit,
                    cancellationToken);

                var context = BuildContext(listing, recentMessages);
                var aiReply = await aiResponder.GenerateReplyAsync(context, trimmed, cancellationToken);
                var aiTimestamp = DateTime.UtcNow;
                if (aiTimestamp <= now)
                {
                    aiTimestamp = now.AddMilliseconds(1);
                }

                aiReplyEntity = new ChatMessage
                {
                    Id = Guid.NewGuid(),
                    ConversationId = conversation.Id,
                    SenderRole = ChatSenderRole.AiAssistant,
                    SenderUserId = null,
                    SenderName = AiDisplayName,
                    Content = aiReply.Content,
                    SuggestedHandoff = aiReply.SuggestHandoff,
                    CreatedAt = aiTimestamp
                };

                chatRepository.AddMessage(aiReplyEntity);
                conversation.LastMessageAt = aiTimestamp;
                conversation.UpdatedAt = aiTimestamp;

                if (aiReply.SuggestHandoff && conversation.Status == ChatConversationStatus.AiActive)
                {
                    conversation.Status = ChatConversationStatus.HandoffPending;
                    conversation.HandoffRequestedAt ??= aiTimestamp;
                    conversation.HandoffReason ??= string.IsNullOrWhiteSpace(aiReply.HandoffReason)
                        ? "AI đề xuất kết nối với chủ nhà"
                        : aiReply.HandoffReason.Trim();
                    statusChanged = true;
                }
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        var conversationDto = MapConversation(conversation);
        var userMessageDto = MapMessage(userMessage);
        var aiMessageDto = aiReplyEntity is null ? null : MapMessage(aiReplyEntity);

        await realtimeNotifier.NotifyMessageAsync(conversationDto, userMessageDto, cancellationToken);
        if (aiMessageDto is not null)
        {
            await realtimeNotifier.NotifyMessageAsync(conversationDto, aiMessageDto, cancellationToken);
        }

        if (statusChanged)
        {
            await realtimeNotifier.NotifyConversationUpdatedAsync(conversationDto, cancellationToken);
        }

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

        if (conversation.Status == ChatConversationStatus.HandoffPending ||
            conversation.Status == ChatConversationStatus.LandlordActive)
        {
            return UseCaseResult<ChatConversationDto>.Success(MapConversation(conversation));
        }

        var now = DateTime.UtcNow;
        conversation.Status = ChatConversationStatus.HandoffPending;
        conversation.HandoffRequestedAt = now;
        conversation.HandoffReason = string.IsNullOrWhiteSpace(trimmedReason)
            ? "Sinh viên yêu cầu trao đổi trực tiếp với chủ nhà"
            : trimmedReason;
        conversation.LastMessageAt = now;
        conversation.UpdatedAt = now;

        var systemMessage = new ChatMessage
        {
            Id = Guid.NewGuid(),
            ConversationId = conversation.Id,
            SenderRole = ChatSenderRole.System,
            SenderUserId = null,
            SenderName = SystemDisplayName,
            Content = "Đã gửi yêu cầu kết nối đến chủ nhà. Chủ nhà sẽ sớm tham gia cuộc trò chuyện.",
            SuggestedHandoff = false,
            CreatedAt = now
        };

        chatRepository.AddMessage(systemMessage);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var conversationDto = MapConversation(conversation);
        await realtimeNotifier.NotifyMessageAsync(conversationDto, MapMessage(systemMessage), cancellationToken);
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

        if (!IsParticipant(conversation, userId))
        {
            return UseCaseResult<ChatConversationDto>.Failure(
                new ApplicationError(ChatErrorCodes.ConversationForbidden, "You do not have access to this conversation."));
        }

        if (conversation.Status == ChatConversationStatus.Closed)
        {
            return UseCaseResult<ChatConversationDto>.Success(MapConversation(conversation));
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
            SenderName = SystemDisplayName,
            Content = "Cuộc trò chuyện đã được đóng.",
            SuggestedHandoff = false,
            CreatedAt = now
        };

        chatRepository.AddMessage(systemMessage);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var conversationDto = MapConversation(conversation);
        await realtimeNotifier.NotifyMessageAsync(conversationDto, MapMessage(systemMessage), cancellationToken);
        await realtimeNotifier.NotifyConversationUpdatedAsync(conversationDto, cancellationToken);

        return UseCaseResult<ChatConversationDto>.Success(conversationDto);
    }

    private static bool IsParticipant(ChatConversation conversation, Guid userId) =>
        conversation.StudentId == userId || conversation.LandlordId == userId;

    private static ListingChatContext BuildContext(Listing listing, IReadOnlyList<ChatMessage> recentMessages)
    {
        var amenities = listing.Amenities
            .Select(a => a.Code.ToString())
            .Distinct()
            .ToList();

        var rules = listing.Rules
            .Select(r => r.Text)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .ToList();

        ListingChatHouseRulesContext? houseRules = listing.HouseRules is null
            ? null
            : new ListingChatHouseRulesContext(
                listing.HouseRules.QuietHours,
                listing.HouseRules.GuestPolicy,
                listing.HouseRules.CookingRules,
                listing.HouseRules.ParkingRules);

        var history = recentMessages
            .Select(m => new ChatContextMessage(m.SenderRole, m.SenderName, m.Content))
            .ToList();

        return new ListingChatContext(
            listing.Id,
            listing.Title,
            listing.Description,
            listing.Price,
            listing.Deposit,
            listing.AreaM2,
            listing.RoomType,
            listing.Bedrooms,
            listing.Address,
            listing.Status,
            string.IsNullOrWhiteSpace(listing.LandlordName) ? "Chủ nhà" : listing.LandlordName,
            amenities,
            rules,
            houseRules,
            history);
    }

    private static ChatConversationDto MapConversation(ChatConversation conversation)
    {
        var listing = conversation.Listing;
        var thumbnail = listing?.Photos
            .OrderByDescending(p => p.IsCover)
            .ThenBy(p => p.SortOrder)
            .Select(p => p.ThumbUrl ?? p.Url)
            .FirstOrDefault();

        var landlordName = !string.IsNullOrWhiteSpace(conversation.Landlord?.DisplayName)
            ? conversation.Landlord.DisplayName
            : (!string.IsNullOrWhiteSpace(listing?.LandlordName) ? listing.LandlordName : "Chủ nhà");

        return new ChatConversationDto(
            conversation.Id,
            conversation.ListingId,
            listing?.Title ?? "Phòng trọ",
            listing?.Price ?? 0,
            listing?.Address ?? string.Empty,
            thumbnail,
            conversation.StudentId,
            conversation.Student?.DisplayName ?? "Sinh viên",
            conversation.LandlordId,
            landlordName,
            conversation.Status,
            conversation.HandoffReason,
            conversation.HandoffRequestedAt,
            conversation.LastMessageAt,
            conversation.CreatedAt);
    }

    private static ChatMessageDto MapMessage(ChatMessage message) =>
        new(
            message.Id,
            message.ConversationId,
            message.SenderRole,
            message.SenderUserId,
            message.SenderName,
            message.Content,
            message.SuggestedHandoff,
            message.CreatedAt);
}
