namespace RoomToRentRadar.Services.Favourites.Core;

/// <summary>
/// UI-agnostic feedback port for favourite undo snackbars and error toasts (US06 AC4, BR-FAV-03, UC-10 E1/E2).
/// Implemented in the MAUI layer; mocked in unit tests.
/// </summary>
public interface IFavouriteFeedbackService
{
    Task ShowUndoRemovedAsync(string roomTitle, Func<Task> onUndoAsync, CancellationToken ct = default);

    Task DismissUndoAsync(CancellationToken ct = default);

    Task ShowErrorAsync(string errorResourceKey, CancellationToken ct = default);

    Task ShowInfoAsync(string messageResourceKey, CancellationToken ct = default);
}
