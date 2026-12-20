using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Models.Deposits;
using RoomToRentRadar.Services.Deposits;

namespace RoomToRentRadar.ViewModels.Deposits;

public sealed partial class DepositHistoryViewModel(
    IDepositPaymentService payments,
    INavigationService navigation,
    IAuthSessionState session) : DepositScreenViewModelBase(session)
{
    private DepositHistoryCursor? _nextCursor;
    private CancellationTokenSource? _request;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty))]
    public partial IReadOnlyList<DepositHistoryItem> Items { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty), nameof(CanLoadMore))]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty))]
    public partial string? ErrorMessage { get; private set; }

    public bool ShowEmpty => !IsLoading && ErrorMessage is null && Items.Count == 0;
    public bool CanLoadMore => !IsLoading && _nextCursor is not null;

    [RelayCommand]
    public Task RefreshAsync() => LoadAsync(null);

    [RelayCommand]
    public Task LoadMoreAsync() => _nextCursor is { } cursor ? LoadAsync(cursor) : Task.CompletedTask;

    [RelayCommand]
    public async Task OpenAsync(DepositHistoryItem? item)
    {
        if (item is null || !IsActive || !IsStudentSession || !IsCurrentSession(ActiveSession))
        {
            return;
        }

        try
        {
            await navigation.GoToAsync(
                $"{AppRoutes.DepositPaymentResult}?{DepositNavigationKeys.TransactionIdQueryKey}={item.Transaction.TransactionId:D}");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            ErrorMessage = Text("Deposit_Error_NavigationFailed");
        }
    }

    [RelayCommand]
    private async Task GoBackAsync()
    {
        try
        {
            await navigation.GoToAsync("..");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            ErrorMessage = Text("Deposit_Error_NavigationFailed");
        }
    }

    private async Task LoadAsync(DepositHistoryCursor? cursor)
    {
        var stamp = ActiveSession;
        if (!IsActive || !IsStudentSession || !IsCurrentSession(stamp) || _request is not null)
        {
            return;
        }

        using var request = new CancellationTokenSource();
        _request = request;
        IsLoading = true;
        ErrorMessage = null;
        try
        {
            var page = await payments.GetHistoryAsync(cursor, request.Token);
            if (!IsCurrentRequest(request, stamp))
            {
                return;
            }

            var existing = cursor is null ? Enumerable.Empty<DepositHistoryItem>() : Items;
            Items = existing.Concat(page.Items
                .Where(transaction => transaction.TransactionId != Guid.Empty)
                .Select(CreateItem))
                .DistinctBy(item => item.Transaction.TransactionId)
                .ToArray();
            _nextCursor = page.NextCursor == cursor ? null : page.NextCursor;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (IsCurrentRequest(request, stamp))
            {
                ErrorMessage = DepositErrorMapper.MapException(ex);
            }
        }
        finally
        {
            if (ReferenceEquals(_request, request))
            {
                _request = null;
                IsLoading = false;
            }
        }
    }

    private bool IsCurrentRequest(CancellationTokenSource request, (Guid? UserId, long Epoch) stamp) =>
        IsActive && IsCurrentSession(stamp) && ReferenceEquals(_request, request);

    private DepositHistoryItem CreateItem(DepositSummaryDto transaction)
    {
        var culture = LocalizationResourceManager.Instance.CurrentCulture;
        var statusKey = transaction.ParsedStatus switch
        {
            DepositTransactionStatus.Initiating or DepositTransactionStatus.Pending => "Pending",
            DepositTransactionStatus.Failed when transaction.FailureCode is
                "deposit_cancelled_by_student" or DepositTransactionDto.MoMoUserCancelledFailureCode => "Cancelled",
            DepositTransactionStatus.RequiresManualReview => "ManualReview",
            _ => transaction.ParsedStatus.ToString()
        };

        var amount = DepositCurrencyFormatter.FormatAmount(transaction.AmountVnd, transaction.Currency, culture);
        var createdAt = transaction.CreatedAtUtc.ToLocalTime().ToString("g", culture);
        var deadline = transaction.ParsedStatus.CanContinuePayment(transaction.ExpiresAtUtc, TimeProvider.GetUtcNow())
            ? FormatText("Deposit_HistoryDeadline", transaction.ExpiresAtUtc.ToLocalTime().ToString("g", culture))
            : null;
        return new DepositHistoryItem(transaction, amount, createdAt, Text($"Deposit_Status_{statusKey}"), deadline);
    }

    protected override void OnLocalizationUpdated() =>
        Items = Items.Select(item => CreateItem(item.Transaction)).ToArray();

    protected override void OnDeactivated() => ClearSessionState();

    protected override void ClearSessionState()
    {
        var request = _request;
        _request = null;
        request?.Cancel();
        _nextCursor = null;
        Items = [];
        ErrorMessage = null;
        IsLoading = false;
    }
}

public sealed record DepositHistoryItem(
    DepositSummaryDto Transaction,
    string Amount,
    string CreatedAt,
    string Status,
    string? Deadline);
