using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.MapSearch;
using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.RoomGallery;

namespace RoomToRentRadar.Services.RoomListings;

/// <summary>
/// Service implementation for sending listing creation request.
/// Integrates with IApiClient and uploads listing form data and photo streams via multipart/form-data.
/// </summary>
public class CreateListingService : ICreateListingService
{
    private readonly IApiClient _apiClient;
    private readonly IRoomGalleryService? _galleryService;
    private readonly IExploreRefreshNotifier? _exploreRefreshNotifier;

    public CreateListingService(
        IApiClient apiClient,
        IRoomGalleryService? galleryService = null,
        IExploreRefreshNotifier? exploreRefreshNotifier = null)
    {
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
        _galleryService = galleryService;
        _exploreRefreshNotifier = exploreRefreshNotifier;
    }

    public async Task<CreateListingResult> CreateListingAsync(CreateListingRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var location = request.Location;
        if (location is not null && !ListingLocation.IsValid(location))
        {
            return InvalidLocation();
        }

        var requestStarted = false;
        try
        {
            using var multipartContent = new MultipartFormDataContent();

            multipartContent.Add(new StringContent(request.Title), "title");
            multipartContent.Add(new StringContent(request.Address), "address");
            multipartContent.Add(new StringContent(request.MonthlyRentVnd.ToString(CultureInfo.InvariantCulture)), "monthlyRentVnd");
            multipartContent.Add(new StringContent(request.DepositVnd.ToString(CultureInfo.InvariantCulture)), "depositVnd");
            multipartContent.Add(new StringContent(request.AreaM2.ToString(CultureInfo.InvariantCulture)), "areaM2");
            multipartContent.Add(new StringContent(request.RoomType), "roomType");

            if (!string.IsNullOrWhiteSpace(request.Description))
            {
                multipartContent.Add(new StringContent(request.Description), "description");
            }

            if (location is not null)
            {
                multipartContent.Add(new StringContent(location.Latitude.ToString("R", CultureInfo.InvariantCulture)), "latitude");
                multipartContent.Add(new StringContent(location.Longitude.ToString("R", CultureInfo.InvariantCulture)), "longitude");
            }

            if (request.ExtendedPayload is { Fields.Count: > 0 } extended)
            {
                foreach (var entry in extended.Fields)
                {
                    multipartContent.Add(new StringContent(entry.Value), entry.Key);
                }
            }

            if (request.PhotoUrls != null)
            {
                foreach (var url in request.PhotoUrls)
                {
                    if (!string.IsNullOrWhiteSpace(url))
                    {
                        multipartContent.Add(new StringContent(url), "photoUrls");
                    }
                }
            }

            if (request.PublishImmediately.HasValue)
            {
                multipartContent.Add(new StringContent(request.PublishImmediately.Value ? "true" : "false"), "publishImmediately");
            }

            if (request.CoverPhotoIndex is >= 0)
            {
                multipartContent.Add(new StringContent(request.CoverPhotoIndex.Value.ToString(CultureInfo.InvariantCulture)), "coverPhotoIndex");
            }

            var standardPhotos = (request.Photos ?? []).Where(p => !p.Is360).ToList();
            var panoramaPhotos = (request.Photos ?? []).Where(p => p.Is360)
                .Concat(request.PanoramaPhotos ?? [])
                .ToList();

            var photoAddError = await AddPhotoStreamsAsync(multipartContent, standardPhotos, "photos", "photo", cancellationToken);
            if (photoAddError is not null)
            {
                return photoAddError;
            }

            var panoramaAddError = await AddPhotoStreamsAsync(multipartContent, panoramaPhotos, "panoramaPhotos", "panorama", cancellationToken);
            if (panoramaAddError is not null)
            {
                return panoramaAddError;
            }

            cancellationToken.ThrowIfCancellationRequested();
            requestStarted = true;
            var response = !string.IsNullOrWhiteSpace(request.IdempotencyKey)
                ? await _apiClient.PostMultipartAsync<CreateListingApiResponse>(
                    "api/v1/landlord/listings",
                    multipartContent,
                    request.IdempotencyKey,
                    cancellationToken)
                : await _apiClient.PostMultipartAsync<CreateListingApiResponse>(
                    "api/v1/landlord/listings",
                    multipartContent,
                    cancellationToken);

            if (response is null || response.ResolvedId is not { } listingId || string.IsNullOrWhiteSpace(listingId))
            {
                return Failure("ListingSubmit_Unconfirmed");
            }

            _galleryService?.InvalidateCache(listingId);
            if (response.IsPublished)
            {
                _exploreRefreshNotifier?.NotifyListingPublished();
            }

            var persisted = response.Latitude is { } latitude && response.Longitude is { } longitude
                ? new GeoCoordinate(latitude, longitude)
                : null;

            if (ListingLocation.IsValid(persisted))
            {
                return CreateListingResult.Success(listingId) with
                {
                    PersistedLocation = persisted,
                    IsPublished = response.IsPublished,
                    CoverImageId = response.CoverImageId,
                    Images = response.Images
                };
            }

            return CreateListingResult.Success(listingId) with
            {
                HasLocationResponseWarning = location is not null || response.Latitude.HasValue || response.Longitude.HasValue,
                IsPublished = response.IsPublished,
                CoverImageId = response.CoverImageId,
                Images = response.Images
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ApiValidationException ex) when (ex.Fields.Any(IsLocationField))
        {
            return InvalidLocation() with { ValidationErrorFields = ex.Fields };
        }
        catch (ApiValidationException ex)
        {
            return Failure("ListingSubmit_InvalidForm") with { ValidationErrorFields = ex.Fields };
        }
        catch (HttpRequestException ex) when (ex.StatusCode is { } status)
        {
            return status switch
            {
                HttpStatusCode.BadRequest => Failure("ListingSubmit_InvalidForm"),
                HttpStatusCode.Unauthorized => Failure("ListingSubmit_SignIn"),
                HttpStatusCode.Forbidden => Failure("ListingSubmit_Forbidden"),
                HttpStatusCode.NotFound => Failure("ListingSubmit_Unavailable"),
                _ when (int)status >= 500 => CreateListingResult.Failure(string.Format(
                    CultureInfo.CurrentCulture, AppResources.GetString("ListingSubmit_ServerUnconfirmed"), (int)status)),
                _ => CreateListingResult.Failure(string.Format(
                    CultureInfo.CurrentCulture, AppResources.GetString("ListingSubmit_HttpError"), (int)status))
            };
        }
        catch (FileNotFoundException) when (!requestStarted)
        {
            return Failure("ListingSubmit_MissingPhoto");
        }
        catch (Exception)
        {
            return Failure(requestStarted ? "ListingSubmit_Unconfirmed" : "ListingSubmit_InvalidPhoto");
        }
    }

    private static async Task<CreateListingResult?> AddPhotoStreamsAsync(
        MultipartFormDataContent multipartContent,
        IReadOnlyList<ListingPhotoItem> photos,
        string formFieldName,
        string fileNamePrefix,
        CancellationToken cancellationToken)
    {
        for (int i = 0; i < photos.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var photo = photos[i];
            var stream = await Task.Run(photo.OpenReadStreamAsync, cancellationToken).ConfigureAwait(false);
            if (stream.CanSeek && stream.Length == 0)
            {
                await stream.DisposeAsync();
                return Failure("ListingSubmit_InvalidPhoto");
            }

            var fileName = string.IsNullOrWhiteSpace(photo.FileName) ? $"{fileNamePrefix}_{i}.jpg" : photo.FileName;
            var contentType = ListingPhotoItem.ResolveContentType(photo.ContentType, fileName);
            var streamContent = new StreamContent(stream);
            try
            {
                streamContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
                multipartContent.Add(streamContent, formFieldName, fileName);
            }
            catch
            {
                streamContent.Dispose();
                throw;
            }
        }

        return null;
    }

    private static bool IsLocationField(string field) =>
        string.Equals(field, "latitude", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(field, "longitude", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(field, "coordinates", StringComparison.OrdinalIgnoreCase);

    private static CreateListingResult InvalidLocation() =>
        Failure("ListingSubmit_InvalidLocation") with { HasLocationError = true };

    private static CreateListingResult Failure(string resource) =>
        CreateListingResult.Failure(AppResources.GetString(resource));
}

public sealed class CreateListingApiResponse
{
    [JsonPropertyName("listingId")]
    public string? ListingId { get; set; }

    [JsonPropertyName("id")]
    public string? Id { get; set; }

    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? Status { get; set; }
    public string? Message { get; set; }
    public bool IsPublished { get; set; }
    public string? CoverImageId { get; set; }
    public List<ListingImageModel>? Images { get; set; }

    [JsonIgnore]
    public string? ResolvedId => !string.IsNullOrWhiteSpace(ListingId) ? ListingId : Id;
}
