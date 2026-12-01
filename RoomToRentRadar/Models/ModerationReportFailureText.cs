using System.Net;

namespace RoomToRentRadar.Models;

public readonly record struct ModerationReportFailure(string Text, bool IsBlocking, bool ShouldLog);

public static class ModerationReportFailureText
{
    private const string ClaimConflictCode = "claim_conflict";
    private const string NotClaimOwnerCode = "not_claim_owner";
    private const string InvalidReportStateCode = "invalid_report_state";
    private const string ResolutionConflictCode = "resolution_conflict";
    private const string InvalidListingTransitionCode = "invalid_listing_transition";
    private const string ReportNotFoundCode = "report_not_found";

    public static ModerationReportFailure ForLoad(HttpStatusCode statusCode) => statusCode switch
    {
        HttpStatusCode.Unauthorized => new(
            "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.", true, true),
        HttpStatusCode.Forbidden => new(
            "Tài khoản của bạn không có quyền kiểm duyệt báo cáo.", true, true),
        HttpStatusCode.NotFound => new(
            "Nhóm báo cáo không còn tồn tại.", true, true),
        _ => new(
            "Không thể tải chi tiết nhóm báo cáo. Kiểm tra kết nối và thử lại.", true, true)
    };

    public static ModerationReportFailure ForAction(string? code, HttpStatusCode statusCode)
    {
        switch (code)
        {
            case ClaimConflictCode:
                return new("Nhóm báo cáo đã được điều hành viên khác nhận xử lý.", false, false);
            case NotClaimOwnerCode:
                return new("Bạn không phải người nhận xử lý nhóm báo cáo này.", false, false);
            case InvalidReportStateCode:
                return new("Nhóm báo cáo không còn báo cáo nào đang mở.", false, false);
            case ResolutionConflictCode:
                return new("Nhóm báo cáo vừa được xử lý bởi người khác.", false, false);
            case InvalidListingTransitionCode:
                return new("Không thể đổi trạng thái tin đăng ở trạng thái hiện tại.", false, false);
            case ReportNotFoundCode:
                return new("Nhóm báo cáo không còn tồn tại.", true, false);
        }

        return statusCode switch
        {
            HttpStatusCode.Unauthorized => new(
                "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.", true, false),
            HttpStatusCode.Forbidden => new(
                "Bạn không có quyền thực hiện thao tác này.", false, false),
            HttpStatusCode.Conflict => new(
                "Thao tác không thể hoàn tất do trạng thái nhóm báo cáo vừa thay đổi.", false, false),
            _ => new(
                "Không thể hoàn tất thao tác. Kiểm tra kết nối và thử lại.", false, true)
        };
    }
}
