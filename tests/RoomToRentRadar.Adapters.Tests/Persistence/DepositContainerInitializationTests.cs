using System.Net;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;
using Moq;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Configurations;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;

namespace RoomToRentRadar.Adapters.Tests.Persistence;

[TestFixture]
public sealed class DepositContainerInitializationTests
{
    private readonly Mock<CosmosClient> _client = new();
    private readonly Mock<Container> _container = new();

    private CosmosDepositTransactionsContainerProvider CreateProvider()
    {
        _client.Reset();
        _container.Reset();
        _client.Setup(c => c.GetContainer("test-db", "deposits")).Returns(_container.Object);
        var services = Mock.Of<IServiceProvider>(s => s.GetService(typeof(CosmosClient)) == _client.Object);
        return new CosmosDepositTransactionsContainerProvider(
            Options.Create(new CosmosDbOptions { DatabaseName = "test-db" }), services, "deposits");
    }

    [Test]
    public async Task ExistingContainer_IsOpenedOnceWithoutProvisioning()
    {
        using var provider = CreateProvider();
        _container.Setup(c => c.ReadContainerAsync(null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<ContainerResponse>());

        await Task.WhenAll(provider.EnsureContainerAsync(), provider.EnsureContainerAsync());

        _container.Verify(c => c.ReadContainerAsync(null, It.IsAny<CancellationToken>()), Times.Once);
        _client.Verify(c => c.CreateDatabaseIfNotExistsAsync("test-db", (int?)null, null, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task MissingContainer_CreateUnavailable_RechecksBeforeRetryingProvisioning()
    {
        using var provider = CreateProvider();
        _container.SetupSequence(c => c.ReadContainerAsync(null, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CosmosException("Missing", HttpStatusCode.NotFound, 0, "test", 0))
            .ReturnsAsync(Mock.Of<ContainerResponse>());
        var database = new Mock<Database>();
        _client.Setup(c => c.CreateDatabaseIfNotExistsAsync("test-db", (int?)null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<DatabaseResponse>(r => r.Database == database.Object));
        database.Setup(d => d.CreateContainerIfNotExistsAsync(
                It.Is<ContainerProperties>(p => p.Id == "deposits" && p.PartitionKeyPath == "/partitionKey"),
                (int?)null, null, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CosmosException("High demand", HttpStatusCode.ServiceUnavailable, 1007, "test", 0));

        await provider.EnsureContainerAsync();
        await provider.EnsureContainerAsync();

        _container.Verify(c => c.ReadContainerAsync(null, It.IsAny<CancellationToken>()), Times.Exactly(2));
        database.VerifyAll();
    }

    [Test]
    public async Task UnavailableContainer_StopsAfterOneRetryAndAllowsLaterRecovery()
    {
        using var provider = CreateProvider();
        var error = new CosmosException("High demand", HttpStatusCode.ServiceUnavailable, 1007, "test", 0);
        _container.SetupSequence(c => c.ReadContainerAsync(null, It.IsAny<CancellationToken>()))
            .ThrowsAsync(error).ThrowsAsync(error).ReturnsAsync(Mock.Of<ContainerResponse>());

        Assert.That(Assert.ThrowsAsync<CosmosException>(() => provider.EnsureContainerAsync()), Is.SameAs(error));
        await provider.EnsureContainerAsync();

        _container.Verify(c => c.ReadContainerAsync(null, It.IsAny<CancellationToken>()), Times.Exactly(3));
        _client.Verify(c => c.CreateDatabaseIfNotExistsAsync("test-db", (int?)null, null, It.IsAny<CancellationToken>()), Times.Never);
    }
}
