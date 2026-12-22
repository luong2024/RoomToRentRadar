using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Validators;

public sealed record ValidatedPendingModerationQuery(
    string? CampusId,
    int Page,
    int PageSize,
    bool Descending);

public static class RoomModerationValidator
{
    public const int DefaultPage = 1;
    public const int MaxPage = 100_000;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public static ValidatedPendingModerationQuery ValidatePendingQuery(GetPendingRoomModerationQuery? query)
    {
        ArgumentNullException.ThrowIfNull(query);

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        if (query.Page is < 1 or > MaxPage)
        {
            errors["page"] = [$"Page must be between 1 and {MaxPage:N0}."];
        }

        if (query.PageSize is < 1 or > MaxPageSize)
        {
            errors["pageSize"] = [$"PageSize must be between 1 and {MaxPageSize}."];
        }

        var descending = false;
        if (!string.IsNullOrWhiteSpace(query.SortOrder))
        {
            var normalizedOrder = query.SortOrder.Trim().ToLowerInvariant();
            if (normalizedOrder == "desc")
            {
                descending = true;
            }
            else if (normalizedOrder != "asc")
            {
                errors["sortOrder"] = ["SortOrder must be either 'asc' or 'desc'."];
            }
        }

        if (errors.Count > 0)
        {
            throw new ValidationException(errors);
        }

        var normalizedCampusId = string.IsNullOrWhiteSpace(query.CampusId)
            ? null
            : query.CampusId.Trim();

        return new ValidatedPendingModerationQuery(
            normalizedCampusId,
            query.Page,
            query.PageSize,
            descending);
    }

    public static (string RoomId, Guid ModeratorId) ValidateApproveCommand(ApproveRoomModerationCommand? command)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.RoomId))
        {
            throw new RequestValidationException("id", "Room identifier is required.");
        }

        if (command.ModeratorId == Guid.Empty)
        {
            throw new RequestValidationException("moderatorId", "A valid moderator identifier is required.");
        }

        return (command.RoomId.Trim(), command.ModeratorId);
    }

    public static (string RoomId, Guid ModeratorId, string TrimmedReason) ValidateRejectCommand(RejectRoomModerationCommand? command)
    {
        ArgumentNullException.ThrowIfNull(command);

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        if (string.IsNullOrWhiteSpace(command.RoomId))
        {
            errors["id"] = ["Room identifier is required."];
        }

        if (command.ModeratorId == Guid.Empty)
        {
            errors["moderatorId"] = ["A valid moderator identifier is required."];
        }

        var trimmedReason = command.Reason?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedReason))
        {
            errors["reason"] = ["Rejection reason is required."];
        }
        else if (trimmedReason.Length < Room.MinRejectionReasonLength || trimmedReason.Length > Room.MaxRejectionReasonLength)
        {
            errors["reason"] = [$"Rejection reason must be between {Room.MinRejectionReasonLength} and {Room.MaxRejectionReasonLength} characters."];
        }

        if (errors.Count > 0)
        {
            throw new RequestValidationException(errors);
        }

        return (command.RoomId.Trim(), command.ModeratorId, trimmedReason);
    }

    public static (string RoomId, Guid AdminId, string TrimmedReason) ValidateRemoveCommand(RemoveReportedListingCommand? command)
    {
        ArgumentNullException.ThrowIfNull(command);

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        if (string.IsNullOrWhiteSpace(command.RoomId))
        {
            errors["id"] = ["Room identifier is required."];
        }

        if (command.AdminId == Guid.Empty)
        {
            errors["adminId"] = ["A valid administrator identifier is required."];
        }

        var trimmedReason = command.RemovalReason?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedReason))
        {
            errors["removalReason"] = ["Removal reason is required."];
        }
        else if (trimmedReason.Length < Room.MinRemovalReasonLength || trimmedReason.Length > Room.MaxRemovalReasonLength)
        {
            errors["removalReason"] = [$"Removal reason must be between {Room.MinRemovalReasonLength} and {Room.MaxRemovalReasonLength} characters."];
        }

        if (errors.Count > 0)
        {
            throw new RequestValidationException(errors);
        }

        return (command.RoomId.Trim(), command.AdminId, trimmedReason);
    }
}
