namespace RoomToRentRadar.Ports.Contracts.Common;

/// <summary>Stable UPPER_SNAKE ProblemDetails error codes (ADR-012, docs/api/openapi.yaml); the last four are generic fallbacks.</summary>
public static class ProblemCodes
{
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string InvalidSortOption = "INVALID_SORT_OPTION";
    public const string InvalidPriceRange = "INVALID_PRICE_RANGE";
    public const string InvalidAreaRange = "INVALID_AREA_RANGE";
    public const string InvalidDistanceRange = "INVALID_DISTANCE_RANGE";
    public const string CampusNotFound = "CAMPUS_NOT_FOUND";
    public const string DuplicateRoom = "DUPLICATE_ROOM";
    public const string InvalidCredentials = "INVALID_CREDENTIALS";
    public const string InvalidToken = "INVALID_TOKEN";
    public const string AccountLocked = "ACCOUNT_LOCKED";
    public const string InvalidVerificationCode = "INVALID_VERIFICATION_CODE";
    public const string VerificationCodeExpired = "VERIFICATION_CODE_EXPIRED";
    public const string VerificationTooManyAttempts = "VERIFICATION_TOO_MANY_ATTEMPTS";
    public const string VerificationCooldown = "VERIFICATION_COOLDOWN";
    public const string EmailDeliveryFailed = "EMAIL_DELIVERY_FAILED";
    public const string ForbiddenRole = "FORBIDDEN_ROLE";
    public const string LandlordNotApproved = "LANDLORD_NOT_APPROVED";
    public const string EmailTaken = "EMAIL_TAKEN";
    public const string RoomNotFound = "ROOM_NOT_FOUND";
    public const string ListingNotAvailable = "LISTING_NOT_AVAILABLE";
    public const string InvalidStateTransition = "INVALID_STATE_TRANSITION";
    public const string AlreadyReported = "ALREADY_REPORTED";
    public const string LimitExceeded = "LIMIT_EXCEEDED";
    public const string ConcurrencyConflict = "CONCURRENCY_CONFLICT";
    public const string EtagMismatch = "ETAG_MISMATCH";
    public const string IfMatchRequired = "IF_MATCH_REQUIRED";
    public const string FileTooLarge = "FILE_TOO_LARGE";
    public const string UnsupportedMediaType = "UNSUPPORTED_MEDIA_TYPE";
    public const string RateLimited = "RATE_LIMITED";
    public const string InvalidAddressSelection = "INVALID_ADDRESS_SELECTION";
    public const string UnsupportedListingProvince = "UNSUPPORTED_LISTING_PROVINCE";
    public const string AiToolForbidden = "AI_TOOL_FORBIDDEN";
    public const string AiProviderUnavailable = "AI_PROVIDER_UNAVAILABLE";
    public const string AiQuotaExceeded = "AI_QUOTA_EXCEEDED";
    public const string AiActionNotFound = "AI_ACTION_NOT_FOUND";
    public const string AiActionExpired = "AI_ACTION_EXPIRED";
    public const string AiActionAlreadyResolved = "AI_ACTION_ALREADY_RESOLVED";

    // US15 / T15.2 payment codes (promoted into docs/api/openapi.yaml).
    public const string RoomNotDepositable = "ROOM_NOT_DEPOSITABLE";
    public const string RoomDepositInProgress = "ROOM_DEPOSIT_IN_PROGRESS";
    public const string ActivePaymentOrderExists = "ACTIVE_PAYMENT_ORDER_EXISTS";
    public const string PaymentIdempotencyConflict = "PAYMENT_IDEMPOTENCY_CONFLICT";
    public const string PaymentInvalidPurpose = "PAYMENT_INVALID_PURPOSE";
    public const string PaymentNotAllowed = "PAYMENT_NOT_ALLOWED";
    public const string PaymentInvalidState = "PAYMENT_INVALID_STATE";
    public const string PaymentAttemptLimitReached = "PAYMENT_ATTEMPT_LIMIT_REACHED";
    public const string PaymentProviderUnavailable = "PAYMENT_PROVIDER_UNAVAILABLE";
    public const string PaymentLaunchTokenInvalid = "PAYMENT_LAUNCH_TOKEN_INVALID";

    public const string NotFound = "NOT_FOUND";
    public const string Forbidden = "FORBIDDEN";
    public const string Unauthorized = "UNAUTHORIZED";
    public const string InternalError = "INTERNAL_ERROR";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>
    {
        ValidationFailed,
        InvalidSortOption,
        InvalidPriceRange,
        InvalidAreaRange,
        InvalidDistanceRange,
        CampusNotFound,
        DuplicateRoom,
        InvalidCredentials,
        InvalidToken,
        AccountLocked,
        InvalidVerificationCode,
        VerificationCodeExpired,
        VerificationTooManyAttempts,
        VerificationCooldown,
        EmailDeliveryFailed,
        ForbiddenRole,
        LandlordNotApproved,
        EmailTaken,
        RoomNotFound,
        ListingNotAvailable,
        InvalidStateTransition,
        AlreadyReported,
        LimitExceeded,
        ConcurrencyConflict,
        EtagMismatch,
        IfMatchRequired,
        FileTooLarge,
        UnsupportedMediaType,
        RateLimited,
        InvalidAddressSelection,
        UnsupportedListingProvince,
        AiToolForbidden,
        AiProviderUnavailable,
        AiQuotaExceeded,
        AiActionNotFound,
        AiActionExpired,
        AiActionAlreadyResolved,
        RoomNotDepositable,
        RoomDepositInProgress,
        ActivePaymentOrderExists,
        PaymentIdempotencyConflict,
        PaymentInvalidPurpose,
        PaymentNotAllowed,
        PaymentInvalidState,
        PaymentAttemptLimitReached,
        PaymentProviderUnavailable,
        PaymentLaunchTokenInvalid,
        NotFound,
        Forbidden,
        Unauthorized,
        InternalError
    };
}