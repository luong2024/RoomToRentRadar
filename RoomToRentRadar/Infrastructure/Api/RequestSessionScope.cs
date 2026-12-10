using RoomToRentRadar.Core.Interfaces;

namespace RoomToRentRadar.Infrastructure.Api;

internal sealed class RequestSessionScope : IDisposable
{
    private static readonly AsyncLocal<RequestSessionScope?> CurrentScope = new();
    private readonly RequestSessionScope? _previous;
    private readonly IAuthenticationSessionService _session;
    private readonly Guid _userId;
    private readonly long _epoch;
    private readonly CancellationTokenSource _cancellation;

    public RequestSessionScope(IAuthenticationSessionService session, Guid userId, CancellationToken cancellationToken)
    {
        _session = session;
        _userId = userId;
        _epoch = session.SessionEpoch;
        _cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _previous = CurrentScope.Value;
        session.CurrentUserChanged += OnUserChanged;
        CurrentScope.Value = this;
        try { ThrowIfChanged(); }
        catch { Dispose(); throw; }
    }

    public CancellationToken Token => _cancellation.Token;
    public static void VerifyCurrent() => CurrentScope.Value?.ThrowIfChanged();

    public void ThrowIfChanged()
    {
        Token.ThrowIfCancellationRequested();
        if (!_session.IsAuthenticated || _session.SessionEpoch != _epoch || _session.CurrentUser?.Id != _userId)
            throw new OperationCanceledException("The authentication session changed during the request.");
    }

    private void OnUserChanged(object? sender, Core.Models.Authentication.AuthUser? user)
    {
        if (!_session.IsAuthenticated || _session.SessionEpoch != _epoch || user?.Id != _userId)
        {
            try { _cancellation.Cancel(); }
            catch (ObjectDisposedException) { }
        }
    }

    public void Dispose()
    {
        _session.CurrentUserChanged -= OnUserChanged;
        CurrentScope.Value = _previous;
        _cancellation.Dispose();
    }
}
