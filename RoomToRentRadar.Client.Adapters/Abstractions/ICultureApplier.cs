namespace RoomToRentRadar.Client.Adapters.Abstractions;

/// <summary>
/// Applies a normalized language code (<c>en</c> or <c>vi</c>) to the UI localization host.
/// </summary>
public interface ICultureApplier
{
    void Apply(string languageCode);
}
