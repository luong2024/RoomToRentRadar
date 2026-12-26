using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Entities;

/// <summary>
/// Aggregate Root representing a tenant's room viewing appointment request and its lifecycle (US16).
/// </summary>
public sealed class ViewingAppointment
{
    public const int SlotDurationMinutes = 60;
    public const int MaxLeadDays = 30;
    public const int MaxRoomIdLength = 128;
    public const int MaxRoomTitleLength = 200;
    public const int MaxNoteLength = 500;
    public const int MaxDeclineReasonLength = 500;
    public const int MinCancelReasonLength = 5;
    public const int MaxCancelReasonLength = 500;
    public const int MaxIdempotencyKeyLength = 128;
    public const string RoleStudent = "STUDENT";
    public const string RoleLandlord = "LANDLORD";

    private static readonly char[] ForbiddenIdChars = ['/', '\\', '?', '#'];

    public string Id { get; }
    public string RoomId { get; }
    public string RoomTitle { get; }
    public Guid TenantId { get; }
    public Guid LandlordId { get; private set; }
    public DateTimeOffset ScheduledStartUtc { get; }
    public DateTimeOffset ScheduledEndUtc { get; }
    public string? Note { get; }
    public ViewingAppointmentStatus Status { get; private set; }
    public string? DeclineReason { get; private set; }
    public string? CancelledByRole { get; private set; }
    public string? CancellationReason { get; private set; }
    public DateTimeOffset? ConfirmedAtUtc { get; private set; }
    public DateTimeOffset? DeclinedAtUtc { get; private set; }
    public DateTimeOffset? CancelledAtUtc { get; private set; }
    public string? IdempotencyKey { get; }
    public DateTimeOffset CreatedAtUtc { get; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public string? ConcurrencyToken { get; private set; }

    private ViewingAppointment(
        string id,
        string roomId,
        string roomTitle,
        Guid tenantId,
        Guid landlordId,
        DateTimeOffset scheduledStartUtc,
        DateTimeOffset scheduledEndUtc,
        string? note,
        ViewingAppointmentStatus status,
        string? declineReason,
        string? cancelledByRole,
        string? cancellationReason,
        DateTimeOffset? confirmedAtUtc,
        DateTimeOffset? declinedAtUtc,
        DateTimeOffset? cancelledAtUtc,
        string? idempotencyKey,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc,
        string? concurrencyToken)
    {
        Id = id;
        RoomId = roomId;
        RoomTitle = roomTitle;
        TenantId = tenantId;
        LandlordId = landlordId;
        ScheduledStartUtc = scheduledStartUtc;
        ScheduledEndUtc = scheduledEndUtc;
        Note = note;
        Status = status;
        DeclineReason = declineReason;
        CancelledByRole = cancelledByRole;
        CancellationReason = cancellationReason;
        ConfirmedAtUtc = confirmedAtUtc;
        DeclinedAtUtc = declinedAtUtc;
        CancelledAtUtc = cancelledAtUtc;
        IdempotencyKey = idempotencyKey;
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = updatedAtUtc;
        ConcurrencyToken = concurrencyToken;
    }

    public static ViewingAppointment Create(
        string roomId,
        string roomTitle,
        Guid tenantId,
        Guid landlordId,
        DateTimeOffset scheduledStartUtc,
        string? note,
        DateTimeOffset utcNow,
        string? idempotencyKey = null)
    {
        var validatedRoomId = ValidateRoomId(roomId);
        var validatedRoomTitle = ValidateRoomTitle(roomTitle);

        if (tenantId == Guid.Empty)
        {
            throw new ViewingValidationException("TenantId is required.");
        }

        if (landlordId == Guid.Empty)
        {
            throw new ViewingValidationException("LandlordId is required.");
        }

        if (tenantId == landlordId)
        {
            throw new ViewingValidationException("Landlord cannot request a viewing for their own room.");
        }

        var normalizedUtcNow = utcNow.ToUniversalTime();
        var normalizedStartUtc = scheduledStartUtc.ToUniversalTime();

        if (normalizedStartUtc <= normalizedUtcNow)
        {
            throw new ViewingPastTimeException("Viewing date and time must be in the future.");
        }

        if (normalizedStartUtc > normalizedUtcNow.AddDays(MaxLeadDays))
        {
            throw new ViewingValidationException($"Viewing appointments can only be scheduled up to {MaxLeadDays} days in advance.");
        }

        var normalizedNote = NormalizeOptionalText(note, MaxNoteLength, nameof(note));
        var normalizedIdempotencyKey = NormalizeOptionalText(idempotencyKey, MaxIdempotencyKeyLength, nameof(idempotencyKey));
        var scheduledEndUtc = normalizedStartUtc.AddMinutes(SlotDurationMinutes);

        return new ViewingAppointment(
            id: Guid.NewGuid().ToString("N"),
            roomId: validatedRoomId,
            roomTitle: validatedRoomTitle,
            tenantId: tenantId,
            landlordId: landlordId,
            scheduledStartUtc: normalizedStartUtc,
            scheduledEndUtc: scheduledEndUtc,
            note: normalizedNote,
            status: ViewingAppointmentStatus.Pending,
            declineReason: null,
            cancelledByRole: null,
            cancellationReason: null,
            confirmedAtUtc: null,
            declinedAtUtc: null,
            cancelledAtUtc: null,
            idempotencyKey: normalizedIdempotencyKey,
            createdAtUtc: normalizedUtcNow,
            updatedAtUtc: normalizedUtcNow,
            concurrencyToken: null);
    }

    public static ViewingAppointment Rehydrate(
        string id,
        string roomId,
        string roomTitle,
        Guid tenantId,
        Guid landlordId,
        DateTimeOffset scheduledStartUtc,
        DateTimeOffset scheduledEndUtc,
        string? note,
        ViewingAppointmentStatus status,
        string? declineReason,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc,
        string? concurrencyToken = null,
        string? cancelledByRole = null,
        string? cancellationReason = null,
        DateTimeOffset? confirmedAtUtc = null,
        DateTimeOffset? declinedAtUtc = null,
        DateTimeOffset? cancelledAtUtc = null,
        string? idempotencyKey = null)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new ViewingValidationException("Appointment Id is required.");
        }

        if (!Enum.IsDefined(status))
        {
            throw new ViewingValidationException($"Unsupported viewing status '{status}'.");
        }

        var normalizedStartUtc = scheduledStartUtc.ToUniversalTime();
        var normalizedEndUtc = scheduledEndUtc.ToUniversalTime();
        if (normalizedEndUtc <= normalizedStartUtc)
        {
            normalizedEndUtc = normalizedStartUtc.AddMinutes(SlotDurationMinutes);
        }

        return new ViewingAppointment(
            id: id.Trim(),
            roomId: ValidateRoomId(roomId),
            roomTitle: string.IsNullOrWhiteSpace(roomTitle) ? "Rental Room" : roomTitle.Trim(),
            tenantId: tenantId,
            landlordId: landlordId,
            scheduledStartUtc: normalizedStartUtc,
            scheduledEndUtc: normalizedEndUtc,
            note: string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            status: status,
            declineReason: string.IsNullOrWhiteSpace(declineReason) ? null : declineReason.Trim(),
            cancelledByRole: string.IsNullOrWhiteSpace(cancelledByRole) ? null : cancelledByRole.Trim().ToUpperInvariant(),
            cancellationReason: string.IsNullOrWhiteSpace(cancellationReason) ? null : cancellationReason.Trim(),
            confirmedAtUtc: confirmedAtUtc?.ToUniversalTime(),
            declinedAtUtc: declinedAtUtc?.ToUniversalTime(),
            cancelledAtUtc: cancelledAtUtc?.ToUniversalTime(),
            idempotencyKey: string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim(),
            createdAtUtc: createdAtUtc.ToUniversalTime(),
            updatedAtUtc: updatedAtUtc.ToUniversalTime(),
            concurrencyToken: concurrencyToken);
    }

    public void Confirm(Guid actorLandlordId, DateTimeOffset utcNow)
    {
        EnsureLandlordOwner(actorLandlordId);

        if (Status != ViewingAppointmentStatus.Pending)
        {
            throw new InvalidViewingStatusTransitionException(
                $"Only Pending appointments can be confirmed. Current status is '{Status}'.");
        }

        var normalizedUtcNow = utcNow.ToUniversalTime();
        if (ScheduledStartUtc <= normalizedUtcNow)
        {
            throw new ViewingPastTimeException(
                "Cannot confirm a viewing appointment whose scheduled time has already passed.");
        }

        Status = ViewingAppointmentStatus.Confirmed;
        DeclineReason = null;
        ConfirmedAtUtc = normalizedUtcNow;
        UpdatedAtUtc = normalizedUtcNow;
    }

    public void Decline(Guid actorLandlordId, string? reason, DateTimeOffset utcNow)
    {
        EnsureLandlordOwner(actorLandlordId);

        if (Status != ViewingAppointmentStatus.Pending)
        {
            throw new InvalidViewingStatusTransitionException(
                $"Only Pending appointments can be declined. Current status is '{Status}'.");
        }

        var normalizedUtcNow = utcNow.ToUniversalTime();
        Status = ViewingAppointmentStatus.Declined;
        DeclineReason = NormalizeOptionalText(reason, MaxDeclineReasonLength, nameof(reason));
        DeclinedAtUtc = normalizedUtcNow;
        UpdatedAtUtc = normalizedUtcNow;
    }

    public void Cancel(Guid actorTenantId, DateTimeOffset utcNow)
    {
        if (actorTenantId == Guid.Empty || actorTenantId != TenantId)
        {
            throw new ViewingAccessForbiddenException(
                "Only the tenant who created this viewing request can cancel it.");
        }

        if (Status is not (ViewingAppointmentStatus.Pending or ViewingAppointmentStatus.Confirmed))
        {
            throw new InvalidViewingStatusTransitionException(
                $"Only Pending or Confirmed appointments can be cancelled. Current status is '{Status}'.");
        }

        var normalizedUtcNow = utcNow.ToUniversalTime();
        if (normalizedUtcNow >= ScheduledStartUtc)
        {
            throw new ViewingCancellationExpiredException(
                "Viewing appointments cannot be cancelled at or after the scheduled time.");
        }

        Status = ViewingAppointmentStatus.Cancelled;
        CancelledByRole = RoleStudent;
        CancellationReason = null;
        CancelledAtUtc = normalizedUtcNow;
        UpdatedAtUtc = normalizedUtcNow;
    }

    public void CancelByLandlord(Guid actorLandlordId, string? reason, DateTimeOffset utcNow)
    {
        EnsureLandlordOwner(actorLandlordId);

        if (Status != ViewingAppointmentStatus.Confirmed)
        {
            throw new InvalidViewingStatusTransitionException(
                $"Only Confirmed appointments can be cancelled by the landlord. Use Decline for Pending requests. Current status is '{Status}'.");
        }

        var normalizedUtcNow = utcNow.ToUniversalTime();
        if (normalizedUtcNow >= ScheduledStartUtc)
        {
            throw new ViewingCancellationExpiredException(
                "Viewing appointments cannot be cancelled at or after the scheduled time.");
        }

        var normalizedReason = NormalizeOptionalText(reason, MaxCancelReasonLength, nameof(reason));
        if (normalizedReason is null || normalizedReason.Length < MinCancelReasonLength)
        {
            throw new ViewingValidationException(
                $"Cancellation reason must be between {MinCancelReasonLength} and {MaxCancelReasonLength} characters.");
        }

        Status = ViewingAppointmentStatus.Cancelled;
        CancelledByRole = RoleLandlord;
        CancellationReason = normalizedReason;
        CancelledAtUtc = normalizedUtcNow;
        UpdatedAtUtc = normalizedUtcNow;
    }

    /// <summary>
    /// Returns true when the requested start time and normalized note match this appointment's booking payload.
    /// Used to validate safe replay of an Idempotency-Key.
    /// </summary>
    public bool MatchesRequestPayload(DateTimeOffset scheduledStartUtc, string? note)
    {
        var normalizedNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        return ScheduledStartUtc == scheduledStartUtc.ToUniversalTime() &&
               string.Equals(Note, normalizedNote, StringComparison.Ordinal);
    }

    /// <summary>
    /// Checks whether this appointment overlaps a Confirmed appointment for the same room
    /// using half-open intervals [Start, End) so adjacent back-to-back slots do not conflict.
    /// </summary>
    public bool OverlapsConfirmedSlot(ViewingAppointment other)
    {
        ArgumentNullException.ThrowIfNull(other);

        if (string.Equals(Id, other.Id, StringComparison.Ordinal))
        {
            return false;
        }

        if (!string.Equals(RoomId, other.RoomId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (other.Status != ViewingAppointmentStatus.Confirmed)
        {
            return false;
        }

        return ScheduledStartUtc < other.ScheduledEndUtc && other.ScheduledStartUtc < ScheduledEndUtc;
    }

    public void SetConcurrencyToken(string? concurrencyToken)
    {
        ConcurrencyToken = concurrencyToken;
    }

    public void SyncLandlordOwner(Guid authoritativeLandlordId)
    {
        if (authoritativeLandlordId == Guid.Empty)
        {
            throw new ViewingValidationException("LandlordId is required.");
        }

        LandlordId = authoritativeLandlordId;
    }

    private void EnsureLandlordOwner(Guid actorLandlordId)
    {
        if (actorLandlordId == Guid.Empty || actorLandlordId != LandlordId)
        {
            throw new ViewingAccessForbiddenException(
                "Only the landlord who owns this room listing can manage its viewing requests.");
        }
    }

    private static string ValidateRoomId(string? roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new ViewingValidationException("RoomId is required.");
        }

        var trimmed = roomId.Trim();
        if (trimmed.Length > MaxRoomIdLength)
        {
            throw new ViewingValidationException($"RoomId must not exceed {MaxRoomIdLength} characters.");
        }

        if (trimmed.IndexOfAny(ForbiddenIdChars) >= 0)
        {
            throw new ViewingValidationException("RoomId contains invalid characters.");
        }

        return trimmed;
    }

    private static string ValidateRoomTitle(string? roomTitle)
    {
        if (string.IsNullOrWhiteSpace(roomTitle))
        {
            throw new ViewingValidationException("RoomTitle is required.");
        }

        var trimmed = roomTitle.Trim();
        if (trimmed.Length > MaxRoomTitleLength)
        {
            return trimmed[..MaxRoomTitleLength];
        }

        return trimmed;
    }

    private static string? NormalizeOptionalText(string? value, int maxLength, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new ViewingValidationException($"{fieldName} must not exceed {maxLength} characters.");
        }

        return trimmed;
    }
}
