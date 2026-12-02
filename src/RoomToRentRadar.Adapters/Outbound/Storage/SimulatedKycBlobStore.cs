using System.Collections.Concurrent;
using Azure;

namespace RoomToRentRadar.Adapters.Outbound.Storage;

internal sealed class SimulatedKycBlobStore : IKycBlobBackend
{
    private readonly ConcurrentDictionary<string, SimulatedKycBlob> _blobs = new(StringComparer.OrdinalIgnoreCase);
    internal bool SimulateCopyFailure { get; set; }

    public Task<KycBlobReadResult> ReadAsync(string name, long maximumLength, CancellationToken cancellationToken)
    {
        if (!TryGet(name, out var blob) || blob is null)
            throw new InvalidOperationException("The KYC document blob does not exist in storage.");
        return Task.FromResult(new KycBlobReadResult(blob.ContentType, blob.ContentLength,
            blob.ContentLength > maximumLength ? null : blob.Content));
    }

    public Task PromoteAsync(string source, string destination, CancellationToken cancellationToken)
    {
        if (SimulateCopyFailure)
            throw new RequestFailedException("Failed to promote KYC document to verified storage. Copy status: 'Failed'. Staging document was preserved.");
        if (!TryGet(source, out var blob) || blob is null)
            throw new InvalidOperationException("The KYC document blob does not exist in storage.");
        Promote(source, destination, blob);
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string name, CancellationToken cancellationToken)
    {
        Remove(name);
        return Task.CompletedTask;
    }

    public Task DeletePrefixAsync(string prefix, CancellationToken cancellationToken)
    {
        RemovePrefix(prefix);
        return Task.CompletedTask;
    }

    internal void Register(string name, string contentType, long length, byte[] content) =>
        _blobs[name] = new SimulatedKycBlob(contentType, length, content);

    internal bool TryGet(string name, out SimulatedKycBlob? blob) => _blobs.TryGetValue(name, out blob);

    internal void Promote(string source, string destination, SimulatedKycBlob blob)
    {
        _blobs[destination] = blob;
        _blobs.TryRemove(source, out _);
    }

    internal void Remove(string name) => _blobs.TryRemove(name, out _);

    internal void RemovePrefix(string prefix)
    {
        var keys = _blobs.Keys.Where(key => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var key in keys) _blobs.TryRemove(key, out _);
    }
}

internal sealed record SimulatedKycBlob(string ContentType, long ContentLength, byte[] Content);
