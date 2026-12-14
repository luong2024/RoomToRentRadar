using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Addresses;

namespace RoomToRentRadarUnitTests.Api;

/// <summary>
/// T08.8 UNIT-06 — GET /api/addresses/* integration tests through the real HTTP pipeline (BR-ADDR-01..03).
/// Reuses the WebApplicationFactory + isolated SQLite in-memory pattern from
/// <see cref="CampusesEndpointIntegrationTests"/>. Every request is sent without an auth header to prove
/// the endpoints are anonymous.
/// </summary>
[TestFixture]
public class AddressesEndpointIntegrationTests
{
    private const string JwtSigningKey = "integration-test-signing-key-at-least-32-bytes-long!!";
    private const string ExpectedCatalogVersion = "2025.07-QD19-v1";

    // The API serializes enums as strings (ADR-012) and uses camelCase, so typed reads mirror that.
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void SetUp()
    {
        _factory = CreateFactory();
        _client = _factory.CreateClient();
    }

    [TearDown]
    public void TearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private static WebApplicationFactory<Program> CreateFactory() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(webHost =>
        {
            webHost.UseEnvironment("Development");
            webHost.UseSetting("DatabaseProvider", "Sqlite");
            webHost.UseSetting("Sqlite:ConnectionString", "Data Source=:memory:");
            webHost.UseSetting("Sqlite:SeedDemoRooms", "false");
            webHost.UseSetting("Jwt:SigningKey", JwtSigningKey);
            webHost.UseSetting("Jwt:Issuer", "RoomToRentRadar.Api");
            webHost.UseSetting("Jwt:Audience", "RoomToRentRadar.Client");
        });

    [Test]
    public async Task GetProvinces_Anonymous_ReturnsThirtyFourProvincesWithCatalogEtag()
    {
        var response = await _client.GetAsync("/api/addresses/provinces");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Headers.ETag?.Tag, Is.EqualTo($"\"{ExpectedCatalogVersion}\""),
            "BR-ADDR-01: the province list carries the seeded catalog version as its ETag.");
        Assert.That(response.Headers.CacheControl, Is.Not.Null,
            "Public reference data is cacheable but revalidated through the ETag.");
        Assert.Multiple(() =>
        {
            Assert.That(response.Headers.CacheControl!.Public, Is.True);
            Assert.That(response.Headers.CacheControl.MaxAge, Is.EqualTo(TimeSpan.Zero));
            Assert.That(response.Headers.CacheControl.MustRevalidate, Is.True);
        });

        var provinces = await response.Content.ReadFromJsonAsync<List<AddressProvinceDto>>();
        Assert.That(provinces, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(provinces!.Count, Is.EqualTo(34), "The catalog holds all 34 provinces (BR-ADDR-02).");
            Assert.That(provinces[0].ProvinceId, Is.EqualTo("01"), "Provinces are ordered by sortOrder.");
        });
    }

    [Test]
    public async Task GetProvinces_InvalidOnlyListingSupported_Returns400ValidationFailed()
    {
        var response = await _client.GetAsync("/api/addresses/provinces?onlyListingSupported=notabool");

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    [Test]
    public async Task GetProvinces_OnlyListingSupported_ReturnsThaiNguyenOnly()
    {
        var response = await _client.GetAsync("/api/addresses/provinces?onlyListingSupported=true");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var provinces = await response.Content.ReadFromJsonAsync<List<AddressProvinceDto>>();
        Assert.That(provinces, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(provinces!, Has.Count.EqualTo(1));
            Assert.That(provinces![0].ProvinceId, Is.EqualTo("19"));
            Assert.That(provinces[0].IsListingSupported, Is.True);
        });
    }

    [Test]
    public async Task GetWards_ThaiNguyen_ReturnsNinetyTwoUnitsWithCatalogEtag()
    {
        var response = await _client.GetAsync("/api/addresses/wards?provinceId=19");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Headers.ETag?.Tag, Is.EqualTo($"\"{ExpectedCatalogVersion}\""));

        var wards = await response.Content.ReadFromJsonAsync<List<AddressWardDto>>();
        Assert.That(wards, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(wards!.Count, Is.EqualTo(92));
            Assert.That(wards.Count(ward => ward.UnitType == "Ward"), Is.EqualTo(15));
            Assert.That(wards.Count(ward => ward.UnitType == "Commune"), Is.EqualTo(77));
        });
    }

    [Test]
    public async Task GetWards_MissingProvinceId_Returns400ValidationFailed()
    {
        var response = await _client.GetAsync("/api/addresses/wards");

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    [Test]
    public async Task GetWards_UnknownProvince_Returns400InvalidAddressSelection()
    {
        var response = await _client.GetAsync("/api/addresses/wards?provinceId=99");

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "INVALID_ADDRESS_SELECTION");
    }

    [Test]
    public async Task GetHamlets_QuyetThang_ReturnsThreeSubdivisions()
    {
        var response = await _client.GetAsync("/api/addresses/hamlets?wardId=05455");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Headers.ETag?.Tag, Is.EqualTo($"\"{ExpectedCatalogVersion}\""));

        var hamlets = await response.Content.ReadFromJsonAsync<List<AddressHamletDto>>(JsonOptions);
        Assert.That(hamlets, Is.Not.Null);
        Assert.That(hamlets!.Count, Is.EqualTo(3));
    }

    [Test]
    public async Task GetHamlets_StreetKind_ReturnsTwoStreets()
    {
        var response = await _client.GetAsync("/api/addresses/hamlets?wardId=05455&kind=Street");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var hamlets = await response.Content.ReadFromJsonAsync<List<AddressHamletDto>>(JsonOptions);
        Assert.That(hamlets, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(hamlets!.Count, Is.EqualTo(2));
            Assert.That(hamlets.All(hamlet => hamlet.Kind == AddressSubdivisionKind.Street), Is.True);
        });
    }

    [Test]
    public async Task GetHamlets_WardWithoutSubdivisions_ReturnsEmptyList()
    {
        var response = await _client.GetAsync("/api/addresses/hamlets?wardId=01840");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var hamlets = await response.Content.ReadFromJsonAsync<List<AddressHamletDto>>();
        Assert.That(hamlets, Is.Not.Null);
        Assert.That(hamlets!, Is.Empty);
    }

    [Test]
    public async Task GetHamlets_UnknownWard_Returns400InvalidAddressSelection()
    {
        var response = await _client.GetAsync("/api/addresses/hamlets?wardId=99999");

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "INVALID_ADDRESS_SELECTION");
    }

    [Test]
    public async Task GetHamlets_UnknownKind_Returns400ValidationFailed()
    {
        var response = await _client.GetAsync("/api/addresses/hamlets?wardId=05455&kind=Banana");

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    [Test]
    public async Task GetHamlets_NumericUndefinedKind_Returns400ValidationFailed()
    {
        var response = await _client.GetAsync("/api/addresses/hamlets?wardId=05455&kind=999");

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    [Test]
    public async Task GetCatalogVersion_ReturnsSeededManifestWithEtag()
    {
        var response = await _client.GetAsync("/api/addresses/catalog-version");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Headers.ETag?.Tag, Is.EqualTo($"\"{ExpectedCatalogVersion}\""));

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = body.RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("version").GetString(), Is.EqualTo(ExpectedCatalogVersion));
            Assert.That(root.GetProperty("effectiveDate").GetString(), Is.EqualTo("2025-07-01"));
            Assert.That(root.GetProperty("provinceCount").GetInt32(), Is.EqualTo(34));
            Assert.That(root.GetProperty("wardCount").GetInt32(), Is.EqualTo(92));
            Assert.That(root.GetProperty("hamletCount").GetInt32(), Is.EqualTo(13));
            Assert.That(root.GetProperty("source").GetString(), Does.Contain("19/2025"));
        });
    }

    [Test]
    public async Task GetProvinces_WithMatchingIfNoneMatch_Returns304()
    {
        Assert.That(
            await SendIfNoneMatchAsync("/api/addresses/provinces"),
            Is.EqualTo(HttpStatusCode.NotModified));
    }

    [Test]
    public async Task GetWards_WithMatchingIfNoneMatch_Returns304()
    {
        Assert.That(
            await SendIfNoneMatchAsync("/api/addresses/wards?provinceId=19"),
            Is.EqualTo(HttpStatusCode.NotModified));
    }

    [Test]
    public async Task GetHamlets_WithMatchingIfNoneMatch_Returns304()
    {
        Assert.That(
            await SendIfNoneMatchAsync("/api/addresses/hamlets?wardId=05455"),
            Is.EqualTo(HttpStatusCode.NotModified));
    }

    [Test]
    public async Task GetCatalogVersion_WithMatchingIfNoneMatch_Returns304()
    {
        Assert.That(
            await SendIfNoneMatchAsync("/api/addresses/catalog-version"),
            Is.EqualTo(HttpStatusCode.NotModified));
    }

    private async Task<HttpStatusCode> SendIfNoneMatchAsync(string url)
    {
        var first = await _client.GetAsync(url);
        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var etag = first.Headers.ETag!.ToString();

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("If-None-Match", etag);
        var second = await _client.SendAsync(request);

        Assert.That(second.Headers.ETag?.ToString(), Is.EqualTo(etag),
            "A 304 response keeps the catalog ETag so clients can keep revalidating.");
        return second.StatusCode;
    }

    private static async Task AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string expectedCode)
    {
        var payload = await response.Content.ReadAsStringAsync();
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(expectedStatus), payload);
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
        });

        using var problem = JsonDocument.Parse(payload);
        Assert.That(problem.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(expectedCode), payload);
    }
}
