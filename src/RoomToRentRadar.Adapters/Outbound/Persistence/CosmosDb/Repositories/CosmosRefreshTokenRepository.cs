using System.Net;
using Microsoft.Azure.Cosmos;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

public sealed class CosmosRefreshTokenRepository : IRefreshTokenRepository, ICosmosUnitOfWorkParticipant
{
    private readonly ICosmosDbContext _dbContext;
    private readonly Dictionary<Guid, RefreshToken> _addedTokens = [];
    private readonly Dictionary<Guid, RefreshToken> _dirtyTokens = [];
    private readonly Dictionary<Guid, string?> _tokenEtags = [];

    public CosmosRefreshTokenRepository(ICosmosDbContext dbContext, ICosmosUnitOfWork unitOfWork)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        _dbContext = dbContext;
        unitOfWork.RegisterParticipant(this);
    }

    public async Task<RefreshToken?> GetByTokenHashAsync(
        string tokenHash,
        CancellationToken cancellationToken = default)
    {
        var tracked = _dirtyTokens.Values
            .Concat(_addedTokens.Values)
            .FirstOrDefault(t => string.Equals(t.TokenHash, tokenHash, StringComparison.Ordinal));
        if (tracked is not null)
        {
            return tracked;
        }

        var query = CreateByTokenHashQuery(tokenHash);
        var results = await _dbContext.RefreshTokens.QueryAsync(query, cancellationToken);
        var doc = results.FirstOrDefault();
        if (doc is null)
        {
            return null;
        }

        TrackLoaded(doc.Id, doc.ETag);
        return MapToDomain(doc);
    }

    public async Task<IReadOnlyList<RefreshToken>> GetByFamilyAsync(
        Guid tokenFamily,
        CancellationToken cancellationToken = default)
    {
        var familyString = tokenFamily.ToString();
        var query = CreateByFamilyQuery(familyString);
        var docs = await _dbContext.RefreshTokens.QueryAsync(query, cancellationToken);

        foreach (var doc in docs)
        {
            TrackLoaded(doc.Id, doc.ETag);
        }

        var dbTokens = docs.Select(MapToDomain).ToList();

        // Merge with any tracked tokens in unit of work
        var trackedTokens = _dirtyTokens.Values
            .Concat(_addedTokens.Values)
            .Where(t => t.TokenFamily == tokenFamily);
        var combined = new Dictionary<Guid, RefreshToken>();

        foreach (var token in dbTokens)
        {
            combined[token.Id] = token;
        }

        foreach (var tracked in trackedTokens)
        {
            combined[tracked.Id] = tracked;
        }

        return combined.Values.ToList();
    }

    public Task AddAsync(RefreshToken refreshToken, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(refreshToken);
        _addedTokens[refreshToken.Id] = refreshToken;
        return Task.CompletedTask;
    }

    public void Update(RefreshToken refreshToken)
    {
        ArgumentNullException.ThrowIfNull(refreshToken);
        if (!_addedTokens.ContainsKey(refreshToken.Id))
        {
            _dirtyTokens[refreshToken.Id] = refreshToken;
        }
    }

    public async Task CommitChangesAsync(
        bool inTransaction,
        ICollection<Func<Task>> rollbackActions,
        CancellationToken cancellationToken)
    {
        foreach (var token in _addedTokens.Values.ToList())
        {
            var doc = MapToDocument(token);
            try
            {
                var created = await _dbContext.RefreshTokens.CreateItemAsync(doc, doc.Id, cancellationToken);
                _tokenEtags[token.Id] = created.ETag;

                if (inTransaction)
                {
                    var idToDelete = doc.Id;
                    rollbackActions.Add(() => _dbContext.RefreshTokens.DeleteItemAsync(idToDelete, idToDelete, CancellationToken.None));
                }
            }
            catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
            {
                throw new RoomToRentRadar.Application.Exceptions.ConcurrencyConflictException(
                    "Refresh token conflict occurred. Please retry.",
                    ex);
            }
        }

        _addedTokens.Clear();

        foreach (var token in _dirtyTokens.Values.ToList())
        {
            var doc = MapToDocument(token);
            _tokenEtags.TryGetValue(token.Id, out var expectedEtag);

            if (inTransaction)
            {
                var previous = await _dbContext.RefreshTokens.ReadItemAsync(doc.Id, doc.Id, cancellationToken);
                if (previous is not null)
                {
                    rollbackActions.Add(() => _dbContext.RefreshTokens.UpsertItemAsync(previous, previous.Id, CancellationToken.None));
                }
            }

            try
            {
                var replaced = await _dbContext.RefreshTokens.ReplaceItemAsync(
                    doc,
                    doc.Id,
                    doc.Id,
                    expectedEtag,
                    cancellationToken);

                _tokenEtags[token.Id] = replaced.ETag;
            }
            catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.PreconditionFailed)
            {
                throw new InvalidRefreshTokenException(
                    "Refresh token has been concurrently modified or already rotated. Session invalidation enforced.");
            }
        }

        _dirtyTokens.Clear();
    }

    public void ResetTracking()
    {
        _addedTokens.Clear();
        _dirtyTokens.Clear();
        _tokenEtags.Clear();
    }

    private void TrackLoaded(string id, string? etag)
    {
        if (Guid.TryParse(id, out var guid))
        {
            _tokenEtags[guid] = etag;
        }
    }

    private static CosmosReadQuery<RefreshTokenDocument> CreateByTokenHashQuery(string tokenHash)
    {
        var definition = new QueryDefinition("SELECT * FROM c WHERE c.tokenHash = @tokenHash")
            .WithParameter("@tokenHash", tokenHash);

        return new CosmosReadQuery<RefreshTokenDocument>(
            definition,
            docs => docs
                .Where(doc => CosmosRawJson.EqualsString(doc, "tokenHash", tokenHash))
                .ToList());
    }

    private static CosmosReadQuery<RefreshTokenDocument> CreateByFamilyQuery(string familyString)
    {
        var definition = new QueryDefinition("SELECT * FROM c WHERE c.tokenFamily = @tokenFamily")
            .WithParameter("@tokenFamily", familyString);

        return new CosmosReadQuery<RefreshTokenDocument>(
            definition,
            docs => docs
                .Where(doc => CosmosRawJson.EqualsString(doc, "tokenFamily", familyString))
                .ToList());
    }

    public static RefreshToken MapToDomain(RefreshTokenDocument doc)
    {
        return RefreshToken.Reconstitute(
            Guid.Parse(doc.Id),
            Guid.Parse(doc.UserId),
            doc.TokenHash,
            Guid.Parse(doc.TokenFamily),
            doc.CreatedAt,
            doc.ExpiresAt,
            doc.RevokedAt,
            string.IsNullOrEmpty(doc.ReplacedByTokenId) ? null : Guid.Parse(doc.ReplacedByTokenId),
            doc.RevocationReason);
    }

    public static RefreshTokenDocument MapToDocument(RefreshToken token)
    {
        return new RefreshTokenDocument
        {
            Id = token.Id.ToString(),
            UserId = token.UserId.ToString(),
            TokenHash = token.TokenHash,
            TokenFamily = token.TokenFamily.ToString(),
            CreatedAt = token.CreatedAt,
            ExpiresAt = token.ExpiresAt,
            RevokedAt = token.RevokedAt,
            ReplacedByTokenId = token.ReplacedByTokenId?.ToString(),
            RevocationReason = token.RevocationReason
        };
    }
}
