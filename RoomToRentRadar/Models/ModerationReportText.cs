using RoomToRentRadar.Shared.Listings;
using RoomToRentRadar.Shared.Moderation;
using RoomToRentRadar.Shared.Reports;

namespace RoomToRentRadar.Models;

public static class ModerationReportText
{
    public static string ForReason(ListingReportReason reason) => reason switch
    {
        ListingReportReason.Spam => "Spam",
        ListingReportReason.WrongInfo => "Thông tin sai",
        ListingReportReason.Scam => "Lừa đảo",
        ListingReportReason.Offensive => "Nội dung phản cảm",
        ListingReportReason.AlreadyRented => "Đã cho thuê",
        _ => reason.ToString()
    };

    public static string ForReportStatus(ListingReportStatus status) => status switch
    {
        ListingReportStatus.Open => "Mới",
        ListingReportStatus.InReview => "Đang xem xét",
        ListingReportStatus.Resolved => "Đã xử lý",
        ListingReportStatus.Dismissed => "Đã bỏ qua",
        _ => status.ToString()
    };

    public static string ForListingStatus(ListingStatus status) => status switch
    {
        ListingStatus.Draft => "Nháp",
        ListingStatus.PendingReview => "Chờ duyệt",
        ListingStatus.Published => "Đang đăng",
        ListingStatus.Hidden => "Đã ẩn",
        ListingStatus.Removed => "Đã gỡ",
        _ => status.ToString()
    };

    public static string ForResolutionAction(ModerationResolutionAction action) => action switch
    {
        ModerationResolutionAction.Dismiss => "Bỏ qua báo cáo",
        ModerationResolutionAction.HideListing => "Ẩn tin đăng",
        ModerationResolutionAction.RemoveListing => "Gỡ tin đăng",
        ModerationResolutionAction.WarnOwner => "Cảnh báo chủ trọ",
        _ => action.ToString()
    };
}