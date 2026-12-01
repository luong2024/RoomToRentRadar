namespace RoomToRentRadar.Services.Maps.Core;

/// <summary>Controls device screen wake lock while turn-by-turn guidance is active (BR-DIR-04).</summary>
public interface IScreenService
{
    void SetKeepScreenOn(bool keepScreenOn);
}
