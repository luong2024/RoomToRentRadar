using System.Text.Json;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Infrastructure.Services;
using RoomToRentRadar.Models.MapSearch;
using RoomToRentRadar.ViewModels.MapSearch;

namespace RoomToRentRadar.Views.MapSearch;

internal sealed class SavedMapAreaActions(
    Page page,
    MapSearchViewModel viewModel,
    IAuthenticationSessionService authenticationSession,
    Action<IReadOnlyList<GeoCoordinate>> moveToBoundary,
    Action synchronizeMapSession)
{
    private readonly record struct SavedAreaSession(Guid AccountId, long Epoch);

    private Func<SavedAreaSession, Task>? _pendingAction;
    private bool _isRunning;

    public void DiscardPendingAction() => _pendingAction = null;

    public Task ResumeAsync(bool returnedFromSignIn)
    {
        var action = _pendingAction;
        DiscardPendingAction();
        return action is not null && returnedFromSignIn && authenticationSession.IsAuthenticated
            ? RunAsync(action)
            : Task.CompletedTask;
    }

    public Task SaveAsync() =>
        RunAsync(async session =>
        {
            var name = await page.DisplayPromptAsync("Save area", "Name this search area.", "Save", maxLength: 60);
            if (!string.IsNullOrWhiteSpace(name) && IsCurrent(session) &&
                await viewModel.SaveCurrentAreaAsync(session.AccountId, name) && IsCurrent(session))
            {
                await page.DisplayAlertAsync("Area saved", name.Trim(), "OK");
            }
        });

    public Task ManageAsync() =>
        RunAsync(async session =>
        {
            var areas = await viewModel.GetSavedAreasAsync(session.AccountId);
            if (!IsCurrent(session))
                return;

            if (areas.Count == 0)
            {
                await page.DisplayAlertAsync("Saved areas", "Save a confirmed area to search it again later.", "OK");
                return;
            }

            var labels = areas.Select((area, index) => $"{index + 1}. {area.Name}").ToArray();
            var selection = await page.DisplayActionSheetAsync("Saved areas", "Cancel", null, labels);
            int index = Array.IndexOf(labels, selection);
            if (index < 0 || !IsCurrent(session))
                return;

            var area = areas[index];
            var action = await page.DisplayActionSheetAsync(area.Name, "Cancel", "Delete", "Open", "Rename");
            if (!IsCurrent(session))
                return;

            switch (action)
            {
                case "Open":
                    var search = viewModel.OpenSavedAreaAsync(area);
                    moveToBoundary(area.Boundary);
                    await search;
                    break;
                case "Rename":
                    var name = await page.DisplayPromptAsync("Rename area", "Enter a new name.", "Save",
                        maxLength: 60, initialValue: area.Name);
                    if (!string.IsNullOrWhiteSpace(name) && IsCurrent(session))
                        await viewModel.RenameSavedAreaAsync(session.AccountId, area.Id, name);
                    break;
                case "Delete":
                    if (await page.DisplayAlertAsync("Delete saved area?", area.Name, "Delete", "Cancel") &&
                        IsCurrent(session))
                        await viewModel.DeleteSavedAreaAsync(session.AccountId, area.Id);
                    break;
            }
        });

    private bool IsCurrent(SavedAreaSession session) =>
        authenticationSession.IsAuthenticated &&
        authenticationSession.CurrentUser?.Id == session.AccountId &&
        authenticationSession.SessionEpoch == session.Epoch;

    private async Task RunAsync(Func<SavedAreaSession, Task> action)
    {
        if (_isRunning)
            return;

        _isRunning = true;
        try
        {
            await authenticationSession.EnsureInitializedAsync();
            synchronizeMapSession();
            var epoch = authenticationSession.SessionEpoch;
            if (authenticationSession.CurrentUser is not { } user ||
                !IsCurrent(new SavedAreaSession(user.Id, epoch)))
            {
                if (Shell.Current is not { } shell)
                    return;

                _pendingAction = action;
                try
                {
                    await shell.GoToAsync(RouteGuardService.BuildLoginRedirectRoute($"//{AppRoutes.MapSearch}"));
                }
                catch
                {
                    DiscardPendingAction();
                    throw;
                }
                return;
            }

            await action(new SavedAreaSession(user.Id, epoch));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or JsonException or InvalidDataException or InvalidOperationException)
        {
            await page.DisplayAlertAsync("Saved areas", "Couldn’t complete the action. Try again.", "OK");
        }
        finally
        {
            _isRunning = false;
        }
    }
}
