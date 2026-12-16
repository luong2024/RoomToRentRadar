using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;
using Moq;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Configurations;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Adapters.Outbound.Routing;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.RentalConfirmations;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Tests.Persistence;

[TestFixture]
public sealed class CosmosRentalConfirmationRepositoryTests
{
    [Test]
    public async Task CosmosEmulator_IndependentClientsCommitOnlyOneResubmissionForTheSameVersion()
    {
        if (Environment.GetEnvironmentVariable("RTR_TEST_RENTAL_COSMOS") != "1")
            Assert.Ignore("Requires the Cosmos DB Emulator on the default local loopback port.");

        const string endpoint = "https://localhost:8081";
        const string key = "C2y6yDjf5/R+ob0N8A7Cgv30VRDJIWEHLM+4QDU5DE2nQ9nDuVTqobD4b8mGGyPMbIZnqyMsEcaGQy67XIw/Jw==";
        var options = new CosmosDbOptions { AccountEndpoint = endpoint, AuthKey = key, DatabaseName = $"rtr-t41-{Guid.NewGuid():N}" };
        using var firstClient = CreateClient();
        using var secondClient = CreateClient();
        using var firstContext = new CosmosDbContext(options, firstClient);
        using var secondContext = new CosmosDbContext(options, secondClient);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var cancellation = timeout.Token;
        var database = (await firstClient.CreateDatabaseAsync(options.DatabaseName, cancellationToken: cancellation)).Database;
        try
        {
            await database.CreateContainerAsync(options.RentalConfirmationsContainerName, "/userId", cancellationToken: cancellation);
            var first = new CosmosRentalConfirmationRepository(firstContext, TimeProvider.System);
            var second = new CosmosRentalConfirmationRepository(secondContext, TimeProvider.System);
            var userId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            var pending = new RentalConfirmationRequest(Guid.NewGuid(), userId, new("room-a", "Room A", null),
                new DateOnly(2025, 12, 30), now, now, RentalConfirmationRequest.NeedsMoreInformation, 1,
                new("original", "image/png", 64));
            var created = await first.ReserveAsync(userId, "submit:original", "original", null, now.AddMinutes(10), cancellation);
            Assert.That(await first.CommitAsync(created, pending, null, cancellation), Is.True);
            var previous = await first.FindAsync(userId, pending.RequestId, cancellation);
            var left = await first.ReserveAsync(userId, "resubmit:left", "left", null, now.AddMinutes(10), cancellation);
            var duplicate = Assert.ThrowsAsync<RentalConfirmationException>(() =>
                second.ReserveAsync(userId, "resubmit:left", "left", null, now.AddMinutes(10), cancellation));
            Assert.That(duplicate!.Code, Is.EqualTo("submission_in_progress"));
            var right = await second.ReserveAsync(userId, "resubmit:right", "right", null, now.AddMinutes(10), cancellation);
            var resubmitted = pending.Resubmit(pending.Room, pending.MoveInDate, pending.Contract, now);
            var commits = await Task.WhenAll(
                first.CommitAsync(left, resubmitted, previous, cancellation),
                second.CommitAsync(right, resubmitted, previous, cancellation));
            Assert.That(commits, Is.EquivalentTo(new[] { true, false }));
            var history = await first.ListAsync(userId, null, null, 1, cancellation);
            Assert.That(history.Single().SubmissionVersion, Is.EqualTo(2));
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await database.DeleteAsync(cancellationToken: cleanup.Token);
        }

        static CosmosClient CreateClient() => new(endpoint, key, new CosmosClientOptions
        {
            ConnectionMode = ConnectionMode.Gateway,
            HttpClientFactory = () => new HttpClient(new HttpClientHandler
            {
                UseProxy = false,
                ServerCertificateCustomValidationCallback = (_, _, _, _) => true
            })
        });
    }

    [Test]
    public async Task CloseSubmission_FencesLateUploadsAndPreservesCommittedReceipt()
    {
        using var cosmos = CosmosDbContext.CreateInMemory();
        var now = DateTimeOffset.UtcNow;
        var repository = new CosmosRentalConfirmationRepository(cosmos, TimeProvider.System);
        var owner = Guid.NewGuid();
        var other = Guid.NewGuid();
        var submissionKey = Guid.NewGuid();
        var key = $"submit:{owner:N}:{submissionKey:N}";
        var otherKey = $"submit:{other:N}:{submissionKey:N}";
        Assert.That(await repository.CloseSubmissionAsync(owner, key, CancellationToken.None), Is.Null);
        var delayed = Assert.ThrowsAsync<RentalConfirmationException>(() => repository.ReserveAsync(
            owner, key, "fingerprint", null, now.AddMinutes(10), CancellationToken.None));
        Assert.That(delayed!.Code, Is.EqualTo("submission_closed"));

        var active = await repository.ReserveAsync(other, otherKey, "fingerprint", null, now.AddMinutes(10), CancellationToken.None);
        var busy = Assert.ThrowsAsync<RentalConfirmationException>(() => repository.CloseSubmissionAsync(other, otherKey, CancellationToken.None));
        Assert.That(busy!.Code, Is.EqualTo("submission_in_progress"));
        var request = new RentalConfirmationRequest(Guid.NewGuid(), other, new("room-a", "Room A", null),
            new DateOnly(2025, 12, 30), now, now, RentalConfirmationRequest.PendingConfirmation, 1,
            new("blob", "image/png", 64));
        Assert.That(await repository.CommitAsync(active, request, null, CancellationToken.None), Is.True);
        Assert.That((await repository.CloseSubmissionAsync(other, otherKey, CancellationToken.None))?.RequestId, Is.EqualTo(request.RequestId));
        Assert.That(await repository.CloseSubmissionAsync(owner, key, CancellationToken.None), Is.Null);
        Assert.That(await repository.ClaimNextAsync(CancellationToken.None), Is.Null);
    }

    [Test]
    public async Task CallWork_ExpiredLeaseCanBeReclaimedWithANewEtag()
    {
        using var cosmos = CosmosDbContext.CreateInMemory();
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var options = new Mock<IOptionsMonitor<RentalConfirmationRoutingOptions>>();
        options.SetupGet(source => source.CurrentValue).Returns(new RentalConfirmationRoutingOptions { QueueNewSubmissions = true });
        var first = new CosmosRentalConfirmationRepository(cosmos, clock, options.Object);
        var second = new CosmosRentalConfirmationRepository(cosmos, clock, options.Object);
        var userId = Guid.NewGuid();
        var request = new RentalConfirmationRequest(Guid.NewGuid(), userId, new("room-a", "Room A", null),
            new DateOnly(2025, 12, 30), clock.Now, clock.Now, RentalConfirmationRequest.PendingConfirmation,
            1, new("blob", "image/png", 64));
        var submission = await first.ReserveAsync(userId, "submit:request", "fingerprint", null,
            clock.Now.AddMinutes(10), CancellationToken.None);

        Assert.That(await first.ClaimNextAsync(CancellationToken.None), Is.Null);
        Assert.That(await first.CommitAsync(submission with { ETag = "stale" }, request, null, CancellationToken.None), Is.False);
        Assert.That(await first.FindAsync(userId, request.RequestId, CancellationToken.None), Is.Null);
        Assert.That(await first.ClaimNextAsync(CancellationToken.None), Is.Null);
        Assert.That(await first.CommitAsync(submission, request, null, CancellationToken.None), Is.True);
        var claims = await Task.WhenAll(
            Task.Run(() => first.ClaimNextAsync(CancellationToken.None)),
            Task.Run(() => second.ClaimNextAsync(CancellationToken.None)));
        var original = claims.OfType<RentalConfirmationCallLease>().Single();
        Assert.That(original.Work, Is.EqualTo(new RentalConfirmationCallWork(request.RequestId, 1)));
        clock.Now = original.ExpiresAt.AddTicks(-1);
        Assert.That(await second.ClaimNextAsync(CancellationToken.None), Is.Null);

        clock.Now = original.ExpiresAt;
        var renewed = await second.ClaimNextAsync(CancellationToken.None);
        Assert.That(renewed, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(renewed!.Id, Is.EqualTo(original.Id));
            Assert.That(renewed.UserId, Is.EqualTo(userId));
            Assert.That(renewed.Work, Is.EqualTo(original.Work));
            Assert.That(renewed.ExpiresAt, Is.GreaterThan(original.ExpiresAt));
            Assert.That(renewed.ETag, Is.Not.Empty.And.Not.EqualTo(original.ETag));
        });
    }

    [Test]
    public async Task Reserve_UsesEtagFromCreatedResource()
    {
        var container = new Mock<ICosmosContainer<RentalConfirmationDocument>>(MockBehavior.Strict);
        container.Setup(c => c.CreateItemAsync(It.IsAny<RentalConfirmationDocument>(), It.IsAny<string>(),
                CancellationToken.None))
            .ReturnsAsync((RentalConfirmationDocument document, string _, CancellationToken _) =>
                document with { ETag = "cosmos-etag" });
        var context = new Mock<ICosmosDbContext>();
        context.SetupGet(c => c.RentalConfirmations).Returns(container.Object);
        var repository = new CosmosRentalConfirmationRepository(context.Object, TimeProvider.System);

        var submission = await repository.ReserveAsync(Guid.NewGuid(), "submit:request", "fingerprint", "blob",
            DateTimeOffset.UtcNow.AddMinutes(10), CancellationToken.None);

        Assert.That(submission.ETag, Is.EqualTo("cosmos-etag"));
    }

    [Test]
    public async Task ExpiredReservation_FencesLateCommitAndCleansOnlyAbandonedBlobAfterRetry()
    {
        using var cosmos = CosmosDbContext.CreateInMemory();
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var repository = new CosmosRentalConfirmationRepository(cosmos, clock);
        var storage = new Mock<IRentalContractStorage>(MockBehavior.Strict);
        storage.Setup(s => s.DeleteAsync("abandoned-blob", CancellationToken.None)).Returns(Task.CompletedTask);
        var userId = Guid.NewGuid();
        const string operation = "submit:repeatable";
        const string fingerprint = "original";
        var abandoned = await repository.ReserveAsync(userId, operation, fingerprint, "abandoned-blob",
            clock.Now.AddMinutes(10), CancellationToken.None);
        var request = new RentalConfirmationRequest(Guid.NewGuid(), userId, new("room-a", "Room A", null),
            new DateOnly(2025, 12, 30), clock.Now, clock.Now, RentalConfirmationRequest.PendingConfirmation,
            1, new("abandoned-blob", "image/png", 64));

        clock.Now = clock.Now.AddMinutes(11);
        var expired = await repository.FindSubmissionAsync(userId, operation, CancellationToken.None);
        Assert.That(expired?.CanRetry, Is.True);
        Assert.That(expired!.Fingerprint, Is.EqualTo(fingerprint));
        var mismatch = Assert.ThrowsAsync<RentalConfirmationException>(() =>
            repository.ReserveAsync(userId, operation, "different", "different-blob",
                clock.Now.AddMinutes(10), CancellationToken.None));
        Assert.That(mismatch!.Code, Is.EqualTo("idempotency_key_reused"));
        var winner = await repository.ReserveAsync(userId, operation, fingerprint, "committed-blob",
            clock.Now.AddMinutes(10), CancellationToken.None);
        var committed = request with { Contract = request.Contract with { BlobKey = "committed-blob" } };
        Assert.That(await repository.CommitAsync(winner, committed, null, CancellationToken.None), Is.True);
        Assert.That(await repository.CommitAsync(abandoned, request, null, CancellationToken.None), Is.False);

        clock.Now = clock.Now.AddHours(2);
        await repository.ReconcileAsync(storage.Object, CancellationToken.None);
        storage.Verify(s => s.DeleteAsync("abandoned-blob", CancellationToken.None), Times.Once);
        storage.VerifyNoOtherCalls();
        var stored = await repository.FindAsync(userId, request.RequestId, CancellationToken.None);
        Assert.That(stored!.Request.Contract.BlobKey, Is.EqualTo("committed-blob"));
        var receipt = await repository.FindSubmissionAsync(userId, operation, CancellationToken.None);
        Assert.That(receipt!.Result!.RequestId, Is.EqualTo(request.RequestId));
    }

    [Test]
    public async Task Cleanup_DefersFailedBlobWithoutBlockingLaterBlob()
    {
        using var cosmos = CosmosDbContext.CreateInMemory();
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var repository = new CosmosRentalConfirmationRepository(cosmos, clock);
        var firstUser = Guid.NewGuid();
        var secondUser = Guid.NewGuid();
        var first = await repository.ReserveAsync(firstUser, "submit:first", "first", "first-blob",
            clock.Now.AddMinutes(10), CancellationToken.None);
        var second = await repository.ReserveAsync(secondUser, "submit:second", "second", "second-blob",
            clock.Now.AddMinutes(11), CancellationToken.None);
        await repository.AbandonAsync(firstUser, first, CancellationToken.None);
        await repository.AbandonAsync(secondUser, second, CancellationToken.None);

        var storage = new Mock<IRentalContractStorage>(MockBehavior.Strict);
        storage.SetupSequence(s => s.DeleteAsync("first-blob", CancellationToken.None))
            .ThrowsAsync(new RentalConfirmationException(503, "storage_unavailable"))
            .Returns(Task.CompletedTask);
        storage.Setup(s => s.DeleteAsync("second-blob", CancellationToken.None)).Returns(Task.CompletedTask);
        clock.Now = clock.Now.AddHours(2);

        Assert.That(await repository.ReconcileAsync(storage.Object, CancellationToken.None), Is.EqualTo(1));
        storage.Verify(s => s.DeleteAsync("second-blob", CancellationToken.None), Times.Once);
        Assert.That(await repository.ReconcileAsync(storage.Object, CancellationToken.None), Is.Zero);
        storage.Verify(s => s.DeleteAsync("first-blob", CancellationToken.None), Times.Once);

        clock.Now = clock.Now.AddMinutes(15);
        Assert.That(await repository.ReconcileAsync(storage.Object, CancellationToken.None), Is.Zero);
        storage.Verify(s => s.DeleteAsync("first-blob", CancellationToken.None), Times.Exactly(2));
        Assert.That(await cosmos.RentalConfirmations.ReadItemAsync("cleanup:first-blob", firstUser.ToString("N")), Is.Null);
    }

    private sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
