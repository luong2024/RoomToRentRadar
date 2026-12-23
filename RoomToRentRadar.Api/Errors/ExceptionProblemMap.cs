using Microsoft.AspNetCore.Http;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;

namespace RoomToRentRadar.Api.Errors;

public sealed record ProblemMapping(int Status, string Title, string ErrorCode);

public static class ExceptionProblemMap
{
    public static ProblemMapping InternalError { get; } =
        new(StatusCodes.Status500InternalServerError, "Internal Server Error", ProblemCodes.InternalError);

    public static ProblemMapping? Resolve(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception switch
        {
            DomainValidationException { ErrorCode: ProblemCodes.DuplicateRoom } =>
                new(StatusCodes.Status409Conflict, "Conflict", ProblemCodes.DuplicateRoom),

            DomainValidationException { ErrorCode: { } errorCode } =>
                new(StatusCodes.Status400BadRequest, "Validation Error", errorCode),

            DomainValidationException =>
                new(StatusCodes.Status400BadRequest, "Validation Error", ProblemCodes.ValidationFailed),

            InvalidCredentialsException =>
                new(StatusCodes.Status401Unauthorized, "Authentication Failed", ProblemCodes.InvalidCredentials),

            InvalidTokenException =>
                new(StatusCodes.Status401Unauthorized, "Authentication Failed", ProblemCodes.InvalidToken),

            AccountLockedException =>
                new(StatusCodes.Status403Forbidden, "Account Locked", ProblemCodes.AccountLocked),

            InvalidVerificationCodeException =>
                new(StatusCodes.Status400BadRequest, "Invalid Verification Code", ProblemCodes.InvalidVerificationCode),

            VerificationCodeExpiredException =>
                new(StatusCodes.Status400BadRequest, "Verification Code Expired", ProblemCodes.VerificationCodeExpired),

            VerificationTooManyAttemptsException =>
                new(StatusCodes.Status400BadRequest, "Too Many Verification Attempts", ProblemCodes.VerificationTooManyAttempts),

            VerificationCooldownException =>
                new(StatusCodes.Status429TooManyRequests, "Too Many Requests", ProblemCodes.VerificationCooldown),

            EmailDeliveryException =>
                new(StatusCodes.Status503ServiceUnavailable, "Email Delivery Failed", ProblemCodes.EmailDeliveryFailed),

            ForbiddenRoleException =>
                new(StatusCodes.Status403Forbidden, "Access Forbidden", ProblemCodes.ForbiddenRole),

            LandlordNotApprovedException =>
                new(StatusCodes.Status403Forbidden, "Access Forbidden", ProblemCodes.LandlordNotApproved),

            UserNotFoundException =>
                new(StatusCodes.Status404NotFound, "Not Found", ProblemCodes.NotFound),

            EntityNotFoundException entityNotFound =>
                new(StatusCodes.Status404NotFound, "Not Found", entityNotFound.ErrorCode),

            DuplicateEmailException =>
                new(StatusCodes.Status409Conflict, "Conflict", ProblemCodes.EmailTaken),

            ConcurrencyConflictException =>
                new(StatusCodes.Status409Conflict, "Conflict", ProblemCodes.ConcurrencyConflict),

            InvalidStateTransitionException stateTransition =>
                new(StatusCodes.Status409Conflict, "Conflict", stateTransition.ErrorCode ?? ProblemCodes.InvalidStateTransition),

            LimitExceededException limitExceeded =>
                new(StatusCodes.Status409Conflict, "Conflict", limitExceeded.ErrorCode ?? ProblemCodes.LimitExceeded),

            IfMatchRequiredException =>
                new(StatusCodes.Status428PreconditionRequired, "Precondition Required", ProblemCodes.IfMatchRequired),

            EtagMismatchException =>
                new(StatusCodes.Status412PreconditionFailed, "Precondition Failed", ProblemCodes.EtagMismatch),

            FileTooLargeException =>
                new(StatusCodes.Status413PayloadTooLarge, "Payload Too Large", ProblemCodes.FileTooLarge),

            UnsupportedMediaTypeException =>
                new(StatusCodes.Status415UnsupportedMediaType, "Unsupported Media Type", ProblemCodes.UnsupportedMediaType),

            AlreadyReportedException =>
                new(StatusCodes.Status409Conflict, "Conflict", ProblemCodes.AlreadyReported),

            RateLimitExceededException =>
                new(StatusCodes.Status429TooManyRequests, "Too Many Requests", ProblemCodes.RateLimited),

            AiToolForbiddenException =>
                new(StatusCodes.Status403Forbidden, "AI Action Forbidden", ProblemCodes.AiToolForbidden),

            AiActionNotFoundException =>
                new(StatusCodes.Status404NotFound, "AI Action Not Found", ProblemCodes.AiActionNotFound),

            AiActionAlreadyResolvedException =>
                new(StatusCodes.Status409Conflict, "AI Action Already Resolved", ProblemCodes.AiActionAlreadyResolved),

            AiActionExpiredException =>
                new(StatusCodes.Status410Gone, "AI Action Expired", ProblemCodes.AiActionExpired),

            AiQuotaExceededException =>
                new(StatusCodes.Status429TooManyRequests, "AI Quota Exceeded", ProblemCodes.AiQuotaExceeded),

            AiProviderUnavailableException =>
                new(StatusCodes.Status503ServiceUnavailable, "AI Provider Unavailable", ProblemCodes.AiProviderUnavailable),

            PaymentConflictException paymentConflict =>
                new(StatusCodes.Status409Conflict, "Conflict", paymentConflict.ErrorCode ?? ProblemCodes.PaymentInvalidState),

            PaymentNotAllowedException =>
                new(StatusCodes.Status403Forbidden, "Payment Not Allowed", ProblemCodes.PaymentNotAllowed),

            PaymentLaunchTokenInvalidException =>
                new(StatusCodes.Status404NotFound, "Not Found", ProblemCodes.PaymentLaunchTokenInvalid),

            PaymentProviderUnavailableException =>
                new(StatusCodes.Status503ServiceUnavailable, "Payment Provider Unavailable", ProblemCodes.PaymentProviderUnavailable),

            _ => null
        };
    }
}