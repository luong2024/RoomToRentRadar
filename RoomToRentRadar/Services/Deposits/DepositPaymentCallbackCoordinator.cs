using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;

namespace RoomToRentRadar.Services.Deposits;

public enum DepositReturnSignalSource
{
    AppResume = 0,
    CallbackUri = 1
}

/// <summary>
/// Signal notifying the active Payment Result screen that the student returned from the external Sandbox browser.
/// Never carries a trusted payment status from callback query parameters; it only triggers Backend reconciliation.
/// </summary>
public sealed record DepositReturnSignal(
    Guid TransactionId,
    string? TransactionCode,
    string RoomId,
    Guid UserId,
    long SessionEpoch,
    DepositReturnSignalSource Source,
    DateTimeOffset ReceivedAtUtc);

/// <summary>
/// Coordinates Sandbox browser return signals from Window lifecycle (Activated/Resumed) and optional
/// App Link / custom-scheme callbacks while enforcing strict session isolation, route validation,
/// transaction matching, and duplicate signal suppression.
/// </summary>
public interface IDepositPaymentCallbackCoordinator
{
    event EventHandler<DepositReturnSignal>? ReturnSignalReceived;

    void MarkBrowserPaymentLaunched(Guid transactionId, string? transactionCode, string roomId);

    void ClearPendingBrowserHandoff(Guid? transactionId = null);

    void SetResultScreenActive(Guid transactionId, bool isActive);

    bool IsResultScreenActive(Guid transactionId);

    bool TryHandleCallbackUri(Uri? callbackUri);

    bool NotifyAppResumed();
}

public sealed class DepositPaymentCallbackCoordinator : IDepositPaymentCallbackCoordinator, IDisposable
{
    public const string CustomCallbackScheme = "com.companyname.roomtorentradar";
    public const string ExpectedReturnPathSuffix = "/payments/momo/return";
    private static readonly TimeSpan DuplicateSignalWindow = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan HandoffMaxAge = TimeSpan.FromHours(2);

    private readonly IAuthSessionState _sessionState;
    private readonly TimeProvider _timeProvider;
    private readonly object _gate = new();

    private PendingBrowserHandoff? _pendingHandoff;
    private Guid? _activeResultTransactionId;
    private (Guid TransactionId, long SessionEpoch, DateTimeOffset AtUtc)? _lastDispatchedSignal;
    private bool _disposed;

    public event EventHandler<DepositReturnSignal>? ReturnSignalReceived;

    public DepositPaymentCallbackCoordinator(
        IAuthSessionState sessionState,
        TimeProvider? timeProvider = null)
    {
        _sessionState = sessionState ?? throw new ArgumentNullException(nameof(sessionState));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _sessionState.CurrentUserChanged += OnCurrentUserChanged;
    }

    public void MarkBrowserPaymentLaunched(Guid transactionId, string? transactionCode, string roomId)
    {
        if (transactionId == Guid.Empty || string.IsNullOrWhiteSpace(roomId))
        {
            return;
        }

        if (!_sessionState.IsAuthenticated || _sessionState.CurrentUser is not { } user)
        {
            return;
        }

        lock (_gate)
        {
            _pendingHandoff = new PendingBrowserHandoff(
                TransactionId: transactionId,
                TransactionCode: string.IsNullOrWhiteSpace(transactionCode) ? null : transactionCode.Trim(),
                RoomId: roomId.Trim(),
                UserId: user.Id,
                SessionEpoch: _sessionState.SessionEpoch,
                LaunchedAtUtc: _timeProvider.GetUtcNow());
        }
    }

    public void ClearPendingBrowserHandoff(Guid? transactionId = null)
    {
        lock (_gate)
        {
            if (_pendingHandoff is null)
            {
                return;
            }

            if (!transactionId.HasValue || _pendingHandoff.TransactionId == transactionId.Value)
            {
                _pendingHandoff = null;
            }
        }
    }

    public void SetResultScreenActive(Guid transactionId, bool isActive)
    {
        if (transactionId == Guid.Empty)
        {
            return;
        }

        lock (_gate)
        {
            if (isActive)
            {
                _activeResultTransactionId = transactionId;
            }
            else if (_activeResultTransactionId == transactionId)
            {
                _activeResultTransactionId = null;
            }
        }
    }

    public bool IsResultScreenActive(Guid transactionId)
    {
        lock (_gate)
        {
            return transactionId != Guid.Empty && _activeResultTransactionId == transactionId;
        }
    }

    public bool TryHandleCallbackUri(Uri? callbackUri)
    {
        if (!IsAllowedCallbackUri(callbackUri))
        {
            return false;
        }

        var query = ParseQueryString(callbackUri!.Query);

        // Extract reference hints only to reject callbacks belonging to a different transaction.
        // Never read or trust payment outcome parameters (such as resultCode or success).
        query.TryGetValue("orderId", out var callbackOrderId);
        query.TryGetValue("transactionId", out var rawCallbackTxId);
        Guid.TryParse(rawCallbackTxId, out var callbackTransactionId);

        DepositReturnSignal? signalToDispatch = null;
        lock (_gate)
        {
            var handoff = GetValidCurrentSessionHandoffUnsafe();
            if (handoff is null)
            {
                return false;
            }

            if (callbackTransactionId != Guid.Empty && callbackTransactionId != handoff.TransactionId)
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(callbackOrderId) &&
                !string.IsNullOrWhiteSpace(handoff.TransactionCode) &&
                !string.Equals(callbackOrderId.Trim(), handoff.TransactionCode, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var now = _timeProvider.GetUtcNow();
            if (IsDuplicateSignalUnsafe(handoff.TransactionId, handoff.SessionEpoch, now))
            {
                return false;
            }

            _lastDispatchedSignal = (handoff.TransactionId, handoff.SessionEpoch, now);
            signalToDispatch = new DepositReturnSignal(
                TransactionId: handoff.TransactionId,
                TransactionCode: handoff.TransactionCode,
                RoomId: handoff.RoomId,
                UserId: handoff.UserId,
                SessionEpoch: handoff.SessionEpoch,
                Source: DepositReturnSignalSource.CallbackUri,
                ReceivedAtUtc: now);
        }

        ReturnSignalReceived?.Invoke(this, signalToDispatch);
        return true;
    }

    public bool NotifyAppResumed()
    {
        DepositReturnSignal? signalToDispatch = null;
        lock (_gate)
        {
            var handoff = GetValidCurrentSessionHandoffUnsafe();
            if (handoff is null)
            {
                return false;
            }

            var now = _timeProvider.GetUtcNow();
            if (IsDuplicateSignalUnsafe(handoff.TransactionId, handoff.SessionEpoch, now))
            {
                return false;
            }

            _lastDispatchedSignal = (handoff.TransactionId, handoff.SessionEpoch, now);
            signalToDispatch = new DepositReturnSignal(
                TransactionId: handoff.TransactionId,
                TransactionCode: handoff.TransactionCode,
                RoomId: handoff.RoomId,
                UserId: handoff.UserId,
                SessionEpoch: handoff.SessionEpoch,
                Source: DepositReturnSignalSource.AppResume,
                ReceivedAtUtc: now);
        }

        ReturnSignalReceived?.Invoke(this, signalToDispatch);
        return true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _sessionState.CurrentUserChanged -= OnCurrentUserChanged;
        lock (_gate)
        {
            _pendingHandoff = null;
            _activeResultTransactionId = null;
            _lastDispatchedSignal = null;
        }
    }

    public static bool IsAllowedCallbackUri(Uri? uri)
    {
        if (uri is null || !uri.IsAbsoluteUri)
        {
            return false;
        }

        var scheme = uri.Scheme;
        var isCustomScheme = string.Equals(scheme, CustomCallbackScheme, StringComparison.OrdinalIgnoreCase);
        var isHttps = string.Equals(scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        var isLoopbackHttp = string.Equals(scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
                             (uri.IsLoopback || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase));

        if (!isCustomScheme && !isHttps && !isLoopbackHttp)
        {
            return false;
        }

        // Normalize custom scheme host+path (e.g., com.companyname.roomtorentradar://payments/momo/return)
        // as well as standard HTTP/HTTPS path (/payments/momo/return).
        var combinedPath = isCustomScheme && !string.IsNullOrWhiteSpace(uri.Host)
            ? $"/{uri.Host}{uri.AbsolutePath}"
            : uri.AbsolutePath;
        var normalizedPath = combinedPath.TrimEnd('/');

        return normalizedPath.EndsWith(ExpectedReturnPathSuffix, StringComparison.OrdinalIgnoreCase);
    }

    private PendingBrowserHandoff? GetValidCurrentSessionHandoffUnsafe()
    {
        if (_pendingHandoff is null)
        {
            return null;
        }

        if (!_sessionState.IsAuthenticated || _sessionState.CurrentUser is not { } user)
        {
            _pendingHandoff = null;
            return null;
        }

        if (_pendingHandoff.UserId != user.Id || _pendingHandoff.SessionEpoch != _sessionState.SessionEpoch)
        {
            _pendingHandoff = null;
            return null;
        }

        if (_timeProvider.GetUtcNow() - _pendingHandoff.LaunchedAtUtc > HandoffMaxAge)
        {
            _pendingHandoff = null;
            return null;
        }

        return _pendingHandoff;
    }

    private bool IsDuplicateSignalUnsafe(Guid transactionId, long sessionEpoch, DateTimeOffset now) =>
        _lastDispatchedSignal is { } last &&
        last.TransactionId == transactionId &&
        last.SessionEpoch == sessionEpoch &&
        now - last.AtUtc < DuplicateSignalWindow;

    private void OnCurrentUserChanged(object? sender, AuthUser? user)
    {
        lock (_gate)
        {
            _pendingHandoff = null;
            _activeResultTransactionId = null;
            _lastDispatchedSignal = null;
        }
    }

    private static Dictionary<string, string> ParseQueryString(string? query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(query))
        {
            return result;
        }

        var trimmed = query.TrimStart('?');
        foreach (var segment in trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separatorIndex = segment.IndexOf('=');
            if (separatorIndex <= 0)
            {
                continue;
            }

            var key = Uri.UnescapeDataString(segment[..separatorIndex]).Trim();
            var value = Uri.UnescapeDataString(segment[(separatorIndex + 1)..]).Trim();
            if (!string.IsNullOrWhiteSpace(key))
            {
                result[key] = value;
            }
        }

        return result;
    }

    private sealed record PendingBrowserHandoff(
        Guid TransactionId,
        string? TransactionCode,
        string RoomId,
        Guid UserId,
        long SessionEpoch,
        DateTimeOffset LaunchedAtUtc);
}
