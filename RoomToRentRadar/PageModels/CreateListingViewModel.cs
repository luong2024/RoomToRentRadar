using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services;
using RoomToRentRadar.Utilities;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// ViewModel màn đăng tin phòng trọ theo đúng SRP &amp; DIP (US08 / T08.1).
/// </summary>
public partial class CreateListingViewModel : ObservableObject
{
    public const int MinimumRequiredPhotos = CreateListingValidator.MinimumRequiredPhotos;
    public const long MaxPhotoSizeBytes = CreateListingValidator.MaxPhotoSizeBytes;

    private readonly ILandlordListingService _landlordListingService;

    private string _title = string.Empty, _titleError = string.Empty;
    private string _description = string.Empty, _descriptionError = string.Empty;
    private string _rentText = string.Empty, _rentError = string.Empty;
    private string _depositText = string.Empty, _depositError = string.Empty;
    private string _areaText = string.Empty, _areaError = string.Empty;
    private string _address = string.Empty, _addressError = string.Empty;
    private string _selectedRoomType = CreateListingDefaults.DefaultRoomType;
    private string _landlordName = string.Empty, _landlordNameError = string.Empty;
    private string _landlordPhone = string.Empty, _landlordPhoneError = string.Empty;
    private string _quietHours = CreateListingDefaults.DefaultQuietHours;
    private string _guestPolicy = CreateListingDefaults.DefaultGuestPolicy;
    private string _cookingRules = CreateListingDefaults.DefaultCookingRules;
    private string _parkingRules = CreateListingDefaults.DefaultParkingRules;
    private string _photosError = string.Empty, _formErrorSummary = string.Empty;
    private bool _isSubmitting, _isSubmittedPendingReview, _submittedIsVerified, _isFromLiveApi, _isModerationBlocked;
    private string _submittedListingId = string.Empty, _submittedStatus = "Published", _submissionStatusText = string.Empty;
    private string _moderationCategory = string.Empty, _moderationSummaryText = string.Empty;
    private int _moderationRiskScore;
    private CreateListingValidationResult? _lastValidationResult;

    public CreateListingViewModel(ILandlordListingService landlordListingService)
    {
        ArgumentNullException.ThrowIfNull(landlordListingService);
        _landlordListingService = landlordListingService;

        PickPhotosCommand = new AsyncRelayCommand(PickPhotosAsync);
        PickPanoramaCommand = new AsyncRelayCommand(PickPanoramaAsync);
        AddSamplePhotosCommand = new RelayCommand(AddSamplePhotos);
        RemovePhotoCommand = new RelayCommand<ListingPhotoDraftModel>(RemovePhoto);
        TogglePhoto360Command = new RelayCommand<ListingPhotoDraftModel>(TogglePhoto360);
        ToggleAmenityCommand = new RelayCommand<SelectableAmenityModel>(ToggleAmenity);
        SelectRoomTypeCommand = new RelayCommand<ListingRoomTypeOptionModel>(SelectRoomType);
        SubmitListingCommand = new AsyncRelayCommand(SubmitListingAsync);
        ResetFormCommand = new RelayCommand(ResetForm);

        InitializeOptions();
    }

    public event Func<Task>? PickPhotosRequested;
    public event Func<Task>? PickPanoramaRequested;

    public ObservableCollection<ListingPhotoDraftModel> Photos { get; } = [];
    public ObservableCollection<SelectableAmenityModel> Amenities { get; } = [];
    public ObservableCollection<ListingRoomTypeOptionModel> RoomTypeOptions { get; } = [];
    public ObservableCollection<string> ModerationReasons { get; } = [];

    public IAsyncRelayCommand PickPhotosCommand { get; }
    public IAsyncRelayCommand PickPanoramaCommand { get; }
    public IRelayCommand AddSamplePhotosCommand { get; }
    public IRelayCommand<ListingPhotoDraftModel> RemovePhotoCommand { get; }
    public IRelayCommand<ListingPhotoDraftModel> TogglePhoto360Command { get; }
    public IRelayCommand<SelectableAmenityModel> ToggleAmenityCommand { get; }
    public IRelayCommand<ListingRoomTypeOptionModel> SelectRoomTypeCommand { get; }
    public IAsyncRelayCommand SubmitListingCommand { get; }
    public IRelayCommand ResetFormCommand { get; }

    public string Title { get => _title; set { if (SetProperty(ref _title, value)) TitleError = string.Empty; } }
    public string TitleError { get => _titleError; private set { if (SetProperty(ref _titleError, value)) OnPropertyChanged(nameof(HasTitleError)); } }
    public bool HasTitleError => !string.IsNullOrEmpty(TitleError);

    public string Description { get => _description; set { if (SetProperty(ref _description, value)) DescriptionError = string.Empty; } }
    public string DescriptionError { get => _descriptionError; private set { if (SetProperty(ref _descriptionError, value)) OnPropertyChanged(nameof(HasDescriptionError)); } }
    public bool HasDescriptionError => !string.IsNullOrEmpty(DescriptionError);

    public string RentText { get => _rentText; set { if (SetProperty(ref _rentText, value)) RentError = string.Empty; } }
    public string RentError { get => _rentError; private set { if (SetProperty(ref _rentError, value)) OnPropertyChanged(nameof(HasRentError)); } }
    public bool HasRentError => !string.IsNullOrEmpty(RentError);

    public string DepositText { get => _depositText; set { if (SetProperty(ref _depositText, value)) DepositError = string.Empty; } }
    public string DepositError { get => _depositError; private set { if (SetProperty(ref _depositError, value)) OnPropertyChanged(nameof(HasDepositError)); } }
    public bool HasDepositError => !string.IsNullOrEmpty(DepositError);

    public string AreaText { get => _areaText; set { if (SetProperty(ref _areaText, value)) AreaError = string.Empty; } }
    public string AreaError { get => _areaError; private set { if (SetProperty(ref _areaError, value)) OnPropertyChanged(nameof(HasAreaError)); } }
    public bool HasAreaError => !string.IsNullOrEmpty(AreaError);

    public string Address { get => _address; set { if (SetProperty(ref _address, value)) AddressError = string.Empty; } }
    public string AddressError { get => _addressError; private set { if (SetProperty(ref _addressError, value)) OnPropertyChanged(nameof(HasAddressError)); } }
    public bool HasAddressError => !string.IsNullOrEmpty(AddressError);

    public string SelectedRoomType
    {
        get => _selectedRoomType;
        set
        {
            if (!SetProperty(ref _selectedRoomType, value)) return;
            foreach (var opt in RoomTypeOptions)
            {
                opt.IsSelected = string.Equals(opt.Value, value, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    public string LandlordName { get => _landlordName; set { if (SetProperty(ref _landlordName, value)) LandlordNameError = string.Empty; } }
    public string LandlordNameError { get => _landlordNameError; private set { if (SetProperty(ref _landlordNameError, value)) OnPropertyChanged(nameof(HasLandlordNameError)); } }
    public bool HasLandlordNameError => !string.IsNullOrEmpty(LandlordNameError);

    public string LandlordPhone { get => _landlordPhone; set { if (SetProperty(ref _landlordPhone, value)) LandlordPhoneError = string.Empty; } }
    public string LandlordPhoneError { get => _landlordPhoneError; private set { if (SetProperty(ref _landlordPhoneError, value)) OnPropertyChanged(nameof(HasLandlordPhoneError)); } }
    public bool HasLandlordPhoneError => !string.IsNullOrEmpty(LandlordPhoneError);

    public string QuietHours { get => _quietHours; set => SetProperty(ref _quietHours, value); }
    public string GuestPolicy { get => _guestPolicy; set => SetProperty(ref _guestPolicy, value); }
    public string CookingRules { get => _cookingRules; set => SetProperty(ref _cookingRules, value); }
    public string ParkingRules { get => _parkingRules; set => SetProperty(ref _parkingRules, value); }

    public string PhotosError { get => _photosError; private set { if (SetProperty(ref _photosError, value)) OnPropertyChanged(nameof(HasPhotosError)); } }
    public bool HasPhotosError => !string.IsNullOrEmpty(PhotosError);
    public bool HasPhotos => Photos.Count > 0;
    public string PhotoCounterText => $"{Photos.Count} / {MinimumRequiredPhotos}+ ảnh";

    public string PhotoCountSummaryText => Photos.Count >= MinimumRequiredPhotos
        ? $"Đã chọn {Photos.Count} ảnh hợp lệ (đạt tối thiểu {MinimumRequiredPhotos} ảnh)"
        : $"Đã chọn {Photos.Count}/{MinimumRequiredPhotos} ảnh bắt buộc (JPG/PNG ≤ 10MB)";

    public string FormErrorSummary { get => _formErrorSummary; private set { if (SetProperty(ref _formErrorSummary, value)) OnPropertyChanged(nameof(HasFormErrorSummary)); } }
    public bool HasFormErrorSummary => !string.IsNullOrEmpty(FormErrorSummary);

    public bool IsSubmitting { get => _isSubmitting; private set => SetProperty(ref _isSubmitting, value); }
    public bool IsSubmittedPendingReview { get => _isSubmittedPendingReview; private set => SetProperty(ref _isSubmittedPendingReview, value); }
    public bool IsModerationBlocked { get => _isModerationBlocked; private set => SetProperty(ref _isModerationBlocked, value); }
    public string ModerationCategory { get => _moderationCategory; private set => SetProperty(ref _moderationCategory, value); }
    public int ModerationRiskScore { get => _moderationRiskScore; private set => SetProperty(ref _moderationRiskScore, value); }
    public string ModerationSummaryText { get => _moderationSummaryText; private set => SetProperty(ref _moderationSummaryText, value); }
    public string SubmittedListingId { get => _submittedListingId; private set => SetProperty(ref _submittedListingId, value); }
    public string SubmittedStatus
    {
        get => _submittedStatus;
        private set
        {
            if (!SetProperty(ref _submittedStatus, value)) return;
            OnPropertyChanged(nameof(ModerationStatusBadgeText));
            OnPropertyChanged(nameof(ModerationBadgeBgHex));
            OnPropertyChanged(nameof(ModerationCardBgHex));
            OnPropertyChanged(nameof(ModerationCardStrokeHex));
        }
    }
    public bool SubmittedIsVerified { get => _submittedIsVerified; private set => SetProperty(ref _submittedIsVerified, value); }
    public string SubmissionStatusText { get => _submissionStatusText; private set => SetProperty(ref _submissionStatusText, value); }
    public string ModerationStatusBadgeText => string.Equals(SubmittedStatus, "Published", StringComparison.OrdinalIgnoreCase)
        ? "Published • Đã đăng công khai"
        : "PendingReview • Chờ kiểm duyệt";
    public string ModerationBadgeBgHex => string.Equals(SubmittedStatus, "Published", StringComparison.OrdinalIgnoreCase) ? "#047857" : "#D97706";
    public string ModerationCardBgHex => string.Equals(SubmittedStatus, "Published", StringComparison.OrdinalIgnoreCase) ? "#ECFDF5" : "#FFFBEB";
    public string ModerationCardStrokeHex => string.Equals(SubmittedStatus, "Published", StringComparison.OrdinalIgnoreCase) ? "#047857" : "#F59E0B";

    public bool IsFromLiveApi { get => _isFromLiveApi; private set { if (SetProperty(ref _isFromLiveApi, value)) OnPropertyChanged(nameof(DataSourceBadgeText)); } }
    public string DataSourceBadgeText => IsFromLiveApi ? "API T08.2 • Kiểm duyệt tự động" : "Kiểm duyệt tự động • Đăng ngay";

    private void InitializeOptions()
    {
        RoomTypeOptions.Clear();
        foreach (var option in CreateListingDefaults.CreateRoomTypeOptions()) RoomTypeOptions.Add(option);

        Amenities.Clear();
        foreach (var amenity in CreateListingDefaults.CreateAmenities()) Amenities.Add(amenity);
    }

    public (bool Success, string? ErrorMessage) TryAddPhoto(
        string fileName,
        string contentType,
        long sizeBytes,
        string localPathOrUrl,
        bool is360 = false)
    {
        var (isValid, errorMessage) = CreateListingValidator.ValidatePhotoFile(fileName, contentType, sizeBytes);
        if (!isValid)
        {
            PhotosError = errorMessage ?? "Ảnh không hợp lệ.";
            return (false, errorMessage);
        }

        var normalizedMime = string.IsNullOrWhiteSpace(contentType)
            ? (fileName.Trim().EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg")
            : contentType.Trim();

        Photos.Add(new ListingPhotoDraftModel
        {
            Id = $"photo-{Guid.NewGuid():N}",
            FileName = fileName.Trim(),
            ContentType = normalizedMime,
            SizeBytes = sizeBytes,
            LocalPathOrUrl = localPathOrUrl,
            Is360 = is360,
            Order = Photos.Count + 1
        });

        RenumberPhotos();
        PhotosError = Photos.Count >= MinimumRequiredPhotos ? string.Empty : PhotosError;
        OnPropertyChanged(nameof(HasPhotos));
        OnPropertyChanged(nameof(PhotoCountSummaryText));
        OnPropertyChanged(nameof(PhotoCounterText));
        return (true, null);
    }

    public bool ValidateForm()
    {
        var result = CreateListingValidator.Validate(
            Title, Description, RentText, DepositText, AreaText, Address, LandlordName, LandlordPhone, Photos);

        _lastValidationResult = result;
        TitleError = result.TitleError;
        DescriptionError = result.DescriptionError;
        RentError = result.RentError;
        DepositError = result.DepositError;
        AreaError = result.AreaError;
        AddressError = result.AddressError;
        LandlordNameError = result.LandlordNameError;
        LandlordPhoneError = result.LandlordPhoneError;
        PhotosError = result.PhotosError;
        FormErrorSummary = result.FormErrorSummary;
        return result.IsValid;
    }

    private async Task PickPhotosAsync()
    {
        if (PickPhotosRequested is not null)
        {
            await PickPhotosRequested.Invoke();
            return;
        }

        AddSamplePhotos();
    }

    private async Task PickPanoramaAsync()
    {
        if (PickPanoramaRequested is not null)
            await PickPanoramaRequested.Invoke();
    }

    private void AddSamplePhotos()
    {
        foreach (var sample in CreateListingDefaults.GetSamplePhotos())
        {
            if (Photos.Any(p => string.Equals(p.FileName, sample.FileName, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            TryAddPhoto(sample.FileName, sample.Mime, sample.Size, sample.Url, sample.Is360);
        }
    }

    private void RemovePhoto(ListingPhotoDraftModel? photo)
    {
        if (photo is null) return;
        Photos.Remove(photo);
        RenumberPhotos();
        OnPropertyChanged(nameof(HasPhotos));
        OnPropertyChanged(nameof(PhotoCountSummaryText));
        OnPropertyChanged(nameof(PhotoCounterText));
    }

    private static void TogglePhoto360(ListingPhotoDraftModel? photo)
    {
        if (photo is not null) photo.Is360 = !photo.Is360;
    }

    private static void ToggleAmenity(SelectableAmenityModel? amenity)
    {
        if (amenity is not null) amenity.IsSelected = !amenity.IsSelected;
    }

    private void SelectRoomType(ListingRoomTypeOptionModel? option)
    {
        if (option is not null) SelectedRoomType = option.Value;
    }

    private async Task SubmitListingAsync()
    {
        if (IsSubmitting) return;
        IsModerationBlocked = false;
        ModerationReasons.Clear();

        if (!ValidateForm() || _lastValidationResult is null)
        {
            IsSubmittedPendingReview = false;
            return;
        }

        var moderation = ListingContentModerationGuard.Evaluate(
            Title, Description, Address, LandlordName, $"{QuietHours} {GuestPolicy} {CookingRules} {ParkingRules}");
        ModerationCategory = moderation.Category;
        ModerationRiskScore = moderation.RiskScore;
        ModerationSummaryText = moderation.SummaryMessage;
        foreach (var reason in moderation.Reasons) ModerationReasons.Add(reason);

        if (!moderation.IsApproved)
        {
            IsModerationBlocked = true;
            IsSubmittedPendingReview = false;
            FormErrorSummary = moderation.SummaryMessage;
            return;
        }

        var houseRules = CreateListingDefaults.CreateDefaultHouseRulesPayload(QuietHours, GuestPolicy, CookingRules, ParkingRules);
        var request = CreateListingValidator.BuildRequestContract(
            Title, Description, _lastValidationResult, SelectedRoomType, Address, Amenities, houseRules, LandlordName, Photos);

        try
        {
            IsSubmitting = true;
            FormErrorSummary = string.Empty;

            var submitResult = await _landlordListingService.SubmitListingAsync(request);
            IsFromLiveApi = submitResult.IsFromLiveApi;

            var response = submitResult.Response;
            SubmittedListingId = response.ListingId;
            SubmittedStatus = string.IsNullOrWhiteSpace(response.Status) ? "Published" : response.Status;
            SubmittedIsVerified = response.IsVerified;
            SubmissionStatusText = string.IsNullOrWhiteSpace(response.Message)
                ? moderation.SummaryMessage
                : response.Message;
            IsSubmittedPendingReview = true;
        }
        catch (Exception)
        {
            IsSubmittedPendingReview = false;
            FormErrorSummary = "Không thể gửi tin đăng. Vui lòng kiểm tra kết nối và thông tin, sau đó thử lại.";
        }
        finally
        {
            IsSubmitting = false;
        }
    }

    private void ResetForm()
    {
        Title = Description = RentText = DepositText = AreaText = Address = LandlordName = LandlordPhone = string.Empty;
        SelectedRoomType = CreateListingDefaults.DefaultRoomType;
        Photos.Clear();

        TitleError = DescriptionError = RentError = DepositError = AreaError = AddressError = string.Empty;
        LandlordNameError = LandlordPhoneError = PhotosError = FormErrorSummary = string.Empty;

        IsModerationBlocked = false;
        ModerationCategory = string.Empty;
        ModerationRiskScore = 0;
        ModerationSummaryText = string.Empty;
        ModerationReasons.Clear();

        IsSubmittedPendingReview = false;
        SubmittedListingId = string.Empty;
        SubmittedStatus = "Published";
        SubmittedIsVerified = false;
        SubmissionStatusText = string.Empty;

        OnPropertyChanged(nameof(HasPhotos));
        OnPropertyChanged(nameof(PhotoCountSummaryText));
        OnPropertyChanged(nameof(PhotoCounterText));
    }

    private void RenumberPhotos()
    {
        for (var i = 0; i < Photos.Count; i++) Photos[i].Order = i + 1;
    }
}
