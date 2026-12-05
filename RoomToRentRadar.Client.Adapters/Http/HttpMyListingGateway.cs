using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Utilities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadar.Client.Adapters.Http;

/// <summary>
/// Landlord listing &amp; photo HTTP gateway (T08.7 / US08, UC-30..UC-33, BR-LST-01..07, BR-MED-01..05).
/// Auth tokens, 401 refresh/replay and network error normalization are provided by the shared
/// <c>NetworkErrorHandler</c> / <c>AuthTokenHandler</c> pipeline (ADR-003). Mutations send a strong
/// <c>If-Match: "&lt;expectedVersion&gt;"</c> header (ADR-012). House rules stay pending until T11.1.
/// </summary>
public sealed class HttpMyListingGateway : IMyListingGateway
{
    private const string IfMatchHeaderName = "If-Match";
    private const string PhotosBaseRoute = "/api/landlord/photos";
    private const string RoomsBaseRoute = "/api/landlord/rooms";

    private readonly HttpClient _httpClient;
    private readonly ILogger<HttpMyListingGateway>? _logger;

    public HttpMyListingGateway(HttpClient httpClient, ILogger<HttpMyListingGateway>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _httpClient = httpClient;
        _logger = logger;
    }

    // ---------------------------------------------------------------- photos (BR-MED-01..05)

    public async Task<PhotoUploadDto> UploadPhotoAsync(
        Stream content,
        string fileName,
        string contentType,
        PhotoKind kind,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        var safeFileName = NormalizeFileName(fileName);
        var mediaType = ParseContentType(contentType);
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Photo kind must be a defined PhotoKind value.");
        }

        using var form = new MultipartFormDataContent();
        using var fileContent = new StreamContent(new LeaveOpenStream(content));
        fileContent.Headers.ContentType = mediaType;
        form.Add(fileContent, "file", safeFileName);
        using var kindContent = new StringContent(kind.ToString());
        form.Add(kindContent, "kind");

        using var response = await _httpClient.PostAsync(PhotosBaseRoute, form, ct);
        var uploaded = await ApiResponseReader.ReadAsync<PhotoUploadDto>(response, _logger, ct);
        return uploaded with
        {
            ThumbUrl = Rewrite(uploaded.ThumbUrl)!,
            MediumUrl = Rewrite(uploaded.MediumUrl)!
        };
    }

    public async Task DeletePhotoAsync(string photoId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(photoId);

        using var response = await _httpClient.DeleteAsync($"{PhotosBaseRoute}/{Uri.EscapeDataString(photoId)}", ct);
        await ApiResponseReader.EnsureSuccessAsync(response, _logger, ct);
    }

    // ---------------------------------------------------------------- listings CRUD (UC-30..UC-32)

    public async Task<PagedMyListings> ListMyListingsAsync(
        ListingStatus? status = null,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        if (status.HasValue && !Enum.IsDefined(status.Value))
        {
            throw new ArgumentOutOfRangeException(nameof(status), status, "Listing status must be a defined ListingStatus value.");
        }

        var pageQuery = $"pageNumber={pageNumber.ToString(CultureInfo.InvariantCulture)}" +
                        $"&pageSize={pageSize.ToString(CultureInfo.InvariantCulture)}";
        var url = status.HasValue
            ? $"{RoomsBaseRoute}?status={status.Value}&{pageQuery}"
            : $"{RoomsBaseRoute}?{pageQuery}";

        using var response = await _httpClient.GetAsync(url, ct);
        var page = await ApiResponseReader.ReadAsync<PagedMyListings>(response, _logger, ct);
        return page with
        {
            Items = page.Items
                .Select(item => item with { CoverThumbUrl = Rewrite(item.CoverThumbUrl) })
                .ToList()
        };
    }

    public async Task<MyListingDetailDto> GetMyListingAsync(string roomId, CancellationToken ct = default)
    {
        using var response = await _httpClient.GetAsync(BuildRoomUrl(roomId), ct);
        return await ReadListingDetailAsync(response, ct);
    }

    public async Task<MyListingDetailDto> CreateListingAsync(UpsertListingRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await _httpClient.PostAsJsonAsync(
            RoomsBaseRoute,
            request,
            ApiResponseReader.JsonOptions,
            ct);
        return await ReadListingDetailAsync(response, ct);
    }

    public async Task<MyListingDetailDto> UpdateListingAsync(
        string roomId,
        UpsertListingRequest request,
        long expectedVersion,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var httpRequest = CreateIfMatchRequest(HttpMethod.Put, BuildRoomUrl(roomId), expectedVersion);
        httpRequest.Content = JsonContent.Create(request, options: ApiResponseReader.JsonOptions);
        return await SendListingDetailAsync(httpRequest, ct);
    }

    // ---------------------------------------------------------------- lifecycle transitions (UC-33, BR-LST-04)

    public Task<MyListingDetailDto> MarkListingRentedAsync(string roomId, long expectedVersion, CancellationToken ct = default) =>
        PostTransitionAsync(roomId, "mark-rented", expectedVersion, ct);

    public Task<MyListingDetailDto> MarkListingAvailableAsync(string roomId, long expectedVersion, CancellationToken ct = default) =>
        PostTransitionAsync(roomId, "mark-available", expectedVersion, ct);

    public Task<MyListingDetailDto> UnpublishListingAsync(string roomId, long expectedVersion, CancellationToken ct = default) =>
        PostTransitionAsync(roomId, "unpublish", expectedVersion, ct);

    public Task<MyListingDetailDto> RepublishListingAsync(string roomId, long expectedVersion, CancellationToken ct = default) =>
        PostTransitionAsync(roomId, "republish", expectedVersion, ct);

    public Task<MyListingDetailDto> ResubmitListingAsync(string roomId, long expectedVersion, CancellationToken ct = default) =>
        PostTransitionAsync(roomId, "resubmit", expectedVersion, ct);

    // ---------------------------------------------------------------- house rules (US11, UC-34, BR-HR-01..02)

    public async Task<HouseRulesDto> UpdateHouseRulesAsync(
        string roomId,
        UpdateHouseRulesRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var httpRequest = new HttpRequestMessage(HttpMethod.Put, $"{BuildRoomUrl(roomId)}/house-rules");
        httpRequest.Content = JsonContent.Create(request, options: ApiResponseReader.JsonOptions);
        using var response = await _httpClient.SendAsync(httpRequest, ct);
        return await ApiResponseReader.ReadAsync<HouseRulesDto>(response, _logger, ct);
    }

    public async Task<IReadOnlyList<HouseRulesDto>> ListHouseRulesVersionsAsync(
        string roomId,
        CancellationToken ct = default)
    {
        using var response = await _httpClient.GetAsync($"{BuildRoomUrl(roomId)}/house-rules/versions", ct);
        return await ApiResponseReader.ReadAsync<IReadOnlyList<HouseRulesDto>>(response, _logger, ct);
    }

    // ---------------------------------------------------------------- helpers

    private async Task<MyListingDetailDto> PostTransitionAsync(
        string roomId,
        string action,
        long expectedVersion,
        CancellationToken ct)
    {
        using var httpRequest = CreateIfMatchRequest(HttpMethod.Post, $"{BuildRoomUrl(roomId)}/{action}", expectedVersion);
        return await SendListingDetailAsync(httpRequest, ct);
    }

    private async Task<MyListingDetailDto> SendListingDetailAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var response = await _httpClient.SendAsync(request, ct);
        return await ReadListingDetailAsync(response, ct);
    }

    private async Task<MyListingDetailDto> ReadListingDetailAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var detail = await ApiResponseReader.ReadAsync<MyListingDetailDto>(response, _logger, ct);
        return detail with { Photos = RewritePhotos(detail.Photos) };
    }

    private static HttpRequestMessage CreateIfMatchRequest(HttpMethod method, string url, long expectedVersion)
    {
        if (expectedVersion < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(expectedVersion),
                expectedVersion,
                "Expected version must be a positive concurrency version.");
        }

        var request = new HttpRequestMessage(method, url);
        request.Headers.TryAddWithoutValidation(
            IfMatchHeaderName,
            $"\"{expectedVersion.ToString(CultureInfo.InvariantCulture)}\"");
        return request;
    }

    private static string BuildRoomUrl(string roomId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        return $"{RoomsBaseRoute}/{Uri.EscapeDataString(roomId)}";
    }

    private static string NormalizeFileName(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        var safeName = Path.GetFileName(fileName.Trim().Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(safeName))
        {
            throw new ArgumentException("File name must contain a non-empty file segment.", nameof(fileName));
        }

        return safeName;
    }

    private static MediaTypeHeaderValue ParseContentType(string contentType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

        if (!MediaTypeHeaderValue.TryParse(contentType.Trim(), out var mediaType))
        {
            throw new ArgumentException($"Invalid media content type '{contentType}'.", nameof(contentType));
        }

        return mediaType;
    }

    private IReadOnlyList<PhotoDto> RewritePhotos(IReadOnlyList<PhotoDto> photos) =>
        photos.Select(photo => photo with
        {
            ThumbUrl = Rewrite(photo.ThumbUrl)!,
            MediumUrl = Rewrite(photo.MediumUrl)!,
            OriginalUrl = Rewrite(photo.OriginalUrl)!
        }).ToList();

    private string? Rewrite(string? url) => MediaUrlRewriter.Rewrite(url, _httpClient.BaseAddress);

    /// <summary>
    /// Thin forwarding stream that ignores disposal so <see cref="StreamContent"/> does not close
    /// a stream owned by the caller of <see cref="UploadPhotoAsync"/>.
    /// </summary>
    private sealed class LeaveOpenStream(Stream inner) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => inner.Length;
        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => inner.Read(buffer);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            inner.ReadAsync(buffer, offset, count, cancellationToken);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.ReadAsync(buffer, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
        public override void CopyTo(Stream destination, int bufferSize) => inner.CopyTo(destination, bufferSize);
        public override Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken) =>
            inner.CopyToAsync(destination, bufferSize, cancellationToken);
        protected override void Dispose(bool disposing)
        {
            // Intentionally do not dispose the caller-owned inner stream.
        }

        public override ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
