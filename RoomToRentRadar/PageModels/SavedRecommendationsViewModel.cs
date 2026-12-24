using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Services;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.PageModels;

public partial class SavedRecommendationsViewModel(
    IFavouriteRecommendationsApiService api,
    INavigationService navigation,
    ILogger<SavedRecommendationsViewModel> logger, IAuthSessionService session) : ObservableObject
{
    private int _loadVersion;

    [ObservableProperty] private IReadOnlyList<RecommendedListingDto> _items = [];
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _hasError;
    [ObservableProperty] private string _message = string.Empty;

    [RelayCommand]
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        var version = ++_loadVersion;
        IsLoading = true;
        HasError = false;
        Items = [];
        Message = string.Empty;

        try
        {
            if (session.UserRole != "Student" || session.UserId is not { } userId)
            {
                Message = "Đăng nhập bằng tài khoản sinh viên để xem gợi ý.";
                return;
            }
            var response = await api.GetAsync(userId, cancellationToken);
            if (version != _loadVersion || cancellationToken.IsCancellationRequested)
                return;

            Items = response.Items;
            Message = response.Message;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (version != _loadVersion || cancellationToken.IsCancellationRequested)
                return;

            logger.LogWarning(ex, "Could not load saved room recommendations.");
            HasError = true;
            Message = "Không tải được danh sách gợi ý.";
        }
        finally
        {
            if (version == _loadVersion)
                IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task OpenRoomAsync(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return;

        try
        {
            await navigation.GoToAsync("roomdetail", new Dictionary<string, object> { ["id"] = id });
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not open recommended room {ListingId}.", id);
            Message = "Không mở được chi tiết phòng. Vui lòng thử lại.";
        }
    }
}
