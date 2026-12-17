using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Refit;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.PageModels;

public sealed record ReportReasonOption(string Code, string Label);

public partial class ReportListingViewModel(
    IListingReportsApiService reportsApi,
    ILogger<ReportListingViewModel> logger) : ObservableObject
{
    private string _listingId = string.Empty;

    public IReadOnlyList<ReportReasonOption> Reasons { get; } =
    [
        new(ListingReportReasons.FakePhoto, "Ảnh không đúng thực tế"),
        new(ListingReportReasons.WrongPrice, "Giá thuê không chính xác"),
        new(ListingReportReasons.RentedOut, "Phòng đã cho thuê")
    ];

    public int MaxNoteLength => CreateListingReportRequest.MaxNoteLength;

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private string _listingTitle = string.Empty;
    [ObservableProperty] private ReportReasonOption? _selectedReason;
    [ObservableProperty] private string? _note;
    [ObservableProperty] private string _message = string.Empty;
    [ObservableProperty] private bool _isSubmitting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFormVisible))]
    private bool _isSubmitted;

    public bool IsFormVisible => !IsSubmitted;

    public void Open(string listingId, string title)
    {
        if (IsSubmitting || string.IsNullOrWhiteSpace(listingId)) return;

        _listingId = listingId;
        ListingTitle = title;
        SelectedReason = null;
        Note = null;
        Message = string.Empty;
        IsSubmitted = false;
        IsOpen = true;
    }

    [RelayCommand]
    public void Close()
    {
        if (!IsSubmitting) IsOpen = false;
    }

    [RelayCommand]
    private async Task SubmitAsync()
    {
        if (!IsOpen || IsSubmitting || IsSubmitted) return;

        if (SelectedReason is not { } reason)
        {
            Message = "Vui lòng chọn lý do báo cáo.";
            return;
        }

        var note = Note?.Trim();
        if (note?.Length > MaxNoteLength)
        {
            Message = $"Ghi chú tối đa {MaxNoteLength} ký tự.";
            return;
        }

        IsSubmitting = true;
        Message = string.Empty;
        try
        {
            await reportsApi.CreateReportAsync(_listingId, new CreateListingReportRequest
            {
                Reason = reason.Code,
                Note = string.IsNullOrEmpty(note) ? null : note
            });
            IsSubmitted = true;
            Message = "Đã gửi báo cáo. Cảm ơn bạn đã giúp kiểm tra tin đăng.";
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
        {
            Message = "Bạn đã báo cáo tin này với cùng lý do.";
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            Message = "Tin đăng này không còn khả dụng để báo cáo.";
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not report listing {ListingId}.", _listingId);
            Message = "Không thể gửi báo cáo. Vui lòng thử lại.";
        }
        finally
        {
            IsSubmitting = false;
        }
    }
}
