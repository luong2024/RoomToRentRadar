using System.ComponentModel.DataAnnotations;

namespace RoomToRentRadar.Api.Models;

public sealed record SubmitRentalIssue(
    [Range(1, int.MaxValue)] int RoomId,
    [Required, StringLength(500, MinimumLength = 5)] string Reason);

public sealed record RentalIssueNotice(int Id, int RoomId, string Reason, string Status, string CreatedAt);
