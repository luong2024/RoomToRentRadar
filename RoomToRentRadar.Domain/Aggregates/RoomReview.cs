using System.Globalization;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Aggregates;

/// <summary>
/// Student rating and optional review for a rental room (US16 AC1, AC4).
/// </summary>
public sealed class RoomReview
{
    public const int MinRating = 1;
    public const int MaxRating = 5;
    public const int MaxCommentLength = 500;

    public string Id { get; private set; }
    public string RoomId { get; private set; }
    public string StudentId { get; private set; }
    public int Rating { get; private set; }
    public string? Comment { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public int Version { get; private set; }

    public string ConcurrencyToken => Version.ToString(CultureInfo.InvariantCulture);

    private RoomReview(
        string id,
        string roomId,
        string studentId,
        int rating,
        string? comment,
        DateTime createdAtUtc,
        DateTime updatedAtUtc,
        int version)
    {
        Id = id;
        RoomId = roomId;
        StudentId = studentId;
        Rating = rating;
        Comment = comment;
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = updatedAtUtc;
        Version = version;
    }

    public static RoomReview Create(
        string id,
        string roomId,
        string studentId,
        int rating,
        string? comment,
        DateTime utcNow)
    {
        var normalizedId = ValidateRequiredId(id, "RoomReview Id is required.");
        var normalizedRoomId = ValidateRequiredId(roomId, "RoomId is required.");
        var normalizedStudentId = ValidateRequiredId(studentId, "StudentId is required.");
        ValidateRating(rating);
        var normalizedComment = NormalizeComment(comment);
        var now = EnsureUtc(utcNow);

        return new RoomReview(
            normalizedId,
            normalizedRoomId,
            normalizedStudentId,
            rating,
            normalizedComment,
            now,
            now,
            version: 1);
    }

    public static RoomReview Rehydrate(
        string id,
        string roomId,
        string studentId,
        int rating,
        string? comment,
        DateTime createdAtUtc,
        DateTime updatedAtUtc,
        int version)
    {
        var normalizedId = ValidateRequiredId(id, "RoomReview Id is required.");
        var normalizedRoomId = ValidateRequiredId(roomId, "RoomId is required.");
        var normalizedStudentId = ValidateRequiredId(studentId, "StudentId is required.");
        ValidateRating(rating);
        var normalizedComment = NormalizeComment(comment);

        if (version < 1)
        {
            throw new DomainValidationException("Version must be at least 1.", "VALIDATION_FAILED");
        }

        return new RoomReview(
            normalizedId,
            normalizedRoomId,
            normalizedStudentId,
            rating,
            normalizedComment,
            EnsureUtc(createdAtUtc),
            EnsureUtc(updatedAtUtc),
            version);
    }

    public void Update(int rating, string? comment, DateTime utcNow)
    {
        ValidateRating(rating);
        var normalizedComment = NormalizeComment(comment);
        var now = EnsureUtc(utcNow);

        Rating = rating;
        Comment = normalizedComment;
        UpdatedAtUtc = now < CreatedAtUtc ? CreatedAtUtc : now;
    }

    private static string ValidateRequiredId(string value, string message)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new DomainValidationException(message, "VALIDATION_FAILED");
        }

        return value.Trim();
    }

    private static void ValidateRating(int rating)
    {
        if (rating < MinRating || rating > MaxRating)
        {
            throw new DomainValidationException(
                $"Rating must be between {MinRating} and {MaxRating} stars.",
                "VALIDATION_FAILED");
        }
    }

    private static string? NormalizeComment(string? comment)
    {
        if (string.IsNullOrWhiteSpace(comment))
        {
            return null;
        }

        var trimmed = comment.Trim();
        if (trimmed.Length > MaxCommentLength)
        {
            throw new DomainValidationException(
                $"Review comment cannot exceed {MaxCommentLength} characters.",
                "VALIDATION_FAILED");
        }

        return trimmed;
    }

    private static DateTime EnsureUtc(DateTime value) =>
        value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
            : value.ToUniversalTime();
}
