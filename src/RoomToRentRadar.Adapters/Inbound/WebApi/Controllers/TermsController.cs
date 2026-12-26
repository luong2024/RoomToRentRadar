using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Adapters.Inbound.WebApi.RateLimiting;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Inbound;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Controllers;

[ApiController]
[Route("api/v1")]
[EnableRateLimiting(RateLimitingPolicies.Terms)]
public sealed class TermsController : ControllerBase
{
    private readonly IGetCurrentTermsUseCase _getCurrentTermsUseCase;
    private readonly IGetMyTermsStatusUseCase _getMyTermsStatusUseCase;
    private readonly IAcceptTermsUseCase _acceptTermsUseCase;

    public TermsController(
        IGetCurrentTermsUseCase getCurrentTermsUseCase,
        IGetMyTermsStatusUseCase getMyTermsStatusUseCase,
        IAcceptTermsUseCase acceptTermsUseCase)
    {
        _getCurrentTermsUseCase = getCurrentTermsUseCase;
        _getMyTermsStatusUseCase = getMyTermsStatusUseCase;
        _acceptTermsUseCase = acceptTermsUseCase;
    }

    [HttpGet("terms/current")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(CurrentLegalDocumentsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public ActionResult<CurrentLegalDocumentsResponse> GetCurrentTerms()
    {
        var dto = _getCurrentTermsUseCase.Execute();
        return Ok(new CurrentLegalDocumentsResponse(
            Terms: MapDocument(dto.Terms),
            Privacy: MapDocument(dto.Privacy)));
    }

    [HttpGet("auth/terms/status")]
    [Authorize]
    [ProducesResponseType(typeof(TermsStatusResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<TermsStatusResponse>> GetMyTermsStatus(CancellationToken cancellationToken)
    {
        if (!TryGetAuthenticatedUserId(User, out var userId))
        {
            return Unauthorized();
        }

        var status = await _getMyTermsStatusUseCase.ExecuteAsync(userId, cancellationToken);
        return Ok(MapStatus(status));
    }

    [HttpPost("auth/terms/accept")]
    [Authorize]
    [ProducesResponseType(typeof(AcceptTermsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<AcceptTermsResponse>> AcceptTerms(
        [FromBody] AcceptTermsRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetAuthenticatedUserId(User, out var userId))
        {
            return Unauthorized();
        }

        var result = await _acceptTermsUseCase.ExecuteAsync(
            new AcceptTermsCommand(
                UserId: userId,
                TermsAccepted: request.TermsAccepted,
                TermsVersion: request.TermsVersion,
                PrivacyAccepted: request.PrivacyAccepted,
                PrivacyVersion: request.PrivacyVersion,
                TermsDocumentHash: request.TermsDocumentHash,
                PrivacyDocumentHash: request.PrivacyDocumentHash),
            cancellationToken);

        return Ok(new AcceptTermsResponse(
            Status: MapStatus(result.Status),
            Recorded: result.Recorded.Select(r => new TermsAcceptanceResponse(
                UserId: r.UserId,
                DocumentType: r.DocumentType,
                Version: r.Version,
                AcceptedAtUtc: r.AcceptedAtUtc,
                Source: r.Source)).ToList()));
    }

    private static bool TryGetAuthenticatedUserId(ClaimsPrincipal principal, out Guid userId)
    {
        var raw = principal.FindFirstValue(ClaimTypes.NameIdentifier)
                  ?? principal.FindFirstValue("sub");
        return Guid.TryParse(raw, out userId) && userId != Guid.Empty;
    }

    private static LegalDocumentResponse MapDocument(LegalDocumentDto dto) =>
        new(
            DocumentType: dto.DocumentType,
            Version: dto.Version,
            EffectiveAtUtc: dto.EffectiveAtUtc,
            Title: dto.Title,
            Summary: dto.Summary,
            Content: dto.Content,
            Url: dto.Url,
            DocumentHash: dto.DocumentHash);

    private static TermsStatusResponse MapStatus(TermsStatusResult status) =>
        new(
            UserId: status.UserId,
            CurrentTermsVersion: status.CurrentTermsVersion,
            AcceptedTermsVersion: status.AcceptedTermsVersion,
            TermsAcceptedAtUtc: status.TermsAcceptedAtUtc,
            RequiresTermsAcceptance: status.RequiresTermsAcceptance,
            CurrentPrivacyVersion: status.CurrentPrivacyVersion,
            AcceptedPrivacyVersion: status.AcceptedPrivacyVersion,
            PrivacyAcceptedAtUtc: status.PrivacyAcceptedAtUtc,
            RequiresPrivacyAcceptance: status.RequiresPrivacyAcceptance,
            RequiresLegalAcceptance: status.RequiresLegalAcceptance);
}
