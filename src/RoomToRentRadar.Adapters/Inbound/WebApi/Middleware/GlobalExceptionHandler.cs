using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.UseCases.RentalConfirmations;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Middleware;

/// <summary>
/// Maps known Domain and Application exceptions to RFC 7807 ProblemDetails HTTP responses.
/// </summary>
public sealed class GlobalExceptionHandler : IExceptionHandler
{
    private readonly ILogger<GlobalExceptionHandler> _logger;

    public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger)
    {
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (httpContext.Request.Path.StartsWithSegments("/api/v1/rental-confirmation-requests") &&
            exception is CosmosException)
            exception = new RentalConfirmationException(503, "storage_unavailable");

        if ((httpContext.Request.Path.StartsWithSegments("/api/v1/auth") ||
             httpContext.Request.Path.StartsWithSegments("/api/v1/terms")) &&
            exception is CosmosException cosmosEx &&
            cosmosEx.StatusCode is System.Net.HttpStatusCode.TooManyRequests
                or System.Net.HttpStatusCode.ServiceUnavailable
                or System.Net.HttpStatusCode.RequestTimeout)
        {
            httpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            var unavailable = new ProblemDetails
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = "Service Temporarily Unavailable",
                Detail = "The authentication service is temporarily unavailable. Please retry.",
                Instance = httpContext.Request.Path
            };
            unavailable.Extensions["code"] = "storage_unavailable";
            await httpContext.Response.WriteAsJsonAsync(unavailable, cancellationToken);
            return true;
        }

        if (exception is RentalConfirmationException rental && rental.Code == "submission_in_progress")
            httpContext.Response.Headers.RetryAfter = "5";

        if (exception is DepositConflictException { RetryAfterSeconds: > 0 } depositConflict)
            httpContext.Response.Headers.RetryAfter = depositConflict.RetryAfterSeconds.Value.ToString();

        var (statusCode, title, detail, extensions) = MapException(exception);

        if (statusCode >= StatusCodes.Status500InternalServerError)
        {
            if (exception is RentalConfirmationException)
                _logger.LogWarning("Rental confirmation request failed. Trace ID {TraceId}.", httpContext.TraceIdentifier);
            else
                _logger.LogError(exception, "Unhandled server error occurred for {Method} {Path}.", httpContext.Request.Method, httpContext.Request.Path);
        }

        var problemDetails = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = detail,
            Instance = httpContext.Request.Path
        };

        if (extensions is not null)
        {
            foreach (var kvp in extensions)
            {
                problemDetails.Extensions[kvp.Key] = kvp.Value;
            }
        }

        httpContext.Response.StatusCode = statusCode;
        if (exception is RentalConfirmationException)
            await httpContext.Response.WriteAsJsonAsync(problemDetails, options: null,
                contentType: "application/problem+json", cancellationToken: cancellationToken);
        else
            await httpContext.Response.WriteAsJsonAsync(problemDetails, cancellationToken);
        return true;
    }

    private static (int StatusCode, string Title, string? Detail, IDictionary<string, object?>? Extensions) MapException(
        Exception exception)
    {
        return exception switch
        {
            RentalConfirmationException rental => (
                rental.Status,
                rental.Status >= 500 ? "Rental confirmation unavailable" : "Rental confirmation request rejected",
                null,
                rental.Field is null
                    ? new Dictionary<string, object?> { ["code"] = rental.Code }
                    : new Dictionary<string, object?>
                    {
                        ["code"] = rental.Status == 400 ? "validation_failed" : rental.Code,
                        ["errors"] = new Dictionary<string, string[]> { [rental.Field] = [rental.Code] }
                    }),

            RequestValidationException validationEx => (
                StatusCodes.Status400BadRequest,
                "Validation Failed",
                validationEx.Message,
                new Dictionary<string, object?> { ["errors"] = validationEx.Errors }),

            ValidationException queryValidationEx => (
                StatusCodes.Status400BadRequest,
                "Validation Failed",
                queryValidationEx.Message,
                new Dictionary<string, object?> { ["errors"] = queryValidationEx.Errors }),

            ListingDomainException listingDomainEx => (
                StatusCodes.Status400BadRequest,
                "Listing Validation Error",
                listingDomainEx.Message,
                new Dictionary<string, object?>
                {
                    ["errors"] = new Dictionary<string, string[]>(StringComparer.Ordinal)
                    {
                        [listingDomainEx.FieldName] = [listingDomainEx.Message]
                    }
                }),

            InvalidEmailException emailEx => (
                StatusCodes.Status400BadRequest,
                "Invalid Email Address",
                emailEx.Message,
                null),

            InvalidRoleException roleEx => (
                StatusCodes.Status400BadRequest,
                "Invalid Role",
                roleEx.Message,
                null),

            AdminSelfRegistrationForbiddenException adminEx => (
                StatusCodes.Status400BadRequest,
                "Invalid Registration Role",
                adminEx.Message,
                null),

            InvalidUserStateException userStateEx => (
                StatusCodes.Status400BadRequest,
                "Invalid User State",
                userStateEx.Message,
                null),

            LegalVersionMismatchException legalVersionEx => (
                StatusCodes.Status400BadRequest,
                "Legal Document Version Mismatch",
                legalVersionEx.Message,
                new Dictionary<string, object?>
                {
                    ["code"] = LegalVersionMismatchException.ErrorCode,
                    ["currentTermsVersion"] = legalVersionEx.CurrentTermsVersion,
                    ["currentPrivacyVersion"] = legalVersionEx.CurrentPrivacyVersion,
                    ["currentTermsDocumentHash"] = legalVersionEx.CurrentTermsDocumentHash,
                    ["currentPrivacyDocumentHash"] = legalVersionEx.CurrentPrivacyDocumentHash,
                    ["errors"] = legalVersionEx.Errors
                }),

            LegalAcceptanceRequiredException legalRequiredEx => (
                StatusCodes.Status400BadRequest,
                "Legal Acceptance Required",
                legalRequiredEx.Message,
                new Dictionary<string, object?>
                {
                    ["code"] = LegalAcceptanceRequiredException.ErrorCode,
                    ["errors"] = legalRequiredEx.Errors
                }),

            TermsRecordAlreadyExistsException termsExistsEx => (
                StatusCodes.Status409Conflict,
                "Terms Acceptance Conflict",
                termsExistsEx.Message,
                new Dictionary<string, object?> { ["code"] = "terms_already_accepted" }),

            DuplicateEmailException duplicateEx => (
                StatusCodes.Status409Conflict,
                "Email Conflict",
                duplicateEx.Message,
                null),

            ExternalIdentityConflictException conflictEx => (
                StatusCodes.Status409Conflict,
                "Identity Conflict",
                conflictEx.Message,
                null),

            ConcurrencyConflictException concurrencyEx => (
                StatusCodes.Status409Conflict,
                "Concurrency Conflict",
                concurrencyEx.Message,
                null),

            AuthenticationFailedException authEx => (
                StatusCodes.Status401Unauthorized,
                "Authentication Failed",
                authEx.Message,
                null),

            InvalidGoogleTokenException googleEx => (
                StatusCodes.Status401Unauthorized,
                "Invalid Google Identity Token",
                googleEx.Message,
                null),

            InvalidRefreshTokenException refreshEx => (
                StatusCodes.Status401Unauthorized,
                "Invalid Refresh Token",
                refreshEx.Message,
                null),

            InvalidRefreshTokenStateException refreshStateEx => (
                StatusCodes.Status401Unauthorized,
                "Invalid Refresh Token State",
                refreshStateEx.Message,
                null),

            UserInactiveException inactiveEx => (
                StatusCodes.Status401Unauthorized,
                "Account Inactive",
                inactiveEx.Message,
                null),

            RouteNotFoundException routeNotFoundEx => (
                StatusCodes.Status404NotFound,
                "Route Not Found",
                routeNotFoundEx.Message,
                null),

            RoutingProviderUnavailableException routingUnavailableEx => (
                StatusCodes.Status502BadGateway,
                "Routing Provider Unavailable",
                routingUnavailableEx.Message,
                null),

            RoutingProviderTimeoutException routingTimeoutEx => (
                StatusCodes.Status504GatewayTimeout,
                "Routing Provider Timeout",
                routingTimeoutEx.Message,
                null),

            NotFoundException resourceNotFoundEx => (
                StatusCodes.Status404NotFound,
                "Resource Not Found",
                resourceNotFoundEx.Message,
                null),

            ProfileNotFoundException notFoundEx => (
                StatusCodes.Status404NotFound,
                "Profile Not Found",
                notFoundEx.Message,
                null),

            ProfileRoleMismatchException roleMismatchEx => (
                StatusCodes.Status403Forbidden,
                "Profile Role Mismatch",
                roleMismatchEx.Message,
                null),

            ProfileDomainException profileDomainEx => (
                StatusCodes.Status400BadRequest,
                "Profile Validation Error",
                profileDomainEx.Message,
                null),

            InvalidConversationException conversationEx => (
                StatusCodes.Status400BadRequest,
                "Invalid Conversation",
                conversationEx.Message,
                null),

            InvalidMessageException messageEx => (
                StatusCodes.Status400BadRequest,
                "Invalid Message",
                messageEx.Message,
                null),

            ConversationAccessDeniedException chatAccessEx => (
                StatusCodes.Status403Forbidden,
                "Conversation Access Denied",
                chatAccessEx.Message,
                null),

            HouseRulesOwnershipException houseRulesOwnershipEx => (
                StatusCodes.Status403Forbidden,
                "Forbidden",
                houseRulesOwnershipEx.Message,
                null),

            HouseRulesDomainException houseRulesDomainEx => (
                StatusCodes.Status400BadRequest,
                "House Rules Validation Error",
                houseRulesDomainEx.Message,
                null),

            InspectionChecklistDomainException inspectionChecklistDomainEx => (
                StatusCodes.Status400BadRequest,
                "Inspection Checklist Validation Error",
                inspectionChecklistDomainEx.Message,
                null),

            ReportDomainException reportDomainEx => (
                StatusCodes.Status400BadRequest,
                "Listing Report Validation Error",
                reportDomainEx.Message,
                null),

            DuplicateReportException duplicateReportEx => (
                StatusCodes.Status409Conflict,
                "Duplicate Listing Report",
                duplicateReportEx.Message,
                null),

            InvalidRoomModerationTransitionException moderationTransitionEx => (
                StatusCodes.Status409Conflict,
                "Invalid Room Moderation State",
                moderationTransitionEx.Message,
                null),

            RoomModerationDomainException moderationDomainEx => (
                StatusCodes.Status400BadRequest,
                "Room Moderation Validation Error",
                moderationDomainEx.Message,
                null),

            InvalidRoomPhotoException invalidPhotoEx => (
                StatusCodes.Status400BadRequest,
                "Invalid Room Photo",
                invalidPhotoEx.Message,
                null),

            RoomPhotoNotFoundException photoNotFoundEx => (
                StatusCodes.Status404NotFound,
                "Room Photo Not Found",
                photoNotFoundEx.Message,
                null),

            RoomPhotoQuotaExceededException photoQuotaEx => (
                StatusCodes.Status409Conflict,
                "Room Photo Quota Exceeded",
                photoQuotaEx.Message,
                null),

            RoomGalleryAccessDeniedException galleryAccessDeniedEx => (
                StatusCodes.Status403Forbidden,
                "Gallery Access Denied",
                galleryAccessDeniedEx.Message,
                null),

            PhotoStorageNotConfiguredException storageNotConfiguredEx => (
                StatusCodes.Status503ServiceUnavailable,
                "Photo Storage Unavailable",
                storageNotConfiguredEx.Message,
                null),

            ListingPublicationSyncException publicationSyncEx => (
                StatusCodes.Status503ServiceUnavailable,
                "Listing Publication Synchronization Pending",
                publicationSyncEx.Message,
                new Dictionary<string, object?> { ["listingId"] = publicationSyncEx.ListingId }),

            RateLimitExceededException rateLimitEx => (
                StatusCodes.Status429TooManyRequests,
                "Rate Limit Exceeded",
                rateLimitEx.Message,
                null),

            InvalidSavedSearchException invalidSavedSearchEx => (
                StatusCodes.Status400BadRequest,
                "Invalid Saved Search",
                invalidSavedSearchEx.Message,
                null),

            SavedSearchNotFoundException savedSearchNotFoundEx => (
                StatusCodes.Status404NotFound,
                "Saved Search Not Found",
                savedSearchNotFoundEx.Message,
                null),

            SavedSearchAccessDeniedException savedSearchAccessDeniedEx => (
                StatusCodes.Status403Forbidden,
                "Saved Search Access Denied",
                savedSearchAccessDeniedEx.Message,
                null),

            SavedSearchQuotaExceededException savedSearchQuotaEx => (
                StatusCodes.Status409Conflict,
                "Saved Search Quota Exceeded",
                savedSearchQuotaEx.Message,
                null),

            AlertDailyLimitExceededException alertDailyLimitEx => (
                StatusCodes.Status429TooManyRequests,
                "Daily Alert Limit Exceeded",
                alertDailyLimitEx.Message,
                null),

            NotificationDomainException notificationEx => (
                StatusCodes.Status400BadRequest,
                "Invalid Notification Request",
                notificationEx.Message,
                null),

            ViewingPastTimeException viewingPastEx => (
                StatusCodes.Status400BadRequest,
                "Invalid Viewing Time",
                viewingPastEx.Message,
                null),

            ViewingValidationException viewingValidationEx => (
                StatusCodes.Status400BadRequest,
                "Invalid Viewing Request",
                viewingValidationEx.Message,
                null),

            ViewingCancellationExpiredException viewingCancelExpiredEx => (
                StatusCodes.Status400BadRequest,
                "Cancellation Window Expired",
                viewingCancelExpiredEx.Message,
                null),

            ViewingAccessForbiddenException viewingForbiddenEx => (
                StatusCodes.Status403Forbidden,
                "Viewing Access Denied",
                viewingForbiddenEx.Message,
                null),

            ViewingSlotConflictException viewingConflictEx => (
                StatusCodes.Status409Conflict,
                "Viewing Slot Conflict",
                viewingConflictEx.Message,
                null),

            InvalidViewingStatusTransitionException viewingTransitionEx => (
                StatusCodes.Status409Conflict,
                "Invalid Viewing Status Transition",
                viewingTransitionEx.Message,
                null),

            DepositValidationException depositValidationEx => (
                StatusCodes.Status400BadRequest,
                "Invalid Deposit Request",
                depositValidationEx.Message,
                BuildDepositErrorExtensions(depositValidationEx.Code, depositValidationEx.FieldName, depositValidationEx.Message)),

            InvalidDepositTransactionException invalidDepositEx => (
                StatusCodes.Status400BadRequest,
                "Invalid Deposit Transaction",
                invalidDepositEx.Message,
                BuildDepositErrorExtensions(invalidDepositEx.Code, invalidDepositEx.FieldName, invalidDepositEx.Message)),

            DepositAccessDeniedException depositForbiddenEx => (
                StatusCodes.Status403Forbidden,
                "Deposit Access Denied",
                depositForbiddenEx.Message,
                new Dictionary<string, object?> { ["code"] = depositForbiddenEx.Code }),

            DepositNotFoundException depositNotFoundEx => (
                StatusCodes.Status404NotFound,
                "Deposit Transaction Not Found",
                depositNotFoundEx.Message,
                new Dictionary<string, object?> { ["code"] = depositNotFoundEx.Code }),

            DepositConflictException depositConflictEx => (
                StatusCodes.Status409Conflict,
                "Deposit Transaction Conflict",
                depositConflictEx.Message,
                new Dictionary<string, object?> { ["code"] = depositConflictEx.Code }),

            InvalidDepositStateTransitionException depositStateEx => (
                StatusCodes.Status409Conflict,
                "Invalid Deposit State Transition",
                depositStateEx.Message,
                new Dictionary<string, object?> { ["code"] = depositStateEx.Code }),

            DepositAmountMismatchException depositMismatchEx => (
                StatusCodes.Status409Conflict,
                "Deposit Amount Mismatch",
                depositMismatchEx.Message,
                new Dictionary<string, object?> { ["code"] = depositMismatchEx.Code }),

            DepositWebhookVerificationException webhookEx => (
                webhookEx.StatusCode,
                webhookEx.StatusCode == StatusCodes.Status401Unauthorized
                    ? "Webhook Signature Verification Failed"
                    : "Invalid Payment Webhook",
                webhookEx.Message,
                new Dictionary<string, object?> { ["code"] = webhookEx.Code }),

            DepositGatewayUnavailableException gatewayUnavailableEx => (
                gatewayUnavailableEx.IsTimeout
                    ? StatusCodes.Status504GatewayTimeout
                    : StatusCodes.Status503ServiceUnavailable,
                gatewayUnavailableEx.IsTimeout
                    ? "Payment Gateway Timeout"
                    : "Payment Gateway Unavailable",
                gatewayUnavailableEx.Message,
                BuildGatewayUnavailableExtensions(gatewayUnavailableEx)),

            _ => (
                StatusCodes.Status500InternalServerError,
                "Internal Server Error",
                "An unexpected error occurred while processing the request.",
                null)
        };
    }

    private static IDictionary<string, object?> BuildDepositErrorExtensions(
        string code,
        string? fieldName,
        string message)
    {
        var extensions = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["code"] = code
        };

        if (!string.IsNullOrWhiteSpace(fieldName))
        {
            extensions["errors"] = new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                [fieldName] = [message]
            };
        }

        return extensions;
    }

    private static IDictionary<string, object?> BuildGatewayUnavailableExtensions(
        DepositGatewayUnavailableException exception)
    {
        var extensions = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["code"] = exception.Code
        };

        if (exception.TransactionId.HasValue)
        {
            extensions["transactionId"] = exception.TransactionId.Value;
        }

        if (!string.IsNullOrWhiteSpace(exception.TransactionCode))
        {
            extensions["transactionCode"] = exception.TransactionCode;
        }

        return extensions;
    }
}
