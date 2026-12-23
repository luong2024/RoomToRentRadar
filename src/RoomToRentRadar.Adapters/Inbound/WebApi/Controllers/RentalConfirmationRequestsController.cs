using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RoomToRentRadar.Adapters.Inbound.WebApi.Authorization;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Adapters.Inbound.WebApi.RateLimiting;
using RoomToRentRadar.Adapters.Outbound.Storage;
using RoomToRentRadar.Application.UseCases.RentalConfirmations;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Controllers;

[ApiController]
[Route("api/v1/rental-confirmation-requests")]
[Authorize(Policy = AuthorizationPolicies.StudentOnly)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class RentalConfirmationRequestsController(RentalConfirmationService service) : ControllerBase
{
    private const long MaxRequestBytes = RentalConfirmationService.MaxContractBytes + 64 * 1024;

    [HttpPost]
    [EnableRateLimiting(RateLimitingPolicies.RentalConfirmations)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes, ValueCountLimit = 12, ValueLengthLimit = 1024)]
    public async Task<IActionResult> Submit(CancellationToken cancellationToken)
    {
        var userId = GetUserId();
        var (key, roomId, date, _, upload) = await ReadSubmissionAsync(false, cancellationToken);
        var result = await service.SubmitAsync(userId, null, key, roomId, date, null, upload, cancellationToken);
        return CreatedAtAction(nameof(Get), new { requestId = result.RequestId }, RentalConfirmationResponse.From(result));
    }

    [HttpGet]
    public async Task<ActionResult<RentalConfirmationPageResponse>> List(
        [FromQuery] string? limit, [FromQuery] string? cursor, CancellationToken cancellationToken)
    {
        var userId = GetUserId();
        var pageSize = limit is null ? 20 : ReadPositiveInt(limit, "limit");
        var page = await service.ListAsync(userId, pageSize, cursor, cancellationToken);
        return new RentalConfirmationPageResponse(page.Items.Select(RentalConfirmationResponse.From).ToArray(), page.NextCursor);
    }

    [HttpGet("{requestId:guid}")]
    public async Task<ActionResult<RentalConfirmationResponse>> Get(Guid requestId, CancellationToken cancellationToken) =>
        RentalConfirmationResponse.From((await service.FindAsync(GetUserId(), requestId, cancellationToken)).Request);

    [HttpPost("{requestId:guid}/resubmit")]
    [EnableRateLimiting(RateLimitingPolicies.RentalConfirmations)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes, ValueCountLimit = 12, ValueLengthLimit = 1024)]
    public async Task<ActionResult<RentalConfirmationResponse>> Resubmit(Guid requestId, CancellationToken cancellationToken)
    {
        var userId = GetUserId();
        await service.FindAsync(userId, requestId, cancellationToken);
        var (key, roomId, date, version, upload) = await ReadSubmissionAsync(true, cancellationToken);
        var result = await service.SubmitAsync(userId, requestId, key, roomId, date, version, upload, cancellationToken);
        return RentalConfirmationResponse.From(result);
    }

    [HttpGet("{requestId:guid}/contract")]
    public async Task<IActionResult> Download(Guid requestId, CancellationToken cancellationToken)
    {
        var (content, mediaType) = await service.OpenContractAsync(GetUserId(), requestId, cancellationToken);
        var extension = mediaType switch { "application/pdf" => "pdf", "image/png" => "png", _ => "jpg" };
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(content, mediaType, $"contract.{extension}");
    }

    [HttpGet("submissions/{key:guid}")]
    public async Task<IActionResult> GetSubmission(Guid key, [FromQuery] Guid? requestId, CancellationToken cancellationToken)
    {
        var result = await service.FindSubmissionResultAsync(GetUserId(), requestId, key, cancellationToken);
        return result is null ? NotFound() : Ok(RentalConfirmationResponse.From(result));
    }

    [HttpPost("submissions/{key:guid}/close")]
    [EnableRateLimiting(RateLimitingPolicies.RentalConfirmations)]
    public async Task<IActionResult> CloseSubmission(Guid key, [FromQuery] Guid? requestId, CancellationToken cancellationToken)
    {
        if (key == Guid.Empty)
            return BadRequest();
        var result = await service.CloseSubmissionAsync(GetUserId(), requestId, key, cancellationToken);
        return result is null ? NoContent() : Ok(RentalConfirmationResponse.From(result));
    }

    private Guid GetUserId()
    {
        var claim = User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(claim, out var userId) || userId == Guid.Empty)
            throw new RentalConfirmationException(401, "invalid_session");
        return userId;
    }

    private async Task<(Guid Key, string? RoomId, DateOnly? Date, int? Version, RentalContractUpload? Upload)>
        ReadSubmissionAsync(bool resubmit, CancellationToken cancellationToken)
    {
        var keys = Request.Headers["Idempotency-Key"];
        if (keys.Count != 1 || !Guid.TryParse(keys[0], out var key) || key == Guid.Empty)
            throw new RentalConfirmationException(400, "invalid_idempotency_key", "idempotencyKey");
        if (Request.ContentLength > MaxRequestBytes)
            throw new RentalConfirmationException(413, "file_too_large", "contract");

        IFormCollection form;
        try
        {
            form = await Request.ReadFormAsync(cancellationToken);
        }
        catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            throw new RentalConfirmationException(413, "file_too_large", "contract");
        }
        catch (InvalidDataException)
        {
            throw new RentalConfirmationException(400, "invalid_multipart", "contract");
        }

        var roomId = ReadSingle(form, "roomId");
        var rawDate = ReadSingle(form, "moveInDate");
        DateOnly? date = null;
        if (rawDate is not null)
        {
            if (!DateOnly.TryParseExact(rawDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                throw new RentalConfirmationException(400, "invalid_date", "moveInDate");
            date = parsed;
        }
        int? version = resubmit ? ReadPositiveInt(ReadSingle(form, "expectedSubmissionVersion"), "expectedSubmissionVersion") : null;

        if (form.Files.Count == 0)
            return (key, roomId, date, version, null);
        if (form.Files.Count != 1 || form.Files[0].Name != "contract")
            throw new RentalConfirmationException(400, "single_file_required", "contract");
        var file = form.Files[0];
        if (file.Length <= 0)
            throw new RentalConfirmationException(400, "required", "contract");
        if (file.Length > RentalConfirmationService.MaxContractBytes)
            throw new RentalConfirmationException(413, "file_too_large", "contract");

        var bytes = new byte[(int)file.Length];
        await using var stream = file.OpenReadStream();
        try
        {
            await stream.ReadExactlyAsync(bytes, cancellationToken);
        }
        catch (IOException)
        {
            throw new RentalConfirmationException(400, "unreadable_file", "contract");
        }
        var mediaType = RentalContractValidator.Validate(file.ContentType, bytes, cancellationToken);
        return (key, roomId, date, version, new RentalContractUpload(mediaType, bytes));
    }

    private static string? ReadSingle(IFormCollection form, string field)
    {
        if (!form.TryGetValue(field, out var values))
            return null;
        if (values.Count != 1)
            throw new RentalConfirmationException(400, "single_value_required", field);
        return values[0] ?? string.Empty;
    }

    private static int ReadPositiveInt(string? value, string field)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var result) || result <= 0)
            throw new RentalConfirmationException(400, value is null ? "required" : "invalid_number", field);
        return result;
    }
}
