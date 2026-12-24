using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Net.Mail;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Models.Contracts;
using RoomToRentRadar.Services;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// ViewModel cho nút Hỗ trợ nổi, Side Drawer, Chat bot AI &amp; Form Gmail góp ý (US15 / T15.3 &amp; T15.4).
/// </summary>
public partial class SupportCenterViewModel : ObservableObject
{
    public const string SupportEmail = "roomtorentradar.g3@gmail.com";
    public const string SupportHotline = "1900 6868";
    public const string SupportPhone = "0984.112.999";

    private readonly ISupportCenterService _supportService;
    private CancellationTokenSource? _toastCts;
    private bool _isDrawerOpen, _isBusy, _contactsLoaded;
    private string _currentView = "menu";
    private string _chatInput = string.Empty, _feedbackEmail = string.Empty, _feedbackBody = string.Empty;
    private string _feedbackError = string.Empty, _toastMessage = string.Empty;
    private string _hotlineDisplay = SupportHotline;
    private string _hotlineHoursDisplay = "08:00 – 21:00";
    private string _zaloPhoneDisplay = SupportPhone;
    private string _supportEmailDisplay = SupportEmail;

    public SupportCenterViewModel(ISupportCenterService supportService)
    {
        ArgumentNullException.ThrowIfNull(supportService);
        _supportService = supportService;

        OpenDrawerCommand = new RelayCommand(OpenDrawer);
        CloseDrawerCommand = new RelayCommand(() => IsDrawerOpen = false);
        ShowMenuCommand = new RelayCommand(() => SetView("menu"));
        OpenChatViewCommand = new RelayCommand(() => SetView("chat"));
        OpenFeedbackViewCommand = new RelayCommand(() => SetView("feedback"));
        CallHotlineCommand = new RelayCommand(() => ShowToast($"Đang kết nối tổng đài tư vấn {HotlineDisplay} ({HotlineHoursDisplay})"));
        CopyHotlinePhoneCommand = new RelayCommand(() => ShowToast($"Đã sao chép SĐT liên hệ: {ZaloPhoneDisplay}"));
        ShowFaqCommand = new AsyncRelayCommand(ShowFaqAsync);
        ReportIssueCommand = new RelayCommand(() => ShowToast("Báo cáo sự cố: Đã ghi nhận phản ánh tới Group 3"));
        SendQuickPromptCommand = new AsyncRelayCommand<string>(SendQuickPromptAsync);
        SendChatCommand = new AsyncRelayCommand(SendChatAsync);
        SubmitFeedbackCommand = new AsyncRelayCommand(SubmitFeedbackAsync);

        ChatMessages.Add(new SupportChatMessageModel
        {
            SenderLabel = "AI RoomRadar",
            Text = "Chào bạn! Mình có thể gợi ý phòng theo giá, khoảng cách tới trường hoặc mức độ an ninh khu vực.",
            IsUser = false
        });
    }

    public ObservableCollection<SupportChatMessageModel> ChatMessages { get; } = [];

    public IRelayCommand OpenDrawerCommand { get; }
    public IRelayCommand CloseDrawerCommand { get; }
    public IRelayCommand ShowMenuCommand { get; }
    public IRelayCommand OpenChatViewCommand { get; }
    public IRelayCommand OpenFeedbackViewCommand { get; }
    public IRelayCommand CallHotlineCommand { get; }
    public IRelayCommand CopyHotlinePhoneCommand { get; }
    public IAsyncRelayCommand ShowFaqCommand { get; }
    public IRelayCommand ReportIssueCommand { get; }
    public IAsyncRelayCommand<string> SendQuickPromptCommand { get; }
    public IAsyncRelayCommand SendChatCommand { get; }
    public IAsyncRelayCommand SubmitFeedbackCommand { get; }

    public bool IsDrawerOpen { get => _isDrawerOpen; set => SetProperty(ref _isDrawerOpen, value); }
    public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }

    public string CurrentView
    {
        get => _currentView;
        private set
        {
            if (!SetProperty(ref _currentView, value)) return;
            OnPropertyChanged(nameof(IsMenuView));
            OnPropertyChanged(nameof(IsChatView));
            OnPropertyChanged(nameof(IsFeedbackView));
            OnPropertyChanged(nameof(CanGoBack));
            OnPropertyChanged(nameof(DrawerTitle));
        }
    }

    public bool IsMenuView => CurrentView == "menu";
    public bool IsChatView => CurrentView == "chat";
    public bool IsFeedbackView => CurrentView == "feedback";
    public bool CanGoBack => CurrentView != "menu";
    public string DrawerTitle => CurrentView switch
    {
        "chat" => "Chat bot AI",
        "feedback" => "Gmail góp ý",
        _ => "Trung tâm hỗ trợ"
    };

    public string HotlineDisplay
    {
        get => _hotlineDisplay;
        private set { if (SetProperty(ref _hotlineDisplay, value)) OnPropertyChanged(nameof(HotlineSubtitle)); }
    }
    public string HotlineHoursDisplay
    {
        get => _hotlineHoursDisplay;
        private set { if (SetProperty(ref _hotlineHoursDisplay, value)) OnPropertyChanged(nameof(HotlineSubtitle)); }
    }
    public string ZaloPhoneDisplay
    {
        get => _zaloPhoneDisplay;
        private set { if (SetProperty(ref _zaloPhoneDisplay, value)) OnPropertyChanged(nameof(ZaloSubtitle)); }
    }
    public string SupportEmailDisplay { get => _supportEmailDisplay; private set => SetProperty(ref _supportEmailDisplay, value); }
    public string HotlineSubtitle => $"{HotlineDisplay} • {HotlineHoursDisplay}";
    public string ZaloSubtitle => $"{ZaloPhoneDisplay} (Zalo / Hotline)";

    public string ChatInput { get => _chatInput; set => SetProperty(ref _chatInput, value); }
    public string FeedbackEmail { get => _feedbackEmail; set { if (SetProperty(ref _feedbackEmail, value)) FeedbackError = string.Empty; } }
    public string FeedbackBody
    {
        get => _feedbackBody;
        set
        {
            if (SetProperty(ref _feedbackBody, value))
            {
                FeedbackError = string.Empty;
                OnPropertyChanged(nameof(FeedbackLengthLabel));
            }
        }
    }
    public string FeedbackLengthLabel => $"{FeedbackBody.Length}/{SupportFeedbackLimitsContract.MaxContentLength}";
    public string FeedbackError { get => _feedbackError; private set { if (SetProperty(ref _feedbackError, value)) OnPropertyChanged(nameof(HasFeedbackError)); } }
    public bool HasFeedbackError => !string.IsNullOrEmpty(FeedbackError);
    public string ToastMessage { get => _toastMessage; private set { if (SetProperty(ref _toastMessage, value)) OnPropertyChanged(nameof(HasToast)); } }
    public bool HasToast => !string.IsNullOrEmpty(ToastMessage);

    private void OpenDrawer()
    {
        SetView("menu");
        IsDrawerOpen = true;
        _ = LoadContactsIfNeededAsync();
    }

    private async Task LoadContactsIfNeededAsync()
    {
        if (_contactsLoaded) return;
        _contactsLoaded = true;
        try
        {
            var info = await _supportService.GetContactsAsync();
            if (!string.IsNullOrWhiteSpace(info.Hotline)) HotlineDisplay = info.Hotline.Trim();
            if (!string.IsNullOrWhiteSpace(info.HotlineHours)) HotlineHoursDisplay = info.HotlineHours.Trim();
            if (!string.IsNullOrWhiteSpace(info.Zalo)) ZaloPhoneDisplay = info.Zalo.Trim();
            if (!string.IsNullOrWhiteSpace(info.SupportEmail)) SupportEmailDisplay = info.SupportEmail.Trim();
        }
        catch
        {
            _contactsLoaded = false;
        }
    }

    public void SetView(string view)
    {
        CurrentView = view is "chat" or "feedback" ? view : "menu";
        FeedbackError = string.Empty;
    }

    private async Task ShowFaqAsync()
    {
        var items = await _supportService.GetFaqAsync();
        var summary = items.Count > 0 ? items[0].Answer : "Kiểm tra ảnh 360° và nội quy trước khi đặt cọc.";
        ShowToast($"FAQ: {summary}");
    }

    private async Task SendChatAsync()
    {
        var question = ChatInput.Trim();
        if (string.IsNullOrWhiteSpace(question)) return;
        ChatInput = string.Empty;
        await SendQuickPromptAsync(question);
    }

    private async Task SendQuickPromptAsync(string? question)
    {
        var trimmed = (question ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmed) || IsBusy) return;

        if (trimmed.Length > SupportChatLimitsContract.MaxMessageLength)
        {
            ShowToast($"Câu hỏi tối đa {SupportChatLimitsContract.MaxMessageLength} ký tự theo quy định API.");
            return;
        }

        var history = ChatMessages
            .Skip(1) // Bỏ qua lời chào tĩnh ban đầu để gửi đúng các lượt hỏi-đáp thực tế
            .TakeLast(SupportChatLimitsContract.MaxHistoryTurns)
            .Select(m => new SupportChatTurnContract
            {
                Role = m.IsUser ? SupportChatLimitsContract.RoleUser : SupportChatLimitsContract.RoleAssistant,
                Text = m.Text
            })
            .ToList();

        ChatMessages.Add(new SupportChatMessageModel { SenderLabel = "Bạn", Text = trimmed, IsUser = true });

        try
        {
            IsBusy = true;
            var response = await _supportService.AskChatAsync(trimmed, history);
            ChatMessages.Add(new SupportChatMessageModel
            {
                SenderLabel = string.Equals(response.ReplySource, "ai", StringComparison.OrdinalIgnoreCase)
                    ? "AI RoomRadar (Claude)"
                    : "AI RoomRadar",
                Text = FormatReplyWithSuggestions(response),
                IsUser = false
            });
        }
        finally { IsBusy = false; }
    }

    private static string FormatReplyWithSuggestions(SupportChatResponseContract response)
    {
        if (response.SuggestedListings is null || response.SuggestedListings.Count == 0)
        {
            return response.Reply;
        }

        var vi = CultureInfo.GetCultureInfo("vi-VN");
        var sb = new StringBuilder(response.Reply);
        sb.AppendLine();
        foreach (var item in response.SuggestedListings.Take(3))
        {
            sb.Append("• ")
              .Append(item.Title)
              .Append(" — ")
              .Append(string.Format(vi, "{0:N0}đ", item.Rent))
              .Append($" • {item.DistanceMeters:0}m tới trường")
              .AppendLine();
        }
        return sb.ToString().TrimEnd();
    }

    private async Task SubmitFeedbackAsync()
    {
        if (IsBusy) return;

        var email = FeedbackEmail.Trim();
        var body = FeedbackBody.Trim();

        if (!IsValidEmail(email))
        {
            FeedbackError = "Vui lòng nhập địa chỉ email hợp lệ (VD: sinhvien@ictu.edu.vn).";
            return;
        }

        if (body.Length < SupportFeedbackLimitsContract.MinContentLength)
        {
            FeedbackError = $"Nội dung góp ý cần tối thiểu {SupportFeedbackLimitsContract.MinContentLength} ký tự.";
            return;
        }

        if (body.Length > SupportFeedbackLimitsContract.MaxContentLength)
        {
            FeedbackError = $"Nội dung góp ý tối đa {SupportFeedbackLimitsContract.MaxContentLength} ký tự.";
            return;
        }

        try
        {
            IsBusy = true;
            FeedbackError = string.Empty;
            var res = await _supportService.SubmitFeedbackAsync(email, body);
            FeedbackEmail = string.Empty;
            FeedbackBody = string.Empty;
            IsDrawerOpen = false;
            ShowToast(string.IsNullOrWhiteSpace(res.Message) ? $"Đã gửi góp ý tới {SupportEmailDisplay}" : res.Message);
        }
        catch (SupportFeedbackSubmissionException ex)
        {
            FeedbackError = ex.UserMessage;
        }
        finally { IsBusy = false; }
    }

    private static bool IsValidEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email)
            || email.Length > SupportFeedbackLimitsContract.MaxEmailLength)
        {
            return false;
        }

        if (!MailAddress.TryCreate(email, out var parsed)
            || !string.Equals(parsed.Address, email, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var domain = parsed.Host;
        return domain.Contains('.') && !domain.StartsWith('.') && !domain.EndsWith('.');
    }

    private void ShowToast(string message)
    {
        ToastMessage = message;
        var previousCts = _toastCts;
        previousCts?.Cancel();
        previousCts?.Dispose();

        var cts = new CancellationTokenSource();
        _toastCts = cts;
        var token = cts.Token;
        var syncContext = SynchronizationContext.Current;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(4000, token);
                if (token.IsCancellationRequested || !ReferenceEquals(_toastCts, cts))
                {
                    return;
                }

                if (syncContext is not null)
                {
                    syncContext.Post(_ =>
                    {
                        if (!token.IsCancellationRequested && ReferenceEquals(_toastCts, cts))
                        {
                            ToastMessage = string.Empty;
                        }
                    }, null);
                }
                else if (!token.IsCancellationRequested && ReferenceEquals(_toastCts, cts))
                {
                    ToastMessage = string.Empty;
                }
            }
            catch (OperationCanceledException) { }
        }, token);
    }
}
