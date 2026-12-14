using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.Controls;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Listings.Core;
using RoomToRentRadar.Services.Navigation.Core;
using ViewState = RoomToRentRadar.PageModels.Base.ViewState;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// SCR-LL-03 House Rules Editor (US11 AC3, UC-34, BR-HR-01..02, US15).
/// Loads version history for an owned listing, prefills the latest rules, and saves new immutable versions.
/// </summary>
public sealed partial class HouseRulesEditorPageModel : BasePageModel, IQueryAttributable
{
    private readonly IMyListingGateway _listingGateway;
    private readonly INavigationService _navigation;

    private string _roomId = string.Empty;
    private Exception? _lastSaveException;
    private HouseRulesValidationResult? _lastValidation;

    public HouseRulesEditorPageModel(
        IMyListingGateway listingGateway,
        INavigationService navigation)
    {
        _listingGateway = listingGateway ?? throw new ArgumentNullException(nameof(listingGateway));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));

        GuestPolicyOptions = HouseRulesFormState.CreateGuestPolicyOptions();
        CookingPolicyOptions = HouseRulesFormState.CreateCookingPolicyOptions();
        SyncPolicySelection();
    }

    public IReadOnlyList<HouseRulePolicyOption<GuestPolicy>> GuestPolicyOptions { get; }
    public IReadOnlyList<HouseRulePolicyOption<CookingPolicy>> CookingPolicyOptions { get; }

    public ObservableCollection<HouseRuleVersionItemModel> Versions { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoVersions))]
    public partial bool HasVersions { get; set; }

    public bool HasNoVersions => !HasVersions;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCurrentVersion))]
    public partial string CurrentVersionBadgeText { get; set; } = string.Empty;

    public bool HasCurrentVersion => !string.IsNullOrWhiteSpace(CurrentVersionBadgeText);

    [ObservableProperty]
    public partial bool HasQuietHours { get; set; }

    [ObservableProperty]
    public partial TimeSpan QuietHoursStart { get; set; } = HouseRulesFormState.DefaultQuietHoursStart;

    [ObservableProperty]
    public partial TimeSpan QuietHoursEnd { get; set; } = HouseRulesFormState.DefaultQuietHoursEnd;

    [ObservableProperty]
    public partial bool HasCurfew { get; set; }

    [ObservableProperty]
    public partial TimeSpan CurfewTime { get; set; } = HouseRulesFormState.DefaultCurfewTime;

    [ObservableProperty]
    public partial GuestPolicy SelectedGuestPolicy { get; set; } = GuestPolicy.DaytimeOnly;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GuestPolicyNoteCounter))]
    public partial string GuestPolicyNote { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGuestPolicyNoteError))]
    public partial string GuestPolicyNoteError { get; set; } = string.Empty;

    public bool HasGuestPolicyNoteError => !string.IsNullOrWhiteSpace(GuestPolicyNoteError);

    [ObservableProperty]
    public partial CookingPolicy SelectedCookingPolicy { get; set; } = CookingPolicy.SharedKitchenOnly;

    [ObservableProperty]
    public partial bool ParkingAvailable { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ParkingRulesCounter))]
    public partial string ParkingRules { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasParkingRulesError))]
    public partial string ParkingRulesError { get; set; } = string.Empty;

    public bool HasParkingRulesError => !string.IsNullOrWhiteSpace(ParkingRulesError);

    [ObservableProperty]
    public partial bool PetsAllowed { get; set; }

    [ObservableProperty]
    public partial bool SmokingAllowed { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OtherRulesCounter))]
    public partial string OtherRules { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOtherRulesError))]
    public partial string OtherRulesError { get; set; } = string.Empty;

    public bool HasOtherRulesError => !string.IsNullOrWhiteSpace(OtherRulesError);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    public partial bool IsSaving { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSaveError))]
    public partial string SaveErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSaveSuccess))]
    public partial string SaveSuccessMessage { get; set; } = string.Empty;

    public bool CanSave => HasContent && !IsLoading && !IsSaving;
    public bool IsSaveBarVisible => State is ViewState.Content or ViewState.Offline;
    public bool HasSaveError => !string.IsNullOrWhiteSpace(SaveErrorMessage);
    public bool HasSaveSuccess => !string.IsNullOrWhiteSpace(SaveSuccessMessage);

    public string GuestPolicyNoteCounter => $"{(GuestPolicyNote ?? string.Empty).Trim().Length}/{HouseRuleVersion.GuestPolicyNoteMaxLength}";
    public string ParkingRulesCounter => $"{(ParkingRules ?? string.Empty).Trim().Length}/{HouseRuleVersion.ParkingRulesMaxLength}";
    public string OtherRulesCounter => $"{(OtherRules ?? string.Empty).Trim().Length}/{HouseRuleVersion.OtherRulesMaxLength}";

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        ArgumentNullException.ThrowIfNull(query);

        _roomId = query.TryGetValue("id", out var rawId) && rawId is string id && !string.IsNullOrWhiteSpace(id)
            ? Uri.UnescapeDataString(id.Trim())
            : string.Empty;

        _ = LoadAsync();
    }

    public Task LoadForRoomAsync(string roomId)
    {
        _roomId = roomId?.Trim() ?? string.Empty;
        return LoadAsync();
    }

    public Task LoadAsync() => RunAsync(LoadInternalAsync);

    [RelayCommand]
    private Task BackAsync() => _navigation.GoBackAsync();

    [RelayCommand]
    private void SelectGuestPolicy(GuestPolicy policy)
    {
        if (!Enum.IsDefined(policy))
        {
            return;
        }

        SelectedGuestPolicy = policy;
        SyncPolicySelection();
    }

    [RelayCommand]
    private void SelectCookingPolicy(CookingPolicy policy)
    {
        if (!Enum.IsDefined(policy))
        {
            return;
        }

        SelectedCookingPolicy = policy;
        SyncPolicySelection();
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (!HasContent || IsLoading || IsSaving || string.IsNullOrWhiteSpace(_roomId))
        {
            return;
        }

        ClearFeedback();
        var state = BuildFormState();
        var validation = HouseRulesFormValidator.Validate(state);
        if (!validation.IsValid)
        {
            _lastValidation = validation;
            ApplyValidationErrors(validation);
            return;
        }

        IsSaving = true;
        try
        {
            var request = HouseRulesRequestMapper.Map(state);
            var created = await _listingGateway.UpdateHouseRulesAsync(_roomId, request);

            InsertOrUpdateVersion(created);
            ApplyFormState(created);
            _lastSaveException = null;
            _lastValidation = null;
            SaveSuccessMessage = string.Format(
                CultureInfo.CurrentCulture,
                GetLocalizedOrFallback("HouseRulesEditor_SaveSuccessFormat", "Saved version v{0}."),
                created.VersionNumber);
        }
        catch (Exception ex)
        {
            _lastSaveException = ex;
            SaveErrorMessage = ErrorMessageMapper.Map(ex, CultureInfo.CurrentCulture);
        }
        finally
        {
            IsSaving = false;
        }
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        if (e.PropertyName is nameof(HasContent) or nameof(IsLoading) or nameof(State))
        {
            OnPropertyChanged(nameof(CanSave));
        }

        if (e.PropertyName == nameof(State))
        {
            OnPropertyChanged(nameof(IsSaveBarVisible));
        }
    }

    protected override void OnLanguageChanged()
    {
        foreach (var option in GuestPolicyOptions)
        {
            option.RefreshLabel();
        }

        foreach (var option in CookingPolicyOptions)
        {
            option.RefreshLabel();
        }

        foreach (var version in Versions)
        {
            version.RefreshLocalizedText();
        }

        if (_lastValidation is not null)
        {
            ApplyValidationErrors(_lastValidation);
        }

        if (_lastSaveException is not null)
        {
            SaveErrorMessage = ErrorMessageMapper.Map(_lastSaveException, CultureInfo.CurrentCulture);
        }

        if (HasSaveSuccess && Versions.Count > 0)
        {
            SaveSuccessMessage = string.Format(
                CultureInfo.CurrentCulture,
                GetLocalizedOrFallback("HouseRulesEditor_SaveSuccessFormat", "Saved version v{0}."),
                Versions[0].VersionNumber);
        }
    }

    private async Task<bool> LoadInternalAsync()
    {
        if (string.IsNullOrWhiteSpace(_roomId))
        {
            throw new InvalidOperationException("Room id is required.");
        }

        ClearFeedback();
        var versions = await _listingGateway.ListHouseRulesVersionsAsync(_roomId);

        Versions.Clear();
        var ordered = versions
            .OrderByDescending(v => v.VersionNumber)
            .ToList();

        foreach (var version in ordered)
        {
            Versions.Add(new HouseRuleVersionItemModel(version));
        }

        HasVersions = Versions.Count > 0;
        var latest = ordered.Count > 0 ? ordered[0] : null;
        ApplyFormState(latest);

        return true;
    }

    private void InsertOrUpdateVersion(HouseRulesDto created)
    {
        var existing = Versions.FirstOrDefault(v => v.VersionNumber == created.VersionNumber);
        if (existing is not null)
        {
            Versions.Remove(existing);
        }

        Versions.Insert(0, new HouseRuleVersionItemModel(created));
        HasVersions = Versions.Count > 0;
        CurrentVersionBadgeText = $"v{created.VersionNumber}";
    }

    private void ApplyFormState(HouseRulesDto? dto)
    {
        var state = new HouseRulesFormState();
        state.LoadFrom(dto);

        HasQuietHours = state.HasQuietHours;
        QuietHoursStart = state.QuietHoursStart;
        QuietHoursEnd = state.QuietHoursEnd;
        HasCurfew = state.HasCurfew;
        CurfewTime = state.CurfewTime;
        SelectedGuestPolicy = state.GuestPolicy;
        GuestPolicyNote = state.GuestPolicyNote;
        SelectedCookingPolicy = state.CookingPolicy;
        ParkingAvailable = state.ParkingAvailable;
        ParkingRules = state.ParkingRules;
        PetsAllowed = state.PetsAllowed;
        SmokingAllowed = state.SmokingAllowed;
        OtherRules = state.OtherRules;
        CurrentVersionBadgeText = dto is null ? string.Empty : $"v{dto.VersionNumber}";

        SyncPolicySelection();
    }

    private HouseRulesFormState BuildFormState() => new()
    {
        HasQuietHours = HasQuietHours,
        QuietHoursStart = QuietHoursStart,
        QuietHoursEnd = QuietHoursEnd,
        HasCurfew = HasCurfew,
        CurfewTime = CurfewTime,
        GuestPolicy = SelectedGuestPolicy,
        GuestPolicyNote = GuestPolicyNote,
        CookingPolicy = SelectedCookingPolicy,
        ParkingAvailable = ParkingAvailable,
        ParkingRules = ParkingRules,
        PetsAllowed = PetsAllowed,
        SmokingAllowed = SmokingAllowed,
        OtherRules = OtherRules
    };

    private void SyncPolicySelection()
    {
        foreach (var option in GuestPolicyOptions)
        {
            option.IsSelected = option.Value == SelectedGuestPolicy;
        }

        foreach (var option in CookingPolicyOptions)
        {
            option.IsSelected = option.Value == SelectedCookingPolicy;
        }
    }

    private void ClearFeedback()
    {
        GuestPolicyNoteError = string.Empty;
        ParkingRulesError = string.Empty;
        OtherRulesError = string.Empty;
        SaveErrorMessage = string.Empty;
        SaveSuccessMessage = string.Empty;
        _lastSaveException = null;
        _lastValidation = null;
    }

    private void ApplyValidationErrors(HouseRulesValidationResult validation)
    {
        GuestPolicyNoteError = ResolveError(validation.GetError(HouseRulesFormFields.GuestPolicyNote));
        ParkingRulesError = ResolveError(validation.GetError(HouseRulesFormFields.ParkingRules));
        OtherRulesError = ResolveError(validation.GetError(HouseRulesFormFields.OtherRules));

        var firstKey = validation.Errors.Values.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(firstKey))
        {
            SaveErrorMessage = ResolveError(firstKey);
        }
    }

    private static string ResolveError(string? key) =>
        string.IsNullOrWhiteSpace(key) ? string.Empty : GetLocalizedOrFallback(key, key);

    private static string GetLocalizedOrFallback(string key, string fallback)
    {
        var value = AppResources.GetString(key);
        return string.IsNullOrWhiteSpace(value) || string.Equals(value, key, StringComparison.Ordinal)
            ? fallback
            : value;
    }
}
