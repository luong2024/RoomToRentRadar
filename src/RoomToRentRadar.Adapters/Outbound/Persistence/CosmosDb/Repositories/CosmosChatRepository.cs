using System.Net;
using Microsoft.Azure.Cosmos;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

/// <summary>
/// Stores each conversation and its messages in the same Cosmos logical partition,
/// allowing append-plus-summary updates to be one transactional batch.
/// </summary>
public sealed class CosmosChatRepository : IConversationRepository, IMessageRepository
{
    private readonly ICosmosDbContext _dbContext;

    public CosmosChatRepository(ICosmosDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<Conversation?> GetByIdAsync(string conversationId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(conversationId))
        {
            return null;
        }

        await _dbContext.EnsureChatContainerAsync(cancellationToken);
        var document = await _dbContext.Chat.ReadItemAsync(conversationId, conversationId, cancellationToken);
        return document is null || document.Type != ChatDocument.ConversationType ? null : document.ToConversation();
    }

    public Task<Conversation?> FindAsync(string roomId, Guid tenantId, Guid landlordId, CancellationToken cancellationToken = default) =>
        GetByIdAsync(Conversation.BuildId(roomId, tenantId, landlordId), cancellationToken);

    public async Task<ConversationCreateResult> CreateIfNotExistsAsync(Conversation conversation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        await _dbContext.EnsureChatContainerAsync(cancellationToken);

        try
        {
            var created = await _dbContext.Chat.CreateItemAsync(ChatDocument.FromConversation(conversation), conversation.Id, cancellationToken);
            return new ConversationCreateResult(created.ToConversation(), WasCreated: true);
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
        {
            var existing = await GetByIdAsync(conversation.Id, cancellationToken)
                ?? throw new ConcurrencyConflictException("The conversation was created concurrently but could not be read.", ex);
            return new ConversationCreateResult(existing, WasCreated: false);
        }
    }

    public async Task<IReadOnlyList<Conversation>> GetByParticipantAsync(
        Guid userId,
        int limit,
        ConversationCursor? cursor,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty || limit <= 0)
        {
            return Array.Empty<Conversation>();
        }

        await _dbContext.EnsureChatContainerAsync(cancellationToken);
        var userIdValue = userId.ToString("D");
        const string visibleConversations = """
            SELECT TOP @limit * FROM c WHERE c.type = @type AND
            ((c.tenantId = @userId AND (NOT IS_DEFINED(c.tenantDeletedThrough) OR c.lastSequence > c.tenantDeletedThrough))
            OR (c.landlordId = @userId AND (NOT IS_DEFINED(c.landlordDeletedThrough) OR c.lastSequence > c.landlordDeletedThrough)))
            """;
        const string order = " ORDER BY c.updatedAt DESC, c.id DESC";
        var queryText = cursor is null
            ? visibleConversations + order
            : visibleConversations + " AND (c.updatedAt < @beforeUpdatedAt OR (c.updatedAt = @beforeUpdatedAt AND c.id < @beforeId))" + order;
        var query = new QueryDefinition(queryText)
            .WithParameter("@limit", limit)
            .WithParameter("@type", ChatDocument.ConversationType)
            .WithParameter("@userId", userIdValue);
        if (cursor is not null)
        {
            query.WithParameter("@beforeUpdatedAt", cursor.UpdatedAt).WithParameter("@beforeId", cursor.Id);
        }

        var documents = await _dbContext.Chat.QueryAsync(
            new CosmosReadQuery<ChatDocument>(query, raw => raw
                .Where(doc => CosmosRawJson.EqualsString(doc, "type", ChatDocument.ConversationType))
                .Where(doc => IsVisibleTo(doc, "tenantId", "tenantDeletedThrough", userIdValue) ||
                              IsVisibleTo(doc, "landlordId", "landlordDeletedThrough", userIdValue))
                .Where(doc => cursor is null || CosmosRawJson.GetDateTimeOffsetSortKey(doc, "updatedAt").Value < cursor.UpdatedAt || (CosmosRawJson.GetDateTimeOffsetSortKey(doc, "updatedAt").Value == cursor.UpdatedAt && string.CompareOrdinal(CosmosRawJson.GetStringSortKey(doc, "id").Value, cursor.Id) < 0))
                .OrderByDescending(doc => CosmosRawJson.GetDateTimeOffsetSortKey(doc, "updatedAt").Value)
                .ThenByDescending(doc => CosmosRawJson.GetStringSortKey(doc, "id").Value, StringComparer.Ordinal)
                .Take(limit)
                .ToList()), cancellationToken);

        return documents.Select(document => document.ToConversation()).ToList();
    }

    private static bool IsVisibleTo(Newtonsoft.Json.Linq.JObject document, string participant, string deletion, string userId) =>
        CosmosRawJson.EqualsString(document, participant, userId) &&
        ((long?)document[deletion] is null || (long?)document["lastSequence"] > (long?)document[deletion]);

    public async Task DeleteForParticipantAsync(
        string conversationId, Guid userId, long sequence, CancellationToken cancellationToken = default)
    {
        await _dbContext.EnsureChatContainerAsync(cancellationToken);
        for (var attempt = 0; ; attempt++)
        {
            var document = await _dbContext.Chat.ReadItemAsync(conversationId, conversationId, cancellationToken)
                ?? throw new NotFoundException("Conversation was not found.");
            var conversation = document.ToConversation();
            if (conversation.GetDeletedThrough(userId) >= sequence)
            {
                return;
            }

            conversation.DeleteFor(userId, sequence);
            try
            {
                await _dbContext.Chat.ReplaceItemAsync(
                    ChatDocument.FromConversation(conversation), conversation.Id, conversation.Id, document.ETag, cancellationToken);
                return;
            }
            catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.PreconditionFailed)
            {
                if (attempt >= 2)
                {
                    throw new ConcurrencyConflictException("The conversation changed while deleting it.", ex);
                }
            }
        }
    }

    public async Task<ConversationReadUpdateResult> UpdateReadPositionAsync(
        string conversationId,
        Guid userId,
        long sequence,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default)
    {
        await _dbContext.EnsureChatContainerAsync(cancellationToken);
        var document = await _dbContext.Chat.ReadItemAsync(conversationId, conversationId, cancellationToken)
            ?? throw new NotFoundException("Conversation was not found.");
        var conversation = document.ToConversation();
        if (!conversation.MarkAsRead(userId, sequence, utcNow))
        {
            return new ConversationReadUpdateResult(conversation, false);
        }

        try
        {
            var updated = await _dbContext.Chat.ReplaceItemAsync(
                ChatDocument.FromConversation(conversation), conversation.Id, conversation.Id, document.ETag, cancellationToken);
            return new ConversationReadUpdateResult(updated.ToConversation(), true);
        }
        catch (CosmosException ex) when (ex.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict)
        {
            throw new ConcurrencyConflictException("The conversation changed while updating its read position.", ex);
        }
    }

    public async Task<Message?> FindByClientMessageIdAsync(
        string conversationId,
        Guid senderId,
        string clientMessageId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(conversationId) || senderId == Guid.Empty || string.IsNullOrWhiteSpace(clientMessageId))
        {
            return null;
        }

        await _dbContext.EnsureChatContainerAsync(cancellationToken);
        var id = Message.BuildId(conversationId, senderId, clientMessageId);
        var document = await _dbContext.Chat.ReadItemAsync(id, conversationId.Trim(), cancellationToken);
        return document is null ? null : document.ToMessage();
    }

    public async Task<MessageAppendResult> AppendAsync(Conversation updatedConversation, Message message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(updatedConversation);
        ArgumentNullException.ThrowIfNull(message);
        await _dbContext.EnsureChatContainerAsync(cancellationToken);

        var existing = await FindByClientMessageIdAsync(message.ConversationId, message.SenderId, message.ClientMessageId, cancellationToken);
        if (existing is not null)
        {
            return new(existing, false);
        }

        var conversationDocument = await _dbContext.Chat.ReadItemAsync(message.ConversationId, message.ConversationId, cancellationToken)
            ?? throw new NotFoundException("Conversation was not found.");
        var currentConversation = conversationDocument.ToConversation();
        if (currentConversation.LastSequence != message.Sequence - 1)
        {
            throw new ConcurrencyConflictException("The conversation changed while appending the message.");
        }
        currentConversation.UpdateLastMessage(message,
            currentConversation.UpdatedAt > updatedConversation.UpdatedAt ? currentConversation.UpdatedAt : updatedConversation.UpdatedAt);

        try
        {
            await _dbContext.Chat.ExecuteTransactionalBatchAsync(message.ConversationId,
            [
                CosmosBatchOperation<ChatDocument>.Create(message.Id, ChatDocument.FromMessage(message)),
                CosmosBatchOperation<ChatDocument>.Replace(currentConversation.Id, ChatDocument.FromConversation(currentConversation), conversationDocument.ETag)
            ], cancellationToken);
            return new(message, true);
        }
        catch (CosmosException ex) when (ex.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed)
        {
            var duplicate = await FindByClientMessageIdAsync(message.ConversationId, message.SenderId, message.ClientMessageId, cancellationToken);
            if (duplicate is not null)
            {
                return new(duplicate, false);
            }

            throw new ConcurrencyConflictException("The conversation changed while appending the message.", ex);
        }
    }

    public async Task<IReadOnlyList<Message>> GetByConversationAsync(
        string conversationId,
        int limit,
        long? beforeSequence,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(conversationId) || limit <= 0)
        {
            return Array.Empty<Message>();
        }

        await _dbContext.EnsureChatContainerAsync(cancellationToken);
        var query = new QueryDefinition(beforeSequence is null
            ? "SELECT TOP @limit * FROM c WHERE c.type = @type AND c.conversationId = @conversationId ORDER BY c.sequence DESC"
            : "SELECT TOP @limit * FROM c WHERE c.type = @type AND c.conversationId = @conversationId AND c.sequence < @beforeSequence ORDER BY c.sequence DESC")
            .WithParameter("@limit", limit).WithParameter("@type", ChatDocument.MessageType).WithParameter("@conversationId", conversationId);
        if (beforeSequence.HasValue) query.WithParameter("@beforeSequence", beforeSequence.Value);
        var documents = await _dbContext.Chat.QueryAsync(new CosmosReadQuery<ChatDocument>(query, raw => raw
            .Where(doc => CosmosRawJson.EqualsString(doc, "type", ChatDocument.MessageType) && CosmosRawJson.EqualsString(doc, "conversationId", conversationId))
            .Where(doc => beforeSequence is null || (long?)doc["sequence"] < beforeSequence.Value)
            .OrderByDescending(doc => (long?)doc["sequence"])
            .Take(limit).ToList(), conversationId), cancellationToken);
        return documents.Select(document => document.ToMessage()).ToList();
    }

    public async Task<int> CountUnreadAsync(string conversationId, Guid userId, long lastReadSequence, CancellationToken cancellationToken = default)
    {
        await _dbContext.EnsureChatContainerAsync(cancellationToken);
        var senderId = userId.ToString("D");
        var query = new QueryDefinition("SELECT VALUE COUNT(1) FROM c WHERE c.type = @type AND c.conversationId = @conversationId AND c.sequence > @lastReadSequence AND c.senderId != @userId")
            .WithParameter("@type", ChatDocument.MessageType)
            .WithParameter("@conversationId", conversationId)
            .WithParameter("@lastReadSequence", lastReadSequence)
            .WithParameter("@userId", senderId);

        return await _dbContext.Chat.CountAsync(
            new CosmosReadQuery<ChatDocument>(query, raw => raw
                .Where(document => CosmosRawJson.EqualsString(document, "type", ChatDocument.MessageType))
                .Where(document => CosmosRawJson.EqualsString(document, "conversationId", conversationId))
                .Where(document => (long?)document["sequence"] > lastReadSequence && !CosmosRawJson.EqualsString(document, "senderId", senderId))
                .ToList(), conversationId), cancellationToken);
    }
}
