using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Middlewares;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Requests.Addresses;
using RoomToRentRadar.Ports.Contracts.Responses.Addresses;
using RoomToRentRadar.Ports.Inbound.UseCases.Addresses;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>
/// Read-only reference data endpoints for the Vietnam address catalog (BR-ADDR-01..03,
/// <c>docs/erd.md</c> §4.1b, <c>docs/api/openapi.yaml</c> Addresses). Open to guests; every response
/// carries an <c>ETag</c> derived from the seeded catalog version so clients can revalidate cheaply.
/// </summary>
[ApiController]
[Route("api/addresses")]
public sealed class AddressesController : ControllerBase
{
    private const string IfNoneMatchHeaderName = "If-None-Match";

    private readonly IListAddressProvincesUseCase _listProvincesUseCase;
    private readonly IListAddressWardsUseCase _listWardsUseCase;
    private readonly IListAddressHamletsUseCase _listHamletsUseCase;
    private readonly IGetAddressCatalogVersionUseCase _getCatalogVersionUseCase;

    public AddressesController(
        IListAddressProvincesUseCase listProvincesUseCase,
        IListAddressWardsUseCase listWardsUseCase,
        IListAddressHamletsUseCase listHamletsUseCase,
        IGetAddressCatalogVersionUseCase getCatalogVersionUseCase)
    {
        ArgumentNullException.ThrowIfNull(listProvincesUseCase);
        ArgumentNullException.ThrowIfNull(listWardsUseCase);
        ArgumentNullException.ThrowIfNull(listHamletsUseCase);
        ArgumentNullException.ThrowIfNull(getCatalogVersionUseCase);

        _listProvincesUseCase = listProvincesUseCase;
        _listWardsUseCase = listWardsUseCase;
        _listHamletsUseCase = listHamletsUseCase;
        _getCatalogVersionUseCase = getCatalogVersionUseCase;
    }

    /// <summary>Provinces ordered by sortOrder (operationId: listAddressProvinces, BR-ADDR-01..02).</summary>
    [HttpGet("provinces")]
    [AllowAnonymous]
    [ReadOnlyEndpoint]
    [ProducesResponseType(typeof(IReadOnlyList<AddressProvinceDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status304NotModified)]
    public async Task<ActionResult<IReadOnlyList<AddressProvinceDto>>> ListProvinces(
        [FromQuery] bool onlyListingSupported = false,
        CancellationToken ct = default)
    {
        var provinces = await _listProvincesUseCase.ExecuteAsync(
            new ListAddressProvincesQuery(onlyListingSupported),
            ct);

        return await WithCatalogEtagAsync(provinces, ct);
    }

    /// <summary>Wards of a province ordered by sortOrder (operationId: listAddressWards, BR-ADDR-01..03).</summary>
    [HttpGet("wards")]
    [AllowAnonymous]
    [ReadOnlyEndpoint]
    [ProducesResponseType(typeof(IReadOnlyList<AddressWardDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status304NotModified)]
    public async Task<ActionResult<IReadOnlyList<AddressWardDto>>> ListWards(
        [FromQuery] string? provinceId,
        CancellationToken ct = default)
    {
        // A missing/blank provinceId reaches the use case as an empty string so it raises the stable
        // 400 VALIDATION_FAILED instead of a model-binding error (BR-ADDR-03).
        var wards = await _listWardsUseCase.ExecuteAsync(
            new ListAddressWardsQuery(provinceId ?? string.Empty),
            ct);

        return await WithCatalogEtagAsync(wards, ct);
    }

    /// <summary>Hamlets/streets of a ward (operationId: listAddressHamlets, BR-ADDR-01..03).</summary>
    [HttpGet("hamlets")]
    [AllowAnonymous]
    [ReadOnlyEndpoint]
    [ProducesResponseType(typeof(IReadOnlyList<AddressHamletDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status304NotModified)]
    public async Task<ActionResult<IReadOnlyList<AddressHamletDto>>> ListHamlets(
        [FromQuery] string? wardId,
        [FromQuery] AddressSubdivisionKind? kind,
        CancellationToken ct = default)
    {
        // Same as wards: blank wardId becomes 400 VALIDATION_FAILED from the use case; an invalid kind
        // is rejected by model binding through ValidationProblemResponseFactory.
        var hamlets = await _listHamletsUseCase.ExecuteAsync(
            new ListAddressHamletsQuery(wardId ?? string.Empty, kind),
            ct);

        return await WithCatalogEtagAsync(hamlets, ct);
    }

    /// <summary>Seeded catalog version manifest (operationId: getAddressCatalogVersion, BR-ADDR-01).</summary>
    [HttpGet("catalog-version")]
    [AllowAnonymous]
    [ReadOnlyEndpoint]
    [ProducesResponseType(typeof(AddressCatalogVersionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status304NotModified)]
    public async Task<ActionResult<AddressCatalogVersionDto>> GetCatalogVersion(CancellationToken ct = default)
    {
        var catalogVersion = await _getCatalogVersionUseCase.ExecuteAsync(ct);

        return await WithCatalogEtagAsync(catalogVersion, ct);
    }

    /// <summary>
    /// Sets the catalog version as the response <c>ETag</c> and returns 304 when the request's
    /// <c>If-None-Match</c> already matches (strong or weak form), otherwise the payload as 200.
    /// </summary>
    private async Task<ActionResult<T>> WithCatalogEtagAsync<T>(T payload, CancellationToken ct)
    {
        var version = (await _getCatalogVersionUseCase.ExecuteAsync(ct)).Version;
        var etag = $"\"{version}\"";
        Response.Headers.ETag = etag;

        if (IfNoneMatchMatches(etag))
        {
            return StatusCode(StatusCodes.Status304NotModified);
        }

        return Ok(payload);
    }

    private bool IfNoneMatchMatches(string etag)
    {
        if (!Request.Headers.TryGetValue(IfNoneMatchHeaderName, out var values))
        {
            return false;
        }

        foreach (var headerValue in values)
        {
            if (string.IsNullOrEmpty(headerValue))
            {
                continue;
            }

            foreach (var rawToken in headerValue.Split(','))
            {
                var token = rawToken.Trim();
                if (string.Equals(token, etag, StringComparison.Ordinal) ||
                    string.Equals(token, "W/" + etag, StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
