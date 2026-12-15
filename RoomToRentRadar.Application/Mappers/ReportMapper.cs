using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.Mappers;

internal static class ReportMapper
{
    public static ReportDto ToDto(ReportQueueRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return new ReportDto(
            Id: row.Id,
            RoomId: row.RoomId,
            RoomTitle: row.RoomTitle,
            RoomStatus: row.RoomStatus,
            ReporterId: row.ReporterId,
            ReporterName: row.ReporterName,
            Reason: row.Reason,
            Note: row.Note,
            Status: row.Status,
            IsHighPriority: row.IsHighPriority,
            CreatedAtUtc: row.CreatedAtUtc,
            ResolvedAtUtc: row.ResolvedAtUtc,
            ResolutionNote: row.ResolutionNote,
            TargetType: row.TargetType,
            TargetUserId: row.TargetUserId,
            TargetUserName: row.TargetUserName,
            TargetUserRole: row.TargetUserRole,
            EnforcementAction: row.EnforcementAction,
            ConversationId: row.ConversationId,
            Version: row.Version);
    }

    public static ReportDetailDto ToDetailDto(
        ReportDetailRow row,
        IPhotoStoragePort photoStorage,
        DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(photoStorage);

        var reporter = new ReportReporterContextDto(
            Id: row.Reporter.Id,
            FullName: row.Reporter.FullName,
            Email: row.Reporter.Email,
            Role: row.Reporter.Role);

        ReportListingContextDto? listing = null;
        if (row.Listing is not null)
        {
            var coverThumbUrl = string.IsNullOrWhiteSpace(row.Listing.CoverThumbStoragePath)
                ? null
                : photoStorage.GetPublicUrl(row.Listing.CoverThumbStoragePath);
            var landlordIsLocked = row.Listing.LandlordIsLockedByAdmin
                || (row.Listing.LandlordLockoutEndUtc.HasValue && row.Listing.LandlordLockoutEndUtc.Value > utcNow);

            listing = new ReportListingContextDto(
                RoomId: row.Listing.RoomId,
                Title: row.Listing.Title,
                Status: row.Listing.Status,
                MonthlyRentVnd: row.Listing.MonthlyRentVnd,
                AddressDisplay: row.Listing.AddressDisplay,
                CoverThumbUrl: coverThumbUrl,
                LandlordId: row.Listing.LandlordId,
                LandlordName: row.Listing.LandlordName,
                LandlordEmail: row.Listing.LandlordEmail,
                LandlordPhoneNumber: row.Listing.LandlordPhoneNumber,
                LandlordIsVerified: row.Listing.LandlordIsVerified,
                LandlordIsLocked: landlordIsLocked);
        }

        ReportUserContextDto? targetUser = null;
        if (row.TargetUser is not null)
        {
            var userIsLocked = row.TargetUser.IsLockedByAdmin
                || (row.TargetUser.LockoutEndUtc.HasValue && row.TargetUser.LockoutEndUtc.Value > utcNow);

            targetUser = new ReportUserContextDto(
                UserId: row.TargetUser.UserId,
                FullName: row.TargetUser.FullName,
                Email: row.TargetUser.Email,
                PhoneNumber: row.TargetUser.PhoneNumber,
                Role: row.TargetUser.Role,
                IsVerified: row.TargetUser.IsVerified,
                IsLocked: userIsLocked,
                IsLockedByAdmin: row.TargetUser.IsLockedByAdmin,
                AdminLockReason: row.TargetUser.AdminLockReason,
                CreatedAtUtc: row.TargetUser.CreatedAtUtc);
        }

        ReportChatSnippetDto? chatSnippet = null;
        if (row.ChatSnippet is not null)
        {
            var messages = row.ChatSnippet.Messages
                .Select(m => new ReportChatMessageDto(
                    Id: m.Id,
                    SenderId: m.SenderId,
                    SenderName: m.SenderName,
                    SenderRole: m.SenderRole,
                    Body: m.Body,
                    SentAtUtc: m.SentAtUtc))
                .ToList();

            chatSnippet = new ReportChatSnippetDto(
                ConversationId: row.ChatSnippet.ConversationId,
                RoomId: row.ChatSnippet.RoomId,
                RoomTitle: row.ChatSnippet.RoomTitle,
                Messages: messages);
        }

        return new ReportDetailDto(
            Id: row.Id,
            TargetType: row.TargetType,
            Reason: row.Reason,
            Note: row.Note,
            Status: row.Status,
            IsHighPriority: row.IsHighPriority,
            ViolationHistoryCount: row.ViolationHistoryCount,
            OpenReportsCount: row.OpenReportsCount,
            Reporter: reporter,
            Listing: listing,
            TargetUser: targetUser,
            ChatSnippet: chatSnippet,
            ResolvedByUserId: row.ResolvedByUserId,
            ResolvedByUserName: row.ResolvedByUserName,
            EnforcementAction: row.EnforcementAction,
            ResolutionNote: row.ResolutionNote,
            CreatedAtUtc: row.CreatedAtUtc,
            ResolvedAtUtc: row.ResolvedAtUtc,
            Version: row.Version);
    }

    public static MyReportDto ToMyReportDto(MyReportRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return new MyReportDto(
            Id: row.Id,
            TargetType: row.TargetType,
            TargetId: row.TargetId,
            TargetSummary: row.TargetSummary,
            Reason: row.Reason,
            Note: row.Note,
            Status: row.Status,
            CreatedAtUtc: row.CreatedAtUtc,
            ResolvedAtUtc: row.ResolvedAtUtc,
            ResolutionNote: row.ResolutionNote);
    }
}
