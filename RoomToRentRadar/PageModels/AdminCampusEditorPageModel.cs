using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Navigation.Core;
using ViewState = RoomToRentRadar.PageModels.Base.ViewState;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// Display item for a reference campus in <see cref="AdminCampusEditorPageModel"/>.
/// </summary>
public sealed partial class AdminCampusItemModel : ObservableObject
{
    public string Id { get; }
    public string Name { get; }
    public string ShortName { get; }
    public string? Address { get; }
    public double Latitude { get; }
    public double Longitude { get; }
    public bool IsCoordinatesVerified { get; }
    public bool IsDefault { get; }
    public int SortOrder { get; }
    public DateTime? UpdatedAtUtc { get; }
    public long Version { get; }

    public string CoordinatesText =>
        string.Create(CultureInfo.InvariantCulture, $"{Latitude:F5}, {Longitude:F5}");

    [ObservableProperty]
    public partial string VerificationBadgeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DefaultBadgeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public AdminCampusItemModel(AdminCampusDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        Id = dto.Id;
        Name = dto.Name;
        ShortName = dto.ShortName;
        Address = dto.Address;
        Latitude = dto.Latitude;
        Longitude = dto.Longitude;
        IsCoordinatesVerified = dto.IsCoordinatesVerified;
        IsDefault = dto.IsDefault;
        SortOrder = dto.SortOrder;
        UpdatedAtUtc = dto.UpdatedAtUtc;
        Version = dto.Version;
        RefreshLocalizedText();
    }

    public void RefreshLocalizedText()
    {
        VerificationBadgeText = IsCoordinatesVerified
            ? AppResources.GetString("AdminCampus_VerifiedBadge")
            : AppResources.GetString("AdminCampus_UnverifiedBadge");
        DefaultBadgeText = AppResources.GetString("AdminCampus_DefaultBadge");
    }
}

/// <summary>
/// US21 / T21.2 (AC2): Admin Campus Master-Data Editor with client-side coordinate validation
/// and strong <c>If-Match</c> optimistic concurrency handling (BR-ADM-06, ADR-012).
/// </summary>
public sealed partial class AdminCampusEditorPageModel : BasePageModel
{
    private readonly IAdminGateway _adminGateway;
    private readonly INavigationService _navigation;
    private readonly IAppSession? _appSession;
    private AdminCampusDto? _editingCampus;

    public ObservableCollection<AdminCampusItemModel> Campuses { get; } = new();

    public bool IsOffline => State == ViewState.Offline;
    public bool HasSelectedCampus => _editingCampus is not null;
    public bool HasFeedback => !string.IsNullOrWhiteSpace(FeedbackMessage);

    [ObservableProperty]
    public partial string SelectedCampusId { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NameInput { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ShortNameInput { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AddressInput { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LatitudeInput { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LongitudeInput { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsCoordinatesVerifiedInput { get; set; }

    [ObservableProperty]
    public partial long EditingVersion { get; set; }

    [ObservableProperty]
    public partial bool IsSaving { get; set; }

    [ObservableProperty]
    public partial bool IsConcurrencyConflict { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFeedback))]
    public partial string FeedbackMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsFeedbackError { get; set; }

    public AdminCampusEditorPageModel(
        IAdminGateway adminGateway,
        INavigationService navigation,
        IAppSession? appSession = null)
    {
        ArgumentNullException.ThrowIfNull(adminGateway);
        ArgumentNullException.ThrowIfNull(navigation);

        _adminGateway = adminGateway;
        _navigation = navigation;
        _appSession = appSession;

        if (_appSession is not null)
        {
            _ = new WeakAdminSessionSubscription<AdminCampusEditorPageModel>(
                this,
                _appSession,
                static (target, sessionEnded) => target.OnSessionChanged(sessionEnded));
        }

        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(State))
            {
                OnPropertyChanged(nameof(IsOffline));
            }
        };
    }

    public Task InitializeAsync() => LoadCampusesAsync(isRefresh: false);

    [RelayCommand]
    private Task RefreshAsync() => LoadCampusesAsync(isRefresh: true);

    [RelayCommand]
    private Task BackAsync() => _navigation.GoBackAsync();

    [RelayCommand]
    private async Task SelectCampusAsync(AdminCampusItemModel? item)
    {
        if (item is null || IsSaving)
        {
            return;
        }

        ClearFeedback();
        IsConcurrencyConflict = false;

        try
        {
            var latest = await _adminGateway.GetAdminCampusAsync(item.Id);
            ApplyEditingCampus(latest);
            ReplaceCampusInList(latest);
        }
        catch (ApiException ex)
        {
            SetFeedback(ErrorMessageMapper.Map(ex, null), isError: true);
        }
        catch (Exception ex)
        {
            SetFeedback(ErrorMessageMapper.Map(ex, null), isError: true);
        }
    }

    [RelayCommand]
    private async Task ReloadSelectedCampusAsync()
    {
        if (string.IsNullOrWhiteSpace(SelectedCampusId) || IsSaving)
        {
            return;
        }

        ClearFeedback();
        IsConcurrencyConflict = false;

        try
        {
            var latest = await _adminGateway.GetAdminCampusAsync(SelectedCampusId);
            ApplyEditingCampus(latest);
            ReplaceCampusInList(latest);
        }
        catch (Exception ex)
        {
            SetFeedback(ErrorMessageMapper.Map(ex, null), isError: true);
        }
    }

    [RelayCommand]
    private async Task SaveCampusAsync()
    {
        if (_editingCampus is null || IsSaving)
        {
            return;
        }

        ClearFeedback();
        IsConcurrencyConflict = false;

        var trimmedName = NameInput?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            SetFeedback(AppResources.GetString("AdminCampus_Err_NameRequired"), isError: true);
            return;
        }

        var trimmedShortName = ShortNameInput?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedShortName))
        {
            SetFeedback(AppResources.GetString("AdminCampus_Err_ShortNameRequired"), isError: true);
            return;
        }

        if (!TryParseCoordinate(LatitudeInput, -90d, 90d, out var latitude))
        {
            SetFeedback(AppResources.GetString("AdminCampus_Err_LatitudeRange"), isError: true);
            return;
        }

        if (!TryParseCoordinate(LongitudeInput, -180d, 180d, out var longitude))
        {
            SetFeedback(AppResources.GetString("AdminCampus_Err_LongitudeRange"), isError: true);
            return;
        }

        var trimmedAddress = string.IsNullOrWhiteSpace(AddressInput) ? null : AddressInput.Trim();
        var request = new UpdateAdminCampusRequest(
            Name: trimmedName,
            ShortName: trimmedShortName,
            Address: trimmedAddress,
            Latitude: latitude,
            Longitude: longitude,
            IsCoordinatesVerified: IsCoordinatesVerifiedInput);

        IsSaving = true;
        try
        {
            var updated = await _adminGateway.UpdateAdminCampusAsync(
                _editingCampus.Id,
                request,
                _editingCampus.Version);

            ApplyEditingCampus(updated);
            ReplaceCampusInList(updated);
            SetFeedback(
                string.Format(CultureInfo.CurrentCulture, AppResources.GetString("AdminCampus_SaveSuccess"), updated.ShortName),
                isError: false);
        }
        catch (ApiException ex) when (ex.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed or (HttpStatusCode)428)
        {
            IsConcurrencyConflict = true;
            SetFeedback(AppResources.GetString("AdminCampus_Err_Concurrency"), isError: true);
        }
        catch (ApiException ex)
        {
            SetFeedback(ErrorMessageMapper.Map(ex, null), isError: true);
        }
        catch (Exception ex)
        {
            SetFeedback(ErrorMessageMapper.Map(ex, null), isError: true);
        }
        finally
        {
            IsSaving = false;
        }
    }

    protected override void OnLanguageChanged()
    {
        foreach (var campus in Campuses)
        {
            campus.RefreshLocalizedText();
        }
    }

    private Task LoadCampusesAsync(bool isRefresh) =>
        RunAsync(async () =>
        {
            var items = await _adminGateway.ListAdminCampusesAsync();
            var sorted = items.OrderBy(c => c.SortOrder).ToList();
            Campuses.Clear();
            foreach (var dto in sorted)
            {
                var model = new AdminCampusItemModel(dto)
                {
                    IsSelected = string.Equals(dto.Id, SelectedCampusId, StringComparison.Ordinal)
                };
                Campuses.Add(model);
            }

            if (_editingCampus is null && sorted.Count > 0)
            {
                ApplyEditingCampus(sorted[0]);
            }

            return Campuses.Count > 0;
        }, isRefresh: isRefresh);

    private void ApplyEditingCampus(AdminCampusDto dto)
    {
        _editingCampus = dto;
        SelectedCampusId = dto.Id;
        NameInput = dto.Name;
        ShortNameInput = dto.ShortName;
        AddressInput = dto.Address ?? string.Empty;
        LatitudeInput = dto.Latitude.ToString("G", CultureInfo.InvariantCulture);
        LongitudeInput = dto.Longitude.ToString("G", CultureInfo.InvariantCulture);
        IsCoordinatesVerifiedInput = dto.IsCoordinatesVerified;
        EditingVersion = dto.Version;
        OnPropertyChanged(nameof(HasSelectedCampus));

        foreach (var item in Campuses)
        {
            item.IsSelected = string.Equals(item.Id, dto.Id, StringComparison.Ordinal);
        }
    }

    private void ReplaceCampusInList(AdminCampusDto dto)
    {
        for (var i = 0; i < Campuses.Count; i++)
        {
            if (string.Equals(Campuses[i].Id, dto.Id, StringComparison.Ordinal))
            {
                Campuses[i] = new AdminCampusItemModel(dto)
                {
                    IsSelected = string.Equals(dto.Id, SelectedCampusId, StringComparison.Ordinal)
                };
                return;
            }
        }
    }

    private static bool TryParseCoordinate(string? raw, double min, double max, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        if (!double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            && !double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out parsed))
        {
            return false;
        }

        if (double.IsNaN(parsed) || double.IsInfinity(parsed) || parsed < min || parsed > max)
        {
            return false;
        }

        value = parsed;
        return true;
    }

    private void SetFeedback(string message, bool isError)
    {
        FeedbackMessage = message;
        IsFeedbackError = isError;
    }

    private void ClearFeedback()
    {
        FeedbackMessage = string.Empty;
        IsFeedbackError = false;
    }

    private void OnSessionChanged(bool sessionEnded)
    {
        if (!sessionEnded)
        {
            return;
        }

        _editingCampus = null;
        SelectedCampusId = string.Empty;
        Campuses.Clear();
        HasContent = false;
        State = ViewState.Empty;
        OnPropertyChanged(nameof(HasSelectedCampus));
    }
}
