using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Adapters.Inbound.WebApi.Authorization;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.RentalConfirmations;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Controllers;

[ApiController]
[Route("api/v1/landlord/rental-confirmation-requests")]
[Authorize(Policy = AuthorizationPolicies.LandlordOnly)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class RentalReviewController(RentalReviewService service, IUserProfileRepository profiles) : ControllerBase
{
    [HttpGet]
    public async Task<RentalWorkspacePage<RentalReviewResponse>> List([FromQuery] string? cursor, CancellationToken token)
    {
        var page = await service.ListAsync(RentalActor.Id(User), cursor, token);
        return new(page.Items.Select(item => RentalReviewResponse.From(item.Request)).ToArray(), page.NextCursor);
    }

    [HttpGet("{requestId:guid}")]
    public async Task<RentalReviewResponse> Get(Guid requestId, CancellationToken token)
    {
        var stored = await service.FindAsync(RentalActor.Id(User), requestId, token);
        var profile = await profiles.GetByUserIdAsync(stored.Request.UserId, token);
        return RentalReviewResponse.From(stored.Request, profile?.FullName);
    }

    [HttpPost("{requestId:guid}/decision")]
    public async Task<RentalReviewResponse> Decide(Guid requestId, RentalDecisionInput input, CancellationToken token) =>
        RentalReviewResponse.From(await service.DecideAsync(RentalActor.Id(User), requestId,
            input.ExpectedSubmissionVersion, input.Decision, input.Reason, token));

    [HttpGet("{requestId:guid}/contract")]
    public async Task<IActionResult> ViewContract(Guid requestId, [FromQuery] int expectedSubmissionVersion, CancellationToken token)
    {
        var (stream, mediaType) = await service.OpenContractAsync(RentalActor.Id(User), requestId, expectedSubmissionVersion, token);
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(stream, mediaType);
    }
}

[ApiController]
[Route("api/v1/notifications")]
[Authorize(Roles = AuthorizationPolicies.Roles.Student + "," + AuthorizationPolicies.Roles.Landlord)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class RentalInboxController(RentalReviewService service) : ControllerBase
{
    private bool IsLandlord => User.IsInRole(AuthorizationPolicies.Roles.Landlord);

    [HttpGet]
    public Task<RentalWorkspacePage<RentalInboxItem>> List([FromQuery] string? cursor, CancellationToken token) =>
        service.ListInboxAsync(RentalActor.Id(User), IsLandlord, cursor, token);

    [HttpGet("unread-count")]
    public async Task<IActionResult> Count(CancellationToken token) =>
        Ok(new { count = await service.CountUnreadAsync(RentalActor.Id(User), IsLandlord, token) });

    [HttpPut("{id}/read")]
    public async Task<IActionResult> MarkRead(string id, CancellationToken token)
    {
        await service.MarkReadAsync(RentalActor.Id(User), IsLandlord, id, token);
        return NoContent();
    }
}

internal static class RentalActor
{
    public static Guid Id(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue("sub") ?? user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) && id != Guid.Empty
            ? id : throw new RentalConfirmationException(401, "invalid_session");
}
