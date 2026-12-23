using System.Collections.Concurrent;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Adapters.Outbound.Storage;

/// <summary>
/// In-memory listing image storage fallback for Development and Testing environments
/// when Azure Blob Storage or Azurite is not configured.
/// </summary>
public sealed class InMemoryListingImageStorageService : IListingImageStorageService
{
    private const string DefaultPublicBaseUrl = "https://in-memory.roomtorentradar.local/listing-images";

    private readonly ConcurrentDictionary<string, StoredListingImage> _images = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, StoredListingImage> Images => _images;

    public async Task<string> StoreAsync(
        Guid ownerId,
        string listingId,
        Stream content,
        string fileName,
        string contentType,
        long length,
        CancellationToken cancellationToken = default)
    {
        if (ownerId == Guid.Empty || string.IsNullOrWhiteSpace(listingId))
        {
            throw new RequestValidationException("image", "A valid owner and listing are required for image storage.");
        }

        var validated = await ListingImageValidator.ReadAndValidateAsync(content, fileName, contentType, length, cancellationToken);
        var blobName = ListingImageStorageService.BuildBlobName(ownerId, listingId.Trim(), validated.Extension);
        _images[blobName] = new StoredListingImage(validated.Bytes, validated.ContentType);

        return $"{DefaultPublicBaseUrl}/{blobName}";
    }

    public bool OwnsUrl(string imageUrl) =>
        !string.IsNullOrWhiteSpace(imageUrl) &&
        imageUrl.StartsWith(DefaultPublicBaseUrl + "/", StringComparison.Ordinal);

    public Task DeleteAsync(string imageUrl, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var prefix = DefaultPublicBaseUrl + "/";
        if (!OwnsUrl(imageUrl))
        {
            throw new RequestValidationException("imageUrl", "The image URL does not belong to listing image storage.");
        }

        var blobName = imageUrl[prefix.Length..];
        _images.TryRemove(blobName, out _);
        return Task.CompletedTask;
    }

    public sealed record StoredListingImage(byte[] Bytes, string ContentType);
}
