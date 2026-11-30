using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Auth;

namespace RoomToRentRadar.ViewModels;

internal sealed partial class HomeAuthSession : ObservableObject
{
    private readonly AuthService? _authService;
    private readonly SynchronizationContext? _uiContext;
    private bool _subscribed;

    public HomeAuthSession(AuthService? authService)
    {
        _authService = authService;
        _uiContext = SynchronizationContext.Current;
        if (_authService is not null)
        {
            Attach();
        }
    }

    [ObservableProperty]
    public partial bool IsSignedIn { get; set; }

    [ObservableProperty]
    public partial string SignedInBadgeText { get; set; } = string.Empty;

    public void Attach()
    {
        if (_authService is null)
        {
            return;
        }

        if (!_subscribed)
        {
            _authService.SessionChanged += OnSessionChanged;
            _subscribed = true;
        }

        Sync();
    }

    public void Detach()
    {
        if (_authService is null || !_subscribed)
        {
            return;
        }

        _authService.SessionChanged -= OnSessionChanged;
        _subscribed = false;
    }

    public void Sync()
    {
        if (_authService is null || !_authService.IsSignedIn)
        {
            IsSignedIn = false;
            SignedInBadgeText = string.Empty;
            return;
        }

        IsSignedIn = true;
        SignedInBadgeText = string.IsNullOrWhiteSpace(_authService.CurrentDisplayName)
            ? FormatRoleLabel(_authService.CurrentRole)
            : _authService.CurrentDisplayName;
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        if (_uiContext is not null && SynchronizationContext.Current != _uiContext)
        {
            _uiContext.Post(_ => Sync(), null);
            return;
        }

        Sync();
    }

    private static string FormatRoleLabel(AppUserRole? role) => role switch
    {
        AppUserRole.Landlord => "Chủ phòng",
        AppUserRole.Moderator => "Kiểm duyệt viên",
        AppUserRole.Admin => "Quản trị viên",
        _ => "Sinh viên"
    };
}
