namespace RoomToRentRadar.Adapters.Tests.Persistence;

using System.Reflection;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using NUnit.Framework;
using RoomToRentRadar.Adapters.Outbound.Authentication;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Configurations;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Domain.Enums;
using DetailRoomStatus = RoomToRentRadar.Domain.Entities.RoomStatus;
using ListingRoomStatus = RoomToRentRadar.Domain.Enums.RoomStatus;
using VerificationStatus = RoomToRentRadar.Domain.Enums.VerificationStatus;

[TestFixture]
public class CosmosStartupSynchronizationTests
{
    private Mock<CosmosClient> _mockClient = null!;
    private Mock<Container> _mockListingsContainer = null!;
    private Mock<Container> _mockRoomDetailsContainer = null!;
    private CosmosDbInitializer _initializer = null!;
    private MethodInfo _synchronizeMethod = null!;

    [SetUp]
    public void SetUp()
    {
        _mockClient = new Mock<CosmosClient>();
        _mockListingsContainer = new Mock<Container>();
        _mockRoomDetailsContainer = new Mock<Container>();

        var options = new CosmosDbOptions
        {
            DatabaseName = "TestDb",
            ContainerName = "RoomListings",
            RoomDetailsContainerName = "RoomDetails",
            CampusesContainerName = "Campuses",
            SeedSampleData = false
        };

        _initializer = new CosmosDbInitializer(
            _mockClient.Object,
            Options.Create(options),
            NullLogger<CosmosDbInitializer>.Instance);

        _synchronizeMethod = typeof(CosmosDbInitializer).GetMethod(
            "SynchronizeRoomDetailsAsync",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
    }

    private void SetupListings(params RoomListingDocument[] listings)
    {
        var page = new Mock<FeedResponse<RoomListingDocument>>();
        page.Setup(response => response.GetEnumerator()).Returns(((IEnumerable<RoomListingDocument>)listings).GetEnumerator());

        var iterator = new Mock<FeedIterator<RoomListingDocument>>();
        iterator.SetupSequence(value => value.HasMoreResults).Returns(true).Returns(false);
        iterator.Setup(value => value.ReadNextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(page.Object);

        _mockListingsContainer.Setup(container => container.GetItemQueryIterator<RoomListingDocument>(
                It.IsAny<QueryDefinition>(), null, null))
            .Returns(iterator.Object);
    }

    private void SetupExistingDetail(RoomDocument? detail)
    {
        if (detail is null)
        {
            _mockRoomDetailsContainer.Setup(container => container.ReadItemAsync<RoomDocument>(
                    It.IsAny<string>(), It.IsAny<PartitionKey>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new CosmosException("Not found", System.Net.HttpStatusCode.NotFound, 0, "1", 0));
        }
        else
        {
            var readResponse = new Mock<ItemResponse<RoomDocument>>();
            readResponse.SetupGet(response => response.Resource).Returns(detail);
            _mockRoomDetailsContainer.Setup(container => container.ReadItemAsync<RoomDocument>(
                    detail.Id, It.IsAny<PartitionKey>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(readResponse.Object);
        }
    }

    [Test]
    public async Task Synchronize_WhenDetailIsDeleted_DoesNotOverwriteOrReviveTombstone()
    {
        // 1. Phòng đã xóa không xuất hiện trở lại
        var listing = new RoomListingDocument
        {
            Id = "room-deleted",
            CampusId = "campus-ictu",
            Title = "Active Listing",
            ProjectionVersion = 10,
            Status = 0
        };
        SetupListings(listing);

        var deletedDetail = new RoomDocument
        {
            Id = "room-deleted",
            Title = "Old Detail",
            IsDeleted = true,
            ProjectionVersion = 10
        };
        SetupExistingDetail(deletedDetail);

        await (Task)_synchronizeMethod.Invoke(_initializer, [_mockListingsContainer.Object, _mockRoomDetailsContainer.Object, CancellationToken.None])!;

        _mockRoomDetailsContainer.Verify(c => c.CreateItemAsync(
            It.IsAny<RoomDocument>(), It.IsAny<PartitionKey?>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockRoomDetailsContainer.Verify(c => c.ReplaceItemAsync(
            It.IsAny<RoomDocument>(), It.IsAny<string>(), It.IsAny<PartitionKey?>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Synchronize_WhenDetailHasNewerProjectionVersion_DoesNotOverwriteWithStaleListing()
    {
        // 2. Projection mới hơn không bị ghi đè bởi dữ liệu cũ
        var listing = new RoomListingDocument
        {
            Id = "room-stale",
            CampusId = "campus-ictu",
            Title = "Stale Title",
            ProjectionVersion = 10,
            Status = 0
        };
        SetupListings(listing);

        var newerDetail = new RoomDocument
        {
            Id = "room-stale",
            Title = "Newer Title",
            ProjectionVersion = 12,
            IsDeleted = false
        };
        SetupExistingDetail(newerDetail);

        await (Task)_synchronizeMethod.Invoke(_initializer, [_mockListingsContainer.Object, _mockRoomDetailsContainer.Object, CancellationToken.None])!;

        _mockRoomDetailsContainer.Verify(c => c.ReplaceItemAsync(
            It.IsAny<RoomDocument>(), It.IsAny<string>(), It.IsAny<PartitionKey?>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestCase("campus-ictu", 0)]
    [TestCase("", 1)]
    public async Task Synchronize_MatchingProjectionOnlyWritesWhenCampusNeedsBackfill(string storedCampus, int writes)
    {
        // 3. Chạy startup synchronization nhiều lần không làm sai dữ liệu và không ghi lại bản ghi có cùng version
        var listing = new RoomListingDocument
        {
            Id = "room-matched",
            CampusId = "campus-ictu",
            Title = "Cozy Studio",
            Description = "Near university",
            MonthlyRentAmount = 2_000_000m,
            AreaSquareMeters = 25.0,
            Address = "123 Street",
            ThumbnailUrl = "https://img.test/thumb.jpg",
            VerificationStatus = 2,
            Status = 0,
            Latitude = 21.5,
            Longitude = 105.8,
            ProjectionVersion = 10
        };
        SetupListings(listing);

        var matchingDetail = new RoomDocument
        {
            Id = "room-matched",
            CampusId = storedCampus,
            Title = "Cozy Studio",
            Description = "Near university",
            Price = 2_000_000m,
            Area = 25.0,
            Address = "123 Street",
            ThumbnailUrl = "https://img.test/thumb.jpg",
            IsVerified = true,
            Status = 0,
            Latitude = 21.5,
            Longitude = 105.8,
            ProjectionVersion = 10,
            IsDeleted = false,
            Amenities = ["Wifi", "Aircon"],
            HouseRules = ["No smoking"]
        };
        SetupExistingDetail(matchingDetail);

        await (Task)_synchronizeMethod.Invoke(_initializer, [_mockListingsContainer.Object, _mockRoomDetailsContainer.Object, CancellationToken.None])!;

        _mockRoomDetailsContainer.Verify(c => c.ReplaceItemAsync(
            It.IsAny<RoomDocument>(), It.IsAny<string>(), It.IsAny<PartitionKey?>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()), Times.Exactly(writes));
        Assert.That(matchingDetail.CampusId, Is.EqualTo(listing.CampusId));
    }

    [Test]
    public async Task Synchronize_WhenDetailHasSameVersionButDivergedContent_ReconcilesFromListingAuthoritativeSource()
    {
        // 4. Khi dữ liệu listing và detail có cùng version nhưng khác nội dung, hệ thống xử lý theo quy tắc đã xác định (reconcile)
        var listing = new RoomListingDocument
        {
            Id = "room-diverged",
            CampusId = "campus-ictu",
            Title = "Corrected Title from Listing",
            Description = "Updated Description",
            MonthlyRentAmount = 2_500_000m,
            AreaSquareMeters = 28.0,
            Address = "Updated Address",
            ThumbnailUrl = "https://img.test/new-thumb.jpg",
            VerificationStatus = 2,
            Status = 0,
            Latitude = 21.58,
            Longitude = 105.81,
            ProjectionVersion = 10
        };
        SetupListings(listing);

        var divergedDetail = new RoomDocument
        {
            Id = "room-diverged",
            Title = "Outdated Title in Detail",
            Description = "Old Description",
            Price = 2_000_000m,
            Area = 25.0,
            Address = "Old Address",
            ThumbnailUrl = "https://img.test/old-thumb.jpg",
            IsVerified = false,
            Status = 0,
            Latitude = 21.50,
            Longitude = 105.80,
            ProjectionVersion = 10,
            IsDeleted = false,
            Amenities = ["Wifi", "Fridge"],
            HouseRules = ["No pets"],
            ETag = "\"etag-detail-1\""
        };
        SetupExistingDetail(divergedDetail);

        RoomDocument? replacedDetail = null;
        _mockRoomDetailsContainer.Setup(c => c.ReplaceItemAsync(
                It.IsAny<RoomDocument>(),
                "room-diverged",
                It.IsAny<PartitionKey?>(),
                It.Is<ItemRequestOptions>(opt => opt.IfMatchEtag == "\"etag-detail-1\""),
                It.IsAny<CancellationToken>()))
            .Callback<RoomDocument, string, PartitionKey?, ItemRequestOptions, CancellationToken>((doc, id, pk, opt, ct) => replacedDetail = doc)
            .ReturnsAsync(new Mock<ItemResponse<RoomDocument>>().Object);

        await (Task)_synchronizeMethod.Invoke(_initializer, [_mockListingsContainer.Object, _mockRoomDetailsContainer.Object, CancellationToken.None])!;

        Assert.That(replacedDetail, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(replacedDetail!.Title, Is.EqualTo("Corrected Title from Listing"));
            Assert.That(replacedDetail.Price, Is.EqualTo(2_500_000m));
            Assert.That(replacedDetail.Area, Is.EqualTo(28.0));
            Assert.That(replacedDetail.Address, Is.EqualTo("Updated Address"));
            Assert.That(replacedDetail.IsVerified, Is.True);
            // Detail-only fields must be preserved during reconciliation
            Assert.That(replacedDetail.Amenities, Is.EqualTo(new[] { "Wifi", "Fridge" }));
            Assert.That(replacedDetail.HouseRules, Is.EqualTo(new[] { "No pets" }));
        });
    }

    [Test]
    public async Task Synchronize_WhenConcurrentUpdateCausesPreconditionFailed_SkipsGracefullyWithoutFailing()
    {
        // 5. Reconciliation hoạt động đúng khi có cập nhật song song (ETag conflict)
        var listing = new RoomListingDocument
        {
            Id = "room-conflict",
            CampusId = "campus-ictu",
            Title = "Updated Title",
            ProjectionVersion = 11,
            Status = 0
        };
        SetupListings(listing);

        var existingDetail = new RoomDocument
        {
            Id = "room-conflict",
            Title = "Old Title",
            ProjectionVersion = 10,
            IsDeleted = false,
            ETag = "\"etag-old\""
        };
        SetupExistingDetail(existingDetail);

        _mockRoomDetailsContainer.Setup(c => c.ReplaceItemAsync(
                It.IsAny<RoomDocument>(),
                "room-conflict",
                It.IsAny<PartitionKey?>(),
                It.IsAny<ItemRequestOptions>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CosmosException("ETag precondition failed", System.Net.HttpStatusCode.PreconditionFailed, 0, "1", 0));

        // Must complete gracefully without throwing CosmosException
        Assert.DoesNotThrowAsync(async () =>
        {
            await (Task)_synchronizeMethod.Invoke(_initializer, [_mockListingsContainer.Object, _mockRoomDetailsContainer.Object, CancellationToken.None])!;
        });
    }

    [TestCase(ListingRoomStatus.Available, VerificationStatus.Verified)]
    [TestCase(ListingRoomStatus.Hidden, VerificationStatus.Unverified)]
    public async Task Synchronize_WhenLandlordEditIsPending_PreservesItAgainstSameVersionProjection(
        ListingRoomStatus status, VerificationStatus verificationStatus)
    {
        var projection = new RoomListingDocument
        {
            Id = "room-edited",
            CampusId = "campus-ictu",
            Title = "Published title",
            ThumbnailUrl = "https://img.test/old.jpg",
            ProjectionVersion = 10,
            Status = (int)status,
            VerificationStatus = (int)verificationStatus
        };
        var editedDetail = new RoomDocument
        {
            Id = projection.Id,
            LandlordId = Guid.NewGuid(),
            Title = "New title waiting for review",
            ThumbnailUrl = "https://img.test/new.jpg",
            Status = (int)DetailRoomStatus.Pending,
            IsVerified = false,
            ProjectionVersion = 10
        };
        SetupListings(projection);
        SetupExistingDetail(editedDetail);

        await (Task)_synchronizeMethod.Invoke(_initializer, [_mockListingsContainer.Object, _mockRoomDetailsContainer.Object, CancellationToken.None])!;

        _mockRoomDetailsContainer.Verify(container => container.ReplaceItemAsync(
            It.IsAny<RoomDocument>(), It.IsAny<string>(), It.IsAny<PartitionKey?>(),
            It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.That(editedDetail.Title, Is.EqualTo("New title waiting for review"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Synchronize_WhenDetailHasOlderVersion_UpdatesDetailAndPreservesDetailOnlyFields(bool isLandlordEditPending)
    {
        var listing = new RoomListingDocument
        {
            Id = "room-older",
            CampusId = "campus-ictu",
            Title = "Brand New Title",
            MonthlyRentAmount = 3_000_000m,
            AreaSquareMeters = 30.0,
            Address = "321 New Road",
            ThumbnailUrl = "https://img.test/new.jpg",
            VerificationStatus = 2,
            Status = 0,
            Latitude = 21.6,
            Longitude = 105.9,
            ProjectionVersion = 15
        };
        SetupListings(listing);

        var olderDetail = new RoomDocument
        {
            Id = "room-older",
            LandlordId = isLandlordEditPending ? Guid.NewGuid() : null,
            Title = "Old Title",
            Price = 2_000_000m,
            Area = 20.0,
            Address = "Old Road",
            ThumbnailUrl = "https://img.test/old.jpg",
            IsVerified = false,
            Status = isLandlordEditPending ? (int)DetailRoomStatus.Pending : (int)DetailRoomStatus.Available,
            ProjectionVersion = 10,
            Amenities = ["Washing machine", "Balcony"],
            HouseRules = ["No smoking"],
            LandlordPhone = "0912345678",
            ETag = "\"etag-older\""
        };
        SetupExistingDetail(olderDetail);

        RoomDocument? updatedDoc = null;
        _mockRoomDetailsContainer.Setup(c => c.ReplaceItemAsync(
                It.IsAny<RoomDocument>(),
                "room-older",
                It.IsAny<PartitionKey?>(),
                It.Is<ItemRequestOptions>(opt => opt.IfMatchEtag == "\"etag-older\""),
                It.IsAny<CancellationToken>()))
            .Callback<RoomDocument, string, PartitionKey?, ItemRequestOptions, CancellationToken>((doc, id, pk, opt, ct) => updatedDoc = doc)
            .ReturnsAsync(new Mock<ItemResponse<RoomDocument>>().Object);

        await (Task)_synchronizeMethod.Invoke(_initializer, [_mockListingsContainer.Object, _mockRoomDetailsContainer.Object, CancellationToken.None])!;

        Assert.That(updatedDoc, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(updatedDoc!.Title, Is.EqualTo("Brand New Title"));
            Assert.That(updatedDoc.Price, Is.EqualTo(3_000_000m));
            Assert.That(updatedDoc.ProjectionVersion, Is.EqualTo(15));
            Assert.That(updatedDoc.IsVerified, Is.True);
            Assert.That(updatedDoc.Status, Is.EqualTo((int)DetailRoomStatus.Available));
            Assert.That(updatedDoc.Amenities, Is.EqualTo(new[] { "Washing machine", "Balcony" }));
            Assert.That(updatedDoc.HouseRules, Is.EqualTo(new[] { "No smoking" }));
            Assert.That(updatedDoc.LandlordPhone, Is.EqualTo("0912345678"));
        });
    }

    [Test]
    public async Task Synchronize_WhenDetailIsRemoved_DoesNotOverwriteOrReviveFromStaleListing()
    {
        var listing = new RoomListingDocument
        {
            Id = "room-removed-sync",
            CampusId = "campus-ictu",
            Title = "Stale Active Listing",
            ProjectionVersion = 15,
            Status = 0,
            VerificationStatus = 2
        };
        SetupListings(listing);

        var removedDetail = new RoomDocument
        {
            Id = "room-removed-sync",
            Title = "Removed Room",
            ModerationStatus = (int)ModerationStatus.Removed,
            RemovalReason = "Vi phạm quy định",
            ProjectionVersion = 10,
            IsDeleted = false
        };
        SetupExistingDetail(removedDetail);

        await (Task)_synchronizeMethod.Invoke(_initializer, [_mockListingsContainer.Object, _mockRoomDetailsContainer.Object, CancellationToken.None])!;

        _mockRoomDetailsContainer.Verify(c => c.ReplaceItemAsync(
            It.IsAny<RoomDocument>(), It.IsAny<string>(), It.IsAny<PartitionKey?>(),
            It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task SeedDefaultAdminAccount_InDevelopment_SeedsUsersEmailIndexAndUserProfilesIdempotently()
    {
        const string configuredEmail = "dev-admin@local.test";
        const string configuredPassword = "DevAdminPassword123!";
        var passwordHasher = new BcryptPasswordHasher();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DevSeed:Enabled"] = "true",
                ["DevSeed:AdminEmail"] = configuredEmail,
                ["DevSeed:AdminPassword"] = configuredPassword
            })
            .Build();

        var envMock = new Mock<IHostEnvironment>();
        envMock.SetupGet(e => e.EnvironmentName).Returns(Environments.Development);

        var usersStore = new Dictionary<string, UserDocument>(StringComparer.Ordinal);
        var emailIndexStore = new Dictionary<string, EmailIndexDocument>(StringComparer.Ordinal);
        var profileStore = new Dictionary<string, UserProfileDocument>(StringComparer.Ordinal);

        var usersContainer = new Mock<Container>();
        usersContainer.Setup(c => c.GetItemQueryIterator<Newtonsoft.Json.Linq.JObject>(It.IsAny<QueryDefinition>(), null, It.IsAny<QueryRequestOptions>()))
            .Returns(() =>
            {
                var page = new Mock<FeedResponse<Newtonsoft.Json.Linq.JObject>>();
                var items = usersStore.Values
                    .Where(u => u.NormalizedEmail == configuredEmail)
                    .Select(u => new Newtonsoft.Json.Linq.JObject { ["id"] = u.Id })
                    .ToList();
                page.Setup(p => p.GetEnumerator()).Returns(() => items.GetEnumerator());
                var iter = new Mock<FeedIterator<Newtonsoft.Json.Linq.JObject>>();
                iter.SetupSequence(i => i.HasMoreResults).Returns(true).Returns(false);
                iter.Setup(i => i.ReadNextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(page.Object);
                return iter.Object;
            });
        usersContainer.Setup(c => c.CreateItemAsync(It.IsAny<UserDocument>(), It.IsAny<PartitionKey?>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Callback<UserDocument, PartitionKey?, ItemRequestOptions, CancellationToken>((doc, _, _, _) => usersStore[doc.Id] = doc)
            .ReturnsAsync(new Mock<ItemResponse<UserDocument>>().Object);

        var emailIndexContainer = new Mock<Container>();
        emailIndexContainer.Setup(c => c.ReadItemAsync<EmailIndexDocument>(It.IsAny<string>(), It.IsAny<PartitionKey>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Returns((string id, PartitionKey _, ItemRequestOptions _, CancellationToken _) =>
            {
                if (!emailIndexStore.TryGetValue(id, out var existing))
                {
                    return Task.FromException<ItemResponse<EmailIndexDocument>>(
                        new CosmosException("Not found", System.Net.HttpStatusCode.NotFound, 0, "1", 0));
                }

                var resp = new Mock<ItemResponse<EmailIndexDocument>>();
                resp.SetupGet(r => r.Resource).Returns(existing);
                return Task.FromResult(resp.Object);
            });
        emailIndexContainer.Setup(c => c.CreateItemAsync(It.IsAny<EmailIndexDocument>(), It.IsAny<PartitionKey?>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Callback<EmailIndexDocument, PartitionKey?, ItemRequestOptions, CancellationToken>((doc, _, _, _) => emailIndexStore[doc.Id] = doc)
            .ReturnsAsync(new Mock<ItemResponse<EmailIndexDocument>>().Object);

        var profilesContainer = new Mock<Container>();
        profilesContainer.Setup(c => c.CreateItemAsync(It.IsAny<UserProfileDocument>(), It.IsAny<PartitionKey?>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Callback<UserProfileDocument, PartitionKey?, ItemRequestOptions, CancellationToken>((doc, _, _, _) => profileStore[doc.Id] = doc)
            .ReturnsAsync(new Mock<ItemResponse<UserProfileDocument>>().Object);

        var databaseMock = new Mock<Database>();
        SetupCreateContainer(databaseMock, "Users", usersContainer.Object);
        SetupCreateContainer(databaseMock, "EmailIndex", emailIndexContainer.Object);
        SetupCreateContainer(databaseMock, "UserProfiles", profilesContainer.Object);

        var initializer = new CosmosDbInitializer(
            _mockClient.Object,
            Options.Create(new CosmosDbOptions
            {
                DatabaseName = "TestDb",
                AccountEndpoint = "https://localhost:8081"
            }),
            NullLogger<CosmosDbInitializer>.Instance,
            envMock.Object,
            config,
            passwordHasher);

        var seedMethod = typeof(CosmosDbInitializer).GetMethod("SeedDefaultAdminAccountAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;

        // First run seeds all 3 containers
        await (Task)seedMethod.Invoke(initializer, [databaseMock.Object, CancellationToken.None])!;
        // Second run is idempotent and skips creation
        await (Task)seedMethod.Invoke(initializer, [databaseMock.Object, CancellationToken.None])!;

        Assert.Multiple(() =>
        {
            Assert.That(CosmosDbInitializer.IsLocalDevelopmentCosmosEndpoint("http://127.0.0.1:8081"), Is.True);
            Assert.That(emailIndexStore.ContainsKey(configuredEmail), Is.True);
            Assert.That(usersStore, Has.Count.EqualTo(1));
            Assert.That(profileStore, Has.Count.EqualTo(1));

            var seededUser = usersStore.Values.Single();
            Assert.That(seededUser.Role, Is.EqualTo("ADMIN"));
            Assert.That(seededUser.IsActive, Is.True);
            Assert.That(passwordHasher.VerifyPassword(configuredPassword, seededUser.PasswordHash!), Is.True);
            Assert.That(emailIndexStore[configuredEmail].UserId, Is.EqualTo(seededUser.Id));
            Assert.That(profileStore[seededUser.Id].Role, Is.EqualTo("ADMIN"));
        });

        usersContainer.Verify(c => c.CreateItemAsync(
            It.IsAny<UserDocument>(), It.IsAny<PartitionKey?>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestCase(null)]
    [TestCase("false")]
    public async Task SeedDefaultAdminAccount_WhenDevSeedDisabledByDefault_DoesNotSeed(string? enabledValue)
    {
        var passwordHasher = new Mock<RoomToRentRadar.Application.Ports.Outbound.IPasswordHasher>(MockBehavior.Strict);
        var databaseMock = new Mock<Database>(MockBehavior.Strict);
        var envMock = new Mock<IHostEnvironment>();
        envMock.SetupGet(e => e.EnvironmentName).Returns(Environments.Development);

        var configValues = new Dictionary<string, string?>
        {
            ["DevSeed:AdminEmail"] = "dev-admin@local.test",
            ["DevSeed:AdminPassword"] = "DevAdminPassword123!"
        };
        if (enabledValue is not null)
        {
            configValues["DevSeed:Enabled"] = enabledValue;
        }

        var initializer = new CosmosDbInitializer(
            _mockClient.Object,
            Options.Create(new CosmosDbOptions { DatabaseName = "TestDb", AccountEndpoint = "https://localhost:8081" }),
            NullLogger<CosmosDbInitializer>.Instance,
            envMock.Object,
            new ConfigurationBuilder().AddInMemoryCollection(configValues).Build(),
            passwordHasher.Object);

        var seedMethod = typeof(CosmosDbInitializer).GetMethod("SeedDefaultAdminAccountAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)seedMethod.Invoke(initializer, [databaseMock.Object, CancellationToken.None])!;

        passwordHasher.VerifyNoOtherCalls();
        databaseMock.VerifyNoOtherCalls();
    }

    [TestCase(null, "DevAdminPassword123!")]
    [TestCase("dev-admin@local.test", null)]
    [TestCase("", "")]
    public async Task SeedDefaultAdminAccount_WhenUserSecretsMissing_SkipsSafelyWithoutThrowing(string? email, string? password)
    {
        var passwordHasher = new Mock<RoomToRentRadar.Application.Ports.Outbound.IPasswordHasher>(MockBehavior.Strict);
        var databaseMock = new Mock<Database>(MockBehavior.Strict);
        var envMock = new Mock<IHostEnvironment>();
        envMock.SetupGet(e => e.EnvironmentName).Returns(Environments.Development);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DevSeed:Enabled"] = "true",
                ["DevSeed:AdminEmail"] = email,
                ["DevSeed:AdminPassword"] = password
            })
            .Build();

        var initializer = new CosmosDbInitializer(
            _mockClient.Object,
            Options.Create(new CosmosDbOptions { DatabaseName = "TestDb", AccountEndpoint = "https://localhost:8081" }),
            NullLogger<CosmosDbInitializer>.Instance,
            envMock.Object,
            config,
            passwordHasher.Object);

        var seedMethod = typeof(CosmosDbInitializer).GetMethod("SeedDefaultAdminAccountAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.DoesNotThrowAsync(async () => await (Task)seedMethod.Invoke(initializer, [databaseMock.Object, CancellationToken.None])!);

        passwordHasher.VerifyNoOtherCalls();
        databaseMock.VerifyNoOtherCalls();
    }

    [TestCase("not-an-email", "DevAdminPassword123!")]
    [TestCase("dev-admin@local.test", "short1")]
    [TestCase("dev-admin@local.test", "onlyletterspassword")]
    public async Task SeedDefaultAdminAccount_WhenCredentialsInvalid_SkipsSafelyWithoutThrowing(string email, string password)
    {
        var passwordHasher = new Mock<RoomToRentRadar.Application.Ports.Outbound.IPasswordHasher>(MockBehavior.Strict);
        var databaseMock = new Mock<Database>(MockBehavior.Strict);
        var envMock = new Mock<IHostEnvironment>();
        envMock.SetupGet(e => e.EnvironmentName).Returns(Environments.Development);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DevSeed:Enabled"] = "true",
                ["DevSeed:AdminEmail"] = email,
                ["DevSeed:AdminPassword"] = password
            })
            .Build();

        var initializer = new CosmosDbInitializer(
            _mockClient.Object,
            Options.Create(new CosmosDbOptions { DatabaseName = "TestDb", AccountEndpoint = "https://localhost:8081" }),
            NullLogger<CosmosDbInitializer>.Instance,
            envMock.Object,
            config,
            passwordHasher.Object);

        var seedMethod = typeof(CosmosDbInitializer).GetMethod("SeedDefaultAdminAccountAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.DoesNotThrowAsync(async () => await (Task)seedMethod.Invoke(initializer, [databaseMock.Object, CancellationToken.None])!);

        passwordHasher.VerifyNoOtherCalls();
        databaseMock.VerifyNoOtherCalls();
    }

    [TestCase("https://prod-account.documents.azure.com:443/")]
    [TestCase("https://localhost.documents.azure.com:443/")]
    [TestCase("https://127.0.0.1.evil.example:8081/")]
    [TestCase("https://10.0.0.10:8081/")]
    [TestCase("")]
    public async Task SeedDefaultAdminAccount_WhenEndpointIsNonLocalCloudHost_BlocksSeeding(string endpoint)
    {
        var passwordHasher = new Mock<RoomToRentRadar.Application.Ports.Outbound.IPasswordHasher>(MockBehavior.Strict);
        var databaseMock = new Mock<Database>(MockBehavior.Strict);
        var envMock = new Mock<IHostEnvironment>();
        envMock.SetupGet(e => e.EnvironmentName).Returns(Environments.Development);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DevSeed:Enabled"] = "true",
                ["DevSeed:AdminEmail"] = "dev-admin@local.test",
                ["DevSeed:AdminPassword"] = "DevAdminPassword123!"
            })
            .Build();

        var initializer = new CosmosDbInitializer(
            _mockClient.Object,
            Options.Create(new CosmosDbOptions { DatabaseName = "TestDb", AccountEndpoint = endpoint }),
            NullLogger<CosmosDbInitializer>.Instance,
            envMock.Object,
            config,
            passwordHasher.Object);

        var seedMethod = typeof(CosmosDbInitializer).GetMethod("SeedDefaultAdminAccountAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)seedMethod.Invoke(initializer, [databaseMock.Object, CancellationToken.None])!;

        passwordHasher.VerifyNoOtherCalls();
        databaseMock.VerifyNoOtherCalls();
    }

    [Test]
    public async Task InitializeAsync_WhenNotDevelopment_NeverSeedsDefaultAdminAccount()
    {
        var passwordHasher = new Mock<RoomToRentRadar.Application.Ports.Outbound.IPasswordHasher>(MockBehavior.Strict);
        var envMock = new Mock<IHostEnvironment>();
        envMock.SetupGet(e => e.EnvironmentName).Returns("Testing");

        var databaseMock = new Mock<Database>();
        var dbResp = new Mock<DatabaseResponse>();
        dbResp.SetupGet(r => r.Database).Returns(databaseMock.Object);
        _mockClient.Setup(c => c.CreateDatabaseIfNotExistsAsync("TestDb", It.IsAny<int?>(), It.IsAny<RequestOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(dbResp.Object);

        var genericContainer = new Mock<Container>();
        var campusResp = new Mock<ItemResponse<CampusDocument>>();
        genericContainer.Setup(c => c.ReadItemAsync<CampusDocument>(It.IsAny<string>(), It.IsAny<PartitionKey>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(campusResp.Object);
        genericContainer.Setup(c => c.GetItemQueryIterator<RoomListingDocument>(It.IsAny<QueryDefinition>(), null, null))
            .Returns(() =>
            {
                var p = new Mock<FeedResponse<RoomListingDocument>>();
                p.Setup(r => r.GetEnumerator()).Returns(() => Enumerable.Empty<RoomListingDocument>().GetEnumerator());
                var it = new Mock<FeedIterator<RoomListingDocument>>();
                it.SetupSequence(i => i.HasMoreResults).Returns(true).Returns(false);
                it.Setup(i => i.ReadNextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(p.Object);
                return it.Object;
            });

        var legacyMissing = new Mock<Container>();
        legacyMissing.Setup(c => c.ReadContainerAsync(It.IsAny<ContainerRequestOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CosmosException("Not found", System.Net.HttpStatusCode.NotFound, 0, "1", 0));
        databaseMock.Setup(d => d.GetContainer("Rooms")).Returns(legacyMissing.Object);

        databaseMock.Setup(d => d.CreateContainerIfNotExistsAsync(It.IsAny<ContainerProperties>(), It.IsAny<int?>(), It.IsAny<RequestOptions>(), It.IsAny<CancellationToken>()))
            .Returns((ContainerProperties props, int? _, RequestOptions? _, CancellationToken _) =>
            {
                var resp = new Mock<ContainerResponse>();
                resp.SetupGet(r => r.Container).Returns(genericContainer.Object);
                resp.SetupGet(r => r.Resource).Returns(props);
                return Task.FromResult(resp.Object);
            });

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DevSeed:Enabled"] = "true",
                ["DevSeed:AdminEmail"] = "dev-admin@local.test",
                ["DevSeed:AdminPassword"] = "DevAdminPassword123!"
            })
            .Build();

        var initializer = new CosmosDbInitializer(
            _mockClient.Object,
            Options.Create(new CosmosDbOptions
            {
                DatabaseName = "TestDb",
                AccountEndpoint = "https://localhost:8081",
                SeedSampleData = false
            }),
            NullLogger<CosmosDbInitializer>.Instance,
            envMock.Object,
            config,
            passwordHasher.Object);

        await initializer.InitializeAsync(isDevelopment: false);

        passwordHasher.VerifyNoOtherCalls();
    }

    private static void SetupCreateContainer(Mock<Database> databaseMock, string containerName, Container container)
    {
        var resp = new Mock<ContainerResponse>();
        resp.SetupGet(r => r.Container).Returns(container);
        resp.SetupGet(r => r.Resource).Returns(new ContainerProperties(containerName, "/id"));
        databaseMock.Setup(d => d.CreateContainerIfNotExistsAsync(
                It.Is<ContainerProperties>(p => p.Id == containerName),
                It.IsAny<int?>(),
                It.IsAny<RequestOptions>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(resp.Object);
    }
}
