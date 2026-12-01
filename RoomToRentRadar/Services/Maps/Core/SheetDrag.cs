namespace RoomToRentRadar.Services.Maps.Core;

public enum SheetDragResult
{
    Stay,
    Up,
    Down
}

/// <summary>Decides what a finger drag on the map's cards and sheets means (SCR-MAP-01).</summary>
public static class SheetDrag
{
    /// <summary>A shorter drag is taken as a wobble and springs back.</summary>
    public const double ThresholdDips = 56;

    /// <param name="totalY">Distance dragged since the finger went down; negative is upwards.</param>
    public static SheetDragResult Decide(double totalY) => totalY switch
    {
        <= -ThresholdDips => SheetDragResult.Up,
        >= ThresholdDips => SheetDragResult.Down,
        _ => SheetDragResult.Stay
    };
}
