using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.Services.Viewings;

namespace RoomToRentRadar.ViewModels.RoomListings;

/// <summary>
/// ViewModel for managing the signed-in landlord's own room listings.
/// </summary>
public partial class MyListingsViewModel : ObservableObject
{
    private readonly ILandlordListingManagementService _listingManagementService;
    private readonly INavigationService _navigationService;
    private readonly IAuthSessionState? _sessionState;
    private readonly IViewingAppointmentService? _viewingAppointmentService;
    private long _loadVersion;
    private long _mutationVersion;
    private long? _loadedSessionEpoch;
    private string? _unpublishingListingId;
    private string? _publishingListingId;
    private int _isNavigatingToEdit;

    public MyListingsViewModel(
        ILandlordListingManagementService listingManagementService,
        INavigationService navigationService,
        IAuthSessionState? sessionState = null,
        IViewingAppointmentService? viewingAppointmentService = null)
    {
        _listingManagementService = listingManagementService ?? throw new ArgumentNullException(nameof(listingManagementService));
        _navigationService = navigationService ?? throw new ArgumentNullException(nameof(navigationService));
        _sessionState = sessionState;
        _viewingAppointmentService = viewingAppointmentService;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingViewings))]
    public partial int PendingViewingsCount { get; set; }

    public bool HasPendingViewings => PendingViewingsCount > 0;

    public ObservableCollection<LandlordListingSummaryModel> Listings { get; } = [];

    public Func<LandlordListingSummaryModel, Task<bool>>? ConfirmUnpublishHandler { get; set; }

    public Func<LandlordListingSummaryModel, Task<bool>>? ConfirmPublishHandler { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    [NotifyPropertyChangedFor(nameof(IsInitialLoading))]
    [NotifyPropertyChangedFor(nameof(CanInteract))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInteract))]
    public partial bool IsRefreshing { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInteract))]
    public partial bool IsUnpublishing { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInteract))]
    public partial bool IsPublishing { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    public partial string? StatusMessage { get; set; }

    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    public bool IsEmpty => !IsLoading && !HasError && Listings.Count == 0;

    public bool IsInitialLoading => IsLoading && Listings.Count == 0;

    public bool HasListings => Listings.Count > 0;

    public int TotalListingsCount => Listings.Count;

    public int PublishedListingsCount => Listings.Count(l => l.IsPubliclyVisible);

    public int PendingListingsCount => Listings.Count(l => !l.IsPubliclyVisible);

    public bool CanInteract => !IsLoading && !IsUnpublishing && !IsPublishing;

    public void ResetIfSessionChanged()
    {
        var currentEpoch = _sessionState?.SessionEpoch;
        if (_loadedSessionEpoch != currentEpoch)
        {
            Listings.Clear();
            HasError = false;
            ErrorMessage = null;
            StatusMessage = null;
            PendingViewingsCount = 0;
            NotifyListingSummaryChanged();
        }
    }

    [RelayCommand]
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!CanInteract)
        {
            IsRefreshing = false;
            return;
        }

        var loadVersion = Interlocked.Increment(ref _loadVersion);
        var mutationVersion = Interlocked.Read(ref _mutationVersion);
        var sessionEpoch = _sessionState?.SessionEpoch;

        HasError = false;
        ErrorMessage = null;
        IsLoading = true;

        try
        {
            var items = await _listingManagementService.GetMyListingsAsync(cancellationToken);
            if (loadVersion != _loadVersion ||
                mutationVersion != Interlocked.Read(ref _mutationVersion) ||
                IsUnpublishing ||
                IsPublishing ||
                sessionEpoch != _sessionState?.SessionEpoch)
            {
                return;
            }

            _loadedSessionEpoch = sessionEpoch;
            Listings.Clear();
            foreach (var item in items)
            {
                Listings.Add(item);
            }
            NotifyListingSummaryChanged();
            _ = RefreshViewingSummarySafeAsync(loadVersion, sessionEpoch, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            if (loadVersion == _loadVersion &&
                mutationVersion == Interlocked.Read(ref _mutationVersion) &&
                !IsUnpublishing &&
                !IsPublishing &&
                sessionEpoch == _sessionState?.SessionEpoch)
            {
                HasError = true;
                ErrorMessage = "Could not load your listings. Pull to refresh or try again.";
                OnPropertyChanged(nameof(IsEmpty));
            }
        }
        finally
        {
            if (loadVersion == _loadVersion)
            {
                IsLoading = false;
                IsRefreshing = false;
                NotifyListingSummaryChanged();
            }
        }
    }

    [RelayCommand]
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (!CanInteract)
        {
            IsRefreshing = false;
            return;
        }

        StatusMessage = null;
        await LoadAsync(cancellationToken);
    }

    // AllowConcurrentExecutions avoids disabling EditListingCommand across every sibling card during navigation.
    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task EditListingAsync(LandlordListingSummaryModel? listing)
    {
        if (listing is null || IsUnpublishing || IsPublishing || string.IsNullOrWhiteSpace(listing.ListingId))
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _isNavigatingToEdit, 1, 0) != 0)
        {
            return;
        }

        try
        {
            await _navigationService.GoToAsync(
                $"{AppRoutes.EditListing}?listingId={Uri.EscapeDataString(listing.ListingId)}");
        }
        finally
        {
            Volatile.Write(ref _isNavigatingToEdit, 0);
        }
    }

    [RelayCommand]
    public async Task UnpublishListingAsync(LandlordListingSummaryModel? listing, CancellationToken cancellationToken = default)
    {
        if (listing is null || !CanInteract || string.IsNullOrWhiteSpace(listing.ListingId))
        {
            return;
        }

        if (ConfirmUnpublishHandler is not null)
        {
            var confirmed = await ConfirmUnpublishHandler(listing);
            if (!confirmed || !CanInteract)
            {
                return;
            }
        }

        var sessionEpoch = _sessionState?.SessionEpoch;
        _unpublishingListingId = listing.ListingId;
        IsUnpublishing = true;
        Interlocked.Increment(ref _mutationVersion);
        HasError = false;
        ErrorMessage = null;
        StatusMessage = null;

        try
        {
            var result = await _listingManagementService.UnpublishListingAsync(listing.ListingId, cancellationToken);
            if (sessionEpoch != _sessionState?.SessionEpoch)
            {
                return;
            }

            if (!result.IsSuccess)
            {
                HasError = true;
                ErrorMessage = result.ErrorMessage ?? "Could not unpublish the listing.";
                return;
            }

            Interlocked.Increment(ref _mutationVersion);
            var index = -1;
            for (var i = 0; i < Listings.Count; i++)
            {
                if (string.Equals(Listings[i].ListingId, listing.ListingId, StringComparison.Ordinal))
                {
                    index = i;
                    break;
                }
            }

            if (index >= 0)
            {
                Listings[index] = Listings[index] with
                {
                    Status = "Pending",
                    ModerationState = "Unpublished",
                    IsVerified = false,
                    IsPubliclyVisible = false,
                    ServerCanPublish = true,
                    LastUpdatedUtc = DateTime.UtcNow
                };
                NotifyListingSummaryChanged();
            }

            StatusMessage = $"\"{listing.Title}\" has been unpublished and hidden from public search.";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            if (sessionEpoch == _sessionState?.SessionEpoch)
            {
                HasError = true;
                ErrorMessage = "Could not unpublish the listing. Please try again.";
            }
        }
        finally
        {
            if (string.Equals(_unpublishingListingId, listing.ListingId, StringComparison.Ordinal))
            {
                _unpublishingListingId = null;
                IsUnpublishing = false;
            }
        }
    }

    [RelayCommand]
    public async Task PublishListingAsync(LandlordListingSummaryModel? listing, CancellationToken cancellationToken = default)
    {
        if (listing is null || !CanInteract || !listing.CanPublish || string.IsNullOrWhiteSpace(listing.ListingId))
        {
            return;
        }

        if (ConfirmPublishHandler is not null)
        {
            var confirmed = await ConfirmPublishHandler(listing);
            if (!confirmed || !CanInteract)
            {
                return;
            }
        }

        var sessionEpoch = _sessionState?.SessionEpoch;
        _publishingListingId = listing.ListingId;
        IsPublishing = true;
        Interlocked.Increment(ref _mutationVersion);
        HasError = false;
        ErrorMessage = null;
        StatusMessage = null;

        try
        {
            var result = await _listingManagementService.PublishListingAsync(listing.ListingId, coverImageId: null, cancellationToken);
            if (sessionEpoch != _sessionState?.SessionEpoch)
            {
                return;
            }

            if (!result.IsSuccess)
            {
                HasError = true;
                ErrorMessage = result.ErrorMessage ?? "Could not publish the listing.";
                return;
            }

            Interlocked.Increment(ref _mutationVersion);
            var index = -1;
            for (var i = 0; i < Listings.Count; i++)
            {
                if (string.Equals(Listings[i].ListingId, listing.ListingId, StringComparison.Ordinal))
                {
                    index = i;
                    break;
                }
            }

            if (index >= 0)
            {
                Listings[index] = Listings[index] with
                {
                    Status = "Available",
                    ModerationState = "Published",
                    IsVerified = false,
                    IsPubliclyVisible = true,
                    ServerCanPublish = false,
                    LastUpdatedUtc = DateTime.UtcNow
                };
                NotifyListingSummaryChanged();
            }

            StatusMessage = $"\"{listing.Title}\" is now published and visible on Explore.";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            if (sessionEpoch == _sessionState?.SessionEpoch)
            {
                HasError = true;
                ErrorMessage = "Could not publish the listing. Please try again.";
            }
        }
        finally
        {
            if (string.Equals(_publishingListingId, listing.ListingId, StringComparison.Ordinal))
            {
                _publishingListingId = null;
                IsPublishing = false;
            }
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task OpenManageMediaAsync(LandlordListingSummaryModel? listing)
    {
        if (listing is null || string.IsNullOrWhiteSpace(listing.ListingId))
        {
            return;
        }

        var encodedId = Uri.EscapeDataString(listing.ListingId.Trim());
        var encodedTitle = Uri.EscapeDataString(listing.Title?.Trim() ?? "Room Media");
        await _navigationService.GoToAsync($"{AppRoutes.ManageRoomMedia}?roomId={encodedId}&title={encodedTitle}");
    }

    [RelayCommand]
    public async Task OpenCreateListingAsync()
    {
        try
        {
            await _navigationService.GoToAsync(AppRoutes.CreateListing);
        }
        catch
        {
            await _navigationService.GoToAsync("//create-listing");
        }
    }

    [RelayCommand]
    public async Task OpenViewingRequestsAsync()
    {
        await _navigationService.GoToAsync($"//{AppRoutes.ViewingAppointments}");
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task OpenRoomViewingsAsync(LandlordListingSummaryModel? listing)
    {
        if (listing is null || string.IsNullOrWhiteSpace(listing.ListingId))
        {
            await OpenViewingRequestsAsync();
            return;
        }

        var encodedId = Uri.EscapeDataString(listing.ListingId.Trim());
        await _navigationService.GoToAsync($"//{AppRoutes.ViewingAppointments}?roomId={encodedId}");
    }

    private async Task RefreshViewingSummarySafeAsync(long loadVersion, long? sessionEpoch, CancellationToken cancellationToken)
    {
        if (_viewingAppointmentService is null)
        {
            return;
        }

        try
        {
            var summary = await _viewingAppointmentService.GetLandlordSummaryAsync(cancellationToken);
            if (summary is not null &&
                loadVersion == Interlocked.Read(ref _loadVersion) &&
                sessionEpoch == _sessionState?.SessionEpoch)
            {
#if ANDROID || IOS || MACCATALYST || WINDOWS
                if (Application.Current is not null && !MainThread.IsMainThread)
                {
                    MainThread.BeginInvokeOnMainThread(() =>
                    {
                        if (loadVersion == Interlocked.Read(ref _loadVersion) &&
                            sessionEpoch == _sessionState?.SessionEpoch)
                        {
                            PendingViewingsCount = summary.PendingCount;
                        }
                    });
                    return;
                }
#endif
                PendingViewingsCount = summary.PendingCount;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Ignore cancellation
        }
        catch (Exception)
        {
            // Badge refresh is best-effort and must not surface unobserved task exceptions.
        }
    }

    [RelayCommand]
    public void OpenMenu() => _navigationService.OpenFlyout();

    private void NotifyListingSummaryChanged()
    {
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IsInitialLoading));
        OnPropertyChanged(nameof(HasListings));
        OnPropertyChanged(nameof(TotalListingsCount));
        OnPropertyChanged(nameof(PublishedListingsCount));
        OnPropertyChanged(nameof(PendingListingsCount));
    }
}
