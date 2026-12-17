using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Requests.Audit;
using RoomToRentRadar.Ports.Contracts.Responses.Audit;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Navigation.Core;
using ViewState = RoomToRentRadar.PageModels.Base.ViewState;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// Read-only display item for a single entry in <see cref="AdminAuditLogsPageModel"/>.
/// </summary>
public sealed partial class AuditLogItemModel : ObservableObject
{
    public string Id { get; }
    public string? UserId { get; }
    public string? UserEmail { get; }
    public string Role { get; }
    public string Action { get; }
    public string EntityType { get; }
    public string? EntityId { get; }
    public string? DetailsJson { get; }
    public int? StatusCode { get; }
    public long? DurationMs { get; }
    public bool IsSuccess { get; }
    public string? ErrorMessage { get; }
    public DateTime TimestampUtc { get; }

    public string ActorDisplay =>
        !string.IsNullOrWhiteSpace(UserEmail)
            ? UserEmail
            : !string.IsNullOrWhiteSpace(UserId)
                ? UserId
                : Role;

    public string EntityDisplay =>
        string.IsNullOrWhiteSpace(EntityId) ? EntityType : $"{EntityType} · {EntityId}";

    public string StatusCodeText =>
        StatusCode.HasValue
            ? StatusCode.Value.ToString(CultureInfo.InvariantCulture)
            : "-";

    public bool HasDetails => !string.IsNullOrWhiteSpace(DetailsJson);
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial string StatusLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TimestampText { get; set; } = string.Empty;

    public AuditLogItemModel(AuditLogDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        Id = dto.Id;
        UserId = dto.UserId;
        UserEmail = dto.UserEmail;
        Role = dto.Role;
        Action = dto.Action;
        EntityType = dto.EntityType;
        EntityId = dto.EntityId;
        DetailsJson = dto.DetailsJson;
        StatusCode = dto.StatusCode;
        DurationMs = dto.DurationMs;
        IsSuccess = dto.IsSuccess;
        ErrorMessage = dto.ErrorMessage;
        TimestampUtc = dto.TimestampUtc;
        RefreshLocalizedText();
    }

    public void RefreshLocalizedText()
    {
        var culture = AppResources.Culture ?? CultureInfo.CurrentUICulture;
        StatusLabel = IsSuccess
            ? AppResources.GetString("AdminAudit_StatusSuccess")
            : AppResources.GetString("AdminAudit_StatusFailed");
        TimestampText = TimestampUtc.ToLocalTime().ToString("g", culture);
    }
}

/// <summary>
/// US21 / T21.2 (AC3, UC-44): Read-only Audit Logs explorer with actor, action type,
/// UTC date range filtering, and pagination.
/// </summary>
public sealed partial class AdminAuditLogsPageModel : BasePageModel
{
    public const int DefaultPageSize = 20;

    private readonly IAdminGateway _adminGateway;
    private readonly INavigationService _navigation;
    private readonly IAppSession? _appSession;

    public ObservableCollection<AuditLogItemModel> Logs { get; } = new();
    public ObservableCollection<string> ActionDisplayOptions { get; } = new();

    public IReadOnlyList<string> ActionOptions { get; } =
    [
        string.Empty,
        "CAMPUS_UPDATED",
        "LANDLORD_APPROVED",
        "LANDLORD_REJECTED",
        "USER_LOCKED",
        "USER_UNLOCKED",
        "REPORT_RESOLVED",
        "LISTING_SUSPENDED"
    ];

    public bool IsOffline => State == ViewState.Offline;
    public bool HasValidationError => !string.IsNullOrWhiteSpace(ValidationError);
    public bool CanGoPrevious => PageNumber > 1 && !IsLoading;
    public bool CanGoNext => PageNumber < TotalPages && !IsLoading;

    [ObservableProperty]
    public partial string ActorQuery { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int SelectedActionIndex { get; set; }

    [ObservableProperty]
    public partial bool FilterByDateRange { get; set; }

    [ObservableProperty]
    public partial DateTime FromDate { get; set; } = DateTime.UtcNow.Date.AddDays(-7);

    [ObservableProperty]
    public partial DateTime ToDate { get; set; } = DateTime.UtcNow.Date;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoPrevious))]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    public partial int PageNumber { get; set; } = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    public partial int TotalPages { get; set; } = 1;

    [ObservableProperty]
    public partial int TotalCount { get; set; }

    [ObservableProperty]
    public partial string PageInfoText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationError))]
    public partial string ValidationError { get; set; } = string.Empty;

    public AdminAuditLogsPageModel(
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
            _ = new WeakAdminSessionSubscription<AdminAuditLogsPageModel>(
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
            else if (e.PropertyName == nameof(IsLoading))
            {
                OnPropertyChanged(nameof(CanGoPrevious));
                OnPropertyChanged(nameof(CanGoNext));
            }
        };

        RefreshActionDisplayOptions();
        UpdatePageInfoText();
    }

    public Task InitializeAsync() => LoadPageAsync(pageNumber: 1, isRefresh: false);

    [RelayCommand]
    private Task RefreshAsync() => LoadPageAsync(pageNumber: PageNumber, isRefresh: true);

    [RelayCommand]
    private Task BackAsync() => _navigation.GoBackAsync();

    [RelayCommand]
    private Task ApplyFiltersAsync() => LoadPageAsync(pageNumber: 1, isRefresh: false);

    [RelayCommand]
    private Task ClearFiltersAsync()
    {
        ActorQuery = string.Empty;
        SelectedActionIndex = 0;
        FilterByDateRange = false;
        ValidationError = string.Empty;
        return LoadPageAsync(pageNumber: 1, isRefresh: false);
    }

    [RelayCommand]
    private Task PreviousPageAsync() =>
        PageNumber > 1 ? LoadPageAsync(pageNumber: PageNumber - 1, isRefresh: false) : Task.CompletedTask;

    [RelayCommand]
    private Task NextPageAsync() =>
        PageNumber < TotalPages ? LoadPageAsync(pageNumber: PageNumber + 1, isRefresh: false) : Task.CompletedTask;

    [RelayCommand]
    private static void ToggleExpand(AuditLogItemModel? item)
    {
        if (item is not null)
        {
            item.IsExpanded = !item.IsExpanded;
        }
    }

    protected override void OnLanguageChanged()
    {
        foreach (var item in Logs)
        {
            item.RefreshLocalizedText();
        }

        RefreshActionDisplayOptions();
        UpdatePageInfoText();
    }

    private void RefreshActionDisplayOptions()
    {
        var savedIndex = SelectedActionIndex;
        ActionDisplayOptions.Clear();
        ActionDisplayOptions.Add(AppResources.GetString("AdminAudit_ActionAll"));
        for (var i = 1; i < ActionOptions.Count; i++)
        {
            ActionDisplayOptions.Add(ActionOptions[i]);
        }

        SelectedActionIndex = savedIndex >= 0 && savedIndex < ActionDisplayOptions.Count ? savedIndex : 0;
    }

    private Task LoadPageAsync(int pageNumber, bool isRefresh)
    {
        ValidationError = string.Empty;

        DateTime? fromUtc = null;
        DateTime? toUtc = null;
        if (FilterByDateRange)
        {
            if (FromDate.Date > ToDate.Date)
            {
                ValidationError = AppResources.GetString("AdminAudit_Err_InvalidDateRange");
                return Task.CompletedTask;
            }

            fromUtc = DateTime.SpecifyKind(FromDate.Date, DateTimeKind.Utc);
            toUtc = DateTime.SpecifyKind(ToDate.Date.AddDays(1).AddTicks(-1), DateTimeKind.Utc);
        }

        var selectedAction = SelectedActionIndex > 0 && SelectedActionIndex < ActionOptions.Count
            ? ActionOptions[SelectedActionIndex]
            : null;

        var request = new AuditLogQueryRequest(
            UserId: null,
            Action: selectedAction,
            EntityType: null,
            FromUtc: fromUtc,
            ToUtc: toUtc,
            PageNumber: pageNumber,
            PageSize: DefaultPageSize,
            Actor: string.IsNullOrWhiteSpace(ActorQuery) ? null : ActorQuery.Trim());

        return RunAsync(async () =>
        {
            var result = await _adminGateway.GetAuditLogsAsync(request);
            Logs.Clear();
            foreach (var dto in result.Items)
            {
                Logs.Add(new AuditLogItemModel(dto));
            }

            TotalCount = result.TotalCount;
            PageNumber = result.PageNumber;
            TotalPages = Math.Max(1, (int)Math.Ceiling(result.TotalCount / (double)Math.Max(1, result.PageSize)));
            UpdatePageInfoText();
            return Logs.Count > 0;
        }, isRefresh: isRefresh);
    }

    private void UpdatePageInfoText()
    {
        var culture = AppResources.Culture ?? CultureInfo.CurrentUICulture;
        PageInfoText = string.Format(
            culture,
            AppResources.GetString("AdminAudit_PageInfoFormat"),
            PageNumber,
            TotalPages,
            TotalCount);
    }

    private void OnSessionChanged(bool sessionEnded)
    {
        if (!sessionEnded)
        {
            return;
        }

        Logs.Clear();
        TotalCount = 0;
        PageNumber = 1;
        TotalPages = 1;
        UpdatePageInfoText();
        HasContent = false;
        State = ViewState.Empty;
    }
}
