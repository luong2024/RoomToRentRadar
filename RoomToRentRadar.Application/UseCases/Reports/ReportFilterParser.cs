using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;

namespace RoomToRentRadar.Application.UseCases.Reports;

internal static class ReportFilterParser
{
    public static ReportStatus ParseStatus(string rawStatus)
    {
        var trimmed = rawStatus.Trim();
        if (string.Equals(trimmed, nameof(ReportStatus.Open), StringComparison.OrdinalIgnoreCase))
        {
            return ReportStatus.Open;
        }

        if (string.Equals(trimmed, nameof(ReportStatus.Dismissed), StringComparison.OrdinalIgnoreCase))
        {
            return ReportStatus.Dismissed;
        }

        if (string.Equals(trimmed, nameof(ReportStatus.ActionTaken), StringComparison.OrdinalIgnoreCase))
        {
            return ReportStatus.ActionTaken;
        }

        throw new DomainValidationException(
            "Status must be 'Open', 'Dismissed', or 'ActionTaken'.",
            ProblemCodes.ValidationFailed);
    }

    public static ReportTargetType ParseTargetType(string rawTargetType)
    {
        var trimmed = rawTargetType.Trim();
        if (string.Equals(trimmed, nameof(ReportTargetType.Listing), StringComparison.OrdinalIgnoreCase))
        {
            return ReportTargetType.Listing;
        }

        if (string.Equals(trimmed, nameof(ReportTargetType.User), StringComparison.OrdinalIgnoreCase))
        {
            return ReportTargetType.User;
        }

        throw new DomainValidationException(
            "TargetType must be 'Listing' or 'User'.",
            ProblemCodes.ValidationFailed);
    }

    public static ReportReason ParseReason(string rawReason)
    {
        var trimmed = rawReason.Trim();
        if (trimmed.Length > 0
            && char.IsLetter(trimmed[0])
            && Enum.TryParse<ReportReason>(trimmed, ignoreCase: true, out var parsed)
            && Enum.IsDefined(parsed))
        {
            return parsed;
        }

        throw new DomainValidationException(
            "Reason must be a valid ReportReason value.",
            ProblemCodes.ValidationFailed);
    }
}
