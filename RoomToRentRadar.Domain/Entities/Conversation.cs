using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Entities;

/// <summary>
/// Chat thread between one student and one landlord about one listing
/// (<c>docs/erd.md</c> §4.16, US14, BR-CHT-01..07).
/// </summary>
public sealed class Conversation
{
    /// <summary>ERD §4.16: max characters stored in <see cref="LastMessagePreview"/>.</summary>
    public const int MaxLastMessagePreviewLength = 100;

    /// <summary>BR-CHT-07: days after a listing becomes unavailable during which replies remain allowed.</summary>
    public const int UnavailableReplyWindowDays = 30;

    public string Id { get; private set; }
    public string RoomId { get; private set; }
    public string StudentId { get; private set; }
    public string LandlordId { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? LastMessageAtUtc { get; private set; }
    public string? LastMessagePreview { get; private set; }

    private Conversation(
        string id,
        string roomId,
        string studentId,
        string landlordId,
        DateTime createdAtUtc,
        DateTime? lastMessageAtUtc,
        string? lastMessagePreview)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new DomainValidationException("Conversation Id is required.");
        }

        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new DomainValidationException("RoomId is required.");
        }

        if (string.IsNullOrWhiteSpace(studentId))
        {
            throw new DomainValidationException("StudentId is required.");
        }

        if (string.IsNullOrWhiteSpace(landlordId))
        {
            throw new DomainValidationException("LandlordId is required.");
        }

        var normalizedStudentId = studentId.Trim();
        var normalizedLandlordId = landlordId.Trim();
        if (string.Equals(normalizedStudentId, normalizedLandlordId, StringComparison.Ordinal))
        {
            throw new DomainValidationException("Student and landlord cannot be the same user.");
        }

        if (lastMessagePreview is not null && lastMessagePreview.Length > MaxLastMessagePreviewLength)
        {
            throw new DomainValidationException(
                $"LastMessagePreview must be at most {MaxLastMessagePreviewLength} characters.");
        }

        Id = id.Trim();
        RoomId = roomId.Trim();
        StudentId = normalizedStudentId;
        LandlordId = normalizedLandlordId;
        CreatedAtUtc = NormalizeUtc(createdAtUtc);
        LastMessageAtUtc = lastMessageAtUtc.HasValue ? NormalizeUtc(lastMessageAtUtc.Value) : null;
        LastMessagePreview = lastMessagePreview;
    }

    public static Conversation Create(
        string roomId,
        string studentId,
        string landlordId,
        DateTime? utcNow = null) =>
        new(
            id: Guid.NewGuid().ToString("N"),
            roomId: roomId,
            studentId: studentId,
            landlordId: landlordId,
            createdAtUtc: utcNow ?? DateTime.UtcNow,
            lastMessageAtUtc: null,
            lastMessagePreview: null);

    public static Conversation Reconstitute(
        string id,
        string roomId,
        string studentId,
        string landlordId,
        DateTime createdAtUtc,
        DateTime? lastMessageAtUtc = null,
        string? lastMessagePreview = null) =>
        new(id, roomId, studentId, landlordId, createdAtUtc, lastMessageAtUtc, lastMessagePreview);

    public bool IsParticipant(string userId)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return false;
        }

        var trimmed = userId.Trim();
        return string.Equals(StudentId, trimmed, StringComparison.Ordinal)
            || string.Equals(LandlordId, trimmed, StringComparison.Ordinal);
    }

    public string GetOtherParticipantId(string currentUserId)
    {
        var trimmed = currentUserId?.Trim() ?? string.Empty;
        if (string.Equals(StudentId, trimmed, StringComparison.Ordinal))
        {
            return LandlordId;
        }

        if (string.Equals(LandlordId, trimmed, StringComparison.Ordinal))
        {
            return StudentId;
        }

        throw new DomainValidationException("User is not a participant of this conversation.");
    }

    public void RecordMessage(string trimmedBody, DateTime sentAtUtc)
    {
        if (string.IsNullOrWhiteSpace(trimmedBody))
        {
            throw new DomainValidationException("Message body is required.");
        }

        LastMessagePreview = BuildPreview(trimmedBody);
        LastMessageAtUtc = NormalizeUtc(sentAtUtc);
    }

    /// <summary>Builds a preview up to <see cref="MaxLastMessagePreviewLength"/> characters (ERD §4.16).</summary>
    public static string BuildPreview(string trimmedBody)
    {
        if (string.IsNullOrWhiteSpace(trimmedBody))
        {
            throw new DomainValidationException("Message body is required.");
        }

        var normalized = trimmedBody.Trim();
        if (normalized.Length <= MaxLastMessagePreviewLength)
        {
            return normalized;
        }

        var cutLength = MaxLastMessagePreviewLength - 1;
        // Avoid splitting a UTF-16 surrogate pair when truncating emoji or supplementary characters.
        if (char.IsHighSurrogate(normalized[cutLength - 1]))
        {
            cutLength--;
        }

        return string.Concat(normalized.AsSpan(0, cutLength), "…");
    }

    /// <summary>
    /// BR-CHT-07: conversations stay writable for 30 days after the listing becomes unavailable.
    /// </summary>
    public static bool CanSendMessages(ListingStatus roomStatus, DateTime roomLastUpdatedAtUtc, DateTime utcNow)
    {
        if (roomStatus == ListingStatus.Available)
        {
            return true;
        }

        if (roomStatus is ListingStatus.Rented or ListingStatus.Unpublished or ListingStatus.Suspended)
        {
            return NormalizeUtc(utcNow) <= NormalizeUtc(roomLastUpdatedAtUtc).AddDays(UnavailableReplyWindowDays);
        }

        return false;
    }

    private static DateTime NormalizeUtc(DateTime value) =>
        value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
}
