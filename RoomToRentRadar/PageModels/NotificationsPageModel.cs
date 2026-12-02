using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fonts;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Responses.Notifications;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Notifications.Core;

namespace RoomToRentRadar.PageModels;

/// <summary>Grouped section (*Today* / *Earlier*) for <c>SCR-NOTI-01</c>.</summary>
public sealed class NotificationGroup : ObservableCollection<NotificationRowItem>
{
    private readonly string _titleKey;

    public NotificationGroup(string titleKey, IEnumerable<NotificationRowItem> items)
        : base(items)
    {
        _titleKey = titleKey;
    }

    public string Title => AppResources.GetString(_titleKey);

    public void RefreshLocalizedTitle()
    {
        OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(Title)));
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

    public string TimestampText => string.Empty;

    public string AccessibilityText => $"{Title}. {Body}";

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
    public NotificationsPageModel(
        INotificationGateway notificationGateway,
        INotificationBadgeService badgeService,
        INavigationService navigation,
        ICampusSelectionService? campusSelection = null)
    {
        ArgumentNullException.ThrowIfNull(notificationGateway);
        ArgumentNullException.ThrowIfNull(badgeService);
        ArgumentNullException.ThrowIfNull(navigation);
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

    public Task AppearAsync() => Task.CompletedTask;

    [RelayCommand]
    private Task RefreshAsync() => Task.CompletedTask;

    [RelayCommand]
    private Task LoadMoreAsync() => Task.CompletedTask;

    [RelayCommand]
    private Task RetryLoadMoreAsync() => Task.CompletedTask;

    [RelayCommand]
    private Task MarkAllReadAsync() => Task.CompletedTask;

    [RelayCommand]
    private Task OpenNotificationAsync(NotificationRowItem? item) => Task.CompletedTask;

    [RelayCommand]
    private Task CloseAsync() => Task.CompletedTask;
}
