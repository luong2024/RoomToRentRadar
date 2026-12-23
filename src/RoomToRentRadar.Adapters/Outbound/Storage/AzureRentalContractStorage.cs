using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.RentalConfirmations;

namespace RoomToRentRadar.Adapters.Outbound.Storage;

public sealed class AzureRentalContractStorage(IConfiguration configuration, IHostEnvironment environment) : IRentalContractStorage
{
    public async Task StoreAsync(string blobKey, string mediaType, byte[] content, CancellationToken cancellationToken)
    {
        try
        {
            var container = GetContainer();
            await container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: cancellationToken);
            await RequirePrivateAsync(container, cancellationToken);
            await using var stream = new MemoryStream(content, writable: false);
            await container.GetBlobClient(blobKey).UploadAsync(stream, new BlobUploadOptions
            {
                Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
                HttpHeaders = new BlobHttpHeaders { ContentType = mediaType, CacheControl = "no-store" }
            }, cancellationToken);
        }
        catch (Exception exception) when (exception is RequestFailedException or IOException or HttpRequestException)
        {
            throw StorageUnavailable();
        }
    }

    public async Task<Stream> OpenAsync(string blobKey, CancellationToken cancellationToken)
    {
        try
        {
            var container = GetContainer();
            await RequirePrivateAsync(container, cancellationToken);
            var result = await container.GetBlobClient(blobKey).DownloadStreamingAsync(cancellationToken: cancellationToken);
            await using var source = result.Value.Content;
            var expectedLength = result.Value.Details.ContentLength;
            if (expectedLength is <= 0 or > RentalConfirmationService.MaxContractBytes)
                throw StorageUnavailable();
            var bytes = new byte[(int)expectedLength];
            await source.ReadExactlyAsync(bytes, cancellationToken);
            return new MemoryStream(bytes, writable: false);
        }
        catch (Exception exception) when (exception is RequestFailedException or IOException or HttpRequestException)
        {
            throw StorageUnavailable();
        }
    }

    public async Task DeleteAsync(string blobKey, CancellationToken cancellationToken)
    {
        try
        {
            await GetContainer().GetBlobClient(blobKey).DeleteIfExistsAsync(
                DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (exception is RequestFailedException or IOException or HttpRequestException)
        {
            throw StorageUnavailable();
        }
    }

    internal BlobContainerClient GetContainer()
    {
        var connectionString = configuration["RentalContractStorage:ConnectionString"] ??
            configuration["AzureStorage:ConnectionString"];
        var name = configuration["RentalContractStorage:ContainerName"] ?? "rental-contracts";
        if (string.IsNullOrWhiteSpace(connectionString))
            throw StorageUnavailable();
        try
        {
            var options = new BlobClientOptions();
            options.Diagnostics.IsLoggingEnabled = false;
            options.Diagnostics.IsDistributedTracingEnabled = false;
            var container = new BlobContainerClient(connectionString, name, options);
            var localEmulator = container.Uri.IsLoopback &&
                (environment.IsDevelopment() || environment.IsEnvironment("Test") || environment.IsEnvironment("Testing"));
            if (container.Uri.Scheme != Uri.UriSchemeHttps &&
                !(localEmulator && container.Uri.Scheme == Uri.UriSchemeHttp))
                throw StorageUnavailable();
            return container;
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException)
        {
            throw StorageUnavailable();
        }
    }

    private static async Task RequirePrivateAsync(BlobContainerClient container, CancellationToken cancellationToken)
    {
        var access = await container.GetAccessPolicyAsync(cancellationToken: cancellationToken);
        if (access.Value.BlobPublicAccess != PublicAccessType.None)
            throw StorageUnavailable();
    }

    private static RentalConfirmationException StorageUnavailable() => new(503, "storage_unavailable");
}
