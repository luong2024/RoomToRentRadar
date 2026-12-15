using System.Net;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Addresses;

namespace RoomToRentRadarUnitTests.ClientAdapters.Gateways;

/// <summary>
/// T08.9 (US08): IAddressCatalogGateway is contract-first against the read-only address catalog API
/// (listAddressProvinces/Wards/Hamlets, getAddressCatalogVersion). Stub handler only, no real network.
/// </summary>
[TestFixture]
public class HttpAddressCatalogGatewayTests
{
    [Test]
    public async Task ListProvincesAsync_200_ParsesList_AndSendsOnlyListingSupportedTrue()
    {
        var sample = new[]
        {
            new AddressProvinceDto("01", "Hà Nội", "HN", "CentrallyGovernedCity", true, true, 1)
        };
        var (gateway, stub) = CreateGateway(_ => JsonResponse(HttpStatusCode.OK, sample));

        var result = await gateway.ListProvincesAsync(onlyListingSupported: true);

        Assert.That(result, Is.EqualTo(sample));
        var recorded = stub.Requests.Single();
        Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Get));
        Assert.That(recorded.Path, Is.EqualTo("/api/addresses/provinces"));
        Assert.That(recorded.Uri.Query, Is.EqualTo("?onlyListingSupported=true"));
    }

    [Test]
    public async Task ListProvincesAsync_OnlyListingSupportedFalse_SendsLowercaseFalse()
    {
        var (gateway, stub) = CreateGateway(_ => JsonResponse(HttpStatusCode.OK, Array.Empty<AddressProvinceDto>()));

        await gateway.ListProvincesAsync(onlyListingSupported: false);

        Assert.That(stub.Requests.Single().Uri.Query, Is.EqualTo("?onlyListingSupported=false"));
    }

    [Test]
    public async Task ListWardsAsync_200_SendsProvinceId_AndPreservesResponseIds()
    {
        var sample = new[]
        {
            new AddressWardDto("00123", "19", "Phường Đồng Quang", "Ward", true, 1)
        };
        var (gateway, stub) = CreateGateway(_ => JsonResponse(HttpStatusCode.OK, sample));

        var result = await gateway.ListWardsAsync("19");

        Assert.That(result.Single().WardId, Is.EqualTo("00123"));
        Assert.That(result.Single().ProvinceId, Is.EqualTo("19"));
        var recorded = stub.Requests.Single();
        Assert.That(recorded.Path, Is.EqualTo("/api/addresses/wards"));
        Assert.That(recorded.Uri.Query, Is.EqualTo("?provinceId=19"));
    }

    [Test]
    public async Task ListHamletsAsync_200_SendsWardIdAndKind()
    {
        var sample = new[]
        {
            new AddressHamletDto("H1", "00123", "Xóm 1", AddressSubdivisionKind.Hamlet, true, 1)
        };
        var (gateway, stub) = CreateGateway(_ => JsonResponse(HttpStatusCode.OK, sample));

        var result = await gateway.ListHamletsAsync("00123", AddressSubdivisionKind.Hamlet);

        Assert.That(result.Single().Kind, Is.EqualTo(AddressSubdivisionKind.Hamlet));
        var recorded = stub.Requests.Single();
        Assert.That(recorded.Path, Is.EqualTo("/api/addresses/hamlets"));
        Assert.That(recorded.Uri.Query, Is.EqualTo("?wardId=00123&kind=Hamlet"));
    }

    [Test]
    public async Task ListHamletsAsync_NullKind_OmitsKindParameter()
    {
        var (gateway, stub) = CreateGateway(_ => JsonResponse(HttpStatusCode.OK, Array.Empty<AddressHamletDto>()));

        await gateway.ListHamletsAsync("00123", kind: null);

        Assert.That(stub.Requests.Single().Uri.Query, Is.EqualTo("?wardId=00123"));
    }

    [Test]
    public async Task GetCatalogVersionAsync_200_ParsesDateOnly()
    {
        var sample = new AddressCatalogVersionDto("2026.1", new DateOnly(2026, 1, 1), "GSO", 34, 500, 1200);
        var (gateway, stub) = CreateGateway(_ => JsonResponse(HttpStatusCode.OK, sample));

        var result = await gateway.GetCatalogVersionAsync();

        Assert.That(result.Version, Is.EqualTo("2026.1"));
        Assert.That(result.EffectiveDate, Is.EqualTo(new DateOnly(2026, 1, 1)));
        Assert.That(result.HamletCount, Is.EqualTo(1200));
        var recorded = stub.Requests.Single();
        Assert.That(recorded.Path, Is.EqualTo("/api/addresses/catalog-version"));
        Assert.That(recorded.Uri.Query, Is.Empty);
    }

    [Test]
    public async Task ListWardsAsync_EmptyArray_ReturnsEmptyList()
    {
        var (gateway, _) = CreateGateway(_ => JsonResponse(HttpStatusCode.OK, Array.Empty<AddressWardDto>()));

        var result = await gateway.ListWardsAsync("19");

        Assert.That(result, Is.Not.Null);
        Assert.That(result, Is.Empty);
    }

    [Test]
    public async Task ListProvincesAsync_EmptyBody_ThrowsApiException()
    {
        var (gateway, _) = CreateGateway(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(string.Empty, Encoding.UTF8, "application/json")
        });

        await Assert.ThatAsync(
            async () => await gateway.ListProvincesAsync(true),
            Throws.TypeOf<ApiException>());
    }

    [Test]
    public async Task ListProvincesAsync_400Problem_MapsErrorCode()
    {
        var (gateway, _) = CreateGateway(_ => Problem(HttpStatusCode.BadRequest, ProblemCodes.InvalidAddressSelection));

        await Assert.ThatAsync(
            async () => await gateway.ListProvincesAsync(true),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.BadRequest)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo(ProblemCodes.InvalidAddressSelection));
    }

    [Test]
    public async Task ListWardsAsync_BlankProvinceId_ThrowsArgumentException_WithoutRequest()
    {
        var (gateway, stub) = CreateGateway(_ => JsonResponse(HttpStatusCode.OK, Array.Empty<AddressWardDto>()));

        await Assert.ThatAsync(
            async () => await gateway.ListWardsAsync(" "),
            Throws.TypeOf<ArgumentException>());

        Assert.That(stub.Requests, Is.Empty);
    }

    [Test]
    public async Task ListHamletsAsync_BlankWardId_ThrowsArgumentException_WithoutRequest()
    {
        var (gateway, stub) = CreateGateway(_ => JsonResponse(HttpStatusCode.OK, Array.Empty<AddressHamletDto>()));

        await Assert.ThatAsync(
            async () => await gateway.ListHamletsAsync(string.Empty, AddressSubdivisionKind.Street),
            Throws.TypeOf<ArgumentException>());

        Assert.That(stub.Requests, Is.Empty);
    }

    [Test]
    public async Task GetCatalogVersionAsync_CancelledToken_IsObserved()
    {
        var (gateway, _) = CreateGateway(_ => JsonResponse(
            HttpStatusCode.OK,
            new AddressCatalogVersionDto("2026.1", new DateOnly(2026, 1, 1), "GSO", 34, 500, 1200)));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThatAsync(
            async () => await gateway.GetCatalogVersionAsync(cts.Token),
            Throws.InstanceOf<OperationCanceledException>());
    }

    private static (HttpAddressCatalogGateway Gateway, StubHttpMessageHandler Stub) CreateGateway(
        Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var stub = new StubHttpMessageHandler(responder);
        var client = new HttpClient(stub) { BaseAddress = new Uri("http://localhost") };
        return (new HttpAddressCatalogGateway(client), stub);
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, object body) =>
        new(status)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(body, ApiResponseReader.JsonOptions),
                Encoding.UTF8,
                "application/json")
        };

    private static HttpResponseMessage Problem(HttpStatusCode status, string errorCode) =>
        new(status)
        {
            Content = new StringContent(
                $$"""{"title":"Error","status":{{(int)status}},"errorCode":"{{errorCode}}"}""",
                Encoding.UTF8,
                "application/problem+json")
        };
}
