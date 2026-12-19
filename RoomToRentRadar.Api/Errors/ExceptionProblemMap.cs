// ADR-012, system-architecture 7.2: single exception -> (status, errorCode, title) table. A rule not in the docs does not exist.
using Microsoft.AspNetCore.Http;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;

namespace RoomToRentRadar.Api.Errors;

public sealed record ProblemMapping(int Status, string Title, string ErrorCode);

public static class ExceptionProblemMap
{
    // R15
    public static ProblemMapping InternalError { get; } =
        new(StatusCodes.Status500InternalServerError, "Internal Server Error", ProblemCodes.InternalError);

    public static ProblemMapping? Resolve(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception switch
        {
            // R1: duplicate room is a conflict, not a generic validation 400.
            DomainValidationException { ErrorCode: ProblemCodes.DuplicateRoom } =>
                new(StatusCodes.Status409Conflict, "Conflict", ProblemCodes.DuplicateRoom),

            // R2
            DomainValidationException { ErrorCode: { } errorCode } =>
                new(StatusCodes.Status400BadRequest, "Validation Error", errorCode),

            // R3
            DomainValidationException =>
                new(StatusCodes.Status400BadRequest, "Validation Error", ProblemCodes.ValidationFailed),

            // R4
            InvalidCredentialsException =>
                new(StatusCodes.Status401Unauthorized, "Authentication Failed", ProblemCodes.InvalidCredentials),

            // R5
            InvalidTokenException =>
                new(StatusCodes.Status401Unauthorized, "Authentication Failed", ProblemCodes.InvalidToken),

            // R6
            AccountLockedException =>
                new(StatusCodes.Status403Forbidden, "Account Locked", ProblemCodes.AccountLocked),

            // R6a..R6e (BR-AUTH-09 / T13.10 Rev 2): OTP validation, cooldown, and real SMTP delivery errors.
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

            // R7
            ForbiddenRoleException =>
                new(StatusCodes.Status403Forbidden, "Access Forbidden", ProblemCodes.ForbiddenRole),

            // R8
            LandlordNotApprovedException =>
                new(StatusCodes.Status403Forbidden, "Access Forbidden", ProblemCodes.LandlordNotApproved),

            // R9: generic code on purpose (anti-IDOR); never confirm that a user id exists.
            UserNotFoundException =>
                new(StatusCodes.Status404NotFound, "Not Found", ProblemCodes.NotFound),

            // R10
            EntityNotFoundException entityNotFound =>
                new(StatusCodes.Status404NotFound, "Not Found", entityNotFound.ErrorCode),

            // R11
            DuplicateEmailException =>
                new(StatusCodes.Status409Conflict, "Conflict", ProblemCodes.EmailTaken),

            // R12
            ConcurrencyConflictException =>
                new(StatusCodes.Status409Conflict, "Conflict", ProblemCodes.ConcurrencyConflict),

            // R13
            InvalidStateTransitionException stateTransition =>
                new(StatusCodes.Status409Conflict, "Conflict", stateTransition.ErrorCode ?? ProblemCodes.InvalidStateTransition),

            // R14
            LimitExceededException limitExceeded =>
                new(StatusCodes.Status409Conflict, "Conflict", limitExceeded.ErrorCode ?? ProblemCodes.LimitExceeded),

            // R16 (ADR-012): mutation without If-Match.
            IfMatchRequiredException =>
                new(StatusCodes.Status428PreconditionRequired, "Precondition Required", ProblemCodes.IfMatchRequired),

            // R17 (ADR-012): stale If-Match.
            EtagMismatchException =>
                new(StatusCodes.Status412PreconditionFailed, "Precondition Failed", ProblemCodes.EtagMismatch),

            // R18: BR-MED-02 upload above 10 MB.
            FileTooLargeException =>
                new(StatusCodes.Status413PayloadTooLarge, "Payload Too Large", ProblemCodes.FileTooLarge),

            // R19: BR-MED-02 magic bytes are not JPEG/PNG.
            UnsupportedMediaTypeException =>
                new(StatusCodes.Status415UnsupportedMediaType, "Unsupported Media Type", ProblemCodes.UnsupportedMediaType),

            // R20: BR-RPT-03 duplicate open report by same user for same room.
            AlreadyReportedException =>
                new(StatusCodes.Status409Conflict, "Conflict", ProblemCodes.AlreadyReported),

            // R21: BR-RPT-02 daily report quota exceeded.
            RateLimitExceededException =>
                new(StatusCodes.Status429TooManyRequests, "Too Many Requests", ProblemCodes.RateLimited),

            // R22..R27: US17 / BR-AI-01..04 Role-aware AI Assistant errors.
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

            // R28..R31: US15 / ADR-016 §8 payment error mappings.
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