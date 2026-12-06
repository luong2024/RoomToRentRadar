using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Ports.Models.Payments;

namespace RoomToRentRadar.Api.Features.Payments;

public static class PaymentProblemFactory
{
    public const string InvalidListingId = "invalid_listing_id";
    public const string RateLimited = "payment_rate_limited";
    public const string CallbackRejected = "invalid_payment_callback";
    public const string InvalidCallbackSecret = "invalid_payment_secret";
    public const string InvalidCallbackPayload = "invalid_payment_payload";

    public static ProblemDetails InvalidListingIdProblem()
    {
        var problem = new ProblemDetails
        {
            Type = "https://tools.ietf.org/html/rfc9110#section-15.5.1",
            Status = StatusCodes.Status400BadRequest,
            Title = "Invalid booking request",
            Detail = "listing_id must be a non-empty identifier."
        };
        problem.Extensions["code"] = InvalidListingId;
        problem.Extensions["field"] = "listing_id";
        return problem;
    }

    public static ProblemDetails CreateFailureProblem(CreateBookingOutcome outcome) => outcome switch
    {
        CreateBookingOutcome.ListingNotFound => Problem(
            StatusCodes.Status404NotFound,
            "https://tools.ietf.org/html/rfc9110#section-15.5.5",
            "Listing not found",
            "No listing exists with the requested identifier.",
            PaymentErrorCodes.ListingNotFound),
        CreateBookingOutcome.ListingUnavailable => Problem(
            StatusCodes.Status409Conflict,
            "https://tools.ietf.org/html/rfc9110#section-15.5.10",
            "Listing not available",
            "The listing is not published and cannot be reserved with a deposit.",
            PaymentErrorCodes.ListingNotAvailable),
        CreateBookingOutcome.DepositNotAvailable => Problem(
            StatusCodes.Status409Conflict,
            "https://tools.ietf.org/html/rfc9110#section-15.5.10",
            "Deposit not available",
            "The listing does not require a deposit.",
            PaymentErrorCodes.DepositNotAvailable),
        CreateBookingOutcome.SelfBookingNotAllowed => Problem(
            StatusCodes.Status422UnprocessableEntity,
            "https://tools.ietf.org/html/rfc9110#section-15.5.21",
            "Self booking not allowed",
            "You cannot reserve your own listing.",
            PaymentErrorCodes.SelfBookingNotAllowed),
        CreateBookingOutcome.ActiveBookingExists => Problem(
            StatusCodes.Status409Conflict,
            "https://tools.ietf.org/html/rfc9110#section-15.5.10",
            "Active booking exists",
            "You already have an active deposit booking for this listing.",
            PaymentErrorCodes.ActiveBookingExists),
        CreateBookingOutcome.ListingAlreadyReserved => Problem(
            StatusCodes.Status409Conflict,
            "https://tools.ietf.org/html/rfc9110#section-15.5.10",
            "Listing already reserved",
            "Another renter is currently holding this listing with a deposit.",
            PaymentErrorCodes.ListingAlreadyReserved),
        CreateBookingOutcome.PaymentUnavailable => Problem(
            StatusCodes.Status503ServiceUnavailable,
            "https://tools.ietf.org/html/rfc9110#section-15.6.4",
            "Payment provider unavailable",
            "The SePay merchant credentials are not configured on this server.",
            PaymentErrorCodes.PaymentProviderUnavailable),
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null)
    };

    public static ProblemDetails BookingNotFoundProblem()
    {
        var problem = new ProblemDetails
        {
            Type = "https://tools.ietf.org/html/rfc9110#section-15.5.5",
            Status = StatusCodes.Status404NotFound,
            Title = "Booking not found",
            Detail = "No booking of the current user exists with the requested identifier."
        };
        problem.Extensions["code"] = PaymentErrorCodes.BookingNotFound;
        return problem;
    }

    public static ProblemDetails BookingCancellationNotAllowedProblem() => Problem(
        StatusCodes.Status409Conflict,
        "https://tools.ietf.org/html/rfc9110#section-15.5.10",
        "Booking cancellation not allowed",
        "Only a deposited demo booking with a succeeded simulated payment can be cancelled and refunded.",
        PaymentErrorCodes.BookingCancellationNotAllowed);

    public static ProblemDetails PendingBookingCancellationNotAllowedProblem() => Problem(
        StatusCodes.Status409Conflict,
        "https://tools.ietf.org/html/rfc9110#section-15.5.10",
        "Booking cancellation not allowed",
        "Only an active pending or deposited booking can be cancelled.",
        PaymentErrorCodes.BookingCancellationNotAllowed);

    public static ProblemDetails ResumeFailureProblem(ResumeBookingCheckoutOutcome outcome) => outcome switch
    {
        ResumeBookingCheckoutOutcome.BookingNotFound => BookingNotFoundProblem(),
        ResumeBookingCheckoutOutcome.BookingNotPayable => Problem(
            StatusCodes.Status409Conflict,
            "https://tools.ietf.org/html/rfc9110#section-15.5.10",
            "Booking not payable",
            "Only a booking with a pending payment can resume checkout.",
            PaymentErrorCodes.BookingNotPayable),
        ResumeBookingCheckoutOutcome.BookingExpired => Problem(
            StatusCodes.Status409Conflict,
            "https://tools.ietf.org/html/rfc9110#section-15.5.10",
            "Booking expired",
            "The deposit hold for this booking has expired.",
            PaymentErrorCodes.BookingExpired),
        ResumeBookingCheckoutOutcome.PaymentUnavailable => Problem(
            StatusCodes.Status503ServiceUnavailable,
            "https://tools.ietf.org/html/rfc9110#section-15.6.4",
            "Payment provider unavailable",
            "The SePay merchant credentials are not configured on this server.",
            PaymentErrorCodes.PaymentProviderUnavailable),
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null)
    };

    public static ProblemDetails InsecureCallbackProblem()
    {
        var problem = new ProblemDetails
        {
            Type = "https://tools.ietf.org/html/rfc9110#section-15.5.1",
            Status = StatusCodes.Status400BadRequest,
            Title = "Callback rejected",
            Detail = "Payment callbacks are only accepted over HTTPS."
        };
        problem.Extensions["code"] = CallbackRejected;
        return problem;
    }

    public static ProblemDetails InvalidIpnSecretProblem() => Problem(
        StatusCodes.Status401Unauthorized,
        "https://tools.ietf.org/html/rfc9110#section-15.5.2",
        "Unauthorized webhook",
        "The X-Secret-Key header is missing or invalid.",
        InvalidCallbackSecret);

    public static ProblemDetails InvalidIpnPayloadProblem() => Problem(
        StatusCodes.Status400BadRequest,
        "https://tools.ietf.org/html/rfc9110#section-15.5.1",
        "Invalid webhook payload",
        "The SePay IPN JSON body is malformed or missing required fields.",
        InvalidCallbackPayload);

    public static ProblemDetails RateLimitedProblem()
    {
        var problem = new ProblemDetails
        {
            Type = "https://tools.ietf.org/html/rfc6585#section-4",
            Status = StatusCodes.Status429TooManyRequests,
            Title = "Too many payment requests",
            Detail = "Deposit checkout requests are limited per user. Retry after a short delay."
        };
        problem.Extensions["code"] = RateLimited;
        return problem;
    }

    private static ProblemDetails Problem(
        int status,
        string type,
        string title,
        string detail,
        string code)
    {
        var problem = new ProblemDetails
        {
            Type = type,
            Status = status,
            Title = title,
            Detail = detail
        };
        problem.Extensions["code"] = code;
        return problem;
    }
}
