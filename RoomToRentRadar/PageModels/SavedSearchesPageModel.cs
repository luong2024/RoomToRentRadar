using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fonts;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Requests.SavedSearches;
using RoomToRentRadar.Ports.Contracts.Responses.SavedSearches;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Search.Core;
using ViewState = RoomToRentRadar.PageModels.Base.ViewState;

namespace RoomToRentRadar.PageModels;

/// <summary>Row view-model for <c>SCR-SAVED-01</c> (US05 AC4, US07 AC1/AC3).</summary>
public sealed partial class SavedSearchRowItem : ObservableObject
{
    private readonly string _campusDisplayName;

    public SavedSearchRowItem(SavedSearchDto dto, string? campusDisplayName = null)
    {
        ArgumentNullException.ThrowIfNull(dto);
        Dto = dto;
        _campusDisplayName = string.IsNullOrWhiteSpace(campusDisplayName)
            ? dto.Criteria.CampusId
            : campusDisplayName.Trim();
        AlertState = dto.AlertState;
    }

    public SavedSearchDto Dto { get; private set; }

    public string Id => Dto.Id;
    public string Name => Dto.Name;
    public SearchCriteriaDto Criteria => Dto.Criteria;
    public string CampusDisplayName => _campusDisplayName;
    public string Summary => SavedSearchHelper.BuildSummary(Dto.Criteria, _campusDisplayName);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AlertBadgeText))]
    [NotifyPropertyChangedFor(nameof(AlertIconGlyph))]
    [NotifyPropertyChangedFor(nameof(IsAlertActive))]
    [NotifyPropertyChangedFor(nameof(IsAlertPaused))]
    [NotifyPropertyChangedFor(nameof(IsAlertOff))]
    public partial AlertState AlertState { get; set; }

    public bool IsAlertActive => AlertState == AlertState.Active;
    public bool IsAlertPaused => AlertState == AlertState.Paused;
    public bool IsAlertOff => AlertState == AlertState.Off;

    public string AlertBadgeText => AlertState switch
    {
        AlertState.Active => AppResources.GetString("SavedSearches_Alert_Active"),
        AlertState.Paused => AppResources.GetString("SavedSearches_Alert_Paused"),
        _ => AppResources.GetString("SavedSearches_Alert_Off")
    };

    public string AlertIconGlyph => AlertState switch
    {
        AlertState.Active => FluentUI.alert_20_regular,
        AlertState.Paused => FluentUI.alert_snooze_20_regular,
        _ => FluentUI.alert_off_20_regular
    };

    public string MoreDescription => string.Format(
        CultureInfo.CurrentCulture,
        AppResources.GetString("SavedSearches_MoreDescription"),
        Name);

    public void UpdateFrom(SavedSearchDto updated)
    {
        Dto = updated ?? throw new ArgumentNullException(nameof(updated));
        AlertState = updated.AlertState;
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Criteria));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(MoreDescription));
    }

    public void RefreshLocalizedText()
    {
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(AlertBadgeText));
        OnPropertyChanged(nameof(MoreDescription));
    }
}

/// <summary>
/// SCR-SAVED-01 Saved searches &amp; alerts (US05 AC4, US07 AC1/AC3, UC-07, UC-08).
/// </summary>
public partial class SavedSearchesPageModel : BasePageModel
{
    private readonly ISavedSearchGateway _gateway;
    private readonly ISearchCriteriaStore _criteriaStore;
    private readonly ISavedSearchDraftStore _draftStore;
    private readonly ICampusSelectionService _campusSelection;
    private readonly INavigationService _navigation;
    private readonly INotificationPermissionService? _notificationPermission;

    private SearchCriteriaDto? _sheetCriteria;
    private string? _renamingSavedSearchId;
    private int _sessionGeneration;
    private CancellationTokenSource? _loadCts;

    public ObservableCollection<SavedSearchRowItem> Items { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SheetTitleText))]
    public partial bool IsSheetOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SheetTitleText))]
    public partial bool IsRenameMode { get; set; }

    [ObservableProperty]
    public partial string SheetName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SheetSummary { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool SheetAlertsEnabled { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSheetError))]
    public partial string SheetError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveSheet))]
    public partial bool IsSavingSheet { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBannerMessage))]
    public partial string BannerMessage { get; set; } = string.Empty;

    public bool CanSaveSheet => !IsSavingSheet;
    public bool HasSheetError => !string.IsNullOrWhiteSpace(SheetError);
    public bool HasBannerMessage => !string.IsNullOrWhiteSpace(BannerMessage);
    public bool ShowAlertToggle => !IsRenameMode;

    /// <summary>Optional test hook replacing <c>Shell.Current.DisplayActionSheetAsync</c>.</summary>
    public Func<string, string, string, string[], Task<string?>>? ActionSheetRequested { get; set; }

    /// <summary>Optional test hook replacing <c>Shell.Current.DisplayAlertAsync</c>.</summary>
    public Func<string, string, string, string, Task<bool>>? ConfirmDialogRequested { get; set; }

    public string TitleText => AppResources.GetString("SavedSearches_Title");
    public string SubtitleText => AppResources.GetString("SavedSearches_Subtitle");
    public string EmptyTitleText => AppResources.GetString("SavedSearches_EmptyTitle");
    public string EmptyMessageText => AppResources.GetString("SavedSearches_EmptyMessage");
    public string SaveCurrentButtonText => AppResources.GetString("SavedSearches_SaveCurrentButton");
    public string BackDescription => AppResources.GetString("SavedSearches_BackDescription");
    public string SheetTitleText => AppResources.GetString(
        IsRenameMode ? "SavedSearches_Sheet_RenameTitle" : "SavedSearches_Sheet_SaveTitle");
    public string SheetNameLabelText => AppResources.GetString("SavedSearches_Sheet_NameLabel");
    public string SheetNamePlaceholderText => AppResources.GetString("SavedSearches_Sheet_NamePlaceholder");
    public string SheetGetAlertsText => AppResources.GetString("SavedSearches_Sheet_GetAlerts");
    public string SheetAlertCapHintText => AppResources.GetString("SavedSearches_Sheet_AlertCapHint");
    public string AlertCapHintText => AppResources.GetString("SavedSearches_Sheet_AlertCapHint");
    public string SheetSaveActionText => AppResources.GetString("SavedSearches_Sheet_SaveAction");
    public string SheetCancelActionText => AppResources.GetString("SavedSearches_Sheet_CancelAction");

    public SavedSearchesPageModel(
        ISavedSearchGateway gateway,
        ISearchCriteriaStore criteriaStore,
        ISavedSearchDraftStore draftStore,
        ICampusSelectionService campusSelection,
        INavigationService navigation,
        INotificationPermissionService? notificationPermission = null)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        _criteriaStore = criteriaStore ?? throw new ArgumentNullException(nameof(criteriaStore));
        _draftStore = draftStore ?? throw new ArgumentNullException(nameof(draftStore));
        _campusSelection = campusSelection ?? throw new ArgumentNullException(nameof(campusSelection));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _notificationPermission = notificationPermission;
    }

    public Task AppearAsync()
    {
        BannerMessage = string.Empty;
        if (_draftStore.ConsumePendingDraft() is { } draft)
        {
            OpenSaveSheet(draft.Criteria, draft.CampusDisplayName);
        }

        return LoadAsync(isRefresh: false);
    }

    public void ResetForSignedOut()
    {
        Interlocked.Increment(ref _sessionGeneration);
        var cts = Interlocked.Exchange(ref _loadCts, null);
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }

        CancelSheet();
        BannerMessage = string.Empty;
        ErrorMessage = string.Empty;
        Items.Clear();
        HasContent = false;
        IsLoading = false;
        IsRefreshing = false;
        State = ViewState.Empty;
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync(isRefresh: true);

    [RelayCommand]
    private Task CloseAsync() => _navigation.GoBackAsync();

    [RelayCommand]
    private void OpenSaveCurrentSheet()
    {
        var current = _criteriaStore.Current;
        var campusId = string.IsNullOrWhiteSpace(current.CampusId)
            ? (_campusSelection.SelectedCampusId ?? ICampusSelectionService.DefaultCampusId)
            : current.CampusId;
        var campusName = string.IsNullOrWhiteSpace(current.CampusDisplayName)
            ? campusId
            : current.CampusDisplayName;

        var criteriaDto = SavedSearchHelper.ToSearchCriteriaDto(current, campusId);
        OpenSaveSheet(criteriaDto, campusName);
    }

    [RelayCommand]
    private void CancelSheet()
    {
        IsSheetOpen = false;
        SheetError = string.Empty;
        _sheetCriteria = null;
        _renamingSavedSearchId = null;
    }

    [RelayCommand]
    private async Task SubmitSheetAsync()
    {
        if (IsSavingSheet)
        {
            return;
        }

        var trimmedName = SheetName?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmedName) || trimmedName.Length > SavedSearch.MaxNameLength)
        {
            SheetError = AppResources.GetString("SavedSearches_NameRequiredError");
            return;
        }

        if (_sheetCriteria is null)
        {
            CancelSheet();
            return;
        }

        IsSavingSheet = true;
        SheetError = string.Empty;
        BannerMessage = string.Empty;
        var generation = Volatile.Read(ref _sessionGeneration);

        try
        {
            if (IsRenameMode && _renamingSavedSearchId is not null)
            {
                var updated = await _gateway.UpdateSavedSearchAsync(
                    _renamingSavedSearchId,
                    new UpdateSavedSearchRequest(trimmedName, _sheetCriteria));
                if (generation != Volatile.Read(ref _sessionGeneration))
                {
                    return;
                }

                var existing = Items.FirstOrDefault(i => i.Id == updated.Id);
                existing?.UpdateFrom(updated);
            }
            else
            {
                var alertState = SheetAlertsEnabled ? AlertState.Active : AlertState.Off;
                var created = await _gateway.CreateSavedSearchAsync(
                    new CreateSavedSearchRequest(trimmedName, _sheetCriteria, alertState));
                if (generation != Volatile.Read(ref _sessionGeneration))
                {
                    return;
                }

                Items.Insert(0, CreateRowItem(created));
                HasContent = Items.Count > 0;
                State = HasContent ? ViewState.Content : ViewState.Empty;
                if (alertState == AlertState.Active)
                {
                    await EnsureNotificationPermissionAsync();
                }
            }

            CancelSheet();
        }
        catch (ApiException ex)
        {
            if (generation == Volatile.Read(ref _sessionGeneration))
            {
                SheetError = ErrorMessageMapper.Map(ex, null);
            }
        }
        catch (Exception ex)
        {
            if (generation == Volatile.Read(ref _sessionGeneration))
            {
                SheetError = ErrorMessageMapper.Map(ex, null);
            }
        }
        finally
        {
            IsSavingSheet = false;
        }
    }

    [RelayCommand]
    private async Task CycleAlertStateAsync(SavedSearchRowItem? row)
    {
        if (row is null)
        {
            return;
        }

        var nextState = row.AlertState switch
        {
            AlertState.Active => AlertState.Paused,
            AlertState.Paused => AlertState.Off,
            _ => AlertState.Active
        };

        await SetAlertStateAsync(row, nextState);
    }

    [RelayCommand]
    private async Task ShowRowActionsAsync(SavedSearchRowItem? row)
    {
        if (row is null || ActionSheetRequested is null)
        {
            return;
        }

        var turnOn = AppResources.GetString("SavedSearches_Action_TurnOn");
        var pause = AppResources.GetString("SavedSearches_Action_Pause");
        var turnOff = AppResources.GetString("SavedSearches_Action_TurnOff");
        var rename = AppResources.GetString("SavedSearches_Action_Rename");
        var delete = AppResources.GetString("SavedSearches_Action_Delete");
        var cancel = AppResources.GetString("SavedSearches_Sheet_CancelAction");

        var actions = new List<string>();
        if (row.AlertState != AlertState.Active) actions.Add(turnOn);
        if (row.AlertState != AlertState.Paused) actions.Add(pause);
        if (row.AlertState != AlertState.Off) actions.Add(turnOff);
        actions.Add(rename);

        var chosen = await ActionSheetRequested(row.Name, cancel, delete, actions.ToArray());

        if (string.IsNullOrEmpty(chosen) || chosen == cancel)
        {
            return;
        }

        if (chosen == turnOn)
        {
            await SetAlertStateAsync(row, AlertState.Active);
        }
        else if (chosen == pause)
        {
            await SetAlertStateAsync(row, AlertState.Paused);
        }
        else if (chosen == turnOff)
        {
            await SetAlertStateAsync(row, AlertState.Off);
        }
        else if (chosen == rename)
        {
            IsRenameMode = true;
            OnPropertyChanged(nameof(ShowAlertToggle));
            _renamingSavedSearchId = row.Id;
            _sheetCriteria = row.Criteria;
            SheetName = row.Name;
            SheetSummary = row.Summary;
            SheetError = string.Empty;
            IsSheetOpen = true;
        }
        else if (chosen == delete)
        {
            await ConfirmAndDeleteAsync(row);
        }
    }

    [RelayCommand]
    private async Task OpenSavedSearchAsync(SavedSearchRowItem? row)
    {
        if (row is null)
        {
            return;
        }

        var campusDisplay = ResolveCampusDisplayName(row.Criteria.CampusId);
        var criteria = SavedSearchHelper.ToRoomSearchCriteria(row.Criteria, campusDisplay);
        _criteriaStore.Apply(criteria);

        if (row.Criteria.Polygon is { Count: >= 3 } polygon)
        {
            _draftStore.SetPendingMapArea(new PendingMapAreaDraft(row.Criteria.CampusId, campusDisplay, polygon));
            await _navigation.GoToTabAsync(AppRoutes.Map);
            return;
        }

        await _navigation.GoToTabAsync(AppRoutes.Explore);
    }

    protected override void OnLanguageChanged()
    {
        OnPropertyChanged(nameof(TitleText));
        OnPropertyChanged(nameof(SubtitleText));
        OnPropertyChanged(nameof(EmptyTitleText));
        OnPropertyChanged(nameof(EmptyMessageText));
        OnPropertyChanged(nameof(SaveCurrentButtonText));
        OnPropertyChanged(nameof(BackDescription));
        OnPropertyChanged(nameof(SheetTitleText));
        OnPropertyChanged(nameof(SheetNameLabelText));
        OnPropertyChanged(nameof(SheetNamePlaceholderText));
        OnPropertyChanged(nameof(SheetGetAlertsText));
        OnPropertyChanged(nameof(SheetAlertCapHintText));
        OnPropertyChanged(nameof(AlertCapHintText));
        OnPropertyChanged(nameof(SheetSaveActionText));
        OnPropertyChanged(nameof(SheetCancelActionText));

        foreach (var item in Items)
        {
            item.RefreshLocalizedText();
        }
    }

    private Task LoadAsync(bool isRefresh)
    {
        var generation = Volatile.Read(ref _sessionGeneration);
        var nextCts = new CancellationTokenSource();
        var previousCts = Interlocked.Exchange(ref _loadCts, nextCts);
        if (previousCts is not null)
        {
            previousCts.Cancel();
            previousCts.Dispose();
        }

        var token = nextCts.Token;

        return RunAsync(async () =>
        {
            try
            {
                var list = await _gateway.ListMySavedSearchesAsync(token);
                if (generation != Volatile.Read(ref _sessionGeneration) || token.IsCancellationRequested)
                {
                    Items.Clear();
                    return false;
                }

                Items.Clear();
                foreach (var dto in list)
                {
                    Items.Add(CreateRowItem(dto));
                }

                return Items.Count > 0;
            }
            catch (OperationCanceledException) when (generation != Volatile.Read(ref _sessionGeneration) || token.IsCancellationRequested)
            {
                Items.Clear();
                return false;
            }
            catch when (generation != Volatile.Read(ref _sessionGeneration))
            {
                Items.Clear();
                return false;
            }
        }, isRefresh);
    }

    private SavedSearchRowItem CreateRowItem(SavedSearchDto dto) =>
        new(dto, ResolveCampusDisplayName(dto.Criteria.CampusId));

    private string ResolveCampusDisplayName(string campusId)
    {
        if (string.IsNullOrWhiteSpace(campusId))
        {
            return campusId;
        }

        var match = _campusSelection.CachedCampuses?.FirstOrDefault(
            c => string.Equals(c.Id, campusId, StringComparison.Ordinal));
        return string.IsNullOrWhiteSpace(match?.ShortName) ? campusId : match.ShortName;
    }

    private void OpenSaveSheet(SearchCriteriaDto criteria, string campusDisplayName)
    {
        IsRenameMode = false;
        OnPropertyChanged(nameof(ShowAlertToggle));
        _renamingSavedSearchId = null;
        _sheetCriteria = criteria;
        SheetName = SavedSearchHelper.SuggestDefaultName(criteria, campusDisplayName);
        SheetSummary = SavedSearchHelper.BuildSummary(criteria, campusDisplayName);
        SheetAlertsEnabled = true;
        SheetError = string.Empty;
        IsSheetOpen = true;
    }

    private async Task SetAlertStateAsync(SavedSearchRowItem row, AlertState targetState)
    {
        BannerMessage = string.Empty;
        var generation = Volatile.Read(ref _sessionGeneration);
        try
        {
            var updated = await _gateway.SetSavedSearchAlertAsync(
                row.Id,
                new SetAlertStateRequest(targetState));
            if (generation != Volatile.Read(ref _sessionGeneration))
            {
                return;
            }

            row.UpdateFrom(updated);
            if (targetState == AlertState.Active)
            {
                await EnsureNotificationPermissionAsync();
            }
        }
        catch (ApiException ex) when (ex.IsNetworkError)
        {
            if (generation == Volatile.Read(ref _sessionGeneration))
            {
                BannerMessage = AppResources.GetString("SavedSearches_OfflineNotice");
            }
        }
        catch (Exception ex)
        {
            if (generation == Volatile.Read(ref _sessionGeneration))
            {
                BannerMessage = ErrorMessageMapper.Map(ex, null);
            }
        }
    }

    private async Task EnsureNotificationPermissionAsync()
    {
        if (_notificationPermission is null)
        {
            return;
        }

        if (!await _notificationPermission.IsGrantedAsync())
        {
            // UC-07 A2, BR-ALR-06: ask on enable; if denied, keep alert active for inbox-only delivery.
            await _notificationPermission.RequestAsync();
        }
    }

    private async Task ConfirmAndDeleteAsync(SavedSearchRowItem row)
    {
        if (ConfirmDialogRequested is null)
        {
            return;
        }

        var confirmTitle = AppResources.GetString("SavedSearches_DeleteConfirmTitle");
        var confirmMessage = string.Format(
            CultureInfo.CurrentCulture,
            AppResources.GetString("SavedSearches_DeleteConfirmMessage"),
            row.Name);
        var deleteText = AppResources.GetString("SavedSearches_Action_Delete");
        var cancelText = AppResources.GetString("SavedSearches_Sheet_CancelAction");

        var generation = Volatile.Read(ref _sessionGeneration);
        var confirmed = await ConfirmDialogRequested(confirmTitle, confirmMessage, deleteText, cancelText);
        if (!confirmed || generation != Volatile.Read(ref _sessionGeneration))
        {
            return;
        }

        BannerMessage = string.Empty;
        try
        {
            await _gateway.DeleteSavedSearchAsync(row.Id);
            if (generation != Volatile.Read(ref _sessionGeneration))
            {
                return;
            }

            Items.Remove(row);
            HasContent = Items.Count > 0;
            State = HasContent ? ViewState.Content : ViewState.Empty;
        }
        catch (ApiException ex) when (ex.IsNetworkError)
        {
            if (generation == Volatile.Read(ref _sessionGeneration))
            {
                BannerMessage = AppResources.GetString("SavedSearches_OfflineNotice");
            }
        }
        catch (Exception ex)
        {
            if (generation == Volatile.Read(ref _sessionGeneration))
            {
                BannerMessage = ErrorMessageMapper.Map(ex, null);
            }
        }
    }
}
