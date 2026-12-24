using System.Net;
using Microsoft.Azure.Cosmos;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

public sealed class CosmosTermsAcceptanceRepository : ITermsAcceptanceRepository, ICosmosUnitOfWorkParticipant
{
    private const int MinLimit = 1;
    private const int MaxLimit = 100;

    private readonly ICosmosDbContext _dbContext;
    private readonly Dictionary<string, TermsAcceptanceRecord> _addedRecords = new(StringComparer.Ordinal);

    public CosmosTermsAcceptanceRepository(ICosmosDbContext dbContext, ICosmosUnitOfWork unitOfWork)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        _dbContext = dbContext;
        unitOfWork.RegisterParticipant(this);
    }

    public async Task<TermsAcceptanceRecord?> GetByUserDocumentAndVersionAsync(
        Guid userId,
        LegalDocumentType documentType,
        string version,
        CancellationToken cancellationToken = default)
    {
        var id = TermsAcceptanceRecord.BuildId(userId, documentType, version);
        if (_addedRecords.TryGetValue(id, out var staged))
        {
            return staged;
        }

        var doc = await _dbContext.TermsAcceptances.ReadItemAsync(id, userId.ToString("D"), cancellationToken);
        return doc is null ? null : MapToDomain(doc);
    }

    public Task AddAsync(TermsAcceptanceRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        _addedRecords[record.Id] = record;
        return Task.CompletedTask;
    }

    public async Task<IReadOnlyList<TermsAcceptanceRecord>> GetByUserIdAsync(
        Guid userId,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var boundedLimit = Math.Clamp(limit, MinLimit, MaxLimit);
        var userIdStr = userId.ToString("D");

        var definition = new QueryDefinition(
            "SELECT * FROM c WHERE c.userId = @userId ORDER BY c.acceptedAt DESC, c.id DESC OFFSET 0 LIMIT @limit")
            .WithParameter("@userId", userIdStr)
            .WithParameter("@limit", boundedLimit);

        var query = new CosmosReadQuery<TermsAcceptanceDocument>(
            definition,
            docs => docs
                .Where(doc => CosmosRawJson.EqualsString(doc, "userId", userIdStr))
                .OrderByDescending(doc => doc["acceptedAt"]?.ToObject<DateTimeOffset>() ?? DateTimeOffset.MinValue)
                .ThenByDescending(doc => doc["id"]?.ToString() ?? string.Empty, StringComparer.Ordinal)
                .Take(boundedLimit)
                .ToList());

        var results = await _dbContext.TermsAcceptances.QueryAsync(query, cancellationToken);
        return results.Select(MapToDomain).ToList();
    }

    public async Task CommitChangesAsync(
        bool inTransaction,
        ICollection<Func<Task>> rollbackActions,
        CancellationToken cancellationToken)
    {
        foreach (var record in _addedRecords.Values.ToList())
        {
            var doc = MapToDocument(record);
            try
            {
                await _dbContext.TermsAcceptances.CreateItemAsync(doc, doc.UserId, cancellationToken);
                if (inTransaction)
                {
                    var idToDelete = doc.Id;
                    var pkToDelete = doc.UserId;
                    rollbackActions.Add(() =>
                        _dbContext.TermsAcceptances.DeleteItemAsync(idToDelete, pkToDelete, CancellationToken.None));
                }
            }
            catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
            {
                throw new TermsRecordAlreadyExistsException(doc.Id, ex);
            }
        }

        _addedRecords.Clear();
    }

    public void ResetTracking()
    {
        _addedRecords.Clear();
    }

    private static TermsAcceptanceRecord MapToDomain(TermsAcceptanceDocument doc) =>
        TermsAcceptanceRecord.Reconstitute(
            id: doc.Id,
            userId: Guid.Parse(doc.UserId),
            documentType: LegalDocumentTypeExtensions.Parse(doc.DocumentType),
            version: doc.TermsVersion,
            acceptedAtUtc: doc.AcceptedAt,
            source: TermsAcceptanceSourceExtensions.Parse(doc.Source),
            documentHash: doc.DocumentHash);

    private static TermsAcceptanceDocument MapToDocument(TermsAcceptanceRecord record) =>
        new()
        {
            Id = record.Id,
            UserId = record.UserId.ToString("D"),
            DocumentType = record.DocumentType.ToWireName(),
            TermsVersion = record.TermsVersion,
            AcceptedAt = record.AcceptedAt,
            Source = record.Source.ToWireName(),
            DocumentHash = record.DocumentHash
        };
}
