using Microsoft.Azure.Cosmos;
using Moq;
using Newtonsoft.Json.Linq;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Adapters.Tests.Persistence;

[TestFixture]
public class CosmosReadQueryParityTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 11, 20, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task AllRepositories_WorkThroughNonInMemoryContainerProxy_AndForwardCancellationTokens()
    {
        using var dbContext = CosmosDbContext.CreateInMemory();
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;

        var usersProxy = CreateDelegatingProxy((InMemoryCosmosContainer<UserDocument>)dbContext.Users);
        var tokensProxy = CreateDelegatingProxy((InMemoryCosmosContainer<RefreshTokenDocument>)dbContext.RefreshTokens);
        var profilesProxy = CreateDelegatingProxy((InMemoryCosmosContainer<UserProfileDocument>)dbContext.UserProfiles);
        var favouritesProxy = CreateDelegatingProxy((InMemoryCosmosContainer<FavouriteDocument>)dbContext.Favourites);
        var photosProxy = CreateDelegatingProxy((InMemoryCosmosContainer<RoomPhotoDocument>)dbContext.RoomPhotos);

        var proxyContext = new Mock<ICosmosDbContext>();
        proxyContext.SetupGet(c => c.Users).Returns(usersProxy.Proxy);
        proxyContext.SetupGet(c => c.RefreshTokens).Returns(tokensProxy.Proxy);
        proxyContext.SetupGet(c => c.EmailIndex).Returns(dbContext.EmailIndex);
        proxyContext.SetupGet(c => c.ExternalLoginIndex).Returns(dbContext.ExternalLoginIndex);
        proxyContext.SetupGet(c => c.UserProfiles).Returns(profilesProxy.Proxy);
        proxyContext.SetupGet(c => c.Favourites).Returns(favouritesProxy.Proxy);
        proxyContext.SetupGet(c => c.RoomPhotos).Returns(photosProxy.Proxy);
        proxyContext.Setup(c => c.EnsureFavouritesContainerAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        proxyContext.Setup(c => c.EnsureRoomPhotosContainerAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var unitOfWork = new CosmosUnitOfWork(proxyContext.Object);
        var userRepo = new CosmosUserRepository(proxyContext.Object, unitOfWork);
        var tokenRepo = new CosmosRefreshTokenRepository(proxyContext.Object, unitOfWork);
        var profileRepo = new CosmosUserProfileRepository(proxyContext.Object);
        var favouriteRepo = new CosmosFavouriteRepository(proxyContext.Object);
        var photoRepo = new CosmosRoomPhotoRepository(proxyContext.Object);

        var user = Domain.Entities.User.RegisterGoogleUser(EmailAddress.Create("proxy@example.com"), "proxy-sub", UserRole.Landlord, FixedNow);
        await dbContext.Users.CreateItemAsync(new UserDocument
        {
            Id = user.Id.ToString(),
            Email = user.Email.Value,
            NormalizedEmail = user.Email.Value,
            Role = user.Role.ToRoleName(),
            IsActive = true,
            IsVerified = true,
            SecurityStamp = user.SecurityStamp,
            CreatedAt = FixedNow,
            UpdatedAt = FixedNow,
            ExternalLogins =
            [
                new UserExternalLoginDocument
                {
                    Id = Guid.NewGuid().ToString(),
                    UserId = user.Id.ToString(),
                    Provider = "GOOGLE",
                    ProviderSubject = "proxy-sub",
                    ProviderEmail = user.Email.Value,
                    CreatedAt = FixedNow
                }
            ]
        }, user.Id.ToString());

        var family = Guid.NewGuid();
        var refreshToken = RefreshToken.Create(user.Id, "proxy-hash", family, FixedNow, FixedNow.AddDays(1));
        await dbContext.RefreshTokens.CreateItemAsync(new RefreshTokenDocument
        {
            Id = refreshToken.Id.ToString(),
            UserId = user.Id.ToString(),
            TokenHash = "proxy-hash",
            TokenFamily = family.ToString(),
            CreatedAt = FixedNow,
            ExpiresAt = FixedNow.AddDays(1)
        }, refreshToken.Id.ToString());

        var profile = UserProfile.CreateDefault(user.Id, UserRole.Landlord, FixedNow);
        profile.UpdateLandlordDetails(new LandlordDetails(
            "Biz", "Addr", "123", null, "f", "b", KycVerificationStatus.Pending, null, null, null, null, null, 5.0, 0), FixedNow);
        await dbContext.UserProfiles.CreateItemAsync(UserProfileDocument.FromDomain(profile), user.Id.ToString());

        await favouriteRepo.AddIfNotExistsAsync(FavouriteRoom.Create(user.Id, "room-1", FixedNow), token);
        await photoRepo.AddWithinQuotaAsync("room-1", 10, true, (order, cover) => RoomPhoto.Create(
            "photo-1", "room-1", "https://cdn/1.jpg", "https://cdn/1t.jpg", "k1", "kt1",
            "image/jpeg", 100, 100, 100, false, cover, order, null, user.Id, FixedNow), token);
        await photoRepo.MarkPendingDeletionAsync("room-1", "photo-1", token);

        Assert.That(await userRepo.GetByEmailAsync(EmailAddress.Create("proxy@example.com"), token), Is.Not.Null);
        Assert.That(await userRepo.GetByExternalLoginAsync("GOOGLE", "proxy-sub", token), Is.Not.Null);
        Assert.That(await tokenRepo.GetByTokenHashAsync("proxy-hash", token), Is.Not.Null);
        Assert.That(await tokenRepo.GetByFamilyAsync(family, token), Has.Count.EqualTo(1));
        Assert.That(await profileRepo.GetPendingLandlordsAsync(0, 10, token), Has.Count.EqualTo(1));
        Assert.That(await favouriteRepo.GetByUserIdAsync(user.Id, token), Has.Count.EqualTo(1));
        Assert.That(await photoRepo.GetByRoomIdAsync("room-1", token), Is.Empty);
        Assert.That(await photoRepo.GetPendingDeletionAsync("room-1", token), Has.Count.EqualTo(1));

        Assert.Multiple(() =>
        {
            Assert.That(usersProxy.Queries, Has.Count.EqualTo(2));
            Assert.That(usersProxy.Tokens, Is.All.EqualTo(token));
            Assert.That(tokensProxy.Queries, Has.Count.EqualTo(2));
            Assert.That(tokensProxy.Tokens, Is.All.EqualTo(token));
            Assert.That(profilesProxy.Queries, Has.Count.EqualTo(1));
            Assert.That(profilesProxy.Tokens, Is.All.EqualTo(token));
            Assert.That(favouritesProxy.Queries, Has.Count.EqualTo(2));
            Assert.That(favouritesProxy.Queries[0].PartitionKey, Is.EqualTo(user.Id.ToString("D")));
            Assert.That(favouritesProxy.Queries[1].PartitionKey, Is.EqualTo(user.Id.ToString("D")));
            Assert.That(favouritesProxy.Tokens, Is.All.EqualTo(token));
            Assert.That(photosProxy.Queries, Has.Count.EqualTo(4));
            Assert.That(photosProxy.Queries.Select(q => q.PartitionKey), Is.All.EqualTo("room-1"));
            Assert.That(photosProxy.Tokens, Is.All.EqualTo(token));
        });
    }

    [Test]
    public async Task RoomPhotoQueries_PreserveSqlSemanticsForNullMissingLegacyDocumentTypeIsDeletedCasingAndOrdering()
    {
        using var dbContext = CosmosDbContext.CreateInMemory();
        var container = (InMemoryCosmosContainer<RoomPhotoDocument>)dbContext.RoomPhotos;
        var repo = new CosmosRoomPhotoRepository(dbContext);
        var uploader = Guid.NewGuid().ToString("D");

        container.SeedRawJson("active-photo", "room-1", $$"""
            {
              "id": "active-photo",
              "roomId": "room-1",
              "documentType": "photo",
              "isDeleted": false,
              "displayOrder": 2,
              "uploadedAtUtc": "2026-11-20T10:02:00+00:00",
              "uploadedByUserId": "{{uploader}}",
              "url": "https://cdn/2.jpg",
              "thumbnailUrl": "https://cdn/2t.jpg",
              "objectKey": "2",
              "thumbnailObjectKey": "2t",
              "contentType": "image/jpeg",
              "sizeBytes": 100,
              "width": 100,
              "height": 100
            }
            """);

        // Legacy photo: missing documentType and missing isDeleted and missing displayOrder
        container.SeedRawJson("active-legacy", "room-1", $$"""
            {
              "id": "active-legacy",
              "roomId": "room-1",
              "uploadedAtUtc": "2026-11-20T10:01:00+00:00",
              "uploadedByUserId": "{{uploader}}",
              "url": "https://cdn/1.jpg",
              "thumbnailUrl": "https://cdn/1t.jpg",
              "objectKey": "1",
              "thumbnailObjectKey": "1t",
              "contentType": "image/jpeg",
              "sizeBytes": 100,
              "width": 100,
              "height": 100
            }
            """);

        container.SeedRawJson("gallery-state", "room-1", """
            {
              "id": "__gallery_state__:room-1",
              "roomId": "room-1",
              "documentType": "gallery-state",
              "photoCount": 2,
              "isDeleted": false
            }
            """);

        container.SeedRawJson("null-doctype", "room-1", $$"""
            {
              "id": "null-doctype",
              "roomId": "room-1",
              "documentType": null,
              "isDeleted": false,
              "displayOrder": 0,
              "uploadedByUserId": "{{uploader}}"
            }
            """);

        container.SeedRawJson("other-doctype", "room-1", $$"""
            {
              "id": "other-doctype",
              "roomId": "room-1",
              "documentType": "thumbnail-cache",
              "isDeleted": false,
              "displayOrder": 0,
              "uploadedByUserId": "{{uploader}}"
            }
            """);

        container.SeedRawJson("upper-doctype", "room-1", $$"""
            {
              "id": "upper-doctype",
              "roomId": "room-1",
              "documentType": "PHOTO",
              "isDeleted": false,
              "displayOrder": 0,
              "uploadedByUserId": "{{uploader}}"
            }
            """);

        container.SeedRawJson("null-isdeleted", "room-1", $$"""
            {
              "id": "null-isdeleted",
              "roomId": "room-1",
              "documentType": "photo",
              "isDeleted": null,
              "displayOrder": 0,
              "uploadedByUserId": "{{uploader}}"
            }
            """);

        container.SeedRawJson("wrong-case-room", "Room-1", $$"""
            {
              "id": "wrong-case-room",
              "roomId": "Room-1",
              "documentType": "photo",
              "isDeleted": false,
              "displayOrder": 0,
              "uploadedByUserId": "{{uploader}}"
            }
            """);

        container.SeedRawJson("pending-photo", "room-1", $$"""
            {
              "id": "pending-photo",
              "roomId": "room-1",
              "documentType": "photo",
              "isDeleted": true,
              "displayOrder": 3,
              "uploadedByUserId": "{{uploader}}"
            }
            """);

        container.SeedRawJson("pending-legacy", "room-1", $$"""
            {
              "id": "pending-legacy",
              "roomId": "room-1",
              "isDeleted": true,
              "displayOrder": 4,
              "uploadedByUserId": "{{uploader}}"
            }
            """);

        container.SeedRawJson("pending-null-doctype", "room-1", $$"""
            {
              "id": "pending-null-doctype",
              "roomId": "room-1",
              "documentType": null,
              "isDeleted": true,
              "uploadedByUserId": "{{uploader}}"
            }
            """);

        var active = await repo.GetByRoomIdAsync("room-1");
        var pending = await repo.GetPendingDeletionAsync("room-1");

        Assert.Multiple(() =>
        {
            Assert.That(active.Select(p => p.Id), Is.EqualTo(new[] { "active-legacy", "active-photo" }));
            Assert.That(pending.Select(p => p.Id), Is.EquivalentTo(new[] { "pending-photo", "pending-legacy" }));
        });
    }

    [Test]
    public async Task UserQueries_PreserveSqlCaseSensitivityAndNullMissingSemantics()
    {
        using var dbContext = CosmosDbContext.CreateInMemory();
        var container = (InMemoryCosmosContainer<UserDocument>)dbContext.Users;
        var unitOfWork = new CosmosUnitOfWork(dbContext);
        var repo = new CosmosUserRepository(dbContext, unitOfWork);

        var idExact = Guid.NewGuid();
        var idWrongCase = Guid.NewGuid();
        var idNull = Guid.NewGuid();

        container.SeedRawJson(idExact.ToString(), idExact.ToString(), $$"""
            {
              "id": "{{idExact}}",
              "email": "student@example.com",
              "normalizedEmail": "student@example.com",
              "role": "STUDENT",
              "isActive": true,
              "isVerified": true,
              "securityStamp": "s1",
              "externalLogins": [
                {
                  "id": "{{Guid.NewGuid()}}",
                  "userId": "{{idExact}}",
                  "provider": "GOOGLE",
                  "providerSubject": "Sub-Exact-1",
                  "providerEmail": "student@example.com"
                }
              ]
            }
            """);

        container.SeedRawJson(idWrongCase.ToString(), idWrongCase.ToString(), $$"""
            {
              "id": "{{idWrongCase}}",
              "email": "OTHER@EXAMPLE.COM",
              "normalizedEmail": "OTHER@EXAMPLE.COM",
              "role": "STUDENT",
              "isActive": true,
              "isVerified": true,
              "securityStamp": "s2",
              "externalLogins": [
                {
                  "id": "{{Guid.NewGuid()}}",
                  "userId": "{{idWrongCase}}",
                  "provider": "google",
                  "providerSubject": "sub-exact-1",
                  "providerEmail": "other@example.com"
                }
              ]
            }
            """);

        container.SeedRawJson(idNull.ToString(), idNull.ToString(), $$"""
            {
              "id": "{{idNull}}",
              "email": "null@example.com",
              "normalizedEmail": null,
              "role": "STUDENT",
              "isActive": true,
              "isVerified": true,
              "securityStamp": "s3",
              "externalLogins": null
            }
            """);

        var byEmail = await repo.GetByEmailAsync(EmailAddress.Create("Student@Example.com"));
        var wrongEmail = await repo.GetByEmailAsync(EmailAddress.Create("other@example.com"));
        var byExternal = await repo.GetByExternalLoginAsync("google", "Sub-Exact-1");
        var wrongCaseSubject = await repo.GetByExternalLoginAsync("GOOGLE", "sub-exact-1");

        Assert.Multiple(() =>
        {
            Assert.That(byEmail, Is.Not.Null);
            Assert.That(byEmail!.Id, Is.EqualTo(idExact));
            Assert.That(wrongEmail, Is.Null, "Cosmos SQL c.normalizedEmail = @email is case-sensitive.");
            Assert.That(byExternal, Is.Not.Null);
            Assert.That(byExternal!.Id, Is.EqualTo(idExact));
            Assert.That(wrongCaseSubject, Is.Null, "Cosmos ARRAY_CONTAINS partial match is case-sensitive on provider and providerSubject.");
        });
    }

    [Test]
    public async Task RefreshTokenQueries_PreserveSqlCaseSensitivityAndNullMissingSemantics()
    {
        using var dbContext = CosmosDbContext.CreateInMemory();
        var container = (InMemoryCosmosContainer<RefreshTokenDocument>)dbContext.RefreshTokens;
        var unitOfWork = new CosmosUnitOfWork(dbContext);
        var repo = new CosmosRefreshTokenRepository(dbContext, unitOfWork);

        var userId = Guid.NewGuid();
        var family = Guid.NewGuid();
        var exactTokenId = Guid.NewGuid();
        var upperFamilyTokenId = Guid.NewGuid();
        var nullTokenId = Guid.NewGuid();

        container.SeedRawJson(exactTokenId.ToString(), exactTokenId.ToString(), $$"""
            {
              "id": "{{exactTokenId}}",
              "userId": "{{userId}}",
              "tokenHash": "Hash-Case-1",
              "tokenFamily": "{{family:D}}"
            }
            """);

        container.SeedRawJson(upperFamilyTokenId.ToString(), upperFamilyTokenId.ToString(), $$"""
            {
              "id": "{{upperFamilyTokenId}}",
              "userId": "{{userId}}",
              "tokenHash": "hash-case-1",
              "tokenFamily": "{{family.ToString("D").ToUpperInvariant()}}"
            }
            """);

        container.SeedRawJson(nullTokenId.ToString(), nullTokenId.ToString(), $$"""
            {
              "id": "{{nullTokenId}}",
              "userId": "{{userId}}",
              "tokenHash": null
            }
            """);

        var byHash = await repo.GetByTokenHashAsync("Hash-Case-1");
        var byFamily = await repo.GetByFamilyAsync(family);

        Assert.Multiple(() =>
        {
            Assert.That(byHash, Is.Not.Null);
            Assert.That(byHash!.Id, Is.EqualTo(exactTokenId));
            Assert.That(byFamily.Select(t => t.Id), Is.EqualTo(new[] { exactTokenId }));
        });
    }

    [Test]
    public async Task UserProfilePendingLandlordsQuery_PreservesCaseSensitivityOrderingAndPagination()
    {
        using var dbContext = CosmosDbContext.CreateInMemory();
        var container = (InMemoryCosmosContainer<UserProfileDocument>)dbContext.UserProfiles;
        var repo = new CosmosUserProfileRepository(dbContext);

        var id1 = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var id2 = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var id3 = Guid.Parse("00000000-0000-0000-0000-000000000003");
        var idWrongRoleCase = Guid.Parse("00000000-0000-0000-0000-000000000004");
        var idWrongStatusCase = Guid.Parse("00000000-0000-0000-0000-000000000005");
        var idNullLandlord = Guid.Parse("00000000-0000-0000-0000-000000000006");

        container.SeedRawJson(id1.ToString(), id1.ToString(), $$"""
            {
              "id": "{{id1}}",
              "userId": "{{id1}}",
              "role": "LANDLORD",
              "fullName": "Tie OldestId",
              "updatedAt": "2026-11-20T10:00:00+00:00",
              "landlord": { "verificationStatus": "Pending" }
            }
            """);

        container.SeedRawJson(id2.ToString(), id2.ToString(), $$"""
            {
              "id": "{{id2}}",
              "userId": "{{id2}}",
              "role": "LANDLORD",
              "fullName": "Tie NewerId",
              "updatedAt": "2026-11-20T10:00:00+00:00",
              "landlord": { "verificationStatus": "Pending" }
            }
            """);

        container.SeedRawJson(id3.ToString(), id3.ToString(), $$"""
            {
              "id": "{{id3}}",
              "userId": "{{id3}}",
              "role": "LANDLORD",
              "fullName": "Newest",
              "updatedAt": "2026-11-20T11:00:00+00:00",
              "landlord": { "verificationStatus": "Pending" }
            }
            """);

        container.SeedRawJson(idWrongRoleCase.ToString(), idWrongRoleCase.ToString(), $$"""
            {
              "id": "{{idWrongRoleCase}}",
              "userId": "{{idWrongRoleCase}}",
              "role": "Landlord",
              "fullName": "WrongRoleCase",
              "updatedAt": "2026-11-20T12:00:00+00:00",
              "landlord": { "verificationStatus": "Pending" }
            }
            """);

        container.SeedRawJson(idWrongStatusCase.ToString(), idWrongStatusCase.ToString(), $$"""
            {
              "id": "{{idWrongStatusCase}}",
              "userId": "{{idWrongStatusCase}}",
              "role": "LANDLORD",
              "fullName": "WrongStatusCase",
              "updatedAt": "2026-11-20T12:00:00+00:00",
              "landlord": { "verificationStatus": "pending" }
            }
            """);

        container.SeedRawJson(idNullLandlord.ToString(), idNullLandlord.ToString(), $$"""
            {
              "id": "{{idNullLandlord}}",
              "userId": "{{idNullLandlord}}",
              "role": "LANDLORD",
              "fullName": "NullLandlord",
              "updatedAt": "2026-11-20T12:00:00+00:00",
              "landlord": null
            }
            """);

        var firstPage = await repo.GetPendingLandlordsAsync(skip: 0, take: 2);
        var secondPage = await repo.GetPendingLandlordsAsync(skip: 2, take: 2);
        var beyondEnd = await repo.GetPendingLandlordsAsync(skip: 5, take: 2);

        Assert.Multiple(() =>
        {
            Assert.That(firstPage.Select(p => p.UserId), Is.EqualTo(new[] { id3, id1 }));
            Assert.That(secondPage.Select(p => p.UserId), Is.EqualTo(new[] { id2 }));
            Assert.That(beyondEnd, Is.Empty);
        });
    }

    [Test]
    public async Task FavouriteQuery_PreservesAccountIsolationCaseSensitivityCounterExclusionAndOrdering()
    {
        using var dbContext = CosmosDbContext.CreateInMemory();
        var container = (InMemoryCosmosContainer<FavouriteDocument>)dbContext.Favourites;
        var repo = new CosmosFavouriteRepository(dbContext);

        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        var pkA = userA.ToString("D");
        var pkB = userB.ToString("D");

        container.SeedRawJson($"{pkA}:room-b", pkA, $$"""
            {
              "id": "{{pkA}}:room-b",
              "userId": "{{pkA}}",
              "roomId": "room-b",
              "createdAtUtc": "2026-11-20T09:00:00+00:00"
            }
            """);

        container.SeedRawJson($"{pkA}:room-a", pkA, $$"""
            {
              "id": "{{pkA}}:room-a",
              "userId": "{{pkA}}",
              "roomId": "room-a",
              "createdAtUtc": "2026-11-20T09:00:00+00:00"
            }
            """);

        container.SeedRawJson($"{pkA}:room-newest", pkA, $$"""
            {
              "id": "{{pkA}}:room-newest",
              "userId": "{{pkA}}",
              "roomId": "room-newest",
              "createdAtUtc": "2026-11-20T10:00:00+00:00"
            }
            """);

        container.SeedRawJson($"favourite-count:{pkA}", pkA, $$"""
            {
              "id": "favourite-count:{{pkA}}",
              "userId": "{{pkA}}",
              "roomId": "__quota_counter__",
              "createdAtUtc": "1970-01-01T00:00:00+00:00",
              "quotaCount": 3
            }
            """);

        container.SeedRawJson($"{pkA.ToUpperInvariant()}:room-upper", pkA, $$"""
            {
              "id": "{{pkA.ToUpperInvariant()}}:room-upper",
              "userId": "{{pkA.ToUpperInvariant()}}",
              "roomId": "room-upper",
              "createdAtUtc": "2026-11-20T11:00:00+00:00"
            }
            """);

        container.SeedRawJson($"{pkB}:room-other", pkB, $$"""
            {
              "id": "{{pkB}}:room-other",
              "userId": "{{pkB}}",
              "roomId": "room-other",
              "createdAtUtc": "2026-11-20T12:00:00+00:00"
            }
            """);

        var results = await repo.GetByUserIdAsync(userA);
        Assert.That(results.Select(f => f.RoomId), Is.EqualTo(new[] { "room-newest", "room-a", "room-b" }));
    }

    [Test]
    public void UnsupportedQueryOrNullArguments_ThrowsInsteadOfReturningAllDocuments()
    {
        var container = new InMemoryCosmosContainer<UserDocument>();
        container.SeedRawJson("u1", "u1", """{ "id": "u1", "normalizedEmail": "a@b.com" }""");

        Assert.Multiple(() =>
        {
            Assert.ThrowsAsync<NotSupportedException>(async () =>
                await container.QueryAsync(new QueryDefinition("SELECT * FROM c WHERE c.email = @e").WithParameter("@e", "a@b.com")));

            Assert.ThrowsAsync<NotSupportedException>(async () =>
                await container.QueryAsync(new CosmosReadQuery<UserDocument>(
                    new QueryDefinition("SELECT * FROM c WHERE CONTAINS(c.email, @term)"),
                    _ => throw new NotSupportedException("Unsupported operator CONTAINS."))));

            Assert.Throws<ArgumentNullException>(() =>
                new CosmosReadQuery<UserDocument>(null!, docs => docs));

            Assert.Throws<ArgumentNullException>(() =>
                new CosmosReadQuery<UserDocument>(new QueryDefinition("SELECT * FROM c"), null!));
        });
    }

    [Test]
    public async Task CosmosContainer_QueryAsync_UsesServerSideSqlAndPartitionKeyRouting()
    {
        var cosmosContainerMock = new Mock<Container>();
        QueryDefinition? capturedDefinition = null;
        QueryRequestOptions? capturedOptions = null;

        var docs = new List<FavouriteDocument>
        {
            new() { Id = "u1:r1", UserId = "u1", RoomId = "r1", CreatedAtUtc = FixedNow }
        };

        var feedResponse = new Mock<FeedResponse<FavouriteDocument>>();
        feedResponse.Setup(r => r.GetEnumerator()).Returns(() => docs.GetEnumerator());
        feedResponse.SetupGet(r => r.RequestCharge).Returns(2.83);

        var feedIterator = new Mock<FeedIterator<FavouriteDocument>>();
        feedIterator.SetupSequence(i => i.HasMoreResults).Returns(true).Returns(false);
        feedIterator.Setup(i => i.ReadNextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(feedResponse.Object);

        cosmosContainerMock
            .Setup(c => c.GetItemQueryIterator<FavouriteDocument>(
                It.IsAny<QueryDefinition>(),
                It.IsAny<string>(),
                It.IsAny<QueryRequestOptions>()))
            .Callback<QueryDefinition, string, QueryRequestOptions>((def, _, opts) =>
            {
                capturedDefinition = def;
                capturedOptions = opts;
            })
            .Returns(feedIterator.Object);

        var adapter = new CosmosContainer<FavouriteDocument>(cosmosContainerMock.Object);
        var query = new CosmosReadQuery<FavouriteDocument>(
            new QueryDefinition("SELECT * FROM c WHERE c.userId = @userId").WithParameter("@userId", "u1"),
            _ => throw new InvalidOperationException("In-memory evaluator must never execute on CosmosContainer."),
            partitionKey: "u1");

        var results = await adapter.QueryAsync(query);

        Assert.Multiple(() =>
        {
            Assert.That(results, Has.Count.EqualTo(1));
            Assert.That(capturedDefinition, Is.SameAs(query.Definition));
            Assert.That(capturedOptions, Is.Not.Null);
            Assert.That(capturedOptions!.PartitionKey, Is.EqualTo(new PartitionKey("u1")));
        });
    }

    private static (ICosmosContainer<T> Proxy, List<CosmosReadQuery<T>> Queries, List<CancellationToken> Tokens)
        CreateDelegatingProxy<T>(InMemoryCosmosContainer<T> inner) where T : class
    {
        var queries = new List<CosmosReadQuery<T>>();
        var tokens = new List<CancellationToken>();
        var mock = new Mock<ICosmosContainer<T>>();

        mock.Setup(c => c.CreateItemAsync(It.IsAny<T>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((T item, string pk, CancellationToken ct) => inner.CreateItemAsync(item, pk, ct));
        mock.Setup(c => c.UpsertItemAsync(It.IsAny<T>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((T item, string pk, CancellationToken ct) => inner.UpsertItemAsync(item, pk, ct));
        mock.Setup(c => c.ReplaceItemAsync(It.IsAny<T>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns((T item, string id, string pk, string? etag, CancellationToken ct) => inner.ReplaceItemAsync(item, id, pk, etag, ct));
        mock.Setup(c => c.ReadItemAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string id, string pk, CancellationToken ct) => inner.ReadItemAsync(id, pk, ct));
        mock.Setup(c => c.DeleteItemAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string id, string pk, CancellationToken ct) => inner.DeleteItemAsync(id, pk, ct));
        mock.Setup(c => c.ExecuteTransactionalBatchAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<CosmosBatchOperation<T>>>(), It.IsAny<CancellationToken>()))
            .Returns((string pk, IReadOnlyList<CosmosBatchOperation<T>> ops, CancellationToken ct) => inner.ExecuteTransactionalBatchAsync(pk, ops, ct));
        mock.Setup(c => c.QueryAsync(It.IsAny<CosmosReadQuery<T>>(), It.IsAny<CancellationToken>()))
            .Returns((CosmosReadQuery<T> q, CancellationToken ct) =>
            {
                queries.Add(q);
                tokens.Add(ct);
                return inner.QueryAsync(q, ct);
            });

        return (mock.Object, queries, tokens);
    }
}
