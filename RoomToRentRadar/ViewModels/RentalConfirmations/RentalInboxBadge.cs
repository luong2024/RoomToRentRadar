using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Services.RentalConfirmations;

namespace RoomToRentRadar.ViewModels.RentalConfirmations;

public sealed class RentalInboxBadge(IRentalWorkspaceService service, IAuthSessionState session)
{
    private CancellationTokenSource? _load;

    public async Task RefreshAsync(Action<bool> setVisible)
    {
        Cancel();
        using var load = new CancellationTokenSource();
        _load = load;
        try
        {
            var hasUnread = await HasUnreadAsync(load.Token);
            if (ReferenceEquals(load, _load))
                setVisible(hasUnread);
        }
        finally
        {
            if (ReferenceEquals(load, _load))
                _load = null;
        }
    }

    public void Cancel()
    {
        var load = _load;
        _load = null;
        load?.Cancel();
    }

    private async Task<bool> HasUnreadAsync(CancellationToken token)
    {
        var user = session.CurrentUser;
        if (!session.IsAuthenticated || user is null ||
            !string.Equals(user.Role, UserRoleConstants.Student, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(user.Role, UserRoleConstants.Landlord, StringComparison.OrdinalIgnoreCase))
            return false;

        var epoch = session.SessionEpoch;
        try
        {
            var result = await service.GetUnreadCountAsync((user.Id, epoch), token);
            return !token.IsCancellationRequested && session.IsAuthenticated &&
                session.SessionEpoch == epoch && session.CurrentUser?.Id == user.Id && result.Count > 0;
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException
            or System.Text.Json.JsonException)
        {
            return false;
        }
    }
}
