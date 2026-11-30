using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Models.RoomDetails;
using RoomToRentRadar.Services.RoomDetails;

namespace RoomToRentRadar.ViewModels.RoomDetails;

/// <summary>
/// Manages display, version history, and landlord editing state for room house rules (US11).
/// </summary>
public partial class HouseRulesSectionViewModel : ObservableObject
{
    private readonly IHouseRulesService? _houseRulesService;
    private readonly IAuthenticationSessionService _sessionService;
    private readonly IErrorHandler _errorHandler;
    private readonly Func<string, string, string, string?, Task<bool>>? _displayAlertAsync;
    private RoomDetailModel? _room;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStructuredHouseRules))]
    [NotifyPropertyChangedFor(nameof(ShowLegacyHouseRulesFallback))]
    [NotifyPropertyChangedFor(nameof(ShowEmptyHouseRulesState))]
    [NotifyPropertyChangedFor(nameof(HouseRulesVersionText))]
    [NotifyPropertyChangedFor(nameof(HouseRulesSubtitleText))]
    [NotifyPropertyChangedFor(nameof(CanViewHouseRulesHistory))]
    [NotifyPropertyChangedFor(nameof(CanEditHouseRules))]
    public partial RoomHouseRulesModel? HouseRules { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHouseRulesHistory))]
    public partial List<HouseRulesVersionModel> HouseRulesHistory { get; set; } = [];

    [ObservableProperty]
    public partial bool IsHouseRulesHistoryVisible { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingHistory { get; set; }

    [ObservableProperty]
    public partial bool IsEditHouseRulesVisible { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveHouseRules))]
    public partial bool IsSavingHouseRules { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHouseRulesEditError))]
    public partial string HouseRulesEditError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditQuietHours { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditGuestPolicy { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditCookingRules { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditParkingRules { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditAdditionalRulesText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditChangeNote { get; set; } = string.Empty;

    public HouseRulesSectionViewModel(
        IHouseRulesService? houseRulesService,
        IAuthenticationSessionService sessionService,
        IErrorHandler errorHandler,
        Func<string, string, string, string?, Task<bool>>? displayAlertAsync = null)
    {
        _houseRulesService = houseRulesService;
        _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
        _errorHandler = errorHandler ?? throw new ArgumentNullException(nameof(errorHandler));
        _displayAlertAsync = displayAlertAsync;
        _sessionService.CurrentUserChanged += OnCurrentUserChanged;
    }

    public bool HasStructuredHouseRules => HouseRules is not null && !HouseRules.IsLegacyFallback;
    public bool ShowLegacyHouseRulesFallback =>
        !HasStructuredHouseRules && ((HouseRules?.AdditionalRules.Count ?? 0) > 0 || (_room?.HouseRules.Count ?? 0) > 0);
    public bool ShowEmptyHouseRulesState => !HasStructuredHouseRules && !ShowLegacyHouseRulesFallback;
    public string HouseRulesVersionText => HouseRules?.VersionBadgeText ?? "Legacy";
    public string HouseRulesSubtitleText => HasStructuredHouseRules
        ? HouseRules!.NaturalStatusText
        : "Building & living guidelines";
    public bool CanViewHouseRulesHistory => HasStructuredHouseRules;
    public bool HasHouseRulesHistory => HouseRulesHistory.Count > 0;
    public bool HasHouseRulesEditError => !string.IsNullOrWhiteSpace(HouseRulesEditError);
    public bool CanSaveHouseRules => !IsSavingHouseRules;

    public bool CanEditHouseRules
    {
        get
        {
            var user = _sessionService.CurrentUser;
            if (user is null || _room is null)
            {
                return false;
            }

            if (string.Equals(user.Role, UserRoleConstants.Admin, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return string.Equals(user.Role, UserRoleConstants.Landlord, StringComparison.OrdinalIgnoreCase)
                && HouseRules?.LandlordId is Guid landlordId
                && landlordId != Guid.Empty
                && landlordId == user.Id;
        }
    }

    internal void AttachRoom(RoomDetailModel? room)
    {
        _room = room;
        NotifyStateChanged();
    }

    internal void Reset()
    {
        _room = null;
        HouseRules = null;
        HouseRulesHistory = [];
        NotifyStateChanged();
    }

    internal async Task LoadForRoomAsync(RoomDetailModel room, CancellationToken cancellationToken)
    {
        _room = room;

        if (room.StructuredHouseRules is not null)
        {
            HouseRules = room.StructuredHouseRules;
        }
        else if (_houseRulesService is not null)
        {
            try
            {
                HouseRules = await _houseRulesService.GetHouseRulesAsync(room.Id, cancellationToken);
            }
            catch
            {
                HouseRules = null;
            }
        }
        else
        {
            HouseRules = null;
        }

        NotifyStateChanged();
    }

    [RelayCommand]
    public async Task OpenHouseRulesHistoryAsync()
    {
        if (_room is null || string.IsNullOrWhiteSpace(_room.Id) || _houseRulesService is null)
        {
            return;
        }

        IsHouseRulesHistoryVisible = true;
        IsLoadingHistory = true;

        try
        {
            HouseRulesHistory = await _houseRulesService.GetHouseRulesHistoryAsync(_room.Id);
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
        }
        finally
        {
            IsLoadingHistory = false;
        }
    }

    [RelayCommand]
    public void CloseHouseRulesHistory()
    {
        IsHouseRulesHistoryVisible = false;
    }

    [RelayCommand]
    public void OpenEditHouseRules()
    {
        if (!CanEditHouseRules)
        {
            return;
        }

        HouseRulesEditError = string.Empty;

        if (HouseRules is not null && !HouseRules.IsLegacyFallback)
        {
            EditQuietHours = HouseRules.QuietHours;
            EditGuestPolicy = HouseRules.GuestPolicy;
            EditCookingRules = HouseRules.CookingRules;
            EditParkingRules = HouseRules.ParkingRules;
            EditAdditionalRulesText = string.Join(Environment.NewLine, HouseRules.AdditionalRules);
        }
        else
        {
            EditQuietHours = string.Empty;
            EditGuestPolicy = string.Empty;
            EditCookingRules = string.Empty;
            EditParkingRules = string.Empty;
            EditAdditionalRulesText = _room is not null
                ? string.Join(Environment.NewLine, _room.HouseRules)
                : string.Empty;
        }

        EditChangeNote = string.Empty;
        IsEditHouseRulesVisible = true;
    }

    [RelayCommand]
    public void CloseEditHouseRules()
    {
        IsEditHouseRulesVisible = false;
        HouseRulesEditError = string.Empty;
    }

    [RelayCommand]
    public async Task SaveHouseRulesAsync()
    {
        if (IsSavingHouseRules || _room is null || !CanEditHouseRules || _houseRulesService is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(EditQuietHours) ||
            string.IsNullOrWhiteSpace(EditGuestPolicy) ||
            string.IsNullOrWhiteSpace(EditCookingRules) ||
            string.IsNullOrWhiteSpace(EditParkingRules))
        {
            HouseRulesEditError = "Quiet hours, guest policy, cooking rules, and parking rules are all required.";
            return;
        }

        IsSavingHouseRules = true;
        HouseRulesEditError = string.Empty;

        try
        {
            var additional = EditAdditionalRulesText
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();

            var expectedVersion = HouseRules is not null && !HouseRules.IsLegacyFallback
                ? HouseRules.Version
                : (int?)null;

            var request = new UpdateHouseRulesApiRequest(
                QuietHours: EditQuietHours.Trim(),
                GuestPolicy: EditGuestPolicy.Trim(),
                CookingRules: EditCookingRules.Trim(),
                ParkingRules: EditParkingRules.Trim(),
                AdditionalRules: additional,
                ChangeNote: string.IsNullOrWhiteSpace(EditChangeNote) ? null : EditChangeNote.Trim(),
                ExpectedVersion: expectedVersion);

            var updated = await _houseRulesService.UpdateHouseRulesAsync(_room.Id, request);
            if (updated is not null)
            {
                HouseRules = updated;
                _room.StructuredHouseRules = updated;
                _room.HouseRules =
                [
                    $"Quiet hours: {updated.QuietHours}",
                    $"Guest policy: {updated.GuestPolicy}",
                    $"Cooking rules: {updated.CookingRules}",
                    $"Parking rules: {updated.ParkingRules}",
                    .. updated.AdditionalRules
                ];
                NotifyStateChanged();
            }

            IsEditHouseRulesVisible = false;
            await ShowConfirmationAsync(
                "House Rules Updated",
                $"House rules saved (version {HouseRules?.VersionBadgeText ?? "updated"}).");
        }
        catch (Exception ex)
        {
            var isConflict = ex.Message.Contains("409", StringComparison.OrdinalIgnoreCase)
                || ex.Message.Contains("conflict", StringComparison.OrdinalIgnoreCase);

            HouseRulesEditError = isConflict
                ? "House rules were updated by another session. Please close and reload the room before saving."
                : ex.Message;
        }
        finally
        {
            IsSavingHouseRules = false;
        }
    }

    private void OnCurrentUserChanged(object? sender, AuthUser? user)
    {
        OnPropertyChanged(nameof(CanEditHouseRules));
    }

    private void NotifyStateChanged()
    {
        OnPropertyChanged(nameof(HasStructuredHouseRules));
        OnPropertyChanged(nameof(ShowLegacyHouseRulesFallback));
        OnPropertyChanged(nameof(ShowEmptyHouseRulesState));
        OnPropertyChanged(nameof(HouseRulesVersionText));
        OnPropertyChanged(nameof(HouseRulesSubtitleText));
        OnPropertyChanged(nameof(CanViewHouseRulesHistory));
        OnPropertyChanged(nameof(CanEditHouseRules));
        OnPropertyChanged(nameof(HasHouseRulesHistory));
        OnPropertyChanged(nameof(HasHouseRulesEditError));
    }

    private async Task ShowConfirmationAsync(string title, string message)
    {
        if (_displayAlertAsync is not null)
        {
            await _displayAlertAsync(title, message, "OK", null);
            return;
        }

#if ANDROID || IOS || MACCATALYST || WINDOWS
        if (Shell.Current is not null)
        {
            await Shell.Current.DisplayAlertAsync(title, message, "OK");
        }
#endif
    }
}
