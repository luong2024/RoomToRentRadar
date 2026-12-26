using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.IntegrationTests.Helpers;

public enum ListingPublicationMode
{
    DirectPublish,
    AdminApproved
}

internal sealed record ListingFormOptions(
    string Title,
    bool IncludeNewPhotos = true,
    string? CampusId = "campus-ictu");

internal sealed record VisibilityTarget(
    string TargetListingId,
    string? ControlListingId,
    string UniqueKeyword,
    List<CoordinateDto> Polygon);

internal interface IListingPublicationStrategy
{
    Task<ListingWriteResponse> PublishCreatedListingAsync(
        RemovedListingApiDriver driver,
        ListingWriteResponse created,
        string landlordToken,
        string adminToken);
}

internal sealed class DirectPublishListingStrategy : IListingPublicationStrategy
{
    public async Task<ListingWriteResponse> PublishCreatedListingAsync(
        RemovedListingApiDriver driver,
        ListingWriteResponse created,
        string landlordToken,
        string adminToken)
    {
        using var publishRes = await driver.SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/landlord/listings/{created.ListingId}/publish",
            landlordToken,
            new { });
        Assert.That(publishRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        return (await publishRes.Content.ReadFromJsonAsync<ListingWriteResponse>())!;
    }
}

internal sealed class AdminApproveListingStrategy : IListingPublicationStrategy
{
    public async Task<ListingWriteResponse> PublishCreatedListingAsync(
        RemovedListingApiDriver driver,
        ListingWriteResponse created,
        string landlordToken,
        string adminToken)
    {
        using var approveRes = await driver.SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/admin/rooms/{created.ListingId}/approve",
            adminToken);
        Assert.That(approveRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        return created;
    }
}

internal interface IPublicVisibilityProbe
{
    string SurfaceName { get; }
    Task AssertVisibleAsync(RemovedListingApiDriver driver, VisibilityTarget target);
    Task AssertHiddenAsync(RemovedListingApiDriver driver, VisibilityTarget target);
}

internal sealed class ExploreVisibilityProbe : IPublicVisibilityProbe
{
    private int? _totalCountBefore;

    public string SurfaceName => "Explore (/api/v1/rooms?campusId=campus-ictu)";

    public async Task AssertVisibleAsync(RemovedListingApiDriver driver, VisibilityTarget target)
    {
        var page = await driver.GetJsonAsync<PagedResult<RoomListingDto>>("/api/v1/rooms?campusId=campus-ictu");
        _totalCountBefore = page.TotalCount;

        Assert.That(page.Items.Select(x => x.Id), Does.Contain(target.TargetListingId), SurfaceName);
        if (target.ControlListingId is not null)
        {
            Assert.That(page.Items.Select(x => x.Id), Does.Contain(target.ControlListingId), SurfaceName);
        }
    }

    public async Task AssertHiddenAsync(RemovedListingApiDriver driver, VisibilityTarget target)
    {
        var page = await driver.GetJsonAsync<PagedResult<RoomListingDto>>("/api/v1/rooms?campusId=campus-ictu");

        Assert.That(page.Items.Select(x => x.Id), Does.Not.Contain(target.TargetListingId), SurfaceName);
        if (target.ControlListingId is not null)
        {
            Assert.That(page.Items.Select(x => x.Id), Does.Contain(target.ControlListingId), SurfaceName);
        }

        if (_totalCountBefore.HasValue)
        {
            Assert.That(page.TotalCount, Is.EqualTo(_totalCountBefore.Value - 1), SurfaceName);
        }
    }
}

internal sealed class FilteredSearchVisibilityProbe : IPublicVisibilityProbe
{
    public string SurfaceName => "Filtered Search (/api/v1/rooms?...)";

    private static string BuildUrl(string keyword) =>
        $"/api/v1/rooms?campusId=campus-ictu&keyword={Uri.EscapeDataString(keyword)}" +
        "&minPrice=1500000&maxPrice=2500000&minArea=18&maxArea=30&roomType=BoardingRoom" +
        "&amenities=wifi&amenities=aircon&latitude=21.5852&longitude=105.8074&radiusInKm=5";

    public async Task AssertVisibleAsync(RemovedListingApiDriver driver, VisibilityTarget target)
    {
        var page = await driver.GetJsonAsync<PagedResult<RoomListingDto>>(BuildUrl(target.UniqueKeyword));
        Assert.That(page.Items.Select(x => x.Id), Is.EqualTo(new[] { target.TargetListingId }), SurfaceName);
        Assert.That(page.TotalCount, Is.EqualTo(1), SurfaceName);
    }

    public async Task AssertHiddenAsync(RemovedListingApiDriver driver, VisibilityTarget target)
    {
        var page = await driver.GetJsonAsync<PagedResult<RoomListingDto>>(BuildUrl(target.UniqueKeyword));
        Assert.That(page.Items, Is.Empty, SurfaceName);
        Assert.That(page.TotalCount, Is.EqualTo(0), SurfaceName);
    }
}

internal sealed class LegacySearchVisibilityProbe : IPublicVisibilityProbe
{
    public string SurfaceName => "Legacy Search (/api/rooms?...)";

    private static string BuildUrl(string keyword) =>
        $"/api/rooms?campusId=campus-ictu&keyword={Uri.EscapeDataString(keyword)}&minPrice=1500000&maxPrice=2500000";

    public async Task AssertVisibleAsync(RemovedListingApiDriver driver, VisibilityTarget target)
    {
        var page = await driver.GetJsonAsync<SearchRoomsResult>(BuildUrl(target.UniqueKeyword));
        Assert.That(page.Items.Select(x => x.Id), Is.EqualTo(new[] { target.TargetListingId }), SurfaceName);
        Assert.That(page.TotalCount, Is.EqualTo(1), SurfaceName);
    }

    public async Task AssertHiddenAsync(RemovedListingApiDriver driver, VisibilityTarget target)
    {
        var page = await driver.GetJsonAsync<SearchRoomsResult>(BuildUrl(target.UniqueKeyword));
        Assert.That(page.Items, Is.Empty, SurfaceName);
        Assert.That(page.TotalCount, Is.EqualTo(0), SurfaceName);
    }
}

internal sealed class SpatialMapVisibilityProbe : IPublicVisibilityProbe
{
    private int? _totalCountBefore;

    public string SurfaceName => "Map Spatial Search (/api/v1/rooms/spatial-search)";

    public async Task AssertVisibleAsync(RemovedListingApiDriver driver, VisibilityTarget target)
    {
        var page = await driver.PostSpatialSearchAsync(target.Polygon);
        _totalCountBefore = page.TotalCount;

        Assert.That(page.Items.Select(x => x.Id), Does.Contain(target.TargetListingId), SurfaceName);
        if (target.ControlListingId is not null)
        {
            Assert.That(page.Items.Select(x => x.Id), Does.Contain(target.ControlListingId), SurfaceName);
        }
    }

    public async Task AssertHiddenAsync(RemovedListingApiDriver driver, VisibilityTarget target)
    {
        var page = await driver.PostSpatialSearchAsync(target.Polygon);

        Assert.That(page.Items.Select(x => x.Id), Does.Not.Contain(target.TargetListingId), SurfaceName);
        if (target.ControlListingId is not null)
        {
            Assert.That(page.Items.Select(x => x.Id), Does.Contain(target.ControlListingId), SurfaceName);
        }

        if (_totalCountBefore.HasValue)
        {
            Assert.That(page.TotalCount, Is.EqualTo(_totalCountBefore.Value - 1), SurfaceName);
        }
    }
}

internal sealed class DirectLinkVisibilityProbe(string surfaceName, string routeTemplate) : IPublicVisibilityProbe
{
    public string SurfaceName => surfaceName;

    public async Task AssertVisibleAsync(RemovedListingApiDriver driver, VisibilityTarget target)
    {
        using var response = await driver.GetAsync(string.Format(routeTemplate, target.TargetListingId));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), SurfaceName);
    }

    public async Task AssertHiddenAsync(RemovedListingApiDriver driver, VisibilityTarget target)
    {
        using var response = await driver.GetAsync(string.Format(routeTemplate, target.TargetListingId));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), SurfaceName);
    }
}

internal interface ILandlordMutationOperation
{
    string Name { get; }
    Task<HttpResponseMessage> ExecuteAsync(
        RemovedListingApiDriver driver,
        string landlordToken,
        ListingWriteResponse listing,
        string coverImageId);
}

internal sealed class RepublishListingMutation : ILandlordMutationOperation
{
    public string Name => "POST /publish (without cover)";

    public Task<HttpResponseMessage> ExecuteAsync(
        RemovedListingApiDriver driver,
        string landlordToken,
        ListingWriteResponse listing,
        string coverImageId) =>
        driver.SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/landlord/listings/{listing.ListingId}/publish",
            landlordToken,
            new { });
}

internal sealed class RepublishWithCoverListingMutation : ILandlordMutationOperation
{
    public string Name => "POST /publish (with cover)";

    public Task<HttpResponseMessage> ExecuteAsync(
        RemovedListingApiDriver driver,
        string landlordToken,
        ListingWriteResponse listing,
        string coverImageId) =>
        driver.SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/landlord/listings/{listing.ListingId}/publish",
            landlordToken,
            new PublishListingRequest(coverImageId));
}

internal sealed class EditListingMutation : ILandlordMutationOperation
{
    public string Name => "PUT /listings/{id}";

    public async Task<HttpResponseMessage> ExecuteAsync(
        RemovedListingApiDriver driver,
        string landlordToken,
        ListingWriteResponse listing,
        string coverImageId)
    {
        using var updateForm = RemovedListingApiDriver.CreateMultipartListingForm(
            new ListingFormOptions("Chủ trọ cố gắng sửa để đăng lại", IncludeNewPhotos: false));
        return await driver.SendMultipartAuthorizedAsync(
            HttpMethod.Put,
            $"/api/v1/landlord/listings/{listing.ListingId}",
            landlordToken,
            updateForm);
    }
}

internal sealed class UnpublishListingMutation : ILandlordMutationOperation
{
    public string Name => "POST /unpublish";

    public Task<HttpResponseMessage> ExecuteAsync(
        RemovedListingApiDriver driver,
        string landlordToken,
        ListingWriteResponse listing,
        string coverImageId) =>
        driver.SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/landlord/listings/{listing.ListingId}/unpublish",
            landlordToken);
}

internal sealed class ChangeCoverListingMutation : ILandlordMutationOperation
{
    public string Name => "PATCH /cover";

    public Task<HttpResponseMessage> ExecuteAsync(
        RemovedListingApiDriver driver,
        string landlordToken,
        ListingWriteResponse listing,
        string coverImageId) =>
        driver.SendAuthorizedAsync(
            HttpMethod.Patch,
            $"/api/v1/landlord/listings/{listing.ListingId}/cover",
            landlordToken,
            new SelectListingCoverRequest(coverImageId));
}

internal sealed class RemovedListingApiDriver
{
    private static readonly byte[] OnePixelPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");

    private static readonly IReadOnlyDictionary<ListingPublicationMode, IListingPublicationStrategy> PublicationStrategies =
        new Dictionary<ListingPublicationMode, IListingPublicationStrategy>
        {
            [ListingPublicationMode.DirectPublish] = new DirectPublishListingStrategy(),
            [ListingPublicationMode.AdminApproved] = new AdminApproveListingStrategy()
        };

    private readonly AuthWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public RemovedListingApiDriver(AuthWebApplicationFactory factory, HttpClient client)
    {
        _factory = factory;
        _client = client;
    }

    public static IReadOnlyList<IPublicVisibilityProbe> CreateAllPublicVisibilityProbes() =>
    [
        new ExploreVisibilityProbe(),
        new FilteredSearchVisibilityProbe(),
        new LegacySearchVisibilityProbe(),
        new SpatialMapVisibilityProbe(),
        new DirectLinkVisibilityProbe("Direct Link v1 (/api/v1/rooms/{id})", "/api/v1/rooms/{0}"),
        new DirectLinkVisibilityProbe("Direct Link Legacy (/api/rooms/{id})", "/api/rooms/{0}")
    ];

    public static IReadOnlyList<ILandlordMutationOperation> CreateBlockedLandlordMutations() =>
    [
        new RepublishListingMutation(),
        new RepublishWithCoverListingMutation(),
        new EditListingMutation(),
        new UnpublishListingMutation(),
        new ChangeCoverListingMutation()
    ];

    public static List<CoordinateDto> EnclosingIctuPolygon() =>
    [
        new(21.580, 105.800),
        new(21.580, 105.815),
        new(21.595, 105.815),
        new(21.595, 105.800),
        new(21.580, 105.800)
    ];

    public Task<HttpResponseMessage> GetAsync(string url) => _client.GetAsync(url);

    public async Task<T> GetJsonAsync<T>(string url)
    {
        using var response = await _client.GetAsync(url);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"GET {url} failed with {response.StatusCode}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    public async Task<PagedResult<SpatialRoomSearchResultDto>> PostSpatialSearchAsync(List<CoordinateDto> polygon)
    {
        var request = new SpatialRoomSearchRequestDto
        {
            PolygonCoordinates = polygon,
            MinPrice = 1_500_000m,
            MaxPrice = 2_500_000m,
            RoomType = "BoardingRoom",
            Amenities = [AmenityCatalog.Codes.Wifi, AmenityCatalog.Codes.AirConditioner],
            PageIndex = 1,
            PageSize = 20
        };
        using var response = await _client.PostAsJsonAsync("/api/v1/rooms/spatial-search", request);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        return (await response.Content.ReadFromJsonAsync<PagedResult<SpatialRoomSearchResultDto>>())!;
    }

    public async Task<ListingWriteResponse> CreateListingAsync(string landlordToken, ListingFormOptions options)
    {
        using var createForm = CreateMultipartListingForm(options);
        using var createRes = await SendMultipartAuthorizedAsync(
            HttpMethod.Post,
            "/api/v1/landlord/listings",
            landlordToken,
            createForm);
        Assert.That(createRes.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        return (await createRes.Content.ReadFromJsonAsync<ListingWriteResponse>())!;
    }

    public async Task<ListingWriteResponse> CreateAndPublishListingAsync(
        string landlordToken,
        string adminToken,
        string title,
        ListingPublicationMode publicationMode)
    {
        var created = await CreateListingAsync(landlordToken, new ListingFormOptions(title));
        var strategy = PublicationStrategies[publicationMode];
        return await strategy.PublishCreatedListingAsync(this, created, landlordToken, adminToken);
    }

    public async Task SubmitReportAsync(string listingId, string studentToken, ReportReason reason, string details)
    {
        using var response = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/rooms/{listingId}/reports",
            studentToken,
            new SubmitListingReportRequest(reason, details));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
    }

    public async Task RemoveListingAsync(string listingId, string adminToken, string reason)
    {
        using var response = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/admin/rooms/{listingId}/remove",
            adminToken,
            new RemoveReportedListingRequest(reason));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    public async Task<AuthSessionResponse> RegisterAndLoginAsync(string email, string role)
    {
        using var reg = await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterUserRequest(email, "StrongPassword123!", role));
        Assert.That(reg.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        using var login = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginWithEmailRequest(email, "StrongPassword123!"));
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        return (await login.Content.ReadFromJsonAsync<AuthSessionResponse>())!;
    }

    public async Task<(Guid AdminId, string AccessToken)> CreateAdminSessionAsync(string email)
    {
        using var scope = _factory.Services.CreateScope();
        var userRepository = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();

        var adminUser = User.ProvisionAdminUser(
            EmailAddress.Create(email),
            "hashed-password",
            DateTimeOffset.UtcNow);

        await userRepository.AddAsync(adminUser);
        await unitOfWork.SaveChangesAsync();

        var token = tokenService.GenerateAccessToken(adminUser, DateTimeOffset.UtcNow).Token;
        return (adminUser.Id, token);
    }

    public Task<HttpResponseMessage> SendAuthorizedAsync(HttpMethod method, string url, string token, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return _client.SendAsync(request);
    }

    public async Task<HttpResponseMessage> SendMultipartAuthorizedAsync(
        HttpMethod method,
        string url,
        string token,
        MultipartFormDataContent content)
    {
        using var request = new HttpRequestMessage(method, url) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _client.SendAsync(request);
    }

    public static MultipartFormDataContent CreateMultipartListingForm(ListingFormOptions options)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(options.Title), "title" },
            { new StringContent("1900000"), "monthlyRentVnd" },
            { new StringContent("500000"), "depositVnd" },
            { new StringContent("22"), "areaM2" },
            { new StringContent("BoardingRoom"), "roomType" },
            { new StringContent("Phòng khép kín đầy đủ tiện nghi gần trường ICTU"), "description" },
            { new StringContent("21.5865"), "latitude" },
            { new StringContent("105.8080"), "longitude" },
            { new StringContent("2"), "availableRoomCount" },
            { new StringContent("2"), "maxOccupants" },
            { new StringContent("19"), "provinceCode" },
            { new StringContent("01840"), "wardCode" },
            { new StringContent("Số 15 Ngõ 89 Đường Z115"), "streetAddress" },
            { new StringContent("""["Wifi","AirConditioner"]"""), "amenities" },
            { new StringContent("""{"contactName":"Owner T145","contactPhone":"0901234567","landlordType":"Owner"}"""), "contactInformation" },
            { new StringContent("""{"washingMachineType":"Shared","bathroomType":"Private","kitchenType":"Private","parkingType":"Shared"}"""), "facilities" },
            { new StringContent("""{"accessHoursType":"Unrestricted","livesWithLandlord":false,"allowsPets":false,"allowsCooking":true,"visitorPolicy":"Allowed","tenantGenderPreference":"Any","minimumLeaseMonths":3,"paymentCycleMonths":1,"hasRentalContract":true}"""), "rentalRules" }
        };

        if (!string.IsNullOrWhiteSpace(options.CampusId))
        {
            form.Add(new StringContent(options.CampusId), "campusId");
        }

        if (options.IncludeNewPhotos)
        {
            for (var i = 1; i <= 3; i++)
            {
                var photoContent = new ByteArrayContent(OnePixelPng);
                photoContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
                form.Add(photoContent, "photos", $"room-{i}.png");
            }
        }

        return form;
    }
}
