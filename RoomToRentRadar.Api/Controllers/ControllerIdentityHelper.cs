using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;

namespace RoomToRentRadar.Api.Controllers;

public static class ControllerIdentityHelper
{
    public const string UserIdHeader = "X-User-Id";
    public const string UserRoleHeader = "X-User-Role";

    public static bool TryResolveUserId(
        ControllerBase controller,
        out string userId,
        out ActionResult? errorResult)
    {
        var raw = GetExplicitUserId(controller) ?? GetDevelopmentFallbackUserId(controller);

        if (string.IsNullOrWhiteSpace(raw) || raw.Trim().Length > 100)
        {
            userId = string.Empty;
            errorResult = controller.Problem(
                detail: $"Thiếu thông tin người dùng (cần JWT claim hoặc header '{UserIdHeader}' <= 100 ký tự).",
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Chưa xác thực người dùng");
            return false;
        }

        userId = raw.Trim();
        errorResult = null;
        return true;
    }

    /// <summary>
    /// Định danh do client gửi thật (JWT claim hoặc header <see cref="UserIdHeader"/>), KHÔNG dùng DevAuth fallback;
    /// null nếu không có. Dùng khi cần phân biệt từng người dùng (vd. chặn báo cáo trùng US12).
    /// </summary>
    public static string? GetExplicitUserId(ControllerBase controller)
    {
        var claimId = controller.User?.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? controller.User?.FindFirstValue("sub");
        if (IsJwtAuthenticated(controller))
        {
            // Đã có JWT hợp lệ: chỉ tin claim trong token, bỏ qua header X-User-Id (chống giả mạo danh tính).
            return string.IsNullOrWhiteSpace(claimId) ? null : claimId;
        }

        var raw = !string.IsNullOrWhiteSpace(claimId)
            ? claimId
            : controller.Request?.Headers[UserIdHeader].FirstOrDefault();
        return string.IsNullOrWhiteSpace(raw) ? null : raw;
    }

    /// <summary>
    /// true khi request mang JWT đã được <c>RadarJwtAuthenticationHandler</c> xác thực.
    /// Khi đó header <see cref="UserIdHeader"/>/<see cref="UserRoleHeader"/> KHÔNG được dùng để leo quyền.
    /// </summary>
    public static bool IsJwtAuthenticated(ControllerBase controller) =>
        controller.User?.Identity?.IsAuthenticated == true;

    /// <summary>
    /// Chỉ môi trường Development: khi chưa có đăng nhập (US13) và app MAUI chưa gửi header,
    /// dùng <c>DevAuth:FallbackUserId</c> trong appsettings.Development.json. Không cấp quyền Moderator.
    /// </summary>
    private static string? GetDevelopmentFallbackUserId(ControllerBase controller)
    {
        var services = controller.HttpContext?.RequestServices;
        if (services?.GetService<IWebHostEnvironment>() is not { } env || !env.IsDevelopment())
        {
            return null;
        }

        return services.GetService<IConfiguration>()?["DevAuth:FallbackUserId"];
    }

    public static string? GetExplicitRole(ControllerBase controller)
    {
        var claimRole = controller.User?.FindFirstValue(ClaimTypes.Role)
            ?? controller.User?.FindFirstValue("role");
        if (IsJwtAuthenticated(controller))
        {
            // Role chỉ lấy từ JWT; header X-User-Role bị bỏ qua để tránh Student tự gán Moderator.
            return string.IsNullOrWhiteSpace(claimRole) ? null : claimRole.Trim();
        }

        var raw = !string.IsNullOrWhiteSpace(claimRole)
            ? claimRole
            : controller.Request?.Headers[UserRoleHeader].FirstOrDefault();
        return string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
    }

    /// <summary>
    /// Xác thực chủ trọ (US08/US11). Nếu có role tường minh (JWT hoặc header <see cref="UserRoleHeader"/>)
    /// mà không phải Landlord/Admin/Moderator thì chặn 403 Forbidden.
    /// </summary>
    public static bool TryResolveLandlord(
        ControllerBase controller,
        out string landlordId,
        out ActionResult? errorResult)
    {
        if (!TryResolveUserId(controller, out landlordId, out errorResult))
        {
            return false;
        }

        var explicitRole = GetExplicitRole(controller);
        if (!string.IsNullOrWhiteSpace(explicitRole) || IsJwtAuthenticated(controller))
        {
            bool allowed = string.Equals(explicitRole, "Landlord", StringComparison.OrdinalIgnoreCase)
                || string.Equals(explicitRole, "Admin", StringComparison.OrdinalIgnoreCase)
                || string.Equals(explicitRole, "Moderator", StringComparison.OrdinalIgnoreCase);

            if (!allowed)
            {
                errorResult = controller.Problem(
                    detail: "Chỉ tài khoản vai trò Chủ trọ (Landlord) mới được đăng hoặc chỉnh sửa tin phòng.",
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Không có quyền chủ trọ");
                return false;
            }
        }

        errorResult = null;
        return true;
    }

    public static bool TryResolveModerator(
        ControllerBase controller,
        out string moderatorId,
        out ActionResult? errorResult)
    {
        if (!TryResolveUserId(controller, out moderatorId, out errorResult))
        {
            return false;
        }

        bool hasModeratorRole = controller.User?.IsInRole("Moderator") == true
            || controller.User?.IsInRole("Admin") == true;

        if (!hasModeratorRole && !IsJwtAuthenticated(controller))
        {
            var headerRole = controller.Request?.Headers[UserRoleHeader].FirstOrDefault()?.Trim();
            hasModeratorRole = string.Equals(headerRole, "Moderator", StringComparison.OrdinalIgnoreCase)
                || string.Equals(headerRole, "Admin", StringComparison.OrdinalIgnoreCase);
        }

        if (!hasModeratorRole)
        {
            errorResult = controller.Problem(
                detail: $"Chỉ tài khoản vai trò Moderator/Admin (JWT role hoặc header '{UserRoleHeader}: Moderator') mới được thao tác kiểm duyệt.",
                statusCode: StatusCodes.Status403Forbidden,
                title: "Không có quyền kiểm duyệt");
            return false;
        }

        errorResult = null;
        return true;
    }
}
