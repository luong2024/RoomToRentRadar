using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Models.Profile;
using RoomToRentRadar.Services.Profile;
using RoomToRentRadar.Shared.Services;

namespace RoomToRentRadar.ViewModels.Profile;

public partial class ProfileViewModel : ObservableObject
{
    private readonly IProfileService _profileService;
    private readonly IErrorHandler _errorHandler;
    private readonly IAuthenticationSessionService _sessionService;
    private readonly IProfileUiThreadDispatcher _uiThreadDispatcher;
    private readonly PendingProfileAvatar _pendingAvatar;
    private readonly IProfileAvatarPicker _avatarPicker;
    private readonly INavigationService _navigationService;
    private Guid? _loadedProfileUserId;
    private long _loadVersion;
    private bool _isSynchronizingProfile;
    private bool _isSaving;
    private bool _hasLoadedProfile;
    private CancellationTokenSource? _loadCancellation;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isDirty;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private string _accountEmail = string.Empty;
    [ObservableProperty] private string _role = string.Empty;
    [ObservableProperty] private string _fullName = string.Empty;
    [ObservableProperty] private string? _phoneNumber;
    [ObservableProperty] private string? _bio;
    [ObservableProperty] private string? _avatarUrl;
    [ObservableProperty] private ImageSource? _avatarPreview;
    [ObservableProperty] private string? _studentId;
    [ObservableProperty] private string? _university;
    [ObservableProperty] private string? _faculty;
    [ObservableProperty] private string? _maxBudgetText;
    [ObservableProperty] private string? _businessName;
    [ObservableProperty] private string? _address;
    [ObservableProperty] private string? _verificationStatus;
    [ObservableProperty] private string? _citizenIdNumber;
    [ObservableProperty] private DateTime? _dateOfBirth;
    [ObservableProperty] private DateTime? _citizenIdIssueDate;
    [ObservableProperty] private bool _hasIdentityFrontDocument;
    [ObservableProperty] private bool _hasIdentityBackDocument;
    [ObservableProperty] private bool _isProcessingIdentityImage;
    [ObservableProperty] private ImageSource? _identityFrontPreview;
    [ObservableProperty] private ImageSource? _identityBackPreview;
    [ObservableProperty] private ImageSource? _savedIdentityFrontPreview;
    [ObservableProperty] private ImageSource? _savedIdentityBackPreview;
    [ObservableProperty] private string? _savedCitizenIdNumber;
    [ObservableProperty] private bool _hasSavedIdentityFront;
    [ObservableProperty] private bool _hasSavedIdentityBack;
    [ObservableProperty] private string? _staffCode;
    [ObservableProperty] private string? _department;
    [ObservableProperty] private string? _jobTitle;

    public bool CanUseChat => _sessionService.CurrentUser?.CanUseChat == true;
    public bool IsStudent => string.Equals(Role, "STUDENT", StringComparison.OrdinalIgnoreCase);
    public bool IsLandlord => string.Equals(Role, "LANDLORD", StringComparison.OrdinalIgnoreCase);
    public bool IsAdmin => string.Equals(Role, "ADMIN", StringComparison.OrdinalIgnoreCase);
    public string RoleDisplay => IsStudent ? LocalizationResourceManager.Instance["Profile_RoleStudent"]
        : IsLandlord ? LocalizationResourceManager.Instance["Profile_RoleLandlord"]
        : IsAdmin ? LocalizationResourceManager.Instance["Profile_RoleAdmin"] : Role;
    public string FullNameDisplay => string.IsNullOrWhiteSpace(FullName) ? LocalizationResourceManager.Instance["Profile_NameNotProvided"] : FullName;
    public string VerificationStatusDisplay => VerificationStatus ?? LocalizationResourceManager.Instance["Profile_VerificationNotSubmitted"];
    public string IdentityFrontDocumentStatus => HasIdentityFrontDocument ? "Front selected" : "Select front";
    public string IdentityBackDocumentStatus => HasIdentityBackDocument ? "Back selected" : "Select back";
    public bool IsKycInputStarted => !string.IsNullOrWhiteSpace(CitizenIdNumber) || HasIdentityFrontDocument || HasIdentityBackDocument;
    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);
    internal Guid? ActiveProfileUserId => _hasLoadedProfile && _sessionService.IsAuthenticated &&
        _sessionService.CurrentUser?.Id == _loadedProfileUserId ? _loadedProfileUserId : null;
    public bool ShouldLoadOnAppearing
    {
        get
        {
            var currentUser = _sessionService.CurrentUser;
            return !_isSaving &&
                   !IsBusy &&
                   !IsDirty &&
                   currentUser is not null &&
                   _sessionService.IsAuthenticated &&
                   (!_hasLoadedProfile || _loadedProfileUserId != currentUser.Id);
        }
    }

    public ProfileViewModel(
        IProfileService profileService,
        IErrorHandler errorHandler,
        IAuthenticationSessionService sessionService,
        IProfileUiThreadDispatcher? uiThreadDispatcher = null)
        : this(
            profileService,
            errorHandler,
            sessionService,
            uiThreadDispatcher ?? new MauiProfileUiThreadDispatcher(),
            new PendingProfileAvatar(),
            new ProfileAvatarPicker())
    {
    }

    public ProfileViewModel(
        IProfileService profileService,
        IErrorHandler errorHandler,
        IAuthenticationSessionService sessionService,
        IProfileUiThreadDispatcher uiThreadDispatcher,
        IProfileAvatarPicker avatarPicker,
        INavigationService? navigationService = null)
        : this(profileService, errorHandler, sessionService, uiThreadDispatcher, new PendingProfileAvatar(), avatarPicker, navigationService)
    {
    }

    internal ProfileViewModel(
        IProfileService profileService,
        IErrorHandler errorHandler,
        IAuthenticationSessionService sessionService,
        IProfileUiThreadDispatcher uiThreadDispatcher,
        PendingProfileAvatar pendingAvatar)
        : this(profileService, errorHandler, sessionService, uiThreadDispatcher, pendingAvatar, new ProfileAvatarPicker(), null)
    {
    }

    internal ProfileViewModel(
        IProfileService profileService,
        IErrorHandler errorHandler,
        IAuthenticationSessionService sessionService,
        IProfileUiThreadDispatcher uiThreadDispatcher,
        PendingProfileAvatar pendingAvatar,
        IProfileAvatarPicker avatarPicker,
        INavigationService? navigationService = null)
    {
        _profileService = profileService;
        _errorHandler = errorHandler;
        _sessionService = sessionService;
        _uiThreadDispatcher = uiThreadDispatcher;
        _pendingAvatar = pendingAvatar;
        _avatarPicker = avatarPicker;
        _navigationService = navigationService ?? new ShellNavigationService();
        _sessionService.CurrentUserChanged += OnCurrentUserChanged;
        var weakViewModel = new WeakReference<ProfileViewModel>(this);
        System.ComponentModel.PropertyChangedEventHandler? localizationHandler = null;
        localizationHandler = (_, args) =>
        {
            if (weakViewModel.TryGetTarget(out var viewModel))
            {
                if (args.PropertyName == nameof(LocalizationResourceManager.CurrentCulture))
                {
                    viewModel.OnPropertyChanged(nameof(FullNameDisplay));
                    viewModel.OnPropertyChanged(nameof(VerificationStatusDisplay));
                    viewModel.OnPropertyChanged(nameof(RoleDisplay));
                }
            }
            else
            {
                LocalizationResourceManager.Instance.PropertyChanged -= localizationHandler;
            }
        };
        LocalizationResourceManager.Instance.PropertyChanged += localizationHandler;
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        var loadVersion = Interlocked.Increment(ref _loadVersion);
        using var loadCancellation = new CancellationTokenSource();
        _loadCancellation = loadCancellation;
        Guid? requestedUserId = null;
        try
        {
            IsBusy = true;
            IsLoading = true;
            StatusMessage = string.Empty;

            var currentUser = _sessionService.CurrentUser;
            if (currentUser is null || !_sessionService.IsAuthenticated)
            {
                AccountEmail = string.Empty;
                Role = string.Empty;
                _loadedProfileUserId = null;
                ClearProfile(clearPendingAvatar: true);
                StatusMessage = LocalizationResourceManager.Instance["G4_ProfileStatus_0"];
                return;
            }

            requestedUserId = currentUser.Id;
            // The account identity comes from the active authenticated session;
            // profile details are then loaded only from the protected /me endpoint.
            ClearProfile(clearPendingAvatar: _loadedProfileUserId != currentUser.Id);
            _loadedProfileUserId = currentUser.Id;
            _hasLoadedProfile = false;
            AccountEmail = currentUser.Email;
            Role = currentUser.Role;
            var profile = await _profileService.GetMyProfileAsync(loadCancellation.Token);
            loadCancellation.Token.ThrowIfCancellationRequested();
            if (profile is null) throw new InvalidOperationException("Your profile could not be loaded.");

            if (loadVersion != Volatile.Read(ref _loadVersion) ||
                !ProfileSessionGuard.CanApplyProfile(_sessionService, currentUser, profile))
            {
                return;
            }

            Apply(profile);
            RestorePendingAvatarPreview(currentUser.Id);
        }
        catch (OperationCanceledException) when (loadCancellation.IsCancellationRequested)
        {
            if (loadVersion == Volatile.Read(ref _loadVersion)) StatusMessage = "Đã hủy tải hồ sơ.";
        }
        catch (Exception ex)
        {
            if (loadVersion != Volatile.Read(ref _loadVersion) ||
                (requestedUserId.HasValue && _sessionService.CurrentUser?.Id != requestedUserId))
            {
                return;
            }

            StatusMessage = LocalizationResourceManager.Instance["G4_ProfileStatus_1"];
            _errorHandler.HandleError(ex);
        }
        finally
        {
            if (loadVersion == Volatile.Read(ref _loadVersion))
            {
                IsBusy = false;
                IsLoading = false;
                _loadCancellation = null;
            }
        }
    }

    [RelayCommand]
    private void CancelLoading()
    {
        var cancellation = _loadCancellation;
        if (cancellation is null) return;
        Interlocked.Increment(ref _loadVersion);
        _loadCancellation = null;
        IsLoading = false;
        IsBusy = false;
        StatusMessage = "Đã hủy tải hồ sơ.";
        cancellation.Cancel();
    }

    [RelayCommand]
    public async Task ChooseAvatarAsync()
    {
        try
        {
            var selectingUser = _sessionService.CurrentUser;
            if (selectingUser is null || !ProfileSessionGuard.IsCurrentSession(_sessionService, selectingUser))
            {
                StatusMessage = LocalizationResourceManager.Instance["G4_ProfileStatus_2"];
                return;
            }

            if (_loadedProfileUserId != selectingUser.Id)
            {
                ClearProfile(clearPendingAvatar: true);
                _loadedProfileUserId = null;
                StatusMessage = LocalizationResourceManager.Instance["G4_ProfileStatus_3"];
                return;
            }

            var result = await _avatarPicker.PickAsync();

            // A user may sign out or switch accounts while the native picker is open.
            // Never retain a selection that was started by the previous session.
            if (!ProfileSessionGuard.IsCurrentSession(_sessionService, selectingUser))
            {
                _pendingAvatar.Clear();
                StatusMessage = LocalizationResourceManager.Instance["G4_ProfileStatus_4"];
                return;
            }

            if (result is null) return;

            var contentType = result.ContentType?.ToLowerInvariant();
            if (contentType is not ("image/jpeg" or "image/png"))
            {
                StatusMessage = LocalizationResourceManager.Instance["G4_ProfileStatus_5"];
                return;
            }

            await using var stream = await result.OpenReadAsync();
            var avatarRead = await ProfileInputHelpers.ReadAvatarAsync(stream);
            if (avatarRead.TooLarge)
            {
                StatusMessage = LocalizationResourceManager.Instance["G4_ProfileStatus_6"];
                return;
            }

            var bytes = avatarRead.Bytes!;
            if (!ProfileSessionGuard.IsCurrentSession(_sessionService, selectingUser))
            {
                _pendingAvatar.Clear();
                StatusMessage = LocalizationResourceManager.Instance["G4_ProfileStatus_4"];
                return;
            }

            _pendingAvatar.Set(selectingUser.Id, $"data:{contentType};base64,{Convert.ToBase64String(bytes)}");
            AvatarPreview = ImageSource.FromStream(() => new MemoryStream(bytes));
            IsDirty = true;
            StatusMessage = LocalizationResourceManager.Instance["G4_ProfileStatus_7"];
        }
        catch (Exception ex)
        {
            StatusMessage = LocalizationResourceManager.Instance["G4_ProfileStatus_8"];
            _errorHandler.HandleError(ex);
        }
    }

    [RelayCommand]
    public async Task SaveAsync()
    {
        if (_isSaving)
        {
            return;
        }

        Guid? requestedUserId = null;
        if (string.IsNullOrWhiteSpace(FullName))
        {
            StatusMessage = LocalizationResourceManager.Instance["G4_ProfileStatus_9"];
            return;
        }

        if (!ProfileInputHelpers.IsValidVietnamesePhoneNumber(PhoneNumber))
        {
            StatusMessage = LocalizationResourceManager.Instance["G4_ProfileStatus_10"];
            return;
        }

        if (!decimal.TryParse(MaxBudgetText, out var maxBudget) && !string.IsNullOrWhiteSpace(MaxBudgetText))
        {
            StatusMessage = LocalizationResourceManager.Instance["G4_ProfileStatus_11"];
            return;
        }

        if (IsLandlord && HasPartialKycSubmission())
        {
            StatusMessage = "Enter the citizen ID number and issue date, then select both sides of the ID card.";
            return;
        }

        try
        {
            var currentUser = _sessionService.CurrentUser;
            if (currentUser is null || !ProfileSessionGuard.IsCurrentSession(_sessionService, currentUser))
            {
                StatusMessage = LocalizationResourceManager.Instance["G4_ProfileStatus_12"];
                return;
            }

            if (_loadedProfileUserId != currentUser.Id)
            {
                ClearProfile(clearPendingAvatar: true);
                _loadedProfileUserId = null;
                StatusMessage = LocalizationResourceManager.Instance["G4_ProfileStatus_13"];
                return;
            }

            requestedUserId = currentUser.Id;
            var saveVersion = Interlocked.Increment(ref _loadVersion);
            _loadCancellation?.Cancel();
            _loadCancellation = null;
            IsLoading = false;
            _isSaving = true;
            IsBusy = true;
            var pendingAvatarData = _pendingAvatar.GetFor(currentUser.Id);
            var saved = await _profileService.UpdateAsync(BuildProfile(string.IsNullOrWhiteSpace(MaxBudgetText) ? null : maxBudget), pendingAvatarData);
            if (saved is null) throw new InvalidOperationException("The profile update returned no data.");

            if (saveVersion != Volatile.Read(ref _loadVersion) ||
                !ProfileSessionGuard.CanApplyProfile(_sessionService, currentUser, saved))
            {
                return;
            }

            _pendingAvatar.Clear();
            ClearPendingKyc();
            Apply(saved);
            StatusMessage = LocalizationResourceManager.Instance["G4_ProfileStatus_14"];
        }
        catch (Exception ex)
        {
            if (requestedUserId.HasValue && _sessionService.CurrentUser?.Id != requestedUserId)
            {
                return;
            }

            StatusMessage = LocalizationResourceManager.Instance["G4_ProfileStatus_15"];
            _errorHandler.HandleError(ex);
        }
        finally
        {
            _isSaving = false;
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task OpenViewingAppointmentsAsync()
    {
        if (!IsStudent && !IsLandlord)
        {
            return;
        }

        try
        {
            await _navigationService.GoToAsync($"//{AppRoutes.ViewingAppointments}");
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
        }
    }

    [RelayCommand]
    public async Task OpenAdminModerationAsync()
    {
        if (!IsAdmin)
        {
            return;
        }

        try
        {
            await _navigationService.GoToAsync($"//{AppRoutes.AdminModerationShell}");
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
        }
    }

    partial void OnRoleChanged(string value)
    {
        OnPropertyChanged(nameof(IsStudent)); OnPropertyChanged(nameof(IsLandlord));
        OnPropertyChanged(nameof(IsAdmin)); OnPropertyChanged(nameof(RoleDisplay));
    }

    partial void OnStatusMessageChanged(string value) => OnPropertyChanged(nameof(HasStatusMessage));
    partial void OnVerificationStatusChanged(string? value) => OnPropertyChanged(nameof(VerificationStatusDisplay));
    partial void OnHasIdentityFrontDocumentChanged(bool value)
    {
        OnPropertyChanged(nameof(IdentityFrontDocumentStatus));
        OnPropertyChanged(nameof(IsKycInputStarted));
    }

    partial void OnHasIdentityBackDocumentChanged(bool value)
    {
        OnPropertyChanged(nameof(IdentityBackDocumentStatus));
        OnPropertyChanged(nameof(IsKycInputStarted));
    }

    partial void OnFullNameChanged(string value)
    {
        OnPropertyChanged(nameof(FullNameDisplay));
        MarkDirty();
    }
    partial void OnPhoneNumberChanged(string? value) => MarkDirty();
    partial void OnBioChanged(string? value) => MarkDirty();
    partial void OnStudentIdChanged(string? value) => MarkDirty();
    partial void OnUniversityChanged(string? value) => MarkDirty();
    partial void OnFacultyChanged(string? value) => MarkDirty();
    partial void OnMaxBudgetTextChanged(string? value) => MarkDirty();
    partial void OnBusinessNameChanged(string? value) => MarkDirty();
    partial void OnAddressChanged(string? value) => MarkDirty();
    partial void OnDateOfBirthChanged(DateTime? value) => MarkDirty();
    partial void OnCitizenIdNumberChanged(string? value)
    {
        OnPropertyChanged(nameof(IsKycInputStarted));
        MarkDirty();
    }
    partial void OnCitizenIdIssueDateChanged(DateTime? value) => MarkDirty();
    partial void OnStaffCodeChanged(string? value) => MarkDirty();
    partial void OnDepartmentChanged(string? value) => MarkDirty();
    partial void OnJobTitleChanged(string? value) => MarkDirty();

    private void OnCurrentUserChanged(object? sender, Core.Models.Authentication.AuthUser? user)
    {
        if (_loadedProfileUserId != user?.Id)
        {
            Interlocked.Increment(ref _loadVersion);
        }

        _uiThreadDispatcher.Dispatch(() =>
        {
            OnPropertyChanged(nameof(CanUseChat));
            _ = HandleCurrentUserChangedAsync(user);
        });
    }

    private async Task HandleCurrentUserChangedAsync(Core.Models.Authentication.AuthUser? user)
    {
        if (_loadedProfileUserId == user?.Id)
        {
            return;
        }

        ClearProfile(clearPendingAvatar: true);
        _loadedProfileUserId = null;
        AccountEmail = string.Empty;
        Role = string.Empty;

        if (user is null || !_sessionService.IsAuthenticated || _sessionService.CurrentUser?.Id != user.Id)
        {
            StatusMessage = LocalizationResourceManager.Instance["G4_ProfileStatus_0"];
            return;
        }

        await LoadAsync();
    }

    private void Apply(ProfileApiDto profile)
    {
        _isSynchronizingProfile = true;
        try
        {
            Role = profile.Role; FullName = profile.FullName; PhoneNumber = profile.PhoneNumber; Bio = profile.Bio; AvatarUrl = profile.AvatarUrl;
            StudentId = profile.Tenant?.StudentId; University = profile.Tenant?.University; Faculty = profile.Tenant?.Faculty;
            DateOfBirth = (profile.Tenant?.DateOfBirth ?? profile.Landlord?.DateOfBirth)?.ToDateTime(TimeOnly.MinValue);
            MaxBudgetText = profile.Tenant?.MaxBudget?.ToString(); BusinessName = profile.Landlord?.BusinessName;
            Address = profile.Landlord?.Address; VerificationStatus = profile.Landlord?.VerificationStatus;
            SavedCitizenIdNumber = profile.Landlord?.CitizenIdNumber;
            SavedIdentityFrontPreview = ToPrivateImageSource(profile.Landlord?.IdentityFrontPhotoUrl);
            SavedIdentityBackPreview = ToPrivateImageSource(profile.Landlord?.IdentityBackPhotoUrl);
            HasSavedIdentityFront = SavedIdentityFrontPreview is not null;
            HasSavedIdentityBack = SavedIdentityBackPreview is not null;
            StaffCode = profile.Admin?.StaffCode; Department = profile.Admin?.Department; JobTitle = profile.Admin?.Title;
            AvatarPreview = ToImageSource(profile.AvatarUrl);
            _hasLoadedProfile = true;
        }
        finally
        {
            _isSynchronizingProfile = false;
            IsDirty = false;
        }
    }

    private void ClearProfile(bool clearPendingAvatar = false)
    {
        _isSynchronizingProfile = true;
        try
        {
            if (clearPendingAvatar)
            {
                _pendingAvatar.Clear();
            }

            FullName = string.Empty;
            PhoneNumber = null;
            Bio = null;
            AvatarUrl = null;
            AvatarPreview = null;
            StudentId = null;
            University = null;
            Faculty = null;
            MaxBudgetText = null;
            BusinessName = null;
            Address = null;
            DateOfBirth = null;
            VerificationStatus = null;
            SavedCitizenIdNumber = null;
            SavedIdentityFrontPreview = null;
            SavedIdentityBackPreview = null;
            HasSavedIdentityFront = false;
            HasSavedIdentityBack = false;
            ClearPendingKyc();
            StaffCode = null;
            Department = null;
            JobTitle = null;
        }
        finally
        {
            _isSynchronizingProfile = false;
            _hasLoadedProfile = false;
            IsDirty = false;
        }
    }

    private void RestorePendingAvatarPreview(Guid userId)
    {
        var pendingAvatar = _pendingAvatar.GetFor(userId);
        if (!string.IsNullOrWhiteSpace(pendingAvatar))
        {
            AvatarPreview = ToImageSource(pendingAvatar);
        }
    }

    private void MarkDirty()
    {
        if (!_isSynchronizingProfile)
        {
            IsDirty = true;
        }
    }

    private ProfileApiDto BuildProfile(decimal? maxBudget) => new()
    {
        UserId = _loadedProfileUserId ?? Guid.Empty, Role = Role, FullName = FullName, PhoneNumber = PhoneNumber, Bio = Bio, AvatarUrl = AvatarUrl,
        Tenant = new() { StudentId = StudentId, University = University, Faculty = Faculty, MaxBudget = maxBudget, DateOfBirth = DateOfBirth is { } birthDate ? DateOnly.FromDateTime(birthDate) : null },
        Landlord = new()
        {
            BusinessName = BusinessName,
            Address = Address,
            DateOfBirth = DateOfBirth is { } landlordBirthDate ? DateOnly.FromDateTime(landlordBirthDate) : null,
            CitizenIdNumber = CitizenIdNumber,
            CitizenIdIssueDate = CitizenIdIssueDate is { } issueDate ? DateOnly.FromDateTime(issueDate) : null,
            IdentityFrontDocument = _identityFrontDocument,
            IdentityBackDocument = _identityBackDocument
        },
        Admin = new() { StaffCode = StaffCode, Department = Department, Title = JobTitle }
    };

    private static ImageSource? ToImageSource(string? value)
    {
        if (AvatarDataUri.TryDecode(value, out var bytes) && bytes is not null)
        {
            return ImageSource.FromStream(() => new MemoryStream(bytes));
        }

        return Uri.TryCreate(value, UriKind.Absolute, out var uri)
            ? ImageSource.FromUri(uri)
            : null;
    }

    private static ImageSource? ToPrivateImageSource(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            ? new UriImageSource { Uri = uri, CachingEnabled = false }
            : null;

    private KycDocumentInput? _identityFrontDocument;
    private KycDocumentInput? _identityBackDocument;

    public void SetKycDocument(bool isFront, byte[] content, string contentType)
    {
        if (content.Length == 0)
        {
            throw new ArgumentException("The selected ID-card image is empty.", nameof(content));
        }

        if (contentType is not ("image/jpeg" or "image/png"))
        {
            throw new ArgumentException("Only JPEG and PNG ID-card images are supported.", nameof(contentType));
        }

        if (isFront)
        {
            _identityFrontDocument = new KycDocumentInput(content, contentType);
            IdentityFrontPreview = ImageSource.FromStream(() => new MemoryStream(content, writable: false));
            HasIdentityFrontDocument = true;
        }
        else
        {
            _identityBackDocument = new KycDocumentInput(content, contentType);
            IdentityBackPreview = ImageSource.FromStream(() => new MemoryStream(content, writable: false));
            HasIdentityBackDocument = true;
        }

        MarkDirty();
    }

    private bool HasPartialKycSubmission()
    {
        var hasNumber = !string.IsNullOrWhiteSpace(CitizenIdNumber);
        var hasAny = hasNumber || CitizenIdIssueDate.HasValue || HasIdentityFrontDocument || HasIdentityBackDocument;
        return hasAny && !(hasNumber && CitizenIdIssueDate.HasValue && HasIdentityFrontDocument && HasIdentityBackDocument);
    }

    [RelayCommand]
    private void DiscardKycDraft()
    {
        ClearPendingKyc();
        MarkDirty();
        StatusMessage = "KYC draft discarded.";
    }

    private void ClearPendingKyc()
    {
        CitizenIdNumber = null;
        CitizenIdIssueDate = null;
        _identityFrontDocument = null;
        _identityBackDocument = null;
        IdentityFrontPreview = null;
        IdentityBackPreview = null;
        HasIdentityFrontDocument = false;
        HasIdentityBackDocument = false;
    }

}
