using System.Collections.ObjectModel;
using System.Net;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Configurations;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;

/// <summary>
/// Manages the DepositTransactions Cosmos DB container (or an isolated InMemoryCosmosContainer
/// when CosmosDb:AccountEndpoint is "in-memory") without modifying shared ICosmosDbContext.
/// </summary>
public sealed class CosmosDepositTransactionsContainerProvider : IDepositTransactionsContainerProvider, IDisposable
{
    public const string DefaultContainerName = "DepositTransactions";
    public const string PartitionKeyPath = "/partitionKey";

    private readonly CosmosClient? _cosmosClient;
    private readonly string _databaseName;
    private readonly string _containerName;
    private readonly bool _isInMemory;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private volatile bool _containerEnsured;

    public ICosmosContainer<DepositTransactionDocument> DepositTransactions { get; }

    public CosmosDepositTransactionsContainerProvider(
        IOptions<CosmosDbOptions> cosmosOptions,
        IServiceProvider serviceProvider,
        string? containerName = null)
    {
        ArgumentNullException.ThrowIfNull(cosmosOptions);
        ArgumentNullException.ThrowIfNull(serviceProvider);

        var options = cosmosOptions.Value;
        _databaseName = string.IsNullOrWhiteSpace(options.DatabaseName) ? "RoomToRentRadarDb" : options.DatabaseName.Trim();
        _containerName = string.IsNullOrWhiteSpace(containerName) ? DefaultContainerName : containerName.Trim();
        _isInMemory = string.Equals(options.AccountEndpoint, "in-memory", StringComparison.OrdinalIgnoreCase);

        if (_isInMemory)
        {
            DepositTransactions = new InMemoryCosmosContainer<DepositTransactionDocument>();
            _containerEnsured = true;
        }
        else
        {
            _cosmosClient = serviceProvider.GetRequiredService<CosmosClient>();
            var container = _cosmosClient.GetContainer(_databaseName, _containerName);
            DepositTransactions = new CosmosContainer<DepositTransactionDocument>(container);
        }
    }

    public CosmosDepositTransactionsContainerProvider(ICosmosContainer<DepositTransactionDocument> inMemoryContainer)
    {
        DepositTransactions = inMemoryContainer ?? throw new ArgumentNullException(nameof(inMemoryContainer));
        _databaseName = "InMemory";
        _containerName = DefaultContainerName;
        _isInMemory = true;
        _containerEnsured = true;
    }

    public static CosmosDepositTransactionsContainerProvider CreateInMemory() =>
        new(new InMemoryCosmosContainer<DepositTransactionDocument>());

    public async Task EnsureContainerAsync(CancellationToken cancellationToken = default)
    {
        if (_isInMemory || _cosmosClient is null || _containerEnsured)
        {
            return;
        }

        await _initLock.WaitAsync(cancellationToken);
        try
        {
            if (_containerEnsured)
            {
                return;
            }

            try
            {
                await OpenOrCreateAsync(_cosmosClient, cancellationToken);
            }
            catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.ServiceUnavailable &&
                                             ex.RetryAfter.GetValueOrDefault() <= TimeSpan.FromSeconds(2))
            {
                // A create may have reached Cosmos even if its response failed. Recheck before provisioning.
                await Task.Delay(ex.RetryAfter ?? TimeSpan.FromSeconds(1), cancellationToken);
                await OpenOrCreateAsync(_cosmosClient, cancellationToken);
            }

            _containerEnsured = true;
        }
        finally
        {
            _initLock.Release();
        }
    }

    private async Task OpenOrCreateAsync(CosmosClient client, CancellationToken cancellationToken)
    {
        try
        {
            await client.GetContainer(_databaseName, _containerName).ReadContainerAsync(cancellationToken: cancellationToken);
            return;
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            // Only a confirmed missing resource should trigger provisioning.
            var dbResponse = await client.CreateDatabaseIfNotExistsAsync(_databaseName, cancellationToken: cancellationToken);
            var properties = new ContainerProperties(_containerName, PartitionKeyPath)
            {
                IndexingPolicy = new IndexingPolicy
                {
                    CompositeIndexes =
                    {
                        new Collection<CompositePath>
                        {
                            new() { Path = "/kind", Order = CompositePathSortOrder.Ascending },
                            new() { Path = "/status", Order = CompositePathSortOrder.Ascending },
                            new() { Path = "/updatedAtUtc", Order = CompositePathSortOrder.Ascending }
                        },
                        new Collection<CompositePath>
                        {
                            new() { Path = "/kind", Order = CompositePathSortOrder.Ascending },
                            new() { Path = "/studentId", Order = CompositePathSortOrder.Ascending },
                            new() { Path = "/createdAtUtc", Order = CompositePathSortOrder.Descending }
                        },
                        new Collection<CompositePath>
                        {
                            new() { Path = "/kind", Order = CompositePathSortOrder.Ascending },
                            new() { Path = "/roomId", Order = CompositePathSortOrder.Ascending },
                            new() { Path = "/createdAtUtc", Order = CompositePathSortOrder.Descending }
                        }
                    }
                }
            };

            await dbResponse.Database.CreateContainerIfNotExistsAsync(properties, cancellationToken: cancellationToken);
        }
    }

    public void Dispose()
    {
        _initLock.Dispose();
    }
}
