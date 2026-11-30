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
    Action<IReadOnlyList<GeoCoordinate>> moveToBoundary)
{
    private Func<Guid, Task>? _pendingAction;
    private bool _isRunning;

    public Task ResumeAsync(bool returnedFromSignIn)
    {
        var action = _pendingAction;
        _pendingAction = null;
        return action is not null && returnedFromSignIn && authenticationSession.IsAuthenticated
            ? RunAsync(action)
            : Task.CompletedTask;
    }

    public Task SaveAsync() =>
        RunAsync(async accountId =>
        {
            var name = await page.DisplayPromptAsync("Save area", "Name this search area.", "Save", maxLength: 60);
            if (!string.IsNullOrWhiteSpace(name) && CanAccessSavedAreas(accountId) &&
                await viewModel.SaveCurrentAreaAsync(accountId, name))
            {
                await page.DisplayAlertAsync("Area saved", name.Trim(), "OK");
            }
        });

    public Task ManageAsync() =>
        RunAsync(async accountId =>
        {
            var areas = await viewModel.GetSavedAreasAsync(accountId);
            if (!CanAccessSavedAreas(accountId))
                return;

            if (areas.Count == 0)
            {
                await page.DisplayAlertAsync("Saved areas", "Save a confirmed area to search it again later.", "OK");
                return;
            }

            var labels = areas.Select((area, index) => $"{index + 1}. {area.Name}").ToArray();
            var selection = await page.DisplayActionSheetAsync("Saved areas", "Cancel", null, labels);
            int index = Array.IndexOf(labels, selection);
            if (index < 0 || !CanAccessSavedAreas(accountId))
                return;

            var area = areas[index];
            var action = await page.DisplayActionSheetAsync(area.Name, "Cancel", "Delete", "Open", "Rename");
            if (!CanAccessSavedAreas(accountId))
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
                    if (!string.IsNullOrWhiteSpace(name) && CanAccessSavedAreas(accountId))
                        await viewModel.RenameSavedAreaAsync(accountId, area.Id, name);
                    break;
                case "Delete":
                    if (await page.DisplayAlertAsync("Delete saved area?", area.Name, "Delete", "Cancel") &&
                        CanAccessSavedAreas(accountId))
                        await viewModel.DeleteSavedAreaAsync(accountId, area.Id);
                    break;
            }
        });

    private bool CanAccessSavedAreas(Guid accountId) =>
        authenticationSession.IsAuthenticated && authenticationSession.CurrentUser?.Id == accountId;

    private async Task RunAsync(Func<Guid, Task> action)
    {
        if (_isRunning)
            return;

        _isRunning = true;
        try
        {
            await authenticationSession.EnsureInitializedAsync();
            if (authenticationSession.CurrentUser is not { } user || !CanAccessSavedAreas(user.Id))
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
                    _pendingAction = null;
                    throw;
                }
                return;
            }

            await action(user.Id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            await page.DisplayAlertAsync("Saved areas", "Couldn’t complete the action. Try again.", "OK");
        }
        finally
        {
            _isRunning = false;
        }
    }
}
