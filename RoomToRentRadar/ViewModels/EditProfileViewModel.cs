using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Services.Auth;
using RoomToRentRadar.Services.ErrorHandling;
using RoomToRentRadar.Services.Interactions;
using RoomToRentRadar.Services.Media;
using RoomToRentRadar.Services.Navigation;
using RoomToRentRadar.Services.Profile;
using RoomToRentRadar.Shared.Auth;
using RoomToRentRadar.Shared.Profile;
using RoomToRentRadar.Validations;

namespace RoomToRentRadar.ViewModels;

public partial class EditProfileViewModel : ObservableObject
{
    private readonly IProfileClient _client;
    private readonly AuthService _authService;
    private readonly INavigationService _navigationService;
    private readonly IAlertPrompt _alertPrompt;
    private readonly IErrorHandler _errorHandler;
    private readonly IProfileDetailsStore _detailsStore;
    private readonly IAvatarPicker _avatarPicker;

    private Guid _userId;
    private string _originalDisplayName = string.Empty;
    private bool _hasDateOfBirth;
    private bool _hasMoveInDate;
    private bool _isPopulating;

    public EditProfileViewModel(
        IProfileClient client,
        AuthService authService,
        INavigationService navigationService,
        IAlertPrompt alertPrompt,
        IErrorHandler errorHandler,
        IProfileDetailsStore detailsStore,
        IAvatarPicker avatarPicker)
    {
        _client = client;
        _authService = authService;
        _navigationService = navigationService;
        _alertPrompt = alertPrompt;
        _errorHandler = errorHandler;
        _detailsStore = detailsStore;
        _avatarPicker = avatarPicker;
        State = ProfileState.Loading;
        Email = string.Empty;
        FullName = string.Empty;
        Phone = string.Empty;
        Gender = string.Empty;
        University = string.Empty;
        Major = string.Empty;
        AcademicYear = string.Empty;
        Budget = string.Empty;
        PreferredLocation = string.Empty;
        RoomType = string.Empty;
        RentalDuration = string.Empty;
        Occupants = string.Empty;
        GenderPreference = string.Empty;
        Introduction = string.Empty;
        BusinessName = string.Empty;
        ContactAddress = string.Empty;
        AvatarPath = string.Empty;
        FullNameError = string.Empty;
        PhoneError = string.Empty;
        DateOfBirthError = string.Empty;
        Message = string.Empty;
        _isPopulating = true;
        DateOfBirth = new DateTime(2000, 1, 1);
        MoveInDate = DateTime.Today.AddDays(30);
        _isPopulating = false;
        _hasDateOfBirth = false;
        _hasMoveInDate = false;
    }

    public IReadOnlyList<string> GenderOptions { get; } = ProfileLimits.GenderOptions;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoadingState))]
    [NotifyPropertyChangedFor(nameof(IsContentState))]
    [NotifyPropertyChangedFor(nameof(IsSignedOutState))]
    [NotifyPropertyChangedFor(nameof(IsErrorState))]
    public partial ProfileState State { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditProfile))]
    public partial bool IsStudent { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditProfile))]
    public partial bool IsLandlord { get; set; }

    [ObservableProperty]
    public partial bool IsStaff { get; set; }

    [ObservableProperty]
    public partial bool IsSaving { get; set; }

    [ObservableProperty]
    public partial string Email { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAvatar))]
    public partial string AvatarPath { get; set; }

    [ObservableProperty]
    public partial string FullName { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFullNameError))]
    public partial string FullNameError { get; set; }

    [ObservableProperty]
    public partial string Phone { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPhoneError))]
    public partial string PhoneError { get; set; }

    [ObservableProperty]
    public partial DateTime DateOfBirth { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDateOfBirthError))]
    public partial string DateOfBirthError { get; set; }

    [ObservableProperty]
    public partial string Gender { get; set; }

    [ObservableProperty]
    public partial string University { get; set; }

    [ObservableProperty]
    public partial string Major { get; set; }

    [ObservableProperty]
    public partial string AcademicYear { get; set; }

    [ObservableProperty]
    public partial string Budget { get; set; }

    [ObservableProperty]
    public partial string PreferredLocation { get; set; }

    [ObservableProperty]
    public partial string RoomType { get; set; }

    [ObservableProperty]
    public partial DateTime MoveInDate { get; set; }

    [ObservableProperty]
    public partial string RentalDuration { get; set; }

    [ObservableProperty]
    public partial string Occupants { get; set; }

    [ObservableProperty]
    public partial string GenderPreference { get; set; }

    [ObservableProperty]
    public partial bool HasPets { get; set; }

    [ObservableProperty]
    public partial bool IsSmoker { get; set; }

    [ObservableProperty]
    public partial string Introduction { get; set; }

    [ObservableProperty]
    public partial string BusinessName { get; set; }

    [ObservableProperty]
    public partial string ContactAddress { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string Message { get; set; }

    public bool IsLoadingState => State == ProfileState.Loading;

    public bool IsContentState => State == ProfileState.Content;

    public bool IsSignedOutState => State == ProfileState.SignedOut;

    public bool IsErrorState => State == ProfileState.Error;

    public bool CanEditProfile => IsStudent || IsLandlord;

    public bool HasAvatar => !string.IsNullOrEmpty(AvatarPath);

    public bool HasFullNameError => !string.IsNullOrEmpty(FullNameError);

    public bool HasPhoneError => !string.IsNullOrEmpty(PhoneError);

    public bool HasDateOfBirthError => !string.IsNullOrEmpty(DateOfBirthError);

    public bool HasMessage => !string.IsNullOrEmpty(Message);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        State = ProfileState.Loading;
        Message = string.Empty;
        try
        {
            if (!await _authService.IsSignedInAsync(cancellationToken))
            {
                State = ProfileState.SignedOut;
                return;
            }

            var profile = await _client.GetProfileAsync(cancellationToken);
            _userId = profile.UserId;
            _originalDisplayName = profile.DisplayName;
            Email = profile.Email;
            FullName = profile.DisplayName;
            AvatarPath = _detailsStore.GetAvatarPath(profile.UserId);
            var role = AppUserRoleWire.TryParse(profile.Role);
            IsStudent = role == AppUserRole.Student;
            IsLandlord = role == AppUserRole.Landlord;
            IsStaff = role is null or AppUserRole.Moderator or AppUserRole.Admin;

            if (IsStudent)
            {
                PopulateStudent(profile.Details);
            }
            else if (IsLandlord)
            {
                PopulateLandlord(profile.Details);
            }

            State = ProfileState.Content;
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
        {
            State = ProfileState.SignedOut;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            State = ProfileState.Error;
            Message = "Không thể tải hồ sơ. Kiểm tra kết nối và thử lại.";
            _errorHandler.HandleError(ex);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        if (State != ProfileState.Content || !CanEditProfile || IsSaving || !Validate())
        {
            return;
        }

        IsSaving = true;
        Message = string.Empty;
        try
        {
            var fullName = FullName.Trim();
            if (!string.Equals(fullName, _originalDisplayName, StringComparison.Ordinal))
            {
                await _client.UpdateDisplayNameAsync(fullName, cancellationToken);
                _originalDisplayName = fullName;
            }

            await _client.UpdateProfileDetailsAsync(BuildDetailsRequest(), cancellationToken);
            _detailsStore.SaveAvatarPath(_userId, AvatarPath);
            _authService.UpdateCurrentDisplayName(fullName);

            await _alertPrompt.ShowAsync(
                "Đã lưu thay đổi",
                "Hồ sơ của bạn đã được cập nhật.",
                "OK",
                cancellationToken);
            await _navigationService.GoBackAsync();
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.BadRequest
            && ex.Code == AuthErrorCodes.InvalidDisplayName)
        {
            FullNameError = $"Họ tên không hợp lệ (tối đa {AccountRules.DisplayNameMaxLength} ký tự).";
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.BadRequest
            && ex.Code == AuthErrorCodes.InvalidProfileField)
        {
            Message = "Một số thông tin chưa hợp lệ. Kiểm tra lại số điện thoại, ngày sinh và độ dài nội dung.";
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
        {
            Message = "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Message = "Chưa lưu được hồ sơ. Kiểm tra kết nối và thử lại.";
            _errorHandler.HandleError(ex);
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task PickAvatarAsync(CancellationToken cancellationToken)
    {
        try
        {
            var pickedPath = await _avatarPicker.PickAvatarAsync(_userId, cancellationToken);
            if (pickedPath is not null)
            {
                AvatarPath = pickedPath;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Message = "Không thể chọn ảnh đại diện. Thử lại sau.";
            _errorHandler.HandleError(ex);
        }
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private Task CancelAsync() => _navigationService.GoBackAsync();

    private bool CanCancel() => !IsSaving;

    [RelayCommand]
    private Task SignInAsync() => _navigationService.GoToLoginAsync();

    partial void OnFullNameChanged(string value) => FullNameError = string.Empty;

    partial void OnPhoneChanged(string value) => PhoneError = string.Empty;

    partial void OnDateOfBirthChanged(DateTime value)
    {
        if (_isPopulating)
        {
            return;
        }

        _hasDateOfBirth = true;
        DateOfBirthError = string.Empty;
    }

    partial void OnMoveInDateChanged(DateTime value)
    {
        if (_isPopulating)
        {
            return;
        }

        _hasMoveInDate = true;
    }

    partial void OnIsSavingChanged(bool value) => CancelCommand.NotifyCanExecuteChanged();

    private bool Validate()
    {
        FullNameError = string.Empty;
        PhoneError = string.Empty;
        DateOfBirthError = string.Empty;
        var isValid = true;

        if (!AccountRules.IsDisplayNameValid(FullName.Trim()))
        {
            FullNameError = $"Nhập họ tên (tối đa {AccountRules.DisplayNameMaxLength} ký tự).";
            isValid = false;
        }

        if (!ProfileFormValidator.IsValidPhone(Phone))
        {
            PhoneError = "Số điện thoại không hợp lệ (VD: 0901234567).";
            isValid = false;
        }

        if (IsStudent && !ProfileFormValidator.IsValidBirthDate(DateOfBirth))
        {
            DateOfBirthError = "Ngày sinh phải là một ngày trong quá khứ.";
            isValid = false;
        }

        return isValid;
    }

    private void PopulateStudent(UserProfileDetailsDto? details)
    {
        _isPopulating = true;
        try
        {
            Phone = details?.Phone ?? string.Empty;
            DateOfBirth = details?.DateOfBirth ?? DateTime.Today.AddYears(-20);
            Gender = details?.Gender ?? string.Empty;
            University = details?.University ?? string.Empty;
            Major = details?.Major ?? string.Empty;
            AcademicYear = details?.AcademicYear ?? string.Empty;
            Budget = details?.Budget ?? string.Empty;
            PreferredLocation = details?.PreferredLocation ?? string.Empty;
            RoomType = details?.RoomType ?? string.Empty;
            MoveInDate = details?.MoveInDate ?? DateTime.Today.AddDays(30);
            RentalDuration = details?.RentalDuration ?? string.Empty;
            Occupants = details?.Occupants ?? string.Empty;
            GenderPreference = details?.GenderPreference ?? string.Empty;
            HasPets = details?.HasPets ?? false;
            IsSmoker = details?.IsSmoker ?? false;
            Introduction = details?.Introduction ?? string.Empty;
        }
        finally
        {
            _isPopulating = false;
        }

        _hasDateOfBirth = details?.DateOfBirth is not null;
        _hasMoveInDate = details?.MoveInDate is not null;
    }

    private void PopulateLandlord(UserProfileDetailsDto? details)
    {
        Phone = details?.Phone ?? string.Empty;
        BusinessName = details?.BusinessName ?? string.Empty;
        ContactAddress = details?.ContactAddress ?? string.Empty;
        Introduction = details?.Introduction ?? string.Empty;
    }

    private UpdateUserProfileDetailsRequest BuildDetailsRequest()
    {
        if (IsStudent)
        {
            return new UpdateUserProfileDetailsRequest(
                Phone: ProfileFormValidator.NormalizePhone(Phone),
                DateOfBirth: _hasDateOfBirth ? DateOfBirth.Date : null,
                Gender: Gender,
                University: University.Trim(),
                Major: Major.Trim(),
                AcademicYear: AcademicYear.Trim(),
                Budget: Budget.Trim(),
                PreferredLocation: PreferredLocation.Trim(),
                RoomType: RoomType.Trim(),
                MoveInDate: _hasMoveInDate ? MoveInDate.Date : null,
                RentalDuration: RentalDuration.Trim(),
                Occupants: Occupants.Trim(),
                GenderPreference: GenderPreference.Trim(),
                HasPets: HasPets,
                IsSmoker: IsSmoker,
                Introduction: Introduction.Trim());
        }

        return new UpdateUserProfileDetailsRequest(
            Phone: ProfileFormValidator.NormalizePhone(Phone),
            Introduction: Introduction.Trim(),
            BusinessName: BusinessName.Trim(),
            ContactAddress: ContactAddress.Trim());
    }
}
