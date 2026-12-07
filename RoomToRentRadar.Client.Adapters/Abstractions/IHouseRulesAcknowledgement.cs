namespace RoomToRentRadar.Client.Adapters.Abstractions;

/// <summary>
/// Tracks whether the user has acknowledged a listing's house rules before contacting the landlord (BR-HR-03).
/// </summary>
public interface IHouseRulesAcknowledgement
{
    bool HasSeen(string roomId);

    void MarkSeen(string roomId);
}
