using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fonts;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Requests.Notifications;
using RoomToRentRadar.Ports.Contracts.Responses.Notifications;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Notifications.Core;

namespace RoomToRentRadar.PageModels;

/// <summary>Grouped section (*Today* / *Earlier*) for <c>SCR-NOTI-01</c>.</summary>
public sealed class NotificationGroup : ObservableCollection<NotificationRowItem>
{
    public NotificationGroup(string titleKey, IEnumerable<NotificationRowItem> items)
        : base(items)
    {
        TitleKey = titleKey;
    }

    public string TitleKey { get; }

    public string Title => AppResources.GetString(TitleKey);

    public void RefreshLocalizedTitle()
    {
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Title)));
    }
}

/// <summary>Single row view-model for <c>SCR-NOTI-01</c> (US07, UC-09).</summary>
public sealed partial class NotificationRowItem : ObservableObject
{
    public NotificationRowItem(NotificationDto dto)
    {
        Dto = dto ?? throw new ArgumentNullException(nameof(dto));
        IsRead = dto.IsRead;
    }

    public NotificationDto Dto { get; }
    public string Id => Dto.Id;
    public NotificationType Type => Dto.Type;
    public string Title => Dto.Title;
    public string Body => Dto.Body;
    public NotificationTargetType? TargetType => Dto.TargetType;
    public string? TargetId => Dto.TargetId;
    public DateTime CreatedAtUtc => Dto.CreatedAtUtc;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUnread))]
    public partial bool IsRead { get; set; }

    public bool IsUnread => !IsRead;

    public string IconGlyph => Dto.Type switch
    {
        NotificationType.NewListingMatch => FluentUI.home_24_regular,
        NotificationType.NewMessage => FluentUI.chat_24_regular,
        NotificationType.ListingApproved or NotificationType.LandlordApproved => FluentUI.checkmark_circle_24_regular,
        NotificationType.ListingRejected or NotificationType.ListingSuspended => FluentUI.warning_24_regular,
        NotificationType.ReportResolved => FluentUI.shield_24_regular,
        _ => FluentUI.alert_24_regular
    };

    public string TimestampText
    {
        get
        {
            var culture = AppResources.Culture ?? CultureInfo.CurrentUICulture;
            var local = Dto.CreatedAtUtc.Kind == DateTimeKind.Utc
                ? Dto.CreatedAtUtc.ToLocalTime()
                : Dto.CreatedAtUtc;
            var datePart = CultureFormatting.FormatDate(local, culture);
            var timePart = CultureFormatting.FormatTime(local, culture);
            var format = AppResources.GetString("Notifications_TimestampFormat", culture);
            return string.Format(culture, format, datePart, timePart);
        }
    }

    public string AccessibilityText => $"{Title}. {Body}. {TimestampText}";

    public void MarkRead() => IsRead = true;

    public void RefreshLocalizedText()
    {
        OnPropertyChanged(nameof(TimestampText));
        OnPropertyChanged(nameof(AccessibilityText));
    }
}

/// <summary>
/// <c>SCR-NOTI-01</c> Notifications inbox (US07, UC-09, BR-ALR-01..06, BR-I18N-03).
/// </summary>
public partial class NotificationsPageModel : BasePageModel
{
    private const int PageSize = 20;

    private readonly INotificationGateway _notificationGateway;
    private readonly INotificationBadgeService _badgeService;
    private readonly INavigationService _navigation;
    private readonly ICampusSelectionService? _campusSelection;

    private readonly List<NotificationDto> _loadedDtos = [];
    private int _loadedPage;
    private bool _hasMorePages;

    public NotificationsPageModel(
        INotificationGateway notificationGateway,
        INotificationBadgeService badgeService,
        INavigationService navigation,
        ICampusSelectionService? campusSelection = null)
    {
        _notificationGateway = notificationGateway ?? throw new ArgumentNullException(nameof(notificationGateway));
        _badgeService = badgeService ?? throw new ArgumentNullException(nameof(badgeService));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _campusSelection = campusSelection;
    }

    public ObservableCollection<NotificationGroup> Groups { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnreadNotifications))]
    [NotifyPropertyChangedFor(nameof(CanMarkAllRead))]
    public partial int UnreadCount { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingMore { get; set; }

    [ObservableProperty]
    public partial bool IsLoadMoreFailed { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanMarkAllRead))]
    public partial bool IsMarkingAllRead { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBannerMessage))]
    public partial string BannerMessage { get; set; } = string.Empty;

    public bool HasUnreadNotifications => UnreadCount > 0;
    public bool CanMarkAllRead => HasUnreadNotifications && !IsMarkingAllRead;
    public bool HasBannerMessage => !string.IsNullOrWhiteSpace(BannerMessage);

    public string TitleText => AppResources.GetString("Notifications_Title");
    public string MarkAllReadText => AppResources.GetString("Notifications_MarkAllRead");
    public string EmptyTitleText => AppResources.GetString("Notifications_EmptyTitle");
    public string EmptyMessageText => AppResources.GetString("Notifications_EmptyMessage");
    public string BackDescription => AppResources.GetString("Notifications_BackDescription");
    public string LoadMoreErrorText => AppResources.GetString("Explore_LoadMoreError");
    public string RetryText => AppResources.GetString("State_Retry");

    public Task AppearAsync()
    {
        BannerMessage = string.Empty;
        return RunAsync(LoadFirstPageAsync);
    }

    [RelayCommand]
    private Task RefreshAsync()
    {
        BannerMessage = string.Empty;
        return RunAsync(LoadFirstPageAsync, isRefresh: true);
    }

    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (!_hasMorePages || IsLoadingMore || IsLoading || IsRefreshing || IsLoadMoreFailed)
        {
            return;
        }

        var nextPage = _loadedPage + 1;
        IsLoadingMore = true;
        IsLoadMoreFailed = false;

        try
        {
            var page = await _notificationGateway.ListMyNotificationsAsync(nextPage, PageSize);
            AppendPage(page, nextPage, resetGroups: false);
        }
        catch (Exception)
        {
            IsLoadMoreFailed = true;
        }
        finally
        {
            IsLoadingMore = false;
        }
    }

    [RelayCommand]
    private Task RetryLoadMoreAsync()
    {
        IsLoadMoreFailed = false;
        return LoadMoreAsync();
    }

    [RelayCommand]
    private async Task MarkAllReadAsync()
    {
        if (IsMarkingAllRead || UnreadCount <= 0)
        {
            return;
        }

        BannerMessage = string.Empty;
        IsMarkingAllRead = true;

        try
        {
            await _notificationGateway.MarkNotificationsReadAsync(new MarkNotificationsReadRequest(null, All: true));

            for (var i = 0; i < _loadedDtos.Count; i++)
            {
                if (!_loadedDtos[i].IsRead)
                {
                    _loadedDtos[i] = _loadedDtos[i] with { IsRead = true };
                }
            }

            foreach (var item in Groups.SelectMany(g => g))
            {
                item.MarkRead();
            }

            UnreadCount = 0;
            _badgeService.SetUnreadCount(0);
        }
        catch (ApiException ex) when (ex.IsNetworkError)
        {
            BannerMessage = AppResources.GetString("Notifications_OfflineNotice");
        }
        catch (Exception ex)
        {
            BannerMessage = ErrorMessageMapper.Map(ex, null);
        }
        finally
        {
            IsMarkingAllRead = false;
        }
    }

    [RelayCommand]
    private async Task OpenNotificationAsync(NotificationRowItem? item)
    {
        if (item is null)
        {
            return;
        }

        if (!item.IsRead)
        {
            item.MarkRead();
            var idx = _loadedDtos.FindIndex(d => string.Equals(d.Id, item.Id, StringComparison.Ordinal));
            if (idx >= 0)
            {
                _loadedDtos[idx] = _loadedDtos[idx] with { IsRead = true };
            }

            UnreadCount = Math.Max(0, UnreadCount - 1);
            _badgeService.DecrementUnreadCount();

            try
            {
                await _notificationGateway.MarkNotificationsReadAsync(
                    new MarkNotificationsReadRequest([item.Id], All: false));
            }
            catch
            {
                // Best-effort mark-read must not block deep-link navigation.
            }
        }

        await NavigateToTargetAsync(item.TargetType, item.TargetId);
    }

    [RelayCommand]
    private Task CloseAsync() => _navigation.GoBackAsync();

    protected override void OnLanguageChanged()
    {
        OnPropertyChanged(nameof(TitleText));
        OnPropertyChanged(nameof(MarkAllReadText));
        OnPropertyChanged(nameof(EmptyTitleText));
        OnPropertyChanged(nameof(EmptyMessageText));
        OnPropertyChanged(nameof(BackDescription));
        OnPropertyChanged(nameof(LoadMoreErrorText));
        OnPropertyChanged(nameof(RetryText));

        foreach (var group in Groups)
        {
            group.RefreshLocalizedTitle();
            foreach (var item in group)
            {
                item.RefreshLocalizedText();
            }
        }
    }

    private async Task<bool> LoadFirstPageAsync()
    {
        IsLoadMoreFailed = false;
        var page = await _notificationGateway.ListMyNotificationsAsync(pageNumber: 1, pageSize: PageSize);

        _loadedDtos.Clear();
        Groups.Clear();

        AppendPage(page, pageNumber: 1, resetGroups: true);
        return _loadedDtos.Count > 0;
    }

    private void AppendPage(PagedNotifications page, int pageNumber, bool resetGroups)
    {
        var addedDtos = new List<NotificationDto>(page.Items.Count);
        foreach (var dto in page.Items)
        {
            if (_loadedDtos.Any(existing => string.Equals(existing.Id, dto.Id, StringComparison.Ordinal)))
            {
                continue;
            }

            _loadedDtos.Add(dto);
            addedDtos.Add(dto);
        }

        _loadedPage = pageNumber;
        _hasMorePages = _loadedDtos.Count < page.TotalCount && page.Items.Count > 0;

        UnreadCount = Math.Max(0, page.UnreadCount);
        _badgeService.SetUnreadCount(UnreadCount);

        if (resetGroups)
        {
            RebuildGroups();
            return;
        }

        AppendDtosToGroups(addedDtos);
    }

    private void AppendDtosToGroups(IReadOnlyList<NotificationDto> dtos)
    {
        if (dtos.Count == 0)
        {
            return;
        }

        var today = DateOnly.FromDateTime(DateTime.Today);
        var todayGroup = Groups.FirstOrDefault(g => string.Equals(g.TitleKey, "Notifications_Group_Today", StringComparison.Ordinal));
        var earlierGroup = Groups.FirstOrDefault(g => string.Equals(g.TitleKey, "Notifications_Group_Earlier", StringComparison.Ordinal));

        foreach (var dto in dtos)
        {
            var local = dto.CreatedAtUtc.Kind == DateTimeKind.Utc
                ? dto.CreatedAtUtc.ToLocalTime()
                : dto.CreatedAtUtc;
            var row = new NotificationRowItem(dto);

            if (DateOnly.FromDateTime(local) >= today)
            {
                if (todayGroup is null)
                {
                    todayGroup = new NotificationGroup("Notifications_Group_Today", []);
                    Groups.Insert(0, todayGroup);
                }

                todayGroup.Add(row);
            }
            else
            {
                if (earlierGroup is null)
                {
                    earlierGroup = new NotificationGroup("Notifications_Group_Earlier", []);
                    Groups.Add(earlierGroup);
                }

                earlierGroup.Add(row);
            }
        }
    }

    private void RebuildGroups()
    {
        Groups.Clear();
        AppendDtosToGroups(_loadedDtos);
    }

    private async Task NavigateToTargetAsync(NotificationTargetType? targetType, string? targetId)
    {
        switch (targetType)
        {
            case NotificationTargetType.Room when !string.IsNullOrWhiteSpace(targetId):
            {
                var campusId = _campusSelection?.SelectedCampusId;
                var route = string.IsNullOrWhiteSpace(campusId)
                    ? $"{AppRoutes.RoomDetail}?roomId={Uri.EscapeDataString(targetId)}"
                    : $"{AppRoutes.RoomDetail}?roomId={Uri.EscapeDataString(targetId)}&campusId={Uri.EscapeDataString(campusId)}";
                await _navigation.GoToAsync(route);
                break;
            }
            case NotificationTargetType.SavedSearch:
                await _navigation.GoToAsync(AppRoutes.SavedSearches);
                break;
            case NotificationTargetType.Conversation when !string.IsNullOrWhiteSpace(targetId):
                await _navigation.GoToAsync($"{AppRoutes.ChatConversation}?id={Uri.EscapeDataString(targetId)}");
                break;
        }
    }
}
