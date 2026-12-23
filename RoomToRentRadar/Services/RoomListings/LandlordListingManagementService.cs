using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.MapSearch;
using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.Services.RoomGallery;

namespace RoomToRentRadar.Services.RoomListings;

/// <summary>
/// HTTP adapter for landlord listing management operations (my listings, detail, update, unpublish).
/// </summary>
public sealed class LandlordListingManagementService : ILandlordListingManagementService
{
    private readonly IApiClient _apiClient;
    private readonly IMultipartPutApiClient _multipartPutApiClient;
    private readonly IRoomGalleryService? _galleryService;
    private readonly IExploreRefreshNotifier? _exploreRefreshNotifier;

    public LandlordListingManagementService(
        IApiClient apiClient,
        IMultipartPutApiClient multipartPutApiClient,
        IRoomGalleryService? galleryService = null,
        IExploreRefreshNotifier? exploreRefreshNotifier = null)
    {
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
        _multipartPutApiClient = multipartPutApiClient ?? throw new ArgumentNullException(nameof(multipartPutApiClient));
        _galleryService = galleryService;
        _exploreRefreshNotifier = exploreRefreshNotifier;
    }

    public async Task<IReadOnlyList<LandlordListingSummaryModel>> GetMyListingsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var items = await _apiClient.GetAsync<List<LandlordListingSummaryModel>>(
            "api/v1/landlord/listings",
            cancellationToken);
        return items ?? [];
    }

    public async Task<LandlordListingDetailModel?> GetListingDetailAsync(string listingId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(listingId))
        {
            throw new ArgumentException("A valid listing ID is required.", nameof(listingId));
        }

        cancellationToken.ThrowIfCancellationRequested();
        return await _apiClient.GetAsync<LandlordListingDetailModel>(
            $"api/v1/landlord/listings/{Uri.EscapeDataString(listingId.Trim())}/detail",
            cancellationToken);
    }

    public async Task<ListingManagementOperationResult> UpdateListingAsync(UpdateListingRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.ListingId))
        {
            return ListingManagementOperationResult.Failure("Listing ID is missing.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (request.Location is not null && !ListingLocation.IsValid(request.Location))
        {
            return ListingManagementOperationResult.Failure(
                "The selected coordinates are invalid. Open the map picker to choose a valid location.",
                hasLocationError: true);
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

            if (request.Location is { } location)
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

            var retainedStandard = request.RetainedImageUrls
                .Where(url => !string.IsNullOrWhiteSpace(url))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var retainedPanoramas = request.RetainedPanoramaUrls?
                .Where(url => !string.IsNullOrWhiteSpace(url))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            if (retainedStandard.Count == 0 && (retainedPanoramas is null || retainedPanoramas.Count == 0))
            {
                multipartContent.Add(new StringContent("true"), "replaceGallery");
            }
            else
            {
                if (retainedStandard.Count > 0)
                {
                    foreach (var url in retainedStandard)
                    {
                        multipartContent.Add(new StringContent(url), "imageUrlsToRetain");
                    }
                }
                else if (retainedPanoramas is { Count: > 0 })
                {
                    // Replacing all standard photos while keeping existing 360° panoramas:
                    // pass retained panorama URLs in imageUrlsToRetain so standard photos are cleared without sending conflicting replaceGallery=true.
                    foreach (var url in retainedPanoramas)
                    {
                        multipartContent.Add(new StringContent(url), "imageUrlsToRetain");
                    }
                }

                if (retainedPanoramas is not null)
                {
                    if (retainedPanoramas.Count == 0)
                    {
                        multipartContent.Add(new StringContent("true"), "replacePanoramas");
                    }
                    else
                    {
                        foreach (var url in retainedPanoramas)
                        {
                            multipartContent.Add(new StringContent(url), "panoramaUrlsToRetain");
                        }
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(request.CoverImageId))
            {
                multipartContent.Add(new StringContent(request.CoverImageId.Trim()), "coverImageId");
            }
            else if (request.CoverPhotoIndex is >= 0)
            {
                multipartContent.Add(new StringContent(request.CoverPhotoIndex.Value.ToString(CultureInfo.InvariantCulture)), "coverPhotoIndex");
            }

            var standardNewPhotos = (request.NewPhotos ?? []).Where(p => !p.Is360).ToList();
            var panoramaNewPhotos = (request.NewPhotos ?? []).Where(p => p.Is360)
                .Concat(request.NewPanoramaPhotos ?? [])
                .ToList();

            var photoAddError = await AddPhotoStreamsAsync(multipartContent, standardNewPhotos, "photos", "photo", cancellationToken);
            if (photoAddError is not null)
            {
                return photoAddError;
            }

            var panoramaAddError = await AddPhotoStreamsAsync(multipartContent, panoramaNewPhotos, "panoramaPhotos", "panorama", cancellationToken);
            if (panoramaAddError is not null)
            {
                return panoramaAddError;
            }

            requestStarted = true;
            var response = await _multipartPutApiClient.PutMultipartAsync<UpdateListingApiResponse>(
                $"api/v1/landlord/listings/{Uri.EscapeDataString(request.ListingId.Trim())}",
                multipartContent,
                cancellationToken);

            if (response is null || string.IsNullOrWhiteSpace(response.ResolvedId))
            {
                return ListingManagementOperationResult.Failure("The update could not be confirmed. Refresh My Listings and check.");
            }

            _galleryService?.InvalidateCache(response.ResolvedId);
            if (response.IsPublished)
            {
                _exploreRefreshNotifier?.NotifyListingPublished();
            }

            var persistedLocation = response.Latitude is { } lat && response.Longitude is { } lon
                ? new GeoCoordinate(lat, lon)
                : null;

            return ListingManagementOperationResult.Success(
                response.ResolvedId,
                response.ImageUrls ?? [],
                ListingLocation.IsValid(persistedLocation) ? persistedLocation : null,
                isPublished: response.IsPublished,
                coverImageId: response.CoverImageId,
                images: response.Images);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ApiValidationException ex) when (ex.Fields.Any(IsLocationField))
        {
            return ListingManagementOperationResult.Failure(
                "The selected coordinates are invalid. Open the map picker to choose a valid location.",
                hasLocationError: true,
                validationErrorFields: ex.Fields);
        }
        catch (ApiValidationException ex)
        {
            return ListingManagementOperationResult.Failure(
                "Please review the listing fields and try again.",
                validationErrorFields: ex.Fields);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is { } status)
        {
            return MapHttpFailure(status, "update");
        }
        catch (FileNotFoundException) when (!requestStarted)
        {
            return ListingManagementOperationResult.Failure("A selected photo could not be found. Remove it and pick another.");
        }
        catch (Exception)
        {
            return ListingManagementOperationResult.Failure(
                requestStarted
                    ? "The update could not be confirmed. Refresh My Listings and check."
                    : "A selected photo could not be read. Remove it and try again.");
        }
    }

    public async Task<ListingManagementOperationResult> PublishListingAsync(
        string listingId,
        string? coverImageId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(listingId))
        {
            return ListingManagementOperationResult.Failure("Listing ID is missing.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var trimmedId = listingId.Trim();
            var response = await _apiClient.PostJsonWithValidationAsync<object, UpdateListingApiResponse>(
                $"api/v1/landlord/listings/{Uri.EscapeDataString(trimmedId)}/publish",
                new { coverImageId = string.IsNullOrWhiteSpace(coverImageId) ? null : coverImageId.Trim() },
                cancellationToken);

            var resolvedId = response?.ResolvedId ?? trimmedId;
            _galleryService?.InvalidateCache(resolvedId);
            _exploreRefreshNotifier?.NotifyListingPublished();

            var persistedLocation = response?.Latitude is { } lat && response.Longitude is { } lon
                ? new GeoCoordinate(lat, lon)
                : null;

            return ListingManagementOperationResult.Success(
                resolvedId,
                response?.ImageUrls ?? [],
                ListingLocation.IsValid(persistedLocation) ? persistedLocation : null,
                isPublished: response?.IsPublished ?? true,
                coverImageId: response?.CoverImageId ?? coverImageId,
                images: response?.Images);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ApiValidationException ex) when (ex.Fields.Any(IsLocationField))
        {
            return ListingManagementOperationResult.Failure(
                "The selected coordinates are invalid. Open the map picker to choose a valid location.",
                hasLocationError: true,
                validationErrorFields: ex.Fields);
        }
        catch (ApiValidationException ex)
        {
            return ListingManagementOperationResult.Failure(
                "Please review the listing fields before publishing and try again.",
                validationErrorFields: ex.Fields);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is { } status)
        {
            return MapHttpFailure(status, "publish");
        }
        catch (Exception)
        {
            return ListingManagementOperationResult.Failure("Could not publish the listing. Please check your connection and try again.");
        }
    }

    public async Task<ListingManagementOperationResult> UnpublishListingAsync(string listingId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(listingId))
        {
            return ListingManagementOperationResult.Failure("Listing ID is missing.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            await _apiClient.PostAsync(
                $"api/v1/landlord/listings/{Uri.EscapeDataString(listingId.Trim())}/unpublish",
                new { },
                cancellationToken);

            _galleryService?.InvalidateCache(listingId.Trim());
            return ListingManagementOperationResult.Success(listingId.Trim());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (HttpRequestException ex) when (ex.StatusCode is { } status)
        {
            return MapHttpFailure(status, "unpublish");
        }
        catch (Exception)
        {
            return ListingManagementOperationResult.Failure("Could not unpublish the listing. Please check your connection and try again.");
        }
    }

    private static ListingManagementOperationResult MapHttpFailure(HttpStatusCode status, string action) => status switch
    {
        HttpStatusCode.BadRequest => ListingManagementOperationResult.Failure("Please review the listing fields and try again."),
        HttpStatusCode.Unauthorized => ListingManagementOperationResult.Failure($"Your session expired. Sign in again to {action} the listing."),
        HttpStatusCode.Forbidden => ListingManagementOperationResult.Failure($"Your account does not have permission to {action} this listing."),
        HttpStatusCode.NotFound => ListingManagementOperationResult.Failure("This listing was not found or is no longer available to your account."),
        HttpStatusCode.Conflict => ListingManagementOperationResult.Failure(
            string.Equals(action, "publish", StringComparison.OrdinalIgnoreCase)
                ? "This listing cannot be published right now (it may require administrator approval or was updated elsewhere). Refresh My Listings and check its status."
                : "This listing was updated elsewhere. Reload it before saving again.",
            hasConflictError: true),
        _ when (int)status >= 500 => ListingManagementOperationResult.Failure(
            string.Format(CultureInfo.InvariantCulture, "Server error ({0}). Please try again.", (int)status)),
        _ => ListingManagementOperationResult.Failure(
            string.Format(CultureInfo.InvariantCulture, "Could not {0} the listing (HTTP {1}).", action, (int)status))
    };

    private static async Task<ListingManagementOperationResult?> AddPhotoStreamsAsync(
        MultipartFormDataContent multipartContent,
        IReadOnlyList<ListingPhotoItem> photos,
        string formFieldName,
        string fileNamePrefix,
        CancellationToken cancellationToken)
    {
        for (var i = 0; i < photos.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var photo = photos[i];
            var stream = await photo.OpenReadStreamAsync();
            if (stream.CanSeek && stream.Length == 0)
            {
                await stream.DisposeAsync();
                return ListingManagementOperationResult.Failure("One of the selected photos is empty. Remove it and try again.");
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

    public sealed class UpdateListingApiResponse
    {
        [JsonPropertyName("listingId")]
        public string? ListingId { get; set; }

        [JsonPropertyName("id")]
        public string? Id { get; set; }

        public string? Status { get; set; }
        public List<string>? ImageUrls { get; set; }
        public double? Latitude { get; set; }
        public double? Longitude { get; set; }
        public bool IsPublished { get; set; }
        public string? CoverImageId { get; set; }
        public List<ListingImageModel>? Images { get; set; }

        [JsonIgnore]
        public string? ResolvedId => !string.IsNullOrWhiteSpace(ListingId) ? ListingId : Id;
    }
}
