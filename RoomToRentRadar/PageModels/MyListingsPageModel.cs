using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Net;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Listings.Core;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// Read-only lifecycle of <c>SCR-LL-01</c> (US08, UC-30..UC-33): cached profile plus
/// <c>GET /api/auth/me</c>, 7 status chips, server-side filter, paging and language switching.
/// Transitions are intentionally handled by a later unit.
/// </summary>
public partial class MyListingsPageModel : BasePageModel
{
    public const int PageSize = 20;

    private readonly INavigationService _navigation;
    private readonly IMyListingGateway _listingGateway;
    private readonly IAuthGateway _authGateway;
    private readonly ISessionStore _sessionStore;

    private readonly HashSet<string> _loadedIds = new(StringComparer.Ordinal);

    private CancellationTokenSource? _readCts;
    private long _readVersion;
    private int _currentPage;
    private int _totalCount;
    private IReadOnlyDictionary<ListingStatus, int> _countsByStatus = new Dictionary<ListingStatus, int>();
    private UserProfileDto? _cachedProfile;
    private UserProfileDto? _lastProfile;
    private bool _signInRequested;

    public MyListingsPageModel(
        INavigationService navigation,
        IMyListingGateway listingGateway,
        IAuthGateway authGateway,
        ISessionStore sessionStore)
    {
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _listingGateway = listingGateway ?? throw new ArgumentNullException(nameof(listingGateway));
        _authGateway = authGateway ?? throw new ArgumentNullException(nameof(authGateway));
        _sessionStore = sessionStore ?? throw new ArgumentNullException(nameof(sessionStore));

        StatusChips =
        [
            new MyListingStatusChipItem(null),
            new MyListingStatusChipItem(ListingStatus.Available),
            new MyListingStatusChipItem(ListingStatus.PendingReview),
            new MyListingStatusChipItem(ListingStatus.Rented),
            new MyListingStatusChipItem(ListingStatus.Rejected),
            new MyListingStatusChipItem(ListingStatus.Unpublished),
            new MyListingStatusChipItem(ListingStatus.Suspended)
        ];

        UpdateChipSelection();
    }

    public ObservableCollection<MyListingCardItem> Items { get; } = [];

    public ObservableCollection<MyListingStatusChipItem> StatusChips { get; }

    [ObservableProperty]
    public partial ListingStatus? SelectedStatus { get; set; }

    [ObservableProperty]
    public partial LandlordProfileState ProfileState { get; set; } = LandlordProfileState.Checking;

    [ObservableProperty]
    public partial bool IsLandlordVerified { get; set; }

    [ObservableProperty]
    public partial int AllCount { get; set; }

    [ObservableProperty]
    public partial bool HasMoreItems { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingMore { get; set; }

    [ObservableProperty]
    public partial bool IsLoadMoreFailed { get; set; }

    public bool IsChecking => ProfileState == LandlordProfileState.Checking;

    public bool IsGuest => ProfileState == LandlordProfileState.Guest;

    public bool IsForbiddenRole => ProfileState == LandlordProfileState.ForbiddenRole;

    public bool HasProfileError => ProfileState == LandlordProfileState.Error;

    public bool IsWorkspaceVisible => ProfileState is
        LandlordProfileState.LoadedCached or
        LandlordProfileState.Confirmed or
        LandlordProfileState.CachedOffline;

    public bool IsCachedProfileNoticeVisible => ProfileState == LandlordProfileState.CachedOffline;

    public bool ShowVerificationBanner => IsWorkspaceVisible && !IsLandlordVerified;

    public bool CanPostListing => IsWorkspaceVisible && IsLandlordVerified;

    public string PageTitle => AppResources.GetString("MyListings_Title");

    public string PostListingText => AppResources.GetString("MyListings_PostListing");

    public string PostListingDescription => AppResources.GetString("MyListings_PostListingDescription");

    public string PostListingDisabledHint => AppResources.GetString("MyListings_PostListingDisabledHint");

    public string PendingBannerTitle => AppResources.GetString("MyListings_Pending_Title");

    public string PendingBannerMessage => AppResources.GetString("MyListings_Pending_Message");

    public string CheckContactDetailsText => AppResources.GetString("MyListings_CheckContactDetails");

    public string CachedProfileNotice => AppResources.GetString("MyListings_CachedProfileNotice");

    public string ProfileErrorMessage => ProfileState == LandlordProfileState.Error
        ? AppResources.GetString("MyListings_ProfileError_Message")
        : string.Empty;

    public string GuestTitle => AppResources.GetString("MyListings_Guest_Title");

    public string GuestMessage => AppResources.GetString("MyListings_Guest_Message");

    public string ForbiddenTitle => AppResources.GetString("MyListings_Forbidden_Title");

    public string ForbiddenMessage => AppResources.GetString("MyListings_Forbidden_Message");

    public string EmptyTitle => AppResources.GetString(
        SelectedStatus is null ? "MyListings_EmptyAll_Title" : "MyListings_EmptyFiltered_Title");

    public string EmptyMessage => SelectedStatus is null
        ? AppResources.GetString(IsLandlordVerified
            ? "MyListings_EmptyAll_MessageVerified"
            : "MyListings_EmptyAll_MessageUnverified")
        : AppResources.GetString("MyListings_EmptyFiltered_Message");

    public string EmptyActionText => SelectedStatus is null
        ? (IsLandlordVerified ? AppResources.GetString("MyListings_PostListing") : string.Empty)
        : AppResources.GetString("MyListings_ShowAll");

    public ICommand? EmptyActionCommand => SelectedStatus is null
        ? (IsLandlordVerified ? PostListingCommand : null)
        : ShowAllCommand;

    public string RetryText => AppResources.GetString("State_Retry");

    public string LoadMoreErrorText => AppResources.GetString("Explore_LoadMoreError");

    public string FilterDescription => AppResources.GetString("MyListings_FilterDescription");

    /// <summary>Called by the page each time it appears.</summary>
    public async Task AppearAsync()
    {
        InvalidateRead();

        if (!await _sessionStore.HasValidTokenAsync())
        {
            _cachedProfile = null;
            EnterGuest();
            await RequestSignInAsync(guarded: true);
            return;
        }

        var cached = await _sessionStore.GetCachedUserProfileAsync();
        _cachedProfile = cached;

        if (cached is not null && !IsLandlord(cached))
        {
            EnterForbiddenRole();
            return;
        }

        if (cached is not null)
        {
            ApplyProfile(cached, LandlordProfileState.LoadedCached);
            await RunAsync(LoadFirstPageAsync, isRefresh: HasContent, showSpinner: false);
            await RefreshProfileAsync();
            return;
        }

        if (await RefreshProfileAsync())
        {
            await RunAsync(LoadFirstPageAsync);
        }
    }

    /// <summary>Called when the page disappears; cancels any in-flight read and rejects late responses.</summary>
    public void Disappear()
    {
        _readCts?.Cancel();
        _readVersion++;
        IsLoadingMore = false;
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (!IsWorkspaceVisible)
        {
            return;
        }

        InvalidateRead();
        await RunAsync(LoadFirstPageAsync, isRefresh: true);
    }

    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (!IsWorkspaceVisible || !HasMoreItems || IsLoading || IsRefreshing || IsLoadingMore || IsLoadMoreFailed)
        {
            return;
        }

        var version = _readVersion;
        var nextPage = _currentPage + 1;
        var cancellationToken = _readCts?.Token ?? CancellationToken.None;

        IsLoadingMore = true;
        try
        {
            var page = await _listingGateway.ListMyListingsAsync(SelectedStatus, nextPage, PageSize, cancellationToken);
            if (version != _readVersion)
            {
                return;
            }

            ApplyPage(nextPage, page);
        }
        catch (OperationCanceledException)
        {
            // A newer intent owns the list now; keep the loaded cards.
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
        {
            if (version == _readVersion)
            {
                ClearList();
                await RequestSignInAsync(guarded: true);
            }
        }
        catch (Exception)
        {
            if (version == _readVersion)
            {
                IsLoadMoreFailed = true;
            }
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
    private async Task SelectStatusAsync(MyListingStatusChipItem chip)
    {
        if (chip is null || chip.Status == SelectedStatus)
        {
            return;
        }

        SelectedStatus = chip.Status;
        ClearFirstPageState();
        InvalidateRead();
        await RunAsync(LoadFirstPageAsync);
    }

    [RelayCommand]
    private async Task ShowAllAsync()
    {
        if (SelectedStatus is null)
        {
            return;
        }

        SelectedStatus = null;
        ClearFirstPageState();
        InvalidateRead();
        await RunAsync(LoadFirstPageAsync);
    }

    [RelayCommand]
    private Task PostListingAsync()
    {
        if (!CanPostListing)
        {
            return Task.CompletedTask;
        }

        return _navigation.GoToAsync(AppRoutes.ListingEditor);
    }

    [RelayCommand]
    private Task CheckContactDetailsAsync() => _navigation.GoToTabAsync(AppRoutes.Account);

    [RelayCommand]
    private Task OpenRoomDetailAsync(MyListingCardItem card)
    {
        if (card is null)
        {
            return Task.CompletedTask;
        }

        return _navigation.GoToAsync($"{AppRoutes.RoomDetail}?roomId={Uri.EscapeDataString(card.Id)}");
    }

    [RelayCommand]
    private Task SignInAsync()
    {
        _signInRequested = true;
        return _navigation.RequireSignInAsync(AppRoutes.MyListings);
    }

    [RelayCommand]
    private Task ReloadAsync() => AppearAsync();

    protected override void OnLanguageChanged()
    {
        var culture = AppResources.Culture ?? CultureInfo.CurrentCulture;

        foreach (var chip in StatusChips)
        {
            chip.RefreshLocalized(culture);
        }

        foreach (var item in Items)
        {
            item.RefreshLocalized(culture);
        }

        OnPropertyChanged(nameof(PageTitle));
        OnPropertyChanged(nameof(PostListingText));
        OnPropertyChanged(nameof(PostListingDescription));
        OnPropertyChanged(nameof(PostListingDisabledHint));
        OnPropertyChanged(nameof(PendingBannerTitle));
        OnPropertyChanged(nameof(PendingBannerMessage));
        OnPropertyChanged(nameof(CheckContactDetailsText));
        OnPropertyChanged(nameof(CachedProfileNotice));
        OnPropertyChanged(nameof(ProfileErrorMessage));
        OnPropertyChanged(nameof(GuestTitle));
        OnPropertyChanged(nameof(GuestMessage));
        OnPropertyChanged(nameof(ForbiddenTitle));
        OnPropertyChanged(nameof(ForbiddenMessage));
        OnPropertyChanged(nameof(RetryText));
        OnPropertyChanged(nameof(LoadMoreErrorText));
        OnPropertyChanged(nameof(FilterDescription));
        NotifyEmptyStateProperties();
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        if (e.PropertyName == nameof(State))
        {
            NotifyEmptyStateProperties();
        }
    }

    partial void OnProfileStateChanged(LandlordProfileState value)
    {
        OnPropertyChanged(nameof(IsChecking));
        OnPropertyChanged(nameof(IsGuest));
        OnPropertyChanged(nameof(IsForbiddenRole));
        OnPropertyChanged(nameof(HasProfileError));
        OnPropertyChanged(nameof(IsWorkspaceVisible));
        OnPropertyChanged(nameof(IsCachedProfileNoticeVisible));
        OnPropertyChanged(nameof(ShowVerificationBanner));
        OnPropertyChanged(nameof(CanPostListing));
        OnPropertyChanged(nameof(ProfileErrorMessage));
    }

    partial void OnIsLandlordVerifiedChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowVerificationBanner));
        OnPropertyChanged(nameof(CanPostListing));
        NotifyEmptyStateProperties();
    }

    partial void OnSelectedStatusChanged(ListingStatus? value)
    {
        UpdateChipSelection();
        NotifyEmptyStateProperties();
    }

    private async Task<bool> RefreshProfileAsync()
    {
        var token = await _sessionStore.GetAccessTokenAsync();
        if (string.IsNullOrWhiteSpace(token))
        {
            return HandleProfileFailure();
        }

        try
        {
            var latest = await _authGateway.GetCurrentUserProfileAsync(token);
            if (latest is null)
            {
                return HandleProfileFailure();
            }

            if (!IsLandlord(latest))
            {
                EnterForbiddenRole();
                return false;
            }

            var previous = _lastProfile;
            var requiresTokenRefresh = _cachedProfile is null
                || previous is null
                || latest.IsVerified != previous.IsVerified;

            ApplyProfile(latest, LandlordProfileState.Confirmed);

            if (requiresTokenRefresh)
            {
                await TryRefreshSessionAsync();
            }

            return true;
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
        {
            await RequestSignInAsync(guarded: true);
            SetProfileError();
            return false;
        }
        catch (Exception)
        {
            return HandleProfileFailure();
        }
    }

    private async Task TryRefreshSessionAsync()
    {
        try
        {
            var refreshToken = await _sessionStore.GetRefreshTokenAsync();
            if (string.IsNullOrWhiteSpace(refreshToken))
            {
                return;
            }

            var tokens = await _authGateway.RefreshTokenAsync(new RefreshTokenRequest(refreshToken));
            if (tokens is null)
            {
                return;
            }

            await _sessionStore.SaveSessionAsync(tokens);

            if (tokens.User is { } user && IsLandlord(user))
            {
                ApplyProfile(user, LandlordProfileState.Confirmed);
            }
        }
        catch (Exception)
        {
            // Best effort only: a refresh failure must never erase the latest profile.
        }
    }

    private bool HandleProfileFailure()
    {
        if (_cachedProfile is not null)
        {
            ApplyProfile(_cachedProfile, LandlordProfileState.CachedOffline);
            return true;
        }

        SetProfileError();
        return false;
    }

    private void ApplyProfile(UserProfileDto profile, LandlordProfileState state)
    {
        _lastProfile = profile;
        ProfileState = state;
        IsLandlordVerified = profile.IsVerified;

        foreach (var item in Items)
        {
            item.SetLandlordVerified(profile.IsVerified);
        }

        NotifyEmptyStateProperties();
    }

    private async Task<bool> LoadFirstPageAsync()
    {
        IsLoadMoreFailed = false;
        var version = BeginRead(out var cancellationToken);

        try
        {
            var page = await _listingGateway.ListMyListingsAsync(
                SelectedStatus, 1, PageSize, cancellationToken);

            if (version != _readVersion)
            {
                return Items.Count > 0;
            }

            ApplyFirstPage(page);
            _signInRequested = false;
            return Items.Count > 0;
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
        {
            if (version == _readVersion)
            {
                ClearList();
                await RequestSignInAsync(guarded: true);
            }

            throw;
        }
    }

    private void ApplyFirstPage(PagedMyListings page)
    {
        ApplyCounts(page);
        Items.Clear();
        _loadedIds.Clear();
        _totalCount = page.TotalCount;

        foreach (var dto in page.Items)
        {
            if (_totalCount > 0 && Items.Count >= _totalCount)
            {
                break;
            }

            if (!_loadedIds.Add(dto.Id))
            {
                continue;
            }

            Items.Add(new MyListingCardItem(dto, IsLandlordVerified));
        }

        _currentPage = 1;
        HasMoreItems = Items.Count < _totalCount;
        NotifyEmptyStateProperties();
    }

    private void ApplyPage(int pageNumber, PagedMyListings page)
    {
        ApplyCounts(page);
        _totalCount = page.TotalCount;

        foreach (var dto in page.Items)
        {
            if (Items.Count >= _totalCount)
            {
                break;
            }

            if (!_loadedIds.Add(dto.Id))
            {
                continue;
            }

            Items.Add(new MyListingCardItem(dto, IsLandlordVerified));
        }

        _currentPage = pageNumber;
        HasMoreItems = Items.Count < _totalCount;
        NotifyEmptyStateProperties();
    }

    private void ApplyCounts(PagedMyListings page)
    {
        _countsByStatus = page.CountsByStatus ?? new Dictionary<ListingStatus, int>();
        AllCount = MyListingStateRules.ComputeAllCount(_countsByStatus, page.TotalCount, SelectedStatus);

        foreach (var chip in StatusChips)
        {
            if (chip.Status is null)
            {
                chip.Count = AllCount;
            }
            else
            {
                chip.Count = _countsByStatus.TryGetValue(chip.Status.Value, out var count) ? count : 0;
            }
        }

        UpdateChipSelection();
    }

    private void UpdateChipSelection()
    {
        foreach (var chip in StatusChips)
        {
            chip.IsSelected = chip.Status == SelectedStatus;
        }
    }

    private void EnterGuest()
    {
        _lastProfile = null;
        ProfileState = LandlordProfileState.Guest;
        ClearList();
        State = ViewState.Empty;
    }

    private void EnterForbiddenRole()
    {
        _lastProfile = null;
        ProfileState = LandlordProfileState.ForbiddenRole;
        ClearList();
        State = ViewState.Empty;
    }

    private void SetProfileError()
    {
        ProfileState = LandlordProfileState.Error;
        ClearList();
        State = ViewState.Error;
    }

    private void ClearList()
    {
        ClearFirstPageState();
        HasContent = false;
    }

    private void ClearFirstPageState()
    {
        Items.Clear();
        _loadedIds.Clear();
        _currentPage = 0;
        _totalCount = 0;
        HasMoreItems = false;
        IsLoadMoreFailed = false;
        AllCount = 0;
        _countsByStatus = new Dictionary<ListingStatus, int>();

        foreach (var chip in StatusChips)
        {
            chip.Count = 0;
        }

        UpdateChipSelection();
        HasContent = false;
        NotifyEmptyStateProperties();
    }

    private async Task RequestSignInAsync(bool guarded)
    {
        if (guarded && _signInRequested)
        {
            return;
        }

        _signInRequested = true;
        await _navigation.RequireSignInAsync(AppRoutes.MyListings);
    }

    private long BeginRead(out CancellationToken cancellationToken)
    {
        _readCts?.Cancel();
        _readCts = new CancellationTokenSource();
        _readVersion++;
        cancellationToken = _readCts.Token;
        return _readVersion;
    }

    private void InvalidateRead()
    {
        _readCts?.Cancel();
        _readVersion++;
    }

    private void NotifyEmptyStateProperties()
    {
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyMessage));
        OnPropertyChanged(nameof(EmptyActionText));
        OnPropertyChanged(nameof(EmptyActionCommand));
    }

    private static bool IsLandlord(UserProfileDto profile) =>
        string.Equals(profile.Role, "Landlord", StringComparison.OrdinalIgnoreCase);
}
