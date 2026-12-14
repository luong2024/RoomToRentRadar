using System.ComponentModel.DataAnnotations;

namespace RoomToRentRadar.Api.Models
{
    // ============================================================================
    // US12 / T12.1 — "M" of the MVC Web API: request/response DTOs for HouseRulesController.
    // Reuses ErrorResponse from AuthModels.cs.
    // ============================================================================

    public sealed record SaveHouseRuleRequest(
        [Required(ErrorMessage = "Quy định giờ yên tĩnh không được để trống.")]
        [StringLength(300, MinimumLength = 2, ErrorMessage = "Quy định giờ yên tĩnh phải từ 2 đến 300 ký tự.")]
        string QuietHours,
        [Required(ErrorMessage = "Quy định tiếp khách không được để trống.")]
        [StringLength(500, MinimumLength = 2, ErrorMessage = "Quy định tiếp khách phải từ 2 đến 500 ký tự.")]
        string GuestPolicy,
        [Required(ErrorMessage = "Quy định nấu ăn không được để trống.")]
        [StringLength(500, MinimumLength = 2, ErrorMessage = "Quy định nấu ăn phải từ 2 đến 500 ký tự.")]
        string CookingRules,
        [Required(ErrorMessage = "Quy định gửi xe không được để trống.")]
        [StringLength(500, MinimumLength = 2, ErrorMessage = "Quy định gửi xe phải từ 2 đến 500 ký tự.")]
        string ParkingRules,
        int? ExpectedVersion = null);

    public sealed record HouseRuleVersionResponse(
        int Id,
        int RoomId,
        int VersionNumber,
        string QuietHours,
        string GuestPolicy,
        string CookingRules,
        string ParkingRules,
        string UpdatedAt,
        bool IsCurrent);

    public sealed record HouseRuleHistoryResponse(
        int RoomId,
        HouseRuleVersionResponse? Current,
        IReadOnlyList<HouseRuleVersionResponse> Versions);
}
