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

        await _dbContext.EnsureDatabaseAndContainersAsync(cancellationToken);
        var document = await _dbContext.Chat.ReadItemAsync(conversationId, conversationId, cancellationToken);
        return document is null || document.Type != ChatDocument.ConversationType ? null : document.ToConversation();
    }

    public Task<Conversation?> FindAsync(string roomId, Guid tenantId, Guid landlordId, CancellationToken cancellationToken = default) =>
        GetByIdAsync(Conversation.BuildId(roomId, tenantId, landlordId), cancellationToken);

    public async Task<ConversationCreateResult> CreateIfNotExistsAsync(Conversation conversation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        await _dbContext.EnsureDatabaseAndContainersAsync(cancellationToken);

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
        DateTimeOffset? beforeUpdatedAt,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty || limit <= 0)
        {
            return Array.Empty<Conversation>();
        }

        await _dbContext.EnsureDatabaseAndContainersAsync(cancellationToken);
        var userIdValue = userId.ToString("D");
        var queryText = beforeUpdatedAt is null
            ? "SELECT TOP @limit * FROM c WHERE c.type = @type AND (c.tenantId = @userId OR c.landlordId = @userId) ORDER BY c.updatedAt DESC"
            : "SELECT TOP @limit * FROM c WHERE c.type = @type AND (c.tenantId = @userId OR c.landlordId = @userId) AND c.updatedAt < @beforeUpdatedAt ORDER BY c.updatedAt DESC";
        var query = new QueryDefinition(queryText)
            .WithParameter("@limit", limit)
            .WithParameter("@type", ChatDocument.ConversationType)
            .WithParameter("@userId", userIdValue);
        if (beforeUpdatedAt is not null)
        {
            query.WithParameter("@beforeUpdatedAt", beforeUpdatedAt.Value);
        }

        var documents = await _dbContext.Chat.QueryAsync(
            new CosmosReadQuery<ChatDocument>(query, raw => raw
                .Where(doc => CosmosRawJson.EqualsString(doc, "type", ChatDocument.ConversationType))
                .Where(doc => CosmosRawJson.EqualsString(doc, "tenantId", userIdValue) || CosmosRawJson.EqualsString(doc, "landlordId", userIdValue))
                .Where(doc => beforeUpdatedAt is null || CosmosRawJson.GetDateTimeOffsetSortKey(doc, "updatedAt").Value < beforeUpdatedAt.Value)
                .OrderByDescending(doc => CosmosRawJson.GetDateTimeOffsetSortKey(doc, "updatedAt").Value)
                .Take(limit)
                .ToList()), cancellationToken);

        return documents.Select(document => document.ToConversation()).ToList();
    }

    public async Task<Conversation> UpdateReadPositionAsync(
        string conversationId,
        Guid userId,
        long sequence,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default)
    {
        await _dbContext.EnsureDatabaseAndContainersAsync(cancellationToken);
        var document = await _dbContext.Chat.ReadItemAsync(conversationId, conversationId, cancellationToken)
            ?? throw new NotFoundException("Conversation was not found.");
        var conversation = document.ToConversation();
        conversation.MarkAsRead(userId, sequence, utcNow);

        try
        {
            var updated = await _dbContext.Chat.ReplaceItemAsync(
                ChatDocument.FromConversation(conversation), conversation.Id, conversation.Id, document.ETag, cancellationToken);
            return updated.ToConversation();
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

        var documents = await GetMessageDocumentsAsync(conversationId, cancellationToken);
        return documents
            .Where(document => string.Equals(document.SenderId, senderId.ToString("D"), StringComparison.Ordinal) &&
                               string.Equals(document.ClientMessageId, clientMessageId.Trim(), StringComparison.Ordinal))
            .Select(document => document.ToMessage())
            .SingleOrDefault();
    }

    public async Task<Message> AppendAsync(Conversation updatedConversation, Message message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(updatedConversation);
        ArgumentNullException.ThrowIfNull(message);
        await _dbContext.EnsureDatabaseAndContainersAsync(cancellationToken);

        var existing = await FindByClientMessageIdAsync(message.ConversationId, message.SenderId, message.ClientMessageId, cancellationToken);
        if (existing is not null)
        {
            return existing;
        }

        var conversationDocument = await _dbContext.Chat.ReadItemAsync(message.ConversationId, message.ConversationId, cancellationToken)
            ?? throw new NotFoundException("Conversation was not found.");
        var currentConversation = conversationDocument.ToConversation();
        if (currentConversation.LastSequence != message.Sequence - 1)
        {
            throw new ConcurrencyConflictException("The conversation changed while appending the message.");
        }

        try
        {
            await _dbContext.Chat.ExecuteTransactionalBatchAsync(message.ConversationId,
            [
                CosmosBatchOperation<ChatDocument>.Create(message.Id, ChatDocument.FromMessage(message)),
                CosmosBatchOperation<ChatDocument>.Replace(updatedConversation.Id, ChatDocument.FromConversation(updatedConversation), conversationDocument.ETag)
            ], cancellationToken);
            return message;
        }
        catch (CosmosException ex) when (ex.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed)
        {
            var duplicate = await FindByClientMessageIdAsync(message.ConversationId, message.SenderId, message.ClientMessageId, cancellationToken);
            if (duplicate is not null)
            {
                return duplicate;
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

        var documents = await GetMessageDocumentsAsync(conversationId, cancellationToken);
        return documents
            .Where(document => beforeSequence is null || (document.Sequence ?? 0) < beforeSequence.Value)
            .OrderByDescending(document => document.Sequence)
            .Take(limit)
            .Select(document => document.ToMessage())
            .ToList();
    }

    public async Task<int> CountUnreadAsync(string conversationId, Guid userId, long lastReadSequence, CancellationToken cancellationToken = default)
    {
        var documents = await GetMessageDocumentsAsync(conversationId, cancellationToken);
        return documents.Count(document =>
            (document.Sequence ?? 0) > lastReadSequence &&
            !string.Equals(document.SenderId, userId.ToString("D"), StringComparison.Ordinal));
    }

    private async Task<IReadOnlyList<ChatDocument>> GetMessageDocumentsAsync(string conversationId, CancellationToken cancellationToken)
    {
        await _dbContext.EnsureDatabaseAndContainersAsync(cancellationToken);
        var query = new QueryDefinition("SELECT * FROM c WHERE c.type = @type AND c.conversationId = @conversationId")
            .WithParameter("@type", ChatDocument.MessageType)
            .WithParameter("@conversationId", conversationId);

        return await _dbContext.Chat.QueryAsync(
            new CosmosReadQuery<ChatDocument>(query, raw => raw
                .Where(document => CosmosRawJson.EqualsString(document, "type", ChatDocument.MessageType))
                .Where(document => CosmosRawJson.EqualsString(document, "conversationId", conversationId))
                .ToList(), conversationId), cancellationToken);
    }
}
