using System.Net;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Services.Auth;
using RoomToRentRadar.Services.ErrorHandling;
using RoomToRentRadar.Services.Interactions;
using RoomToRentRadar.Services.Media;
using RoomToRentRadar.Services.Navigation;
using RoomToRentRadar.Services.Profile;
using RoomToRentRadar.Services.Storage;
using RoomToRentRadar.Shared.Auth;
using RoomToRentRadar.Shared.Profile;
using RoomToRentRadar.ViewModels;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class EditProfileViewModelTests
{
    private static readonly Guid UserId = Guid.Parse("0c7a1f42-3b5e-4a8d-9c61-7d2f90a1b2c3");
    private static readonly DateTime CreatedAt = new(2026, 6, 15, 8, 0, 0, DateTimeKind.Utc);

    [Test]
    public void Constructor_StartsInLoadingState()
    {
        var viewModel = CreateViewModel(new FakeProfileClient());

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(ProfileState.Loading));
            Assert.That(viewModel.IsLoadingState, Is.True);
            Assert.That(viewModel.CanEditProfile, Is.False);
            Assert.That(viewModel.HasAvatar, Is.False);
        });
    }

    [Test]
    public async Task Load_WhenSignedOut_ShowsSignedOutWithoutCallingClient()
    {
        var client = new FakeProfileClient();
        var viewModel = CreateViewModel(client, new FakeTokenStore());

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(ProfileState.SignedOut));
            Assert.That(client.GetCalls, Is.Zero);
        });
    }

    [Test]
    public async Task Load_WhenStudent_PopulatesFieldsFromApi()
    {
        var viewModel = CreateViewModel(
            new FakeProfileClient { ProfileResult = Profile(details: StudentDetails()) },
            authService: CreateAuthService(SignedInAs(AppUserRole.Student)),
            store: new InMemoryProfileDetailsStore());

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(ProfileState.Content));
            Assert.That(viewModel.IsStudent, Is.True);
            Assert.That(viewModel.IsLandlord, Is.False);
            Assert.That(viewModel.IsStaff, Is.False);
            Assert.That(viewModel.CanEditProfile, Is.True);
            Assert.That(viewModel.Email, Is.EqualTo("minh@example.test"));
            Assert.That(viewModel.FullName, Is.EqualTo("Minh Anh"));
            Assert.That(viewModel.Phone, Is.EqualTo("0901234567"));
            Assert.That(viewModel.DateOfBirth, Is.EqualTo(new DateTime(2003, 5, 12)));
            Assert.That(viewModel.Gender, Is.EqualTo("Nam"));
            Assert.That(viewModel.University, Is.EqualTo("Đại học Bách khoa TP.HCM"));
            Assert.That(viewModel.Major, Is.EqualTo("Khoa học máy tính"));
            Assert.That(viewModel.AcademicYear, Is.EqualTo("Năm 3"));
            Assert.That(viewModel.Budget, Is.EqualTo("3 – 5 triệu/tháng"));
            Assert.That(viewModel.PreferredLocation, Is.EqualTo("Quận 10, TP.HCM"));
            Assert.That(viewModel.MoveInDate.Date, Is.EqualTo(new DateTime(2026, 12, 20)));
            Assert.That(viewModel.HasPets, Is.True);
            Assert.That(viewModel.HasFullNameError, Is.False);
            Assert.That(viewModel.HasPhoneError, Is.False);
        });
    }

    [Test]
    public async Task Load_WhenLandlord_PopulatesBusinessFields()
    {
        var viewModel = CreateViewModel(
            new FakeProfileClient
            {
                ProfileResult = Profile("Chủ Trọ", "landlord", details: LandlordDetails())
            },
            authService: CreateAuthService(SignedInAs(AppUserRole.Landlord)),
            store: new InMemoryProfileDetailsStore());

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(ProfileState.Content));
            Assert.That(viewModel.IsLandlord, Is.True);
            Assert.That(viewModel.FullName, Is.EqualTo("Chủ Trọ"));
            Assert.That(viewModel.Phone, Is.EqualTo("0987654321"));
            Assert.That(viewModel.BusinessName, Is.EqualTo("Nhà trọ Bình An"));
            Assert.That(viewModel.ContactAddress, Is.EqualTo("12 Hòa Hảo, Quận 10, TP.HCM"));
            Assert.That(viewModel.Introduction, Is.EqualTo("Chuyên cho thuê phòng trọ."));
        });
    }

    [Test]
    public async Task Load_WhenModerator_ShowsStaffWithoutEditableProfile()
    {
        var client = new FakeProfileClient { ProfileResult = Profile("Kiểm Duyệt Viên", "moderator") };
        var prompt = new FakeAlertPrompt();
        var viewModel = CreateViewModel(
            client,
            authService: CreateAuthService(SignedInAs(AppUserRole.Moderator)),
            prompt: prompt);

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(ProfileState.Content));
            Assert.That(viewModel.IsStaff, Is.True);
            Assert.That(viewModel.CanEditProfile, Is.False);
            Assert.That(client.UpdateRequests, Is.Empty);
            Assert.That(prompt.Shown, Is.Empty);
        });
    }

    [Test]
    public async Task Load_WithUnknownRole_ShowsStaffWithoutEditableProfile()
    {
        var viewModel = CreateViewModel(
            new FakeProfileClient { ProfileResult = Profile(role: "auditor") },
            authService: CreateAuthService(SignedInAs(AppUserRole.Student)));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(ProfileState.Content));
            Assert.That(viewModel.IsStaff, Is.True);
            Assert.That(viewModel.IsStudent, Is.False);
            Assert.That(viewModel.IsLandlord, Is.False);
            Assert.That(viewModel.CanEditProfile, Is.False);
        });
    }

    [Test]
    public async Task Load_WhenApiReturnsUnauthorized_ShowsSignedOut()
    {
        var client = new FakeProfileClient
        {
            GetException = new ApiException(HttpStatusCode.Unauthorized, "Sign in required.", "unauthorized")
        };
        var viewModel = CreateViewModel(client, authService: CreateAuthService(SignedInAs(AppUserRole.Student)));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.That(viewModel.State, Is.EqualTo(ProfileState.SignedOut));
    }

    [Test]
    public async Task Load_WhenApiFails_ShowsErrorAndReportsIt()
    {
        var client = new FakeProfileClient { GetException = new HttpRequestException("API offline") };
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(
            client,
            authService: CreateAuthService(SignedInAs(AppUserRole.Student)),
            errorHandler: errorHandler);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(ProfileState.Error));
            Assert.That(viewModel.IsErrorState, Is.True);
            Assert.That(viewModel.Message, Is.Not.Empty);
            Assert.That(errorHandler.Errors, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task Save_Student_UpdatesDisplayNameAndSendsDetails()
    {
        var client = new FakeProfileClient { ProfileResult = Profile(details: StudentDetails()) };
        var prompt = new FakeAlertPrompt();
        var navigation = new FakeNavigationService();
        var authService = CreateAuthService(SignedInAs(AppUserRole.Student));
        var viewModel = CreateViewModel(client, authService: authService, prompt: prompt, navigation: navigation);
        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.FullName = "  Tên Mới  ";
        viewModel.Phone = "0912 345 678";
        viewModel.University = "  Đại học Quốc gia  ";
        viewModel.Introduction = "  Giới thiệu mới  ";
        viewModel.HasPets = true;
        await viewModel.SaveCommand.ExecuteAsync(null);

        var request = client.DetailsRequests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(client.UpdateRequests, Is.EqualTo(new[] { "Tên Mới" }));
            Assert.That(request.Phone, Is.EqualTo("0912345678"));
            Assert.That(request.University, Is.EqualTo("Đại học Quốc gia"));
            Assert.That(request.Introduction, Is.EqualTo("Giới thiệu mới"));
            Assert.That(request.HasPets, Is.True);
            Assert.That(request.DateOfBirth, Is.EqualTo(new DateTime(2003, 5, 12)));
            Assert.That(request.MoveInDate, Is.EqualTo(new DateTime(2026, 12, 20)));
            Assert.That(authService.CurrentDisplayName, Is.EqualTo("Tên Mới"));
            Assert.That(prompt.Shown, Has.Count.EqualTo(1));
            Assert.That(prompt.Shown[0].Title, Is.EqualTo("Đã lưu thay đổi"));
            Assert.That(navigation.GoBackCalls, Is.EqualTo(1));
            Assert.That(viewModel.IsSaving, Is.False);
            Assert.That(viewModel.State, Is.EqualTo(ProfileState.Content));
        });
    }

    [Test]
    public async Task Save_WithUnchangedName_SkipsDisplayNameCallButSendsDetails()
    {
        var client = new FakeProfileClient();
        var prompt = new FakeAlertPrompt();
        var navigation = new FakeNavigationService();
        var viewModel = CreateViewModel(
            client,
            authService: CreateAuthService(SignedInAs(AppUserRole.Student)),
            prompt: prompt,
            navigation: navigation);
        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Phone = "0912345678";
        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(client.UpdateRequests, Is.Empty);
            Assert.That(client.DetailsRequests.Single().Phone, Is.EqualTo("0912345678"));
            Assert.That(prompt.Shown, Has.Count.EqualTo(1));
            Assert.That(navigation.GoBackCalls, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Save_WithInvalidFullName_ShowsFieldErrorWithoutCallingClient()
    {
        var client = new FakeProfileClient();
        var prompt = new FakeAlertPrompt();
        var viewModel = CreateViewModel(
            client,
            authService: CreateAuthService(SignedInAs(AppUserRole.Student)),
            prompt: prompt);
        await viewModel.LoadCommand.ExecuteAsync(null);
        viewModel.FullName = "   ";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.FullNameError, Is.Not.Empty);
            Assert.That(viewModel.HasFullNameError, Is.True);
            Assert.That(client.UpdateRequests, Is.Empty);
            Assert.That(prompt.Shown, Is.Empty);
            Assert.That(viewModel.State, Is.EqualTo(ProfileState.Content));
        });
    }

    [Test]
    public async Task Save_WithInvalidPhone_ShowsPhoneErrorWithoutCallingClient()
    {
        var client = new FakeProfileClient();
        var viewModel = CreateViewModel(client, authService: CreateAuthService(SignedInAs(AppUserRole.Student)));
        await viewModel.LoadCommand.ExecuteAsync(null);
        viewModel.Phone = "12345";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.PhoneError, Is.Not.Empty);
            Assert.That(viewModel.HasPhoneError, Is.True);
            Assert.That(client.UpdateRequests, Is.Empty);
            Assert.That(client.DetailsRequests, Is.Empty);
        });
    }

    [Test]
    public async Task Save_WithFutureBirthDate_ShowsBirthDateErrorForStudent()
    {
        var viewModel = CreateViewModel(
            new FakeProfileClient(),
            authService: CreateAuthService(SignedInAs(AppUserRole.Student)));
        await viewModel.LoadCommand.ExecuteAsync(null);
        viewModel.DateOfBirth = DateTime.Today.AddDays(1);

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.DateOfBirthError, Is.Not.Empty);
            Assert.That(viewModel.HasDateOfBirthError, Is.True);
        });
    }

    [Test]
    public async Task Save_WhenServerRejectsDisplayName_ShowsFieldErrorWithoutSendingDetails()
    {
        var client = new FakeProfileClient
        {
            UpdateException = new ApiException(HttpStatusCode.BadRequest, "Invalid display name.", "invalid_display_name")
        };
        var navigation = new FakeNavigationService();
        var viewModel = CreateViewModel(
            client,
            authService: CreateAuthService(SignedInAs(AppUserRole.Student)),
            navigation: navigation);
        await viewModel.LoadCommand.ExecuteAsync(null);
        viewModel.FullName = "Tên Mới";
        viewModel.Phone = "0901234567";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.FullNameError, Is.Not.Empty);
            Assert.That(client.DetailsRequests, Is.Empty);
            Assert.That(navigation.GoBackCalls, Is.Zero);
            Assert.That(viewModel.IsSaving, Is.False);
        });
    }

    [Test]
    public async Task Save_WhenServerRejectsDetails_ShowsMessageWithoutNavigating()
    {
        var client = new FakeProfileClient
        {
            DetailsException = new ApiException(HttpStatusCode.BadRequest, "Invalid profile field.", "invalid_profile_field")
        };
        var navigation = new FakeNavigationService();
        var viewModel = CreateViewModel(
            client,
            authService: CreateAuthService(SignedInAs(AppUserRole.Student)),
            navigation: navigation);
        await viewModel.LoadCommand.ExecuteAsync(null);
        viewModel.Phone = "0912345678";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.Message, Does.Contain("chưa hợp lệ"));
            Assert.That(viewModel.HasMessage, Is.True);
            Assert.That(navigation.GoBackCalls, Is.Zero);
            Assert.That(viewModel.IsSaving, Is.False);
        });
    }

    [Test]
    public async Task Save_WhenUnauthorized_ShowsSessionExpiredMessage()
    {
        var client = new FakeProfileClient
        {
            UpdateException = new ApiException(HttpStatusCode.Unauthorized, "Sign in required.", "unauthorized")
        };
        var navigation = new FakeNavigationService();
        var viewModel = CreateViewModel(
            client,
            authService: CreateAuthService(SignedInAs(AppUserRole.Student)),
            navigation: navigation);
        await viewModel.LoadCommand.ExecuteAsync(null);
        viewModel.FullName = "Tên Mới";
        viewModel.Phone = "0901234567";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.Message, Does.Contain("Phiên đăng nhập"));
            Assert.That(viewModel.HasMessage, Is.True);
            Assert.That(navigation.GoBackCalls, Is.Zero);
        });
    }

    [Test]
    public async Task Save_WhenApiFails_ShowsMessageAndReportsIt()
    {
        var client = new FakeProfileClient { UpdateException = new HttpRequestException("API offline") };
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(
            client,
            authService: CreateAuthService(SignedInAs(AppUserRole.Student)),
            errorHandler: errorHandler);
        await viewModel.LoadCommand.ExecuteAsync(null);
        viewModel.FullName = "Tên Mới";
        viewModel.Phone = "0901234567";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.Message, Is.Not.Empty);
            Assert.That(errorHandler.Errors, Has.Count.EqualTo(1));
            Assert.That(viewModel.IsSaving, Is.False);
        });
    }

    [Test]
    public async Task Save_Landlord_SendsBusinessFieldsOnly()
    {
        var client = new FakeProfileClient { ProfileResult = Profile("Chủ Trọ", "landlord") };
        var viewModel = CreateViewModel(
            client,
            authService: CreateAuthService(SignedInAs(AppUserRole.Landlord)),
            prompt: new FakeAlertPrompt(),
            navigation: new FakeNavigationService());
        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.BusinessName = "Nhà trọ Mới";
        viewModel.Phone = "0987.654.321";
        await viewModel.SaveCommand.ExecuteAsync(null);

        var request = client.DetailsRequests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(client.UpdateRequests, Is.Empty);
            Assert.That(request.Phone, Is.EqualTo("0987654321"));
            Assert.That(request.BusinessName, Is.EqualTo("Nhà trọ Mới"));
            Assert.That(request.ContactAddress, Is.Empty);
            Assert.That(request.Introduction, Is.Empty);
            Assert.That(request.University, Is.Null);
            Assert.That(request.DateOfBirth, Is.Null);
            Assert.That(request.HasPets, Is.False);
        });
    }

    [Test]
    public async Task Save_WithoutStoredDates_SendsNullDates()
    {
        var details = StudentDetails() with { DateOfBirth = null, MoveInDate = null };
        var client = new FakeProfileClient { ProfileResult = Profile(details: details) };
        var viewModel = CreateViewModel(
            client,
            authService: CreateAuthService(SignedInAs(AppUserRole.Student)),
            prompt: new FakeAlertPrompt(),
            navigation: new FakeNavigationService());
        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Phone = "0912345678";
        await viewModel.SaveCommand.ExecuteAsync(null);

        var request = client.DetailsRequests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(request.DateOfBirth, Is.Null);
            Assert.That(request.MoveInDate, Is.Null);
        });
    }

    [Test]
    public async Task Save_AfterEditingDates_SendsSelectedDates()
    {
        var details = StudentDetails() with { DateOfBirth = null, MoveInDate = null };
        var client = new FakeProfileClient { ProfileResult = Profile(details: details) };
        var viewModel = CreateViewModel(
            client,
            authService: CreateAuthService(SignedInAs(AppUserRole.Student)),
            prompt: new FakeAlertPrompt(),
            navigation: new FakeNavigationService());
        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.DateOfBirth = new DateTime(2004, 1, 2);
        viewModel.MoveInDate = new DateTime(2027, 2, 3);
        await viewModel.SaveCommand.ExecuteAsync(null);

        var request = client.DetailsRequests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(request.DateOfBirth, Is.EqualTo(new DateTime(2004, 1, 2)));
            Assert.That(request.MoveInDate, Is.EqualTo(new DateTime(2027, 2, 3)));
        });
    }

    [Test]
    public async Task PickAvatar_WithSelection_SetsPathAndPersistsOnSave()
    {
        var picker = new FakeAvatarPicker { ResultPath = "/data/avatars/minh.jpg" };
        var store = new InMemoryProfileDetailsStore();
        var viewModel = CreateViewModel(
            new FakeProfileClient(),
            authService: CreateAuthService(SignedInAs(AppUserRole.Student)),
            store: store,
            prompt: new FakeAlertPrompt(),
            navigation: new FakeNavigationService(),
            avatarPicker: picker);
        await viewModel.LoadCommand.ExecuteAsync(null);

        await viewModel.PickAvatarCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(picker.LastUserId, Is.EqualTo(UserId));
            Assert.That(viewModel.AvatarPath, Is.EqualTo("/data/avatars/minh.jpg"));
            Assert.That(viewModel.HasAvatar, Is.True);
        });

        viewModel.Phone = "0901234567";
        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.That(store.GetAvatarPath(UserId), Is.EqualTo("/data/avatars/minh.jpg"));
    }

    [Test]
    public async Task PickAvatar_WhenPickerFails_ShowsMessageAndReportsIt()
    {
        var picker = new FakeAvatarPicker { Exception = new InvalidOperationException("Picker offline") };
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(
            new FakeProfileClient(),
            authService: CreateAuthService(SignedInAs(AppUserRole.Student)),
            errorHandler: errorHandler,
            avatarPicker: picker);
        await viewModel.LoadCommand.ExecuteAsync(null);

        await viewModel.PickAvatarCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.Message, Is.Not.Empty);
            Assert.That(viewModel.AvatarPath, Is.Empty);
            Assert.That(errorHandler.Errors, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task EditingField_ClearsItsValidationError()
    {
        var viewModel = CreateViewModel(
            new FakeProfileClient(),
            authService: CreateAuthService(SignedInAs(AppUserRole.Student)));
        await viewModel.LoadCommand.ExecuteAsync(null);
        viewModel.FullName = "   ";
        viewModel.Phone = "123";
        viewModel.DateOfBirth = DateTime.Today.AddDays(1);
        await viewModel.SaveCommand.ExecuteAsync(null);
        Assert.That(viewModel.HasFullNameError && viewModel.HasPhoneError && viewModel.HasDateOfBirthError, Is.True);

        viewModel.FullName = "Tên Mới";
        viewModel.Phone = "0901234567";
        viewModel.DateOfBirth = new DateTime(2003, 5, 12);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.HasFullNameError, Is.False);
            Assert.That(viewModel.HasPhoneError, Is.False);
            Assert.That(viewModel.HasDateOfBirthError, Is.False);
        });
    }

    [Test]
    public async Task Cancel_NavigatesBack()
    {
        var navigation = new FakeNavigationService();
        var viewModel = CreateViewModel(
            new FakeProfileClient(),
            authService: CreateAuthService(SignedInAs(AppUserRole.Student)),
            navigation: navigation);

        await viewModel.CancelCommand.ExecuteAsync(null);

        Assert.That(navigation.GoBackCalls, Is.EqualTo(1));
    }

    [Test]
    public void Cancel_WhileSaving_IsDisabled()
    {
        var viewModel = CreateViewModel(new FakeProfileClient());

        viewModel.IsSaving = true;
        Assert.That(viewModel.CancelCommand.CanExecute(null), Is.False);

        viewModel.IsSaving = false;
        Assert.That(viewModel.CancelCommand.CanExecute(null), Is.True);
    }

    private static EditProfileViewModel CreateViewModel(
        FakeProfileClient client,
        FakeTokenStore? tokenStore = null,
        AuthService? authService = null,
        InMemoryProfileDetailsStore? store = null,
        FakeAlertPrompt? prompt = null,
        FakeNavigationService? navigation = null,
        FakeErrorHandler? errorHandler = null,
        FakeAvatarPicker? avatarPicker = null)
        => new(
            client,
            authService ?? CreateAuthService(tokenStore ?? new FakeTokenStore()),
            navigation ?? new FakeNavigationService(),
            prompt ?? new FakeAlertPrompt(),
            errorHandler ?? new FakeErrorHandler(),
            store ?? new InMemoryProfileDetailsStore(),
            avatarPicker ?? new FakeAvatarPicker());

    private static AuthService CreateAuthService(FakeTokenStore tokenStore)
        => new(null!, tokenStore);

    private static FakeTokenStore SignedInAs(AppUserRole role)
        => new() { AccessToken = "test-token", Role = role };

    private static UserProfileDto Profile(
        string displayName = "Minh Anh",
        string role = "student",
        string email = "minh@example.test",
        UserProfileDetailsDto? details = null)
        => new(UserId, email, displayName, role, CreatedAt, details);

    private static UserProfileDetailsDto StudentDetails() => new(
        Phone: "0901234567",
        DateOfBirth: new DateTime(2003, 5, 12),
        Gender: "Nam",
        University: "Đại học Bách khoa TP.HCM",
        Major: "Khoa học máy tính",
        AcademicYear: "Năm 3",
        Budget: "3 – 5 triệu/tháng",
        PreferredLocation: "Quận 10, TP.HCM",
        RoomType: "Phòng trọ",
        MoveInDate: new DateTime(2026, 12, 20),
        RentalDuration: "6 tháng",
        Occupants: "1 người",
        GenderPreference: "Không yêu cầu",
        HasPets: true,
        IsSmoker: false,
        Introduction: "Sinh viên năm 3.",
        BusinessName: string.Empty,
        ContactAddress: string.Empty);

    private static UserProfileDetailsDto LandlordDetails() => new(
        Phone: "0987654321",
        DateOfBirth: null,
        Gender: string.Empty,
        University: string.Empty,
        Major: string.Empty,
        AcademicYear: string.Empty,
        Budget: string.Empty,
        PreferredLocation: string.Empty,
        RoomType: string.Empty,
        MoveInDate: null,
        RentalDuration: string.Empty,
        Occupants: string.Empty,
        GenderPreference: string.Empty,
        HasPets: false,
        IsSmoker: false,
        Introduction: "Chuyên cho thuê phòng trọ.",
        BusinessName: "Nhà trọ Bình An",
        ContactAddress: "12 Hòa Hảo, Quận 10, TP.HCM");

    private sealed class FakeProfileClient : IProfileClient
    {
        public UserProfileDto ProfileResult { get; set; } = Profile();

        public Exception? GetException { get; set; }

        public Exception? UpdateException { get; set; }

        public Exception? DetailsException { get; set; }

        public int GetCalls { get; private set; }

        public List<string> UpdateRequests { get; } = [];

        public List<UpdateUserProfileDetailsRequest> DetailsRequests { get; } = [];

        public Task<UserProfileDto> GetProfileAsync(CancellationToken cancellationToken = default)
        {
            GetCalls++;

            return GetException is { } exception
                ? Task.FromException<UserProfileDto>(exception)
                : Task.FromResult(ProfileResult);
        }

        public Task<UserProfileDto> UpdateDisplayNameAsync(
            string displayName,
            CancellationToken cancellationToken = default)
        {
            UpdateRequests.Add(displayName);

            if (UpdateException is { } exception)
            {
                return Task.FromException<UserProfileDto>(exception);
            }

            ProfileResult = ProfileResult with { DisplayName = displayName };
            return Task.FromResult(ProfileResult);
        }

        public Task<UserProfileDto> UpdateProfileDetailsAsync(
            UpdateUserProfileDetailsRequest request,
            CancellationToken cancellationToken = default)
        {
            DetailsRequests.Add(request);

            return DetailsException is { } exception
                ? Task.FromException<UserProfileDto>(exception)
                : Task.FromResult(ProfileResult);
        }
    }

    private sealed class FakeAvatarPicker : IAvatarPicker
    {
        public string? ResultPath { get; set; }

        public Exception? Exception { get; set; }

        public Guid? LastUserId { get; private set; }

        public Task<string?> PickAvatarAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            LastUserId = userId;
            return Exception is { } exception
                ? Task.FromException<string?>(exception)
                : Task.FromResult(ResultPath);
        }
    }

    private sealed class FakeErrorHandler : IErrorHandler
    {
        public List<Exception> Errors { get; } = [];

        public void HandleError(Exception ex) => Errors.Add(ex);
    }

    private sealed class FakeTokenStore : ITokenStore
    {
        public string? AccessToken { get; set; }

        public AppUserRole? Role { get; set; }

        public Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(AccessToken);

        public Task<AppUserRole?> GetRoleAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(Role);

        public Task SaveAsync(
            string accessToken,
            DateTime expiresAt,
            AppUserRole role,
            CancellationToken cancellationToken = default)
        {
            AccessToken = accessToken;
            Role = role;
            return Task.CompletedTask;
        }

        public Task ClearAsync(CancellationToken cancellationToken = default)
        {
            AccessToken = null;
            Role = null;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAlertPrompt : IAlertPrompt
    {
        public List<(string Title, string Message)> Shown { get; } = [];

        public Task ShowAsync(
            string title,
            string message,
            string dismissText = "OK",
            CancellationToken cancellationToken = default)
        {
            Shown.Add((title, message));
            return Task.CompletedTask;
        }

        public Task<bool> ConfirmAsync(
            string title,
            string message,
            string acceptText,
            string cancelText,
            CancellationToken cancellationToken = default)
            => Task.FromResult(true);
    }

    private sealed class FakeNavigationService : INavigationService
    {
        public int GoBackCalls { get; private set; }

        public Task GoBackAsync()
        {
            GoBackCalls++;
            return Task.CompletedTask;
        }

        public Task GoToRoomDetailAsync(Guid listingId)
            => throw new NotSupportedException("The edit profile screen does not open room details.");

        public Task GoToLoginAsync()
            => throw new NotSupportedException("The edit profile screen does not open login.");

        public Task GoToRegisterAsync()
            => throw new NotSupportedException("The edit profile screen does not open registration.");

        public Task GoToRoleRootAsync(AppUserRole? role)
            => throw new NotSupportedException("The edit profile screen does not reset the root.");

        public Task GoToListingEditorAsync(Guid? listingId = null)
            => throw new NotSupportedException("The edit profile screen does not open the listing editor.");

        public Task GoToDirectionsAsync(
            double destinationLat,
            double destinationLng,
            double? originLat,
            double? originLng)
            => throw new NotSupportedException("The edit profile screen does not open directions.");

        public Task GoToComparisonAsync()
            => throw new NotSupportedException("The edit profile screen does not open comparison.");
    }
}
