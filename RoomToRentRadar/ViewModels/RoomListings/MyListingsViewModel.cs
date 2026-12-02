using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.Services.RoomListings;

namespace RoomToRentRadar.ViewModels.RoomListings;

/// <summary>
/// ViewModel for managing the signed-in landlord's own room listings.
/// </summary>
public partial class MyListingsViewModel : ObservableObject
{
    private readonly ILandlordListingManagementService _listingManagementService;
    private readonly INavigationService _navigationService;
    private readonly IAuthSessionState? _sessionState;
    private long _loadVersion;
    private long? _loadedSessionEpoch;
    private string? _unpublishingListingId;

    public MyListingsViewModel(
        ILandlordListingManagementService listingManagementService,
        INavigationService navigationService,
        IAuthSessionState? sessionState = null)
    {
        _listingManagementService = listingManagementService ?? throw new ArgumentNullException(nameof(listingManagementService));
        _navigationService = navigationService ?? throw new ArgumentNullException(nameof(navigationService));
        _sessionState = sessionState;
    }

    public ObservableCollection<LandlordListingSummaryModel> Listings { get; } = [];

    public Func<LandlordListingSummaryModel, Task<bool>>? ConfirmUnpublishHandler { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    [NotifyPropertyChangedFor(nameof(CanInteract))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInteract))]
    public partial bool IsRefreshing { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInteract))]
    public partial bool IsUnpublishing { get; set; }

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

    public bool CanInteract => !IsLoading && !IsUnpublishing;

    public void ResetIfSessionChanged()
    {
        var currentEpoch = _sessionState?.SessionEpoch;
        if (_loadedSessionEpoch != currentEpoch)
        {
            Listings.Clear();
            HasError = false;
            ErrorMessage = null;
            StatusMessage = null;
            OnPropertyChanged(nameof(IsEmpty));
        }
    }

    [RelayCommand]
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        if (IsLoading)
        {
            return;
        }

        var loadVersion = Interlocked.Increment(ref _loadVersion);
        var sessionEpoch = _sessionState?.SessionEpoch;

        HasError = false;
        ErrorMessage = null;
        IsLoading = true;

        try
        {
            var items = await _listingManagementService.GetMyListingsAsync(cancellationToken);
            if (loadVersion != _loadVersion || sessionEpoch != _sessionState?.SessionEpoch)
            {
                return;
            }

            _loadedSessionEpoch = sessionEpoch;
            Listings.Clear();
            foreach (var item in items)
            {
                Listings.Add(item);
            }
            OnPropertyChanged(nameof(IsEmpty));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            if (loadVersion == _loadVersion && sessionEpoch == _sessionState?.SessionEpoch)
            {
                HasError = true;
                ErrorMessage = "Could not load your listings. Pull to refresh or try again.";
                OnPropertyChanged(nameof(IsEmpty));
            }
        }
        finally
        {
            IsLoading = false;
            IsRefreshing = false;
            OnPropertyChanged(nameof(IsEmpty));
        }
    }

    [RelayCommand]
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        StatusMessage = null;
        await LoadAsync(cancellationToken);
    }

    [RelayCommand]
    public async Task EditListingAsync(LandlordListingSummaryModel? listing)
    {
        if (listing is null || IsUnpublishing || string.IsNullOrWhiteSpace(listing.ListingId))
        {
            return;
        }

        await _navigationService.GoToAsync(
            $"{AppRoutes.EditListing}?listingId={Uri.EscapeDataString(listing.ListingId)}");
    }

    [RelayCommand]
    public async Task UnpublishListingAsync(LandlordListingSummaryModel? listing, CancellationToken cancellationToken = default)
    {
        if (listing is null || IsUnpublishing || string.IsNullOrWhiteSpace(listing.ListingId))
        {
            return;
        }

        if (ConfirmUnpublishHandler is not null)
        {
            var confirmed = await ConfirmUnpublishHandler(listing);
            if (!confirmed)
            {
                return;
            }
        }

        var sessionEpoch = _sessionState?.SessionEpoch;
        _unpublishingListingId = listing.ListingId;
        IsUnpublishing = true;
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
                    ModerationState = "PendingReview",
                    IsVerified = false,
                    IsPubliclyVisible = false,
                    LastUpdatedUtc = DateTime.UtcNow
                };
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
    public void OpenMenu() => _navigationService.OpenFlyout();
}
