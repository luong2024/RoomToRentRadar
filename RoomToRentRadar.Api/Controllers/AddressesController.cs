using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Helpers;
using RoomToRentRadar.Api.Middlewares;
using RoomToRentRadar.Datastore.Sqlite.Seed;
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
    /// <summary>Reference data changes only with a new seeded catalog version; revalidate via ETag.</summary>
    private const string CatalogCacheControl = "public, max-age=0, must-revalidate";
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
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status304NotModified)]
    public async Task<ActionResult<IReadOnlyList<AddressProvinceDto>>> ListProvinces(
        [FromQuery] bool onlyListingSupported = false,
        CancellationToken ct = default)
    {
        if (TryHandleCatalogNotModified())
        {
            return StatusCode(StatusCodes.Status304NotModified);
        }

        var provinces = await _listProvincesUseCase.ExecuteAsync(
            new ListAddressProvincesQuery(onlyListingSupported),
            ct);

        return Ok(provinces);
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
        if (TryHandleCatalogNotModified())
        {
            return StatusCode(StatusCodes.Status304NotModified);
        }

        // A missing/blank provinceId reaches the use case as an empty string so it raises the stable
        // 400 VALIDATION_FAILED instead of a model-binding error (BR-ADDR-03).
        var wards = await _listWardsUseCase.ExecuteAsync(
            new ListAddressWardsQuery(provinceId ?? string.Empty),
            ct);

        return Ok(wards);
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
        if (TryHandleCatalogNotModified())
        {
            return StatusCode(StatusCodes.Status304NotModified);
        }

        // Same as wards: blank wardId becomes 400 VALIDATION_FAILED from the use case; an invalid kind
        // is rejected by model binding through ValidationProblemResponseFactory.
        var hamlets = await _listHamletsUseCase.ExecuteAsync(
            new ListAddressHamletsQuery(wardId ?? string.Empty, kind),
            ct);

        return Ok(hamlets);
    }

    /// <summary>Seeded catalog version manifest (operationId: getAddressCatalogVersion, BR-ADDR-01).</summary>
    [HttpGet("catalog-version")]
    [AllowAnonymous]
    [ReadOnlyEndpoint]
    [ProducesResponseType(typeof(AddressCatalogVersionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status304NotModified)]
    public async Task<ActionResult<AddressCatalogVersionDto>> GetCatalogVersion(CancellationToken ct = default)
    {
        if (TryHandleCatalogNotModified())
        {
            return StatusCode(StatusCodes.Status304NotModified);
        }

        var catalogVersion = await _getCatalogVersionUseCase.ExecuteAsync(ct);

        return Ok(catalogVersion);
    }

    /// <summary>
    /// Sets the seeded catalog version as the response <c>ETag</c> (plus a revalidating
    /// <c>Cache-Control</c>) and answers <c>304</c> before any database work when the request's
    /// <c>If-None-Match</c> already matches (ADR-012 §6).
    /// </summary>
    private bool TryHandleCatalogNotModified()
    {
        var etag = $"\"{AddressCatalogSeedData.CatalogVersion}\"";
        Response.Headers.ETag = etag;
        Response.Headers.CacheControl = CatalogCacheControl;

        return EtagHelper.MatchesIfNoneMatch(Request, etag);
    }
}
