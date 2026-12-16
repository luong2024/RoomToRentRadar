using System.ComponentModel.DataAnnotations;

namespace RoomToRentRadar.Api.Models
{
    // ============================================================================
    // US12 / T12.1 — "M" of the MVC Web API: DTOs of HouseRulesController.
    // Reuses ErrorResponse (AuthModels.cs).
    // ============================================================================

    /// <summary>The four structured rules of a room at one version (US12 AC1).</summary>
    public sealed record HouseRuleVersionResponse(
        int RoomId,
        int VersionNumber,
        string QuietHours,
        string GuestPolicy,
        string CookingRules,
        string ParkingRules,
        string UpdatedAt);

    public sealed record HouseRulesHistoryResponse(
        int RoomId,
        HouseRuleVersionResponse Current,
        IReadOnlyList<HouseRuleVersionResponse> Versions);

    /// <summary>
    /// New rules for a room. <paramref name="ExpectedVersion"/> is optional: send the version you loaded and
    /// the server answers 409 if somebody saved a newer one meanwhile, instead of overwriting it.
    /// </summary>
    public sealed record SaveHouseRulesRequest(
        [Required(ErrorMessage = "Giờ giữ yên lặng không được để trống.")]
        [StringLength(200, ErrorMessage = "Giờ giữ yên lặng tối đa 200 ký tự.")]
        string QuietHours,
        [Required(ErrorMessage = "Quy định khách đến chơi không được để trống.")]
        [StringLength(200, ErrorMessage = "Quy định khách đến chơi tối đa 200 ký tự.")]
        string GuestPolicy,
        [Required(ErrorMessage = "Quy định nấu ăn không được để trống.")]
        [StringLength(200, ErrorMessage = "Quy định nấu ăn tối đa 200 ký tự.")]
        string CookingRules,
        [Required(ErrorMessage = "Quy định gửi xe không được để trống.")]
        [StringLength(200, ErrorMessage = "Quy định gửi xe tối đa 200 ký tự.")]
        string ParkingRules,
        int? ExpectedVersion = null);
}
