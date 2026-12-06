namespace RoomToRentRadar.Services.Chat.Core;

/// <summary>
/// Posts work to the UI thread so realtime callbacks (thread-pool) can safely touch bound collections.
/// Kept as an interface so chat logic stays pure C# and unit-testable (US14).
/// </summary>
public interface IUiDispatcher
{
    void Post(Action action);
}
