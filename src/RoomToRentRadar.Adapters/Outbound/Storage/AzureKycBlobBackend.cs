using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace RoomToRentRadar.Adapters.Outbound.Storage;

internal sealed class AzureKycBlobBackend(Func<BlobContainerClient> getContainer) : IKycBlobBackend
{
    public async Task<KycBlobReadResult> ReadAsync(string name, long maximumLength, CancellationToken cancellationToken)
    {
        var client = getContainer().GetBlobClient(name);
        var properties = await client.GetPropertiesAsync(cancellationToken: cancellationToken);
        var length = properties.Value.ContentLength;
        if (length > maximumLength)
            return new KycBlobReadResult(properties.Value.ContentType, length, null);
        using var buffer = new MemoryStream((int)Math.Min(length, maximumLength));
        await client.DownloadToAsync(buffer, cancellationToken: cancellationToken);
        return new KycBlobReadResult(properties.Value.ContentType, length, buffer.ToArray());
    }

    public async Task PromoteAsync(string sourceName, string destinationName, CancellationToken cancellationToken)
    {
        var container = getContainer();
        var source = container.GetBlobClient(sourceName);
        var destination = container.GetBlobClient(destinationName);
        var copy = await destination.StartCopyFromUriAsync(source.Uri, cancellationToken: cancellationToken);
        await copy.WaitForCompletionAsync(cancellationToken);
        var properties = await destination.GetPropertiesAsync(cancellationToken: cancellationToken);
        if (!copy.HasValue || properties.Value.CopyStatus != CopyStatus.Success)
        {
            throw new RequestFailedException(
                $"Failed to promote KYC document to verified storage. Copy status: '{properties.Value.CopyStatus}'. Staging document was preserved.");
        }

        await source.DeleteIfExistsAsync(cancellationToken: cancellationToken);
    }

    public async Task DeleteAsync(string name, CancellationToken cancellationToken) =>
        await getContainer().GetBlobClient(name).DeleteIfExistsAsync(cancellationToken: cancellationToken);

    public async Task DeletePrefixAsync(string prefix, CancellationToken cancellationToken)
    {
        var container = getContainer();
        await foreach (var blob in container.GetBlobsAsync(BlobTraits.None, BlobStates.None, prefix, cancellationToken))
        {
            await container.DeleteBlobIfExistsAsync(blob.Name, cancellationToken: cancellationToken);
        }
    }
}
