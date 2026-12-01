using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Services.Auth;
using RoomToRentRadar.Services.ErrorHandling;
using RoomToRentRadar.Services.Interactions;
using RoomToRentRadar.Services.Navigation;
using RoomToRentRadar.Shared.Listings;

namespace RoomToRentRadar.ViewModels;

public partial class ModerationQueueViewModel : ModerationPagedViewModelBase<ModerationQueueItem>
{
    private readonly IModerationListingClient _client;
    private readonly IAlertPrompt _alertPrompt;
    private readonly List<ModerationQueueItem> _sessionApproved = [];

    private bool _approving;

    public ModerationQueueViewModel(
        IModerationListingClient client,
        AuthService authService,
        INavigationService navigationService,
        IAlertPrompt alertPrompt,
        IErrorHandler errorHandler)
        : base(authService, navigationService, errorHandler)
    {
        _client = client;
        _alertPrompt = alertPrompt;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPendingTab))]
    [NotifyPropertyChangedFor(nameof(IsPublishedTab))]
    [NotifyPropertyChangedFor(nameof(ShowFilterTabs))]
    [NotifyPropertyChangedFor(nameof(EmptyTitleText))]
    [NotifyPropertyChangedFor(nameof(EmptySubtitleText))]
    [NotifyPropertyChangedFor(nameof(QueueSummaryText))]
    [NotifyPropertyChangedFor(nameof(LoadMoreText))]
    public partial ListingStatus SelectedStatus { get; set; } = ListingStatus.PendingReview;

    public bool CanSignOut => !IsSignedOutState;

    public bool IsPendingTab => SelectedStatus == ListingStatus.PendingReview;

    public bool IsPublishedTab => SelectedStatus == ListingStatus.Published;

    public bool ShowFilterTabs => State is not (ModerationQueueState.SignedOut or ModerationQueueState.Denied);

    public override string QueueSummaryText => IsPendingTab
        ? $"{Items.Count} phòng đang chờ phê duyệt"
        : $"{Items.Count} phòng đã duyệt công khai";

    public override string EmptyTitleText => IsPendingTab
        ? "Không có tin nào chờ duyệt"
        : "Chưa có phòng nào đã duyệt";

    public override string EmptySubtitleText => IsPendingTab
        ? "Tất cả phòng mới do chủ trọ gửi lên sẽ hiển thị đầy đủ hình ảnh, thông tin và vị trí tại đây."
        : "Các phòng sau khi được duyệt sẽ xuất hiện tại mục này.";

    public override string LoadMoreText => IsPendingTab
        ? "Tải thêm tin chờ duyệt"
        : "Tải thêm phòng đã duyệt";

    protected override string LoadErrorMessage =>
        "Không thể tải hàng đợi kiểm duyệt. Kiểm tra kết nối và thử lại.";

    protected override string LoadMoreErrorMessage => "Không thể tải thêm tin chờ duyệt.";

    protected override bool CanLoadMore => !_approving;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SelectPendingTabAsync(CancellationToken cancellationToken)
    {
        if (SelectedStatus == ListingStatus.PendingReview)
        {
            return;
        }

        SelectedStatus = ListingStatus.PendingReview;
        await ReloadAsync(cancellationToken);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SelectPublishedTabAsync(CancellationToken cancellationToken)
    {
        if (SelectedStatus == ListingStatus.Published)
        {
            return;
        }

        SelectedStatus = ListingStatus.Published;
        await ReloadAsync(cancellationToken);
    }

    [RelayCommand]
    private Task OpenLocationMapAsync(ModerationQueueItem? item)
        => item is { HasCoordinates: true }
            ? NavigationService.GoToDirectionsAsync(item.Lat, item.Lng, null, null)
            : Task.CompletedTask;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SignOutAsync(CancellationToken cancellationToken)
    {
        InvalidateActiveLoads();
        await AuthService.SignOutAsync(cancellationToken);
        _sessionApproved.Clear();
        Items.Clear();
        SelectedStatus = ListingStatus.PendingReview;
        OnPropertyChanged(nameof(QueueSummaryText));
        State = ModerationQueueState.SignedOut;
        await NavigationService.GoToRoleRootAsync(null);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ApproveAsync(ModerationQueueItem? item, CancellationToken cancellationToken)
    {
        if (item is null || !item.IsPending || _approving || IsBusy)
        {
            return;
        }

        var generation = LoadGeneration;
        _approving = true;
        try
        {
            var confirmed = await _alertPrompt.ConfirmAsync(
                "Duyệt tin đăng",
                $"Duyệt tin “{item.Title}” để hiển thị công khai?",
                "Duyệt tin",
                "Hủy",
                cancellationToken);
            if (!confirmed || generation != LoadGeneration)
            {
                return;
            }

            IsBusy = true;
            Message = string.Empty;
            try
            {
                await _client.ApproveAsync(item.Id, cancellationToken);
                var approvedSnapshot = item.ToApprovedSnapshot(DateTime.UtcNow);
                _sessionApproved.RemoveAll(existing => existing.Id == item.Id);
                _sessionApproved.Insert(0, approvedSnapshot);
                if (generation != LoadGeneration)
                {
                    return;
                }

                await RemoveApprovedAsync(item, "Đã duyệt tin", generation, cancellationToken);
            }
            catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
            {
                Message = "Tin này không còn ở trạng thái chờ duyệt. Tải lại hàng đợi để xem trạng thái mới.";
            }
            catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                if (generation != LoadGeneration)
                {
                    return;
                }

                await RemoveApprovedAsync(item, "Tin này không còn tồn tại", generation, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (!TryHandleAccessFailure(ex))
                {
                    Message = "Không thể duyệt tin. Kiểm tra kết nối và thử lại.";
                    ErrorHandler.HandleError(ex);
                }
            }
            finally
            {
                if (generation == LoadGeneration)
                {
                    IsBusy = false;
                }
            }
        }
        finally
        {
            _approving = false;
        }
    }

    protected override async Task LoadPageAsync(
        string? cursor,
        int generation,
        CancellationToken cancellationToken)
    {
        var isFirstPage = cursor is null;
        var page = SelectedStatus == ListingStatus.PendingReview
            ? await _client.GetPendingListingsAsync(PageSize, cursor, cancellationToken)
            : await _client.GetListingsAsync(SelectedStatus, PageSize, cursor, cancellationToken);
        if (generation != LoadGeneration)
        {
            return;
        }

        var existingIds = Items.Select(existing => existing.Id).ToHashSet();

        if (isFirstPage && SelectedStatus == ListingStatus.Published && _sessionApproved.Count > 0)
        {
            var serverById = page.Items.ToDictionary(dto => dto.Id);
            foreach (var approved in _sessionApproved)
            {
                if (!existingIds.Add(approved.Id))
                {
                    continue;
                }

                Items.Add(serverById.TryGetValue(approved.Id, out var serverDto)
                    ? new ModerationQueueItem(serverDto)
                    : approved);
            }
        }

        foreach (var listing in page.Items)
        {
            if (existingIds.Add(listing.Id))
            {
                Items.Add(new ModerationQueueItem(listing));
            }
        }

        CompletePage(page.Pagination.NextCursor, page.Pagination.HasMore, generation);
    }

    protected override void OnStateChangedCore(ModerationQueueState value)
        => OnPropertyChanged(nameof(ShowFilterTabs));

    private async Task RemoveApprovedAsync(
        ModerationQueueItem item,
        string message,
        int generation,
        CancellationToken cancellationToken)
    {
        Items.Remove(item);
        OnPropertyChanged(nameof(QueueSummaryText));
        Message = $"{message} “{item.Title}”.";
        if (Items.Count > 0)
        {
            return;
        }

        if (HasMore)
        {
            await LoadNextPageAsync(generation, cancellationToken);
        }
        else
        {
            State = ModerationQueueState.Empty;
        }
    }
}
