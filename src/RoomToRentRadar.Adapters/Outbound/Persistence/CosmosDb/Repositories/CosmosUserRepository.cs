using System.Net;
using Microsoft.Azure.Cosmos;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using User = RoomToRentRadar.Domain.Entities.User;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

public sealed class CosmosUserRepository : IUserRepository, ICosmosUnitOfWorkParticipant
{
    private readonly ICosmosDbContext _dbContext;
    private readonly Dictionary<Guid, User> _addedUsers = [];
    private readonly Dictionary<Guid, User> _dirtyUsers = [];
    private readonly Dictionary<Guid, string?> _userEtags = [];

    public CosmosUserRepository(ICosmosDbContext dbContext, ICosmosUnitOfWork unitOfWork)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        _dbContext = dbContext;
        unitOfWork.RegisterParticipant(this);
    }

    public async Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var tracked = GetTrackedUser(id);
        if (tracked is not null)
        {
            return tracked;
        }

        var idString = id.ToString();
        var doc = await _dbContext.Users.ReadItemAsync(idString, idString, cancellationToken);
        if (doc is null)
        {
            return null;
        }

        TrackLoaded(doc.Id, doc.ETag);
        return MapToDomain(doc);
    }

    public async Task<User?> GetByEmailAsync(EmailAddress email, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(email);
        var normalized = email.Value.Trim().ToLowerInvariant();

        var tracked = _dirtyUsers.Values
            .Concat(_addedUsers.Values)
            .FirstOrDefault(u => string.Equals(u.Email.Value, normalized, StringComparison.OrdinalIgnoreCase));
        if (tracked is not null)
        {
            return tracked;
        }

        var query = CreateByEmailQuery(normalized);
        var results = await _dbContext.Users.QueryAsync(query, cancellationToken);
        var doc = results.FirstOrDefault();
        if (doc is null)
        {
            return null;
        }

        TrackLoaded(doc.Id, doc.ETag);
        return MapToDomain(doc);
    }

    public async Task<User?> GetByExternalLoginAsync(
        string provider,
        string providerSubject,
        CancellationToken cancellationToken = default)
    {
        var normalizedProvider = provider.Trim().ToUpperInvariant();
        var normalizedSubject = providerSubject.Trim();

        var tracked = _dirtyUsers.Values
            .Concat(_addedUsers.Values)
            .FirstOrDefault(u => u.ExternalLogins.Any(el =>
                string.Equals(el.Provider, normalizedProvider, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(el.ProviderSubject, normalizedSubject, StringComparison.Ordinal)));
        if (tracked is not null)
        {
            return tracked;
        }

        // Prefer O(1) point read via ExternalLoginIndex container
        var indexId = ExternalLoginIndexDocument.BuildId(normalizedProvider, normalizedSubject);
        var indexDoc = await _dbContext.ExternalLoginIndex.ReadItemAsync(indexId, indexId, cancellationToken);
        if (indexDoc is not null && Guid.TryParse(indexDoc.UserId, out var indexedUserId))
        {
            return await GetByIdAsync(indexedUserId, cancellationToken);
        }

        var query = CreateByExternalLoginQuery(normalizedProvider, normalizedSubject);
        var results = await _dbContext.Users.QueryAsync(query, cancellationToken);
        var doc = results.FirstOrDefault();
        if (doc is null)
        {
            return null;
        }

        TrackLoaded(doc.Id, doc.ETag);
        return MapToDomain(doc);
    }

    public async Task<bool> ExistsByEmailAsync(EmailAddress email, CancellationToken cancellationToken = default)
    {
        var user = await GetByEmailAsync(email, cancellationToken);
        return user is not null;
    }

    public Task AddAsync(User user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        _addedUsers[user.Id] = user;
        return Task.CompletedTask;
    }

    public void Update(User user)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (!_addedUsers.ContainsKey(user.Id))
        {
            _dirtyUsers[user.Id] = user;
        }
    }

    public async Task CommitChangesAsync(
        bool inTransaction,
        ICollection<Func<Task>> rollbackActions,
        CancellationToken cancellationToken)
    {
        await CommitAddedUsersAsync(inTransaction, rollbackActions, cancellationToken);
        await CommitDirtyUsersAsync(inTransaction, rollbackActions, cancellationToken);
    }

    public void ResetTracking()
    {
        _addedUsers.Clear();
        _dirtyUsers.Clear();
        _userEtags.Clear();
    }

    private User? GetTrackedUser(Guid id)
    {
        if (_dirtyUsers.TryGetValue(id, out var dirty))
        {
            return dirty;
        }

        if (_addedUsers.TryGetValue(id, out var added))
        {
            return added;
        }

        return null;
    }

    private void TrackLoaded(string id, string? etag)
    {
        if (Guid.TryParse(id, out var guid))
        {
            _userEtags[guid] = etag;
        }
    }

    private async Task CommitAddedUsersAsync(
        bool inTransaction,
        ICollection<Func<Task>> rollbackActions,
        CancellationToken cancellationToken)
    {
        foreach (var user in _addedUsers.Values.ToList())
        {
            var emailIndexDoc = new EmailIndexDocument
            {
                Id = user.Email.Value.ToLowerInvariant(),
                UserId = user.Id.ToString(),
                CreatedAt = DateTimeOffset.UtcNow
            };

            try
            {
                await _dbContext.EmailIndex.CreateItemAsync(emailIndexDoc, emailIndexDoc.Id, cancellationToken);
                if (inTransaction)
                {
                    rollbackActions.Add(() => _dbContext.EmailIndex.DeleteItemAsync(emailIndexDoc.Id, emailIndexDoc.Id, CancellationToken.None));
                }
            }
            catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
            {
                throw new DuplicateEmailException(ex);
            }

            var createdExternalIndexIds = new List<string>();
            try
            {
                foreach (var el in user.ExternalLogins)
                {
                    var extIndexDoc = new ExternalLoginIndexDocument
                    {
                        Id = ExternalLoginIndexDocument.BuildId(el.Provider, el.ProviderSubject),
                        UserId = user.Id.ToString(),
                        Provider = el.Provider,
                        ProviderSubject = el.ProviderSubject,
                        CreatedAt = el.CreatedAt
                    };

                    await _dbContext.ExternalLoginIndex.CreateItemAsync(extIndexDoc, extIndexDoc.Id, cancellationToken);
                    createdExternalIndexIds.Add(extIndexDoc.Id);

                    if (inTransaction)
                    {
                        var extIdToDelete = extIndexDoc.Id;
                        rollbackActions.Add(() => _dbContext.ExternalLoginIndex.DeleteItemAsync(extIdToDelete, extIdToDelete, CancellationToken.None));
                    }
                }
            }
            catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
            {
                await CleanupCreatedIndexesAsync(emailIndexDoc.Id, createdExternalIndexIds);
                throw new ExternalIdentityConflictException(
                    "This external identity is already linked to another user.",
                    ex);
            }
            catch
            {
                await CleanupCreatedIndexesAsync(emailIndexDoc.Id, createdExternalIndexIds);
                throw;
            }

            var doc = MapToDocument(user);
            try
            {
                var created = await _dbContext.Users.CreateItemAsync(doc, doc.Id, cancellationToken);
                _userEtags[user.Id] = created.ETag;

                if (inTransaction)
                {
                    var idToDelete = doc.Id;
                    rollbackActions.Add(() => _dbContext.Users.DeleteItemAsync(idToDelete, idToDelete, CancellationToken.None));
                }
            }
            catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
            {
                await CleanupCreatedIndexesAsync(emailIndexDoc.Id, createdExternalIndexIds);
                throw new DuplicateEmailException(ex);
            }
            catch
            {
                await CleanupCreatedIndexesAsync(emailIndexDoc.Id, createdExternalIndexIds);
                throw;
            }
        }

        _addedUsers.Clear();
    }

    private async Task CommitDirtyUsersAsync(
        bool inTransaction,
        ICollection<Func<Task>> rollbackActions,
        CancellationToken cancellationToken)
    {
        foreach (var user in _dirtyUsers.Values.ToList())
        {
            var doc = MapToDocument(user);
            _userEtags.TryGetValue(user.Id, out var expectedEtag);

            var previous = await _dbContext.Users.ReadItemAsync(doc.Id, doc.Id, cancellationToken);

            var previousExternalKeys = previous?.ExternalLogins
                .Select(el => ExternalLoginIndexDocument.BuildId(el.Provider, el.ProviderSubject))
                .ToHashSet(StringComparer.Ordinal) ?? [];

            var newlyCreatedExternalIndexIds = new List<string>();
            try
            {
                foreach (var el in user.ExternalLogins)
                {
                    var extId = ExternalLoginIndexDocument.BuildId(el.Provider, el.ProviderSubject);
                    if (previousExternalKeys.Contains(extId))
                    {
                        continue;
                    }

                    var extIndexDoc = new ExternalLoginIndexDocument
                    {
                        Id = extId,
                        UserId = user.Id.ToString(),
                        Provider = el.Provider,
                        ProviderSubject = el.ProviderSubject,
                        CreatedAt = el.CreatedAt
                    };

                    await _dbContext.ExternalLoginIndex.CreateItemAsync(extIndexDoc, extIndexDoc.Id, cancellationToken);
                    newlyCreatedExternalIndexIds.Add(extIndexDoc.Id);

                    if (inTransaction)
                    {
                        var extIdToDelete = extIndexDoc.Id;
                        rollbackActions.Add(() => _dbContext.ExternalLoginIndex.DeleteItemAsync(extIdToDelete, extIdToDelete, CancellationToken.None));
                    }
                }
            }
            catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
            {
                await CleanupCreatedIndexesAsync(null, newlyCreatedExternalIndexIds);
                throw new ExternalIdentityConflictException(
                    "This external identity is already linked to another user.",
                    ex);
            }
            catch
            {
                await CleanupCreatedIndexesAsync(null, newlyCreatedExternalIndexIds);
                throw;
            }

            try
            {
                var replaced = await _dbContext.Users.ReplaceItemAsync(
                    doc,
                    doc.Id,
                    doc.Id,
                    expectedEtag,
                    cancellationToken);

                _userEtags[user.Id] = replaced.ETag;
                if (inTransaction && previous is not null)
                {
                    var rollbackEtag = replaced.ETag;
                    rollbackActions.Add(() => _dbContext.Users.ReplaceItemAsync(
                        previous,
                        previous.Id,
                        previous.Id,
                        rollbackEtag,
                        CancellationToken.None));
                }
            }
            catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.PreconditionFailed)
            {
                await CleanupCreatedIndexesAsync(null, newlyCreatedExternalIndexIds);
                throw new ConcurrencyConflictException(
                    "User state was concurrently modified by another operation. Please retry.",
                    ex);
            }
            catch
            {
                await CleanupCreatedIndexesAsync(null, newlyCreatedExternalIndexIds);
                throw;
            }
        }

        _dirtyUsers.Clear();
    }

    private async Task CleanupCreatedIndexesAsync(string? emailIndexId, IEnumerable<string> externalLoginIndexIds)
    {
        foreach (var extId in externalLoginIndexIds)
        {
            try
            {
                await _dbContext.ExternalLoginIndex.DeleteItemAsync(extId, extId, CancellationToken.None);
            }
            catch
            {
                // Best-effort cleanup
            }
        }

        if (!string.IsNullOrEmpty(emailIndexId))
        {
            try
            {
                await _dbContext.EmailIndex.DeleteItemAsync(emailIndexId, emailIndexId, CancellationToken.None);
            }
            catch
            {
                // Best-effort cleanup
            }
        }
    }

    private static CosmosReadQuery<UserDocument> CreateByEmailQuery(string normalizedEmail)
    {
        var definition = new QueryDefinition("SELECT * FROM c WHERE c.normalizedEmail = @email")
            .WithParameter("@email", normalizedEmail);

        return new CosmosReadQuery<UserDocument>(
            definition,
            docs => docs
                .Where(doc => CosmosRawJson.EqualsString(doc, "normalizedEmail", normalizedEmail))
                .ToList());
    }

    private static CosmosReadQuery<UserDocument> CreateByExternalLoginQuery(
        string normalizedProvider,
        string normalizedSubject)
    {
        var definition = new QueryDefinition(
            "SELECT * FROM c WHERE ARRAY_CONTAINS(c.externalLogins, { \"provider\": @provider, \"providerSubject\": @providerSubject }, true)")
            .WithParameter("@provider", normalizedProvider)
            .WithParameter("@providerSubject", normalizedSubject);

        return new CosmosReadQuery<UserDocument>(
            definition,
            docs => docs
                .Where(doc => CosmosRawJson.ArrayContainsPartialObject(
                    doc,
                    "externalLogins",
                    element =>
                        CosmosRawJson.EqualsString(element, "provider", normalizedProvider) &&
                        CosmosRawJson.EqualsString(element, "providerSubject", normalizedSubject)))
                .ToList());
    }

    public static User MapToDomain(UserDocument doc)
    {
        var logins = doc.ExternalLogins.Select(el => UserExternalLogin.Reconstitute(
            Guid.Parse(el.Id),
            Guid.Parse(el.UserId),
            el.Provider,
            el.ProviderSubject,
            EmailAddress.Create(el.ProviderEmail),
            el.CreatedAt));

        return User.Reconstitute(
            id: Guid.Parse(doc.Id),
            email: EmailAddress.Create(doc.Email),
            passwordHash: doc.PasswordHash,
            role: UserRoleExtensions.ParseRole(doc.Role),
            isActive: doc.IsActive,
            securityStamp: doc.SecurityStamp,
            createdAt: doc.CreatedAt,
            updatedAt: doc.UpdatedAt,
            lastLoginAt: doc.LastLoginAt,
            externalLogins: logins,
            isVerified: doc.IsVerified,
            acceptedTermsVersion: doc.AcceptedTermsVersion,
            termsAcceptedAt: doc.TermsAcceptedAt,
            acceptedPrivacyVersion: doc.AcceptedPrivacyVersion,
            privacyAcceptedAt: doc.PrivacyAcceptedAt,
            ageConfirmedAt: doc.AgeConfirmedAt);
    }

    public static UserDocument MapToDocument(User user)
    {
        return new UserDocument
        {
            Id = user.Id.ToString(),
            Email = user.Email.Value,
            NormalizedEmail = user.Email.Value.ToLowerInvariant(),
            PasswordHash = user.PasswordHash,
            Role = user.Role.ToRoleName(),
            IsActive = user.IsActive,
            IsVerified = user.IsVerified,
            SecurityStamp = user.SecurityStamp,
            CreatedAt = user.CreatedAt,
            UpdatedAt = user.UpdatedAt,
            LastLoginAt = user.LastLoginAt,
            AcceptedTermsVersion = user.AcceptedTermsVersion,
            TermsAcceptedAt = user.TermsAcceptedAt,
            AcceptedPrivacyVersion = user.AcceptedPrivacyVersion,
            PrivacyAcceptedAt = user.PrivacyAcceptedAt,
            AgeConfirmedAt = user.AgeConfirmedAt,
            ExternalLogins = user.ExternalLogins.Select(el => new UserExternalLoginDocument
            {
                Id = el.Id.ToString(),
                UserId = el.UserId.ToString(),
                Provider = el.Provider,
                ProviderSubject = el.ProviderSubject,
                ProviderEmail = el.ProviderEmail.Value,
                CreatedAt = el.CreatedAt
            }).ToList()
        };
    }
}
