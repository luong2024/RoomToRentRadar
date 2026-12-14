using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Favourites.Core;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Notifications.Core;

namespace RoomToRentRadar.PageModels;

// SCR-AUTH-04 (US13 / T13.11, BR-AUTH-09): 6-digit email OTP verification screen with resend countdown.
#if !UNIT_TESTS
[QueryProperty(nameof(Email), "email")]
[QueryProperty(nameof(CooldownQuery), "cooldown")]
#endif
public partial class VerifyEmailPageModel : ObservableObject, IDisposable
{
    public const int OtpLength = 6;
    public const int DefaultResendCooldownSeconds = 60;

    private readonly IAuthGateway _authGateway;
    private readonly ISessionStore _sessionStore;
    private readonly INavigationService _navigation;
    private readonly IDelayProvider _delayProvider;
    private readonly IPushRegistrationCoordinator? _pushRegistrationCoordinator;
    private readonly INotificationBadgeService? _notificationBadgeService;

    private CancellationTokenSource? _countdownCts;
    private bool _disposed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SubtitleText))]
    public partial string Email { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string CooldownQuery { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int InitialCooldownSeconds { get; set; } = DefaultResendCooldownSeconds;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    [NotifyPropertyChangedFor(nameof(Digit0))]
    [NotifyPropertyChangedFor(nameof(Digit1))]
    [NotifyPropertyChangedFor(nameof(Digit2))]
    [NotifyPropertyChangedFor(nameof(Digit3))]
    [NotifyPropertyChangedFor(nameof(Digit4))]
    [NotifyPropertyChangedFor(nameof(Digit5))]
    [NotifyPropertyChangedFor(nameof(IsSlot0Active))]
    [NotifyPropertyChangedFor(nameof(IsSlot1Active))]
    [NotifyPropertyChangedFor(nameof(IsSlot2Active))]
    [NotifyPropertyChangedFor(nameof(IsSlot3Active))]
    [NotifyPropertyChangedFor(nameof(IsSlot4Active))]
    [NotifyPropertyChangedFor(nameof(IsSlot5Active))]
    public partial string OtpCode { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSlot0Active))]
    [NotifyPropertyChangedFor(nameof(IsSlot1Active))]
    [NotifyPropertyChangedFor(nameof(IsSlot2Active))]
    [NotifyPropertyChangedFor(nameof(IsSlot3Active))]
    [NotifyPropertyChangedFor(nameof(IsSlot4Active))]
    [NotifyPropertyChangedFor(nameof(IsSlot5Active))]
    public partial bool IsOtpFocused { get; set; } = false;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCodeError))]
    public partial string CodeError { get; set; } = string.Empty;

    public bool HasCodeError => !string.IsNullOrWhiteSpace(CodeError);

    [ObservableProperty]
    public partial string GeneralError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasGeneralError { get; set; } = false;

    [ObservableProperty]
    public partial string SuccessMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasSuccessMessage { get; set; } = false;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    [NotifyPropertyChangedFor(nameof(CanResend))]
    public partial bool IsBusy { get; set; } = false;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanResend))]
    public partial bool IsResending { get; set; } = false;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanResend))]
    [NotifyPropertyChangedFor(nameof(ResendButtonText))]
    public partial int RemainingCooldownSeconds { get; set; } = 0;

    public bool CanSubmit => !IsBusy && OtpCode.Length == OtpLength;
    public bool CanResend => !IsBusy && !IsResending && RemainingCooldownSeconds <= 0;

    // 6-slot visual OTP display bound directly to OtpCode (supports continuous typing & paste).
    public string Digit0 => GetDigitAt(0);
    public string Digit1 => GetDigitAt(1);
    public string Digit2 => GetDigitAt(2);
    public string Digit3 => GetDigitAt(3);
    public string Digit4 => GetDigitAt(4);
    public string Digit5 => GetDigitAt(5);

    public bool IsSlot0Active => IsOtpFocused && ActiveSlotIndex == 0;
    public bool IsSlot1Active => IsOtpFocused && ActiveSlotIndex == 1;
    public bool IsSlot2Active => IsOtpFocused && ActiveSlotIndex == 2;
    public bool IsSlot3Active => IsOtpFocused && ActiveSlotIndex == 3;
    public bool IsSlot4Active => IsOtpFocused && ActiveSlotIndex == 4;
    public bool IsSlot5Active => IsOtpFocused && ActiveSlotIndex == 5;
    private int ActiveSlotIndex => Math.Min(OtpCode.Length, OtpLength - 1);

    // Localized UI labels (US15)
    public string TitleText => AppResources.GetString("Auth_VerifyEmail_Title");
    public string HeadlineText => AppResources.GetString("Auth_VerifyEmail_Headline");
    public string SubtitleShortText => AppResources.GetString("Auth_VerifyEmail_SubtitleShort");
    public string CheckSpamHintText => AppResources.GetString("Auth_VerifyEmail_CheckSpamHint");
    public string DidntReceiveCodeText => AppResources.GetString("Auth_VerifyEmail_DidntReceiveCode");
    public string SubtitleText => string.Format(
        CultureInfo.CurrentCulture,
        AppResources.GetString("Auth_VerifyEmail_SubtitleFormat"),
        string.IsNullOrWhiteSpace(Email) ? string.Empty : Email.Trim());
    public string CodeLabelText => AppResources.GetString("Auth_VerifyEmail_CodeLabel");
    public string CodePlaceholderText => AppResources.GetString("Auth_VerifyEmail_CodePlaceholder");
    public string VerifyButtonText => AppResources.GetString("Auth_VerifyEmail_VerifyButton");
    public string ResendButtonText => RemainingCooldownSeconds > 0
        ? string.Format(
            CultureInfo.CurrentCulture,
            AppResources.GetString("Auth_VerifyEmail_ResendCountdownFormat"),
            RemainingCooldownSeconds)
        : AppResources.GetString("Auth_VerifyEmail_ResendButton");
    public string BackToLoginText => AppResources.GetString("Auth_VerifyEmail_BackToLogin");

    public VerifyEmailPageModel(
        IAuthGateway authGateway,
        ISessionStore sessionStore,
        INavigationService navigation,
        IDelayProvider? delayProvider = null,
        IPushRegistrationCoordinator? pushRegistrationCoordinator = null,
        INotificationBadgeService? notificationBadgeService = null)
    {
        _authGateway = authGateway ?? throw new ArgumentNullException(nameof(authGateway));
        _sessionStore = sessionStore ?? throw new ArgumentNullException(nameof(sessionStore));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _delayProvider = delayProvider ?? new SystemDelayProvider();
        _pushRegistrationCoordinator = pushRegistrationCoordinator;
        _notificationBadgeService = notificationBadgeService;

        _ = new WeakLocalizationSubscription<VerifyEmailPageModel>(this, static vm => vm.OnLocalizationChanged());
    }

    partial void OnEmailChanged(string value)
    {
        var decoded = string.IsNullOrWhiteSpace(value) ? string.Empty : Uri.UnescapeDataString(value).Trim();
        if (!string.Equals(decoded, value, StringComparison.Ordinal))
        {
            Email = decoded;
        }
    }

    partial void OnCooldownQueryChanged(string value)
    {
        if (int.TryParse(value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed >= 0)
        {
            if (InitialCooldownSeconds == parsed)
            {
                ApplyInitialCooldown(parsed);
            }
            else
            {
                InitialCooldownSeconds = parsed;
            }
        }
    }

    partial void OnInitialCooldownSecondsChanged(int value)
    {
        ApplyInitialCooldown(value);
    }

    private void ApplyInitialCooldown(int seconds)
    {
        if (seconds > 0)
        {
            _ = StartCooldownAsync(seconds);
        }
        else
        {
            CancelCooldown();
            RemainingCooldownSeconds = 0;
        }
    }

    partial void OnOtpCodeChanged(string value)
    {
        var sanitized = SanitizeDigits(value);
        if (!string.Equals(sanitized, value, StringComparison.Ordinal))
        {
            OtpCode = sanitized;
            return;
        }

        if (HasCodeError)
        {
            CodeError = string.Empty;
        }

        if (HasGeneralError)
        {
            GeneralError = string.Empty;
            HasGeneralError = false;
        }
    }

    private void OnLocalizationChanged()
    {
        OnPropertyChanged(nameof(TitleText));
        OnPropertyChanged(nameof(HeadlineText));
        OnPropertyChanged(nameof(SubtitleShortText));
        OnPropertyChanged(nameof(CheckSpamHintText));
        OnPropertyChanged(nameof(DidntReceiveCodeText));
        OnPropertyChanged(nameof(SubtitleText));
        OnPropertyChanged(nameof(CodeLabelText));
        OnPropertyChanged(nameof(CodePlaceholderText));
        OnPropertyChanged(nameof(VerifyButtonText));
        OnPropertyChanged(nameof(ResendButtonText));
        OnPropertyChanged(nameof(BackToLoginText));
    }

    public Task StartCooldownAsync(int seconds)
    {
        CancelCooldown();
        if (seconds <= 0 || _disposed)
        {
            RemainingCooldownSeconds = 0;
            return Task.CompletedTask;
        }

        var cts = new CancellationTokenSource();
        _countdownCts = cts;
        RemainingCooldownSeconds = seconds;
        return RunCooldownLoopAsync(seconds, cts.Token);
    }

    private async Task RunCooldownLoopAsync(int seconds, CancellationToken ct)
    {
        try
        {
            for (var remaining = seconds; remaining > 0; remaining--)
            {
                RemainingCooldownSeconds = remaining;
                await _delayProvider.DelayAsync(TimeSpan.FromSeconds(1), ct);
            }

            if (!ct.IsCancellationRequested)
            {
                RemainingCooldownSeconds = 0;
            }
        }
        catch (OperationCanceledException)
        {
            // Expected when restarted or page closed.
        }
    }

    public void ResumeCooldownIfNeeded()
    {
        if (!_disposed && _countdownCts is null && RemainingCooldownSeconds > 0)
        {
            _ = StartCooldownAsync(RemainingCooldownSeconds);
        }
    }

    public void CancelCooldown()
    {
        var existing = _countdownCts;
        _countdownCts = null;
        if (existing is not null)
        {
            try
            {
                existing.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                existing.Dispose();
            }
        }
    }

    [RelayCommand]
    private async Task VerifyAsync()
    {
        if (IsBusy)
        {
            return;
        }

        CodeError = string.Empty;
        GeneralError = string.Empty;
        HasGeneralError = false;
        SuccessMessage = string.Empty;
        HasSuccessMessage = false;

        if (string.IsNullOrWhiteSpace(OtpCode))
        {
            CodeError = AppResources.GetString("Auth_VerifyEmail_CodeRequired");
            return;
        }

        if (OtpCode.Length != OtpLength)
        {
            CodeError = AppResources.GetString("Auth_VerifyEmail_CodeInvalid");
            return;
        }

        try
        {
            IsBusy = true;
            var request = new VerifyEmailRequest(Email.Trim(), OtpCode);
            var tokens = await _authGateway.VerifyEmailAsync(request);

            if (tokens is not null && !string.IsNullOrEmpty(tokens.AccessToken))
            {
                var saved = await _sessionStore.SaveSessionAsync(tokens);
                if (!saved)
                {
                    GeneralError = AppResources.GetString("Auth_SessionSaveFailed");
                    HasGeneralError = true;
                    return;
                }

                CancelCooldown();

                try
                {
                    await _navigation.CompleteSignInAsync();
                    await SyncNotificationsAfterSignInAsync();
                }
                catch (Exception)
                {
                    GeneralError = AppResources.GetString("Auth_NavigationFailed");
                    HasGeneralError = true;
                }
            }
            else
            {
                GeneralError = AppResources.GetString("Auth_VerifyEmail_Failed");
                HasGeneralError = true;
            }
        }
        catch (ApiException apiEx)
        {
            GeneralError = AuthErrorMessageMapper.Map(apiEx, "Auth_VerifyEmail_Failed");
            HasGeneralError = true;
        }
        catch (HttpRequestException)
        {
            GeneralError = AppResources.GetString("Error_NETWORK_ERROR");
            HasGeneralError = true;
        }
        catch (Exception)
        {
            GeneralError = AppResources.GetString("Error_Unexpected");
            HasGeneralError = true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ResendAsync()
    {
        if (!CanResend || string.IsNullOrWhiteSpace(Email))
        {
            return;
        }

        GeneralError = string.Empty;
        HasGeneralError = false;
        SuccessMessage = string.Empty;
        HasSuccessMessage = false;

        try
        {
            IsResending = true;
            var result = await _authGateway.ResendEmailVerificationAsync(
                new ResendEmailVerificationRequest(Email.Trim()));

            SuccessMessage = AppResources.GetString("Auth_VerifyEmail_ResendSuccess");
            HasSuccessMessage = true;

            var cooldown = result?.ResendCooldownSeconds > 0
                ? result.ResendCooldownSeconds
                : DefaultResendCooldownSeconds;
            _ = StartCooldownAsync(cooldown);
        }
        catch (ApiException apiEx)
        {
            GeneralError = AuthErrorMessageMapper.Map(apiEx, "Auth_VerifyEmail_ResendFailed");
            HasGeneralError = true;
        }
        catch (HttpRequestException)
        {
            GeneralError = AppResources.GetString("Error_NETWORK_ERROR");
            HasGeneralError = true;
        }
        catch (Exception)
        {
            GeneralError = AppResources.GetString("Error_Unexpected");
            HasGeneralError = true;
        }
        finally
        {
            IsResending = false;
        }
    }

    [RelayCommand]
    private async Task BackToLoginAsync()
    {
        CancelCooldown();
        await _navigation.GoToAsync("//" + AppRoutes.Login);
    }

    private async Task SyncNotificationsAfterSignInAsync()
    {
        if (_pushRegistrationCoordinator is not null)
        {
            await _pushRegistrationCoordinator.SyncOnSignedInAsync();
        }

        if (_notificationBadgeService is not null)
        {
            await _notificationBadgeService.RefreshUnreadCountAsync();
        }
    }

    private string GetDigitAt(int index) =>
        index >= 0 && index < OtpCode.Length
            ? OtpCode[index].ToString()
            : string.Empty;

    private static string SanitizeDigits(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return string.Empty;
        }

        var buffer = new char[Math.Min(raw.Length, OtpLength)];
        var count = 0;
        foreach (var ch in raw)
        {
            if (ch is >= '0' and <= '9')
            {
                buffer[count++] = ch;
                if (count == OtpLength)
                {
                    break;
                }
            }
        }

        return new string(buffer, 0, count);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CancelCooldown();
    }
}
