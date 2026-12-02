using Microsoft.Azure.Cosmos;
using Newtonsoft.Json.Linq;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;

/// <summary>
/// Pairs a parameterized Cosmos SQL <see cref="QueryDefinition"/> with an in-memory
/// evaluator over raw JSON documents so Cosmos and in-memory containers implement the
/// same <see cref="ICosmosContainer{T}"/> query contract without type-checking branches.
/// </summary>
public sealed class CosmosReadQuery<T> where T : class
{
    private readonly Func<IReadOnlyList<JObject>, IReadOnlyList<JObject>> _evaluateInMemory;

    public CosmosReadQuery(
        QueryDefinition definition,
        Func<IReadOnlyList<JObject>, IReadOnlyList<JObject>> evaluateInMemory,
        string? partitionKey = null)
    {
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        _evaluateInMemory = evaluateInMemory ?? throw new ArgumentNullException(nameof(evaluateInMemory));
        PartitionKey = string.IsNullOrWhiteSpace(partitionKey) ? null : partitionKey;
    }

    public QueryDefinition Definition { get; }

    public string? PartitionKey { get; }

    internal IReadOnlyList<JObject> EvaluateInMemory(IReadOnlyList<JObject> documents)
    {
        ArgumentNullException.ThrowIfNull(documents);
        return _evaluateInMemory(documents);
    }
}
