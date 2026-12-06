using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RoomToRentRadar.Api.Configuration;
using RoomToRentRadar.Api.Features.Auth;
using RoomToRentRadar.Ports.Inbound;
using RoomToRentRadar.Ports.Models.Payments;
using RoomToRentRadar.Shared.Payments;

namespace RoomToRentRadar.Api.Features.Payments;

[ApiController]
[Authorize]
[Route("api/v1/bookings")]
public sealed class BookingsController(
    IBookingPaymentsUseCase bookingPaymentsUseCase,
    IHostEnvironment hostEnvironment) : ControllerBase
{
    [HttpPost]
    [EnableRateLimiting(PaymentsRateLimitPolicy.Name)]
    [ProducesResponseType(typeof(DepositCheckoutDto), StatusCodes.Status201Created, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<ActionResult<DepositCheckoutDto>> CreateBooking(
        [FromBody] CreateBookingRequest request,
        CancellationToken cancellationToken)
    {
        if (request.ListingId == Guid.Empty)
        {
            return this.ToProblemResult(PaymentProblemFactory.InvalidListingIdProblem());
        }

        var result = await bookingPaymentsUseCase.CreateBookingAsync(
            User.GetUserId(),
            request.ListingId,
            HttpContext.Connection.RemoteIpAddress?.ToString() ?? string.Empty,
            cancellationToken);

        if (result.Outcome != CreateBookingOutcome.Created)
        {
            return this.ToProblemResult(PaymentProblemFactory.CreateFailureProblem(result.Outcome));
        }

        var checkout = result.Checkout!;
        return Created($"/api/v1/bookings/{checkout.BookingId}", checkout);
    }

    [HttpPost("{id:guid}/checkout")]
    [EnableRateLimiting(PaymentsRateLimitPolicy.Name)]
    [ProducesResponseType(typeof(DepositCheckoutDto), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<ActionResult<DepositCheckoutDto>> ResumeCheckout(
        Guid id,
        CancellationToken cancellationToken)
    {
        var result = await bookingPaymentsUseCase.ResumeCheckoutAsync(
            User.GetUserId(),
            id,
            cancellationToken);

        return result.Outcome == ResumeBookingCheckoutOutcome.Ready
            ? Ok(result.Checkout!)
            : this.ToProblemResult(PaymentProblemFactory.ResumeFailureProblem(result.Outcome));
    }

    /// <summary>Cancels the renter's owned pending-payment or deposited booking and releases the listing hold immediately.</summary>
    [HttpPost("{id:guid}/cancel")]
    [EnableRateLimiting(PaymentsRateLimitPolicy.Name)]
    [ProducesResponseType(typeof(BookingDetailDto), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    public async Task<ActionResult<BookingDetailDto>> CancelBooking(
        Guid id,
        CancellationToken cancellationToken)
    {
        var result = await bookingPaymentsUseCase.CancelBookingAsync(
            User.GetUserId(),
            id,
            cancellationToken);

        return result.Outcome switch
        {
            CancelBookingOutcome.Cancelled => Ok(result.Booking!),
            CancelBookingOutcome.BookingNotFound =>
                this.ToProblemResult(PaymentProblemFactory.BookingNotFoundProblem()),
            CancelBookingOutcome.CancellationNotAllowed =>
                this.ToProblemResult(PaymentProblemFactory.PendingBookingCancellationNotAllowedProblem()),
            _ => throw new ArgumentOutOfRangeException(nameof(result.Outcome), result.Outcome, null)
        };
    }

    /// <summary>Simulates a deposit after an explicit Pay action, in Development only.</summary>
    [HttpPost("demo")]
    [EnableRateLimiting(PaymentsRateLimitPolicy.Name)]
    [ProducesResponseType(typeof(DepositCheckoutDto), StatusCodes.Status201Created, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    public async Task<ActionResult<DepositCheckoutDto>> CreateDemoBooking(
        [FromBody] CreateBookingRequest request,
        CancellationToken cancellationToken)
    {
        if (!hostEnvironment.IsDevelopment())
        {
            return NotFound();
        }

        if (request.ListingId == Guid.Empty)
        {
            return this.ToProblemResult(PaymentProblemFactory.InvalidListingIdProblem());
        }

        var result = await bookingPaymentsUseCase.CreateDemoBookingAsync(
            User.GetUserId(),
            request.ListingId,
            cancellationToken);

        if (result.Outcome != CreateBookingOutcome.Created)
        {
            return this.ToProblemResult(PaymentProblemFactory.CreateFailureProblem(result.Outcome));
        }

        var checkout = result.Checkout!;
        return Created($"/api/v1/bookings/{checkout.BookingId}", checkout);
    }

    /// <summary>Cancels and simulates a refund for the renter's demo deposit, in Development only.</summary>
    [HttpPost("demo/{id:guid}/cancel")]
    [EnableRateLimiting(PaymentsRateLimitPolicy.Name)]
    [ProducesResponseType(typeof(BookingDetailDto), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    public async Task<ActionResult<BookingDetailDto>> CancelDemoBooking(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (!hostEnvironment.IsDevelopment())
        {
            return NotFound();
        }

        var result = await bookingPaymentsUseCase.CancelDemoBookingAsync(User.GetUserId(), id, cancellationToken);
        return result.Outcome switch
        {
            CancelDemoBookingOutcome.Cancelled => Ok(result.Booking!),
            CancelDemoBookingOutcome.BookingNotFound =>
                this.ToProblemResult(PaymentProblemFactory.BookingNotFoundProblem()),
            CancelDemoBookingOutcome.CancellationNotAllowed =>
                this.ToProblemResult(PaymentProblemFactory.BookingCancellationNotAllowedProblem()),
            _ => throw new ArgumentOutOfRangeException(nameof(result.Outcome), result.Outcome, null)
        };
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<BookingDetailDto>), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<ActionResult<IReadOnlyList<BookingDetailDto>>> GetBookings(
        CancellationToken cancellationToken)
        => Ok(await bookingPaymentsUseCase.GetBookingsAsync(User.GetUserId(), cancellationToken));

    [HttpGet("{id:guid}")]
    [EnableRateLimiting(PaymentsReadRateLimitPolicy.Name)]
    [ProducesResponseType(typeof(BookingDetailDto), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    public async Task<ActionResult<BookingDetailDto>> GetBooking(
        Guid id,
        CancellationToken cancellationToken)
    {
        var booking = await bookingPaymentsUseCase.GetBookingAsync(
            User.GetUserId(),
            id,
            cancellationToken);
        return booking is null
            ? this.ToProblemResult(PaymentProblemFactory.BookingNotFoundProblem())
            : Ok(booking);
    }
}
