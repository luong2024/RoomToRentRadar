using System.Globalization;

namespace RoomToRentRadar.Models.Viewings;

public enum ViewingAppointmentStatus
{
    Pending = 0,
    Confirmed = 1,
    Declined = 2,
    Cancelled = 3
}

public sealed record ViewingSlotItem(
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    bool IsAvailable)
{
    public string LocalTimeRangeText =>
        $"{StartUtc.ToLocalTime():HH:mm} - {EndUtc.ToLocalTime():HH:mm}";
}

public sealed record LandlordViewingSummary(
    int PendingCount,
    int ConfirmedTodayCount,
    int UpcomingCount);

public sealed record ViewingAppointmentItem(
    string Id,
    string RoomId,
    string RoomTitle,
    Guid TenantId,
    Guid LandlordId,
    DateTimeOffset ScheduledStartUtc,
    DateTimeOffset ScheduledEndUtc,
    string? Note,
    ViewingAppointmentStatus Status,
    string? DeclineReason,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    string? CancelledByRole = null,
    string? CancellationReason = null,
    DateTimeOffset? ConfirmedAtUtc = null,
    DateTimeOffset? DeclinedAtUtc = null,
    DateTimeOffset? CancelledAtUtc = null,
    string? RoomAddress = null,
    string? RoomThumbnailUrl = null,
    decimal? RoomPrice = null,
    string? TenantDisplayName = null,
    string? TenantAvatarUrl = null,
    string? TenantPhone = null,
    string? LandlordDisplayName = null,
    string? LandlordAvatarUrl = null,
    string? LandlordPhone = null)
{
    public string LocalDateText =>
        ScheduledStartUtc.ToLocalTime().ToString("ddd, dd MMM yyyy", CultureInfo.InvariantCulture);

    public string LocalTimeRangeText =>
        $"{ScheduledStartUtc.ToLocalTime():HH:mm} - {ScheduledEndUtc.ToLocalTime():HH:mm}";

    public string StatusDisplayText => Status switch
    {
        ViewingAppointmentStatus.Pending => "Pending",
        ViewingAppointmentStatus.Confirmed => "Confirmed",
        ViewingAppointmentStatus.Declined => "Declined",
        ViewingAppointmentStatus.Cancelled => "Cancelled",
        _ => "Unknown"
    };

    public bool HasNote => !string.IsNullOrWhiteSpace(Note);

    public bool HasDeclineReason => !string.IsNullOrWhiteSpace(DeclineReason);

    public bool HasCancellationReason => !string.IsNullOrWhiteSpace(CancellationReason);

    public bool HasRoomAddress => !string.IsNullOrWhiteSpace(RoomAddress);

    public bool HasTenantDisplayName => !string.IsNullOrWhiteSpace(TenantDisplayName);

    public bool HasTenantPhone => !string.IsNullOrWhiteSpace(TenantPhone);

    public bool HasLandlordDisplayName => !string.IsNullOrWhiteSpace(LandlordDisplayName);

    public bool HasLandlordPhone => !string.IsNullOrWhiteSpace(LandlordPhone);

    public bool CanTenantCancel =>
        Status is ViewingAppointmentStatus.Pending or ViewingAppointmentStatus.Confirmed &&
        DateTimeOffset.UtcNow < ScheduledStartUtc;

    public bool CanLandlordAct => Status == ViewingAppointmentStatus.Pending;

    public bool CanLandlordCancel =>
        Status == ViewingAppointmentStatus.Confirmed &&
        DateTimeOffset.UtcNow < ScheduledStartUtc;
}

public sealed record PagedViewingAppointmentsResult(
    IReadOnlyList<ViewingAppointmentItem> Items,
    int Page,
    int PageSize,
    int TotalCount);

public sealed record ViewingActionResult(
    bool IsSuccess,
    ViewingAppointmentItem? Appointment = null,
    string? ErrorMessage = null,
    bool IsUnauthorized = false,
    bool IsForbidden = false,
    bool IsConflict = false,
    bool IsValidationError = false)
{
    public static ViewingActionResult Success(ViewingAppointmentItem appointment) =>
        new(true, Appointment: appointment);

    public static ViewingActionResult Failure(
        string errorMessage,
        bool isUnauthorized = false,
        bool isForbidden = false,
        bool isConflict = false,
        bool isValidationError = false) =>
        new(
            false,
            ErrorMessage: errorMessage,
            IsUnauthorized: isUnauthorized,
            IsForbidden: isForbidden,
            IsConflict: isConflict,
            IsValidationError: isValidationError);
}

public sealed record ViewingListResult(
    bool IsSuccess,
    PagedViewingAppointmentsResult? Data = null,
    string? ErrorMessage = null,
    bool IsUnauthorized = false,
    bool IsForbidden = false)
{
    public static ViewingListResult Success(PagedViewingAppointmentsResult data) =>
        new(true, Data: data);

    public static ViewingListResult Failure(
        string errorMessage,
        bool isUnauthorized = false,
        bool isForbidden = false) =>
        new(false, ErrorMessage: errorMessage, IsUnauthorized: isUnauthorized, IsForbidden: isForbidden);
}
