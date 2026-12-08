namespace RoomToRentRadar.Services.Auth.Core;

/// <summary>
/// Presentation mode for <c>TermsAndPrivacyPage</c> (SCR-AUTH-03, T13.8).
/// </summary>
public enum TermsDisplayMode
{
    ViewOnly = 0,
    AcceptForSignup = 1
}

/// <summary>
/// Transient in-memory coordinator that links signup screens (<c>RegisterPage</c>,
/// <c>CompleteGoogleRegistrationPage</c>) with <c>TermsAndPrivacyPage</c> without using
/// obsolete <c>MessagingCenter</c> (GUARDRAILS §1.4, BR-AUTH-08).
/// </summary>
public interface ITermsAcceptanceCoordinator
{
    TermsDisplayMode Mode { get; }

    void PrepareForSignup(Action onAccepted);

    void PrepareForViewOnly();

    void Accept();

    void Clear();
}

public sealed class TermsAcceptanceCoordinator : ITermsAcceptanceCoordinator
{
    public const string CurrentTermsVersion = "1.0";

    private readonly object _gate = new();
    private TermsDisplayMode _mode = TermsDisplayMode.ViewOnly;
    private Action? _onAccepted;

    public TermsDisplayMode Mode
    {
        get
        {
            lock (_gate)
            {
                return _mode;
            }
        }
    }

    public void PrepareForSignup(Action onAccepted)
    {
        ArgumentNullException.ThrowIfNull(onAccepted);
        lock (_gate)
        {
            _mode = TermsDisplayMode.AcceptForSignup;
            _onAccepted = onAccepted;
        }
    }

    public void PrepareForViewOnly()
    {
        lock (_gate)
        {
            _mode = TermsDisplayMode.ViewOnly;
            _onAccepted = null;
        }
    }

    public void Accept()
    {
        Action? callback;
        lock (_gate)
        {
            callback = _onAccepted;
            _onAccepted = null;
            _mode = TermsDisplayMode.ViewOnly;
        }

        callback?.Invoke();
    }

    public void Clear()
    {
        lock (_gate)
        {
            _onAccepted = null;
            _mode = TermsDisplayMode.ViewOnly;
        }
    }
}
