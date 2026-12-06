namespace RoomToRentRadar.Domain.Enums;

/// <summary>
/// Outcome of evaluating a room listing against a saved search and its alert rules.
/// </summary>
public enum AlertEvaluationOutcome
{
    Eligible = 0,
    AlertDisabled = 1,
    AlertPaused = 2,
    ListingNotDisplayable = 3,
    SelfOwnedListing = 4,
    CriteriaNotMatched = 5,
    AlreadyNotified = 6,
    DailyLimitReached = 7
}
