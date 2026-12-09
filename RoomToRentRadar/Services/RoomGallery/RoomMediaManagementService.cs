using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.RoomGallery;

namespace RoomToRentRadar.Services.RoomGallery;

public sealed class RoomMediaManagementService : IRoomMediaManagementService
{
    private readonly HttpClient _httpClient;
    private readonly IRoomGalleryService? _galleryService;

    public RoomMediaManagementService(
        HttpClient httpClient,
        IRoomGalleryService? galleryService = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _galleryService = galleryService;
    }

    public async Task<RoomMediaOperationResult<RoomGalleryModel>> GetManagedGalleryAsync(
        string roomId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return RoomMediaOperationResult<RoomGalleryModel>.Failure("Room ID is required.");
        }

        try
        {
            var endpoint = $"api/v1/rooms/{Uri.EscapeDataString(roomId.Trim())}/gallery/manage";
            using var response = await _httpClient.GetAsync(endpoint, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return RoomMediaOperationResult<RoomGalleryModel>.Failure(await ReadErrorMessageAsync(response, "Unable to load room media.", cancellationToken));
            }

            var dto = await response.Content.ReadFromJsonAsync<RoomGalleryApiDto>(cancellationToken: cancellationToken);
            var model = dto is null ? RoomGalleryModel.Empty(roomId.Trim()) : RoomGalleryMapper.ToModel(dto);
            return RoomMediaOperationResult<RoomGalleryModel>.Success(model);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return RoomMediaOperationResult<RoomGalleryModel>.Failure($"Could not load room media: {ex.Message}");
        }
    }

    public async Task<RoomMediaOperationResult<RoomPhotoModel>> UploadPhotoAsync(
        string roomId,
        Stream fileStream,
        string fileName,
        string contentType,
        bool is360,
        string? caption = null,
        CancellationToken cancellationToken = default,
        string? clientUploadId = null)
    {
        if (string.IsNullOrWhiteSpace(roomId) || fileStream is null)
        {
            return RoomMediaOperationResult<RoomPhotoModel>.Failure("Room ID and photo file are required.");
        }

        try
        {
            using var multipart = new MultipartFormDataContent();
            using var streamContent = new StreamContent(fileStream);
            streamContent.Headers.ContentType = new MediaTypeHeaderValue(
                string.IsNullOrWhiteSpace(contentType) ? "image/jpeg" : contentType);

            var safeFileName = string.IsNullOrWhiteSpace(fileName) ? "photo.jpg" : fileName.Trim();
            multipart.Add(streamContent, "file", safeFileName);
            multipart.Add(new StringContent(is360 ? "true" : "false"), "is360");
            if (!string.IsNullOrWhiteSpace(caption))
            {
                multipart.Add(new StringContent(caption.Trim()), "caption");
            }

            var normalizedClientUploadId = string.IsNullOrWhiteSpace(clientUploadId)
                ? null
                : clientUploadId.Trim();
            if (normalizedClientUploadId is not null)
            {
                multipart.Add(new StringContent(normalizedClientUploadId), "clientUploadId");
            }

            var endpoint = $"api/v1/rooms/{Uri.EscapeDataString(roomId.Trim())}/gallery/photos";
            using var requestMessage = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = multipart
            };
            if (normalizedClientUploadId is not null)
            {
                requestMessage.Headers.TryAddWithoutValidation("Idempotency-Key", normalizedClientUploadId);
            }

            using var response = await _httpClient.SendAsync(requestMessage, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return RoomMediaOperationResult<RoomPhotoModel>.Failure(await ReadErrorMessageAsync(response, "Photo upload failed.", cancellationToken));
            }

            var dto = await response.Content.ReadFromJsonAsync<RoomPhotoApiDto>(cancellationToken: cancellationToken);
            if (dto is null)
            {
                return RoomMediaOperationResult<RoomPhotoModel>.Failure("Server returned an empty photo response.");
            }

            _galleryService?.InvalidateCache(roomId.Trim());

            var rawUrl = dto.Url.Trim();
            var resolvedUrl = MediaUrlResolver.ResolveImageUrl(rawUrl) ?? rawUrl;
            var rawThumb = string.IsNullOrWhiteSpace(dto.ThumbnailUrl) ? rawUrl : dto.ThumbnailUrl.Trim();
            var resolvedThumb = MediaUrlResolver.ResolveImageUrl(rawThumb) ?? resolvedUrl;

            return RoomMediaOperationResult<RoomPhotoModel>.Success(new RoomPhotoModel
            {
                Id = dto.Id,
                RoomId = string.IsNullOrWhiteSpace(dto.RoomId) ? roomId.Trim() : dto.RoomId,
                Url = resolvedUrl,
                RawUrl = rawUrl,
                ThumbnailUrl = resolvedThumb,
                Is360 = dto.Is360,
                IsCover = dto.IsCover,
                DisplayOrder = dto.DisplayOrder,
                Width = dto.Width,
                Height = dto.Height,
                Caption = string.IsNullOrWhiteSpace(dto.Caption) ? null : dto.Caption.Trim(),
                UploadedAtUtc = dto.UploadedAtUtc,
                ClientUploadId = string.IsNullOrWhiteSpace(dto.ClientUploadId) ? normalizedClientUploadId : dto.ClientUploadId.Trim()
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return RoomMediaOperationResult<RoomPhotoModel>.Failure($"Photo upload failed: {ex.Message}");
        }
    }

    public async Task<RoomMediaOperationResult> DeletePhotoAsync(
        string roomId,
        string photoId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId) || string.IsNullOrWhiteSpace(photoId))
        {
            return RoomMediaOperationResult.Failure("Room ID and photo ID are required.");
        }

        try
        {
            var endpoint = $"api/v1/rooms/{Uri.EscapeDataString(roomId.Trim())}/gallery/photos/{Uri.EscapeDataString(photoId.Trim())}";
            using var response = await _httpClient.DeleteAsync(endpoint, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                _galleryService?.InvalidateCache(roomId.Trim());
                return RoomMediaOperationResult.NotFound(await ReadErrorMessageAsync(response, "Photo was already deleted.", cancellationToken));
            }

            if (!response.IsSuccessStatusCode)
            {
                return RoomMediaOperationResult.Failure(await ReadErrorMessageAsync(response, "Could not delete photo.", cancellationToken));
            }

            _galleryService?.InvalidateCache(roomId.Trim());
            return RoomMediaOperationResult.Success();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return RoomMediaOperationResult.Failure($"Could not delete photo: {ex.Message}");
        }
    }

    private static async Task<string> ReadErrorMessageAsync(
        HttpResponseMessage response,
        string fallback,
        CancellationToken cancellationToken)
    {
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            return "Please sign in as a Landlord to manage room media.";
        if (response.StatusCode == HttpStatusCode.Forbidden)
            return "You do not have permission to manage media for this room.";

        try
        {
            var raw = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!string.IsNullOrWhiteSpace(raw))
            {
                using var doc = JsonDocument.Parse(raw);
                if (doc.RootElement.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.String)
                {
                    var text = detail.GetString();
                    if (!string.IsNullOrWhiteSpace(text)) return text;
                }

                if (doc.RootElement.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.String)
                {
                    var text = title.GetString();
                    if (!string.IsNullOrWhiteSpace(text)) return text;
                }
            }
        }
        catch
        {
            // Ignore non-JSON error bodies.
        }

        return $"{fallback} (HTTP {(int)response.StatusCode})";
    }
}
