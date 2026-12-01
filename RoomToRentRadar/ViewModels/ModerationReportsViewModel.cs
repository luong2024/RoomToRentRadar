using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Services.Auth;
using RoomToRentRadar.Services.ErrorHandling;
using RoomToRentRadar.Services.Navigation;

namespace RoomToRentRadar.ViewModels;

public partial class ModerationReportsViewModel : ModerationPagedViewModelBase<ModerationReportGroupItem>
{
    private readonly IModerationReportClient _client;

    public ModerationReportsViewModel(
        IModerationReportClient client,
        AuthService authService,
        INavigationService navigationService,
        IErrorHandler errorHandler)
        : base(authService, navigationService, errorHandler)
    {
        _client = client;
    }

    public override string QueueSummaryText => $"{Items.Count} nhóm tin đang có báo cáo";

    public override string EmptyTitleText => "Không có báo cáo nào cần xử lý";

    public override string EmptySubtitleText =>
        "Báo cáo vi phạm từ người dùng được nhóm theo tin đăng và sẽ hiển thị tại đây khi cần kiểm duyệt.";

    public override string LoadMoreText => "Tải thêm nhóm báo cáo";

    protected override string LoadErrorMessage =>
        "Không thể tải hàng đợi báo cáo. Kiểm tra kết nối và thử lại.";

    protected override string LoadMoreErrorMessage =>
        "Không thể tải thêm nhóm báo cáo. Kiểm tra kết nối và thử lại.";

    [RelayCommand]
    private Task OpenReviewAsync(ModerationReportGroupItem? item)
        => item is null
            ? Task.CompletedTask
            : NavigationService.GoToModerationReportReviewAsync(item);

    protected override async Task LoadPageAsync(
        string? cursor,
        int generation,
        CancellationToken cancellationToken)
    {
        var page = await _client.GetReportQueueAsync(PageSize, cursor, cancellationToken);
        if (generation != LoadGeneration)
        {
            return;
        }

        var existingIds = Items.Select(existing => existing.ListingId).ToHashSet();
        foreach (var group in page.Items)
        {
            if (existingIds.Add(group.ListingId))
            {
                Items.Add(new ModerationReportGroupItem(group));
            }
        }

        CompletePage(page.Pagination.NextCursor, page.Pagination.HasMore, generation);
    }
}
