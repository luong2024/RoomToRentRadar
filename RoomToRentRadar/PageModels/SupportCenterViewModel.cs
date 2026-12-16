using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Services;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// ViewModel cho nút Hỗ trợ nổi và Side Drawer Hub (US15 / T15.3).
/// </summary>
public sealed class SupportCenterViewModel : ObservableObject
{
    public const string SupportEmail = "roomtorentradar.g3@gmail.com";
    public const string SupportHotline = "1900 6868";
    public const string SupportPhone = "0984.112.999";

    private readonly ISupportCenterService _supportService;
    private CancellationTokenSource? _toastCts;
    private bool _isDrawerOpen;
    private string _toastMessage = string.Empty;

    public SupportCenterViewModel(ISupportCenterService supportService)
    {
        ArgumentNullException.ThrowIfNull(supportService);
        _supportService = supportService;

        OpenDrawerCommand = new RelayCommand(() => IsDrawerOpen = true);
        CloseDrawerCommand = new RelayCommand(() => IsDrawerOpen = false);
        CallHotlineCommand = new RelayCommand(() => ShowToast($"Đang kết nối tổng đài tư vấn {SupportHotline} (08:00–21:00)"));
        CopyHotlinePhoneCommand = new RelayCommand(() => ShowToast($"Đã sao chép SĐT liên hệ: {SupportPhone}"));
        ShowFaqCommand = new AsyncRelayCommand(ShowFaqAsync);
        ReportIssueCommand = new RelayCommand(() => ShowToast("Báo cáo sự cố: Đã ghi nhận phản ánh tới Group 3"));
        OpenChatPlaceholderCommand = new RelayCommand(() => ShowToast("Tính năng Chat bot AI sẽ hoàn thiện ở T15.4."));
        OpenFeedbackPlaceholderCommand = new RelayCommand(() => ShowToast($"Tính năng Gmail góp ý ({SupportEmail}) sẽ hoàn thiện ở T15.4."));
    }

    public IRelayCommand OpenDrawerCommand { get; }
    public IRelayCommand CloseDrawerCommand { get; }
    public IRelayCommand CallHotlineCommand { get; }
    public IRelayCommand CopyHotlinePhoneCommand { get; }
    public IAsyncRelayCommand ShowFaqCommand { get; }
    public IRelayCommand ReportIssueCommand { get; }
    public IRelayCommand OpenChatPlaceholderCommand { get; }
    public IRelayCommand OpenFeedbackPlaceholderCommand { get; }

    public bool IsDrawerOpen { get => _isDrawerOpen; set => SetProperty(ref _isDrawerOpen, value); }
    public string DrawerTitle => "Trung tâm hỗ trợ";
    public string ToastMessage { get => _toastMessage; private set { if (SetProperty(ref _toastMessage, value)) OnPropertyChanged(nameof(HasToast)); } }
    public bool HasToast => !string.IsNullOrEmpty(ToastMessage);

    private async Task ShowFaqAsync()
    {
        var items = await _supportService.GetFaqAsync();
        var summary = items.Count > 0 ? items[0].Answer : "Kiểm tra ảnh 360° và nội quy trước khi đặt cọc.";
        ShowToast($"FAQ: {summary}");
    }

    private void ShowToast(string message)
    {
        ToastMessage = message;
        _toastCts?.Cancel();
        _toastCts = new CancellationTokenSource();
        var token = _toastCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(4000, token);
                ToastMessage = string.Empty;
            }
            catch (OperationCanceledException) { }
        }, token);
    }
}
