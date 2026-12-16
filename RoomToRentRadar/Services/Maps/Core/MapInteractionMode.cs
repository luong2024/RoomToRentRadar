namespace RoomToRentRadar.Services.Maps.Core;

/// <summary>What a map is for, and so which touches it takes (ADR-014).</summary>
public enum MapInteractionMode
{
    /// <summary>The search map: pan, zoom, tap and drag.</summary>
    Interactive,

    /// <summary>Placing one pin inside a scrolling form: pan, zoom, tap and drag the pin.</summary>
    PinPicker,

    /// <summary>A still picture inside a page: swipes scroll the page, a tap opens the map.</summary>
    Preview
}
