using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Pages.Controls.RoomDetail.Models;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Addresses;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Campuses;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Listings.Core;
using RoomToRentRadar.Services.Maps.Core;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadarUnitTests.Fixtures.Images;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>
/// T08.12 / US08 — direct-publish copy, live language switch, publish flow and AC-09 safety
/// regression for <see cref="ListingEditorPageModel"/> (UC-30, ADR-011, BR-AUTH-03).
/// </summary>
[TestFixture]
public sealed class ListingEditorDirectPublishTests
{
    private static readonly DateTime FixedUtcNow = new(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc);

    private static readonly ExpectedCopy EnglishCopy = new(
        Submit: "Publish listing",
        Submitting: "Publishing…",
        HeaderReview: "Review your listing",
        HeaderSubmitted: "Listing published",
        Hint: "Your listing will be published immediately once you confirm.",
        Status: "Ready to publish",
        SuccessTitle: "Listing published",
        SuccessMessage: "Your listing is now live. Manage it in My listings.",
        Unverified: "You can prepare the form, but photo uploads and publishing unlock after our team verifies your account.");

    private static readonly ExpectedCopy VietnameseCopy = new(
        Submit: "Đăng tin",
        Submitting: "Đang đăng tin…",
        HeaderReview: "Xem lại tin đăng",
        HeaderSubmitted: "Đã đăng tin",
        Hint: "Tin của bạn sẽ được đăng công khai ngay sau khi xác nhận.",
        Status: "Sẵn sàng đăng tin",
        SuccessTitle: "Đăng tin thành công",
        SuccessMessage: "Tin của bạn đã được hiển thị công khai. Quản lý tin trong mục Tin đăng của tôi.",
        Unverified: "Bạn có thể chuẩn bị nội dung, nhưng chỉ tải ảnh và đăng tin được sau khi tài khoản được xác minh.");

    private static readonly string[] LegacyReviewPhrases =
    [
        "24 hours",
        "24 giờ",
        "pending review",
        "Submit for review",
        "Gửi duyệt",
        "gửi duyệt",
        "chờ duyệt"
    ];

    private IMyListingGateway _gateway = null!;
    private ISessionStore _sessionStore = null!;
    private IListingPhotoPickerService _photoPicker = null!;
    private ICampusSelectionService _campusSelection = null!;
    private INavigationService _navigation = null!;
    private IAddressCatalogGateway _addressCatalog = null!;
    private FileListingDraftStore _draftStore = null!;
    private FixedTimeProvider _time = null!;
    private ListingEditorPageModel _sut = null!;
    private string _root = null!;
    private string _pickRoot = null!;
    private List<PickedPhotoFile> _pickedFiles = null!;
    private int _uploadCounter;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));

        _root = Path.Combine(Path.GetTempPath(), "rtrr-listing-direct-publish", Guid.NewGuid().ToString("N"));
        _pickRoot = Path.Combine(_root, "picks");
        Directory.CreateDirectory(_pickRoot);
        _draftStore = new FileListingDraftStore(_root);
        _time = new FixedTimeProvider { UtcNowValue = FixedUtcNow };
        _pickedFiles = [];
        _uploadCounter = 0;

        _gateway = Substitute.For<IMyListingGateway>();
        _sessionStore = Substitute.For<ISessionStore>();
        _photoPicker = Substitute.For<IListingPhotoPickerService>();
        _campusSelection = Substitute.For<ICampusSelectionService>();
        _navigation = Substitute.For<INavigationService>();
        _addressCatalog = Substitute.For<IAddressCatalogGateway>();
        _addressCatalog.ListProvincesAsync(true, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AddressProvinceDto>>(
                [new AddressProvinceDto("19", "Thái Nguyên", "Thái Nguyên", "Province", true, true, 0)]));
        _addressCatalog.ListWardsAsync("19", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AddressWardDto>>(
                [new AddressWardDto("W1", "19", "Tân Thịnh", "Ward", true, 0)]));

        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(true);
        _sessionStore.GetCachedUserProfileAsync(Arg.Any<CancellationToken>()).Returns(CreateProfile());
        _campusSelection.SelectedCampusId.Returns("ICTU");
        _campusSelection.GetCampusesAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(
        [
            new CampusDto("ICTU", "Trường Đại học Công nghệ Thông tin và Truyền thông", "ICTU", 21.5851, 105.8066, true)
        ]);
        _photoPicker.PickPhotosAsync(Arg.Any<CancellationToken>()).Returns(_ => _pickedFiles.ToList());
        _gateway.UploadPhotoAsync(
                Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<PhotoKind>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _uploadCounter++;
                return new PhotoUploadDto(
                    $"photo-{_uploadCounter}", call.ArgAt<PhotoKind>(3), "thumb", "medium", 1200, 800, 1024);
            });

        _sut = CreateSut();
    }

    [TearDown]
    public void TearDown()
    {
        _sut.Dispose();
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));

        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (IOException)
        {
            // A locked temp file must not fail the suite.
        }
    }

    [Test]
    public async Task ReviewAndSubmittedCopy_EnglishAndVietnamese_UseDirectPublishWording()
    {
        StubCreateListingReturnsDirectPublish("room-1");
        await _sut.InitializeAsync();
        await ReachReviewAsync();

        AssertCopy(EnglishCopy, ListingEditorStep.Review);
        _sut.IsSubmitting = true;
        Assert.That(_sut.SubmitButtonText, Is.EqualTo(EnglishCopy.Submitting));
        AssertNoLegacyReviewPhrases([_sut.SubmitButtonText]);
        _sut.IsSubmitting = false;

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        AssertCopy(VietnameseCopy, ListingEditorStep.Review);
        _sut.IsSubmitting = true;
        Assert.That(_sut.SubmitButtonText, Is.EqualTo(VietnameseCopy.Submitting));
        AssertNoLegacyReviewPhrases([_sut.SubmitButtonText]);
        _sut.IsSubmitting = false;

        await _sut.SubmitCommand.ExecuteAsync(null);
        Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Submitted));
        AssertCopy(VietnameseCopy, ListingEditorStep.Submitted);

        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
        AssertCopy(EnglishCopy, ListingEditorStep.Submitted);

        var englishSubmitFailed = AppResources.GetString("ListingEditor_Err_SubmitFailed", new CultureInfo("en-US"));
        var vietnameseSubmitFailed = AppResources.GetString("ListingEditor_Err_SubmitFailed", new CultureInfo("vi-VN"));
        Assert.Multiple(() =>
        {
            Assert.That(englishSubmitFailed, Is.EqualTo("Could not publish the listing. Please try again."));
            Assert.That(vietnameseSubmitFailed, Is.EqualTo("Không đăng được tin. Vui lòng thử lại."));
        });
        AssertNoLegacyReviewPhrases([englishSubmitFailed, vietnameseSubmitFailed]);
    }

    [Test]
    public async Task CultureSwitch_AtReviewAndSubmitted_UpdatesLabelsAndRaisesPropertyChangedOnSameInstance()
    {
        StubCreateListingReturnsDirectPublish("room-1");
        await _sut.InitializeAsync();
        await ReachReviewAsync();
        var changed = new List<string?>();
        _sut.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        changed.Clear();
        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        AssertAllPropertiesInvalidated(changed);
        AssertCultureLabels(EnglishCopy, VietnameseCopy, ListingEditorStep.Review);

        changed.Clear();
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
        AssertAllPropertiesInvalidated(changed);
        AssertCultureLabels(VietnameseCopy, EnglishCopy, ListingEditorStep.Review);

        await _sut.SubmitCommand.ExecuteAsync(null);
        Assert.That(_sut.IsSubmitted, Is.True);

        changed.Clear();
        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        AssertAllPropertiesInvalidated(changed);
        AssertCultureLabels(EnglishCopy, VietnameseCopy, ListingEditorStep.Submitted);

        changed.Clear();
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
        AssertAllPropertiesInvalidated(changed);
        AssertCultureLabels(VietnameseCopy, EnglishCopy, ListingEditorStep.Submitted);
    }

    [Test]
    public void SessionExpiredCopy_UsesPublishWordingInEnglishAndVietnamese()
    {
        var english = AppResources.GetString("ListingEditor_Err_SessionExpired", new CultureInfo("en-US"));
        var vietnamese = AppResources.GetString("ListingEditor_Err_SessionExpired", new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(english, Does.Contain("publish"));
            Assert.That(english, Does.Not.Contain("submit").IgnoreCase);
            Assert.That(vietnamese, Does.Contain("đăng tin"));
            Assert.That(vietnamese, Does.Not.Contain("để gửi"));
        });
    }

    [Test]
    public async Task Submit_VerifiedLandlord_PublishesDirectlyAsAvailableAndNavigatesToMyListings()
    {
        UpsertListingRequest? captured = null;
        _gateway.CreateListingAsync(Arg.Any<UpsertListingRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                captured = call.Arg<UpsertListingRequest>();
                return CreateDirectPublishDetail("room-direct", captured);
            });

        await _sut.InitializeAsync();
        await ReachReviewAsync();

        Assert.That(_sut.CanSubmit, Is.True);
        await _sut.SubmitCommand.ExecuteAsync(null);

        var draftAfterSubmit = await _draftStore.LoadAsync("user-1");
        Assert.Multiple(() =>
        {
            Assert.That(captured, Is.Not.Null);
            Assert.That(captured!.Title, Is.EqualTo("Phòng sạch gần ICTU"));
            Assert.That(_sut.IsSubmitted, Is.True);
            Assert.That(_sut.IsSubmittedStep, Is.True);
            Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Submitted));
            Assert.That(_sut.SubmittedListingId, Is.EqualTo("room-direct"));
            Assert.That(_sut.SubmittedListingTitle, Is.EqualTo("Phòng sạch gần ICTU"));
            Assert.That(_sut.HasSubmitError, Is.False);
            Assert.That(_sut.HeaderTitleText, Is.EqualTo(EnglishCopy.HeaderSubmitted));
            Assert.That(_sut.SuccessTitleText, Is.EqualTo(EnglishCopy.SuccessTitle));
            Assert.That(_sut.SuccessMessageText, Is.EqualTo(EnglishCopy.SuccessMessage));
            Assert.That(draftAfterSubmit, Is.Null);
        });
        await _gateway.Received(1).CreateListingAsync(Arg.Any<UpsertListingRequest>(), Arg.Any<CancellationToken>());

        await _sut.DoneCommand.ExecuteAsync(null);
        await _navigation.Received(1).GoToTabAsync(AppRoutes.MyListings);
    }

    [Test]
    public async Task Initialize_UnverifiedLandlord_ShowsAccountVerificationMessageAndBlocksPublishing()
    {
        _sessionStore.GetCachedUserProfileAsync(Arg.Any<CancellationToken>())
            .Returns(CreateProfile(isVerified: false));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.AccessState, Is.EqualTo(ListingEditorAccessState.UnverifiedLandlord));
            Assert.That(_sut.IsUnverifiedLandlord, Is.True);
            Assert.That(_sut.IsWizardVisible, Is.True);
            Assert.That(_sut.CanUpload, Is.False);
            Assert.That(_sut.UnverifiedMessageText, Is.EqualTo(EnglishCopy.Unverified));
            Assert.That(_sut.UnverifiedMessageText, Does.Contain("verifies your account"));
        });
        AssertNoLegacyReviewPhrases(
        [
            _sut.SubmitText,
            _sut.SubmitButtonText,
            _sut.ReviewSubmitHintText,
            _sut.ReviewPublishStatusText,
            _sut.SuccessTitleText,
            _sut.SuccessMessageText,
            _sut.UnverifiedMessageText
        ]);

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        Assert.Multiple(() =>
        {
            Assert.That(_sut.UnverifiedMessageText, Is.EqualTo(VietnameseCopy.Unverified));
            Assert.That(_sut.UnverifiedMessageText, Does.Contain("tài khoản được xác minh"));
        });
        AssertNoLegacyReviewPhrases([_sut.UnverifiedMessageText]);

        await _sut.PickPhotosCommand.ExecuteAsync(null);
        await _photoPicker.DidNotReceive().PickPhotosAsync(Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Submit_ServerReturnsLandlordNotApproved_KeepsDraftAndShowsLocalizedAccountError()
    {
        await _sut.InitializeAsync();
        await ReachReviewAsync();
        _gateway.CreateListingAsync(Arg.Any<UpsertListingRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MyListingDetailDto>(
                new ApiException("forbidden", HttpStatusCode.Forbidden, ProblemCodes.LandlordNotApproved)));

        await _sut.SubmitCommand.ExecuteAsync(null);

        var draft = await _draftStore.LoadAsync("user-1");
        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsSubmitted, Is.False);
            Assert.That(_sut.IsSubmittedStep, Is.False);
            Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Review));
            Assert.That(_sut.AccessState, Is.EqualTo(ListingEditorAccessState.UnverifiedLandlord));
            Assert.That(_sut.CanUpload, Is.False);
            Assert.That(_sut.SubmitErrorMessage, Is.EqualTo(AppResources.GetString("Error_LANDLORD_NOT_APPROVED")));
            Assert.That(_sut.SubmitErrorMessage, Is.EqualTo("Landlord account is pending approval."));
            Assert.That(_sut.HeaderTitleText, Is.EqualTo(EnglishCopy.HeaderReview));
            Assert.That(draft, Is.Not.Null);
            Assert.That(draft!.Form.TitleText, Is.EqualTo("Phòng sạch gần ICTU"));
        });

        // The 403 message is the account-verification error; editor copy must not promise listing review.
        AssertNoLegacyReviewPhrases(
        [
            _sut.SubmitText,
            _sut.SubmitButtonText,
            _sut.HeaderTitleText,
            _sut.ReviewSubmitHintText,
            _sut.ReviewPublishStatusText,
            _sut.SuccessTitleText,
            _sut.SuccessMessageText,
            _sut.UnverifiedMessageText
        ]);

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        Assert.Multiple(() =>
        {
            Assert.That(_sut.SubmitErrorMessage, Is.EqualTo(AppResources.GetString("Error_LANDLORD_NOT_APPROVED")));
            Assert.That(_sut.SubmitErrorMessage, Is.EqualTo("Tài khoản chủ trọ đang chờ duyệt."));
        });
    }

    [Test]
    public async Task Submit_NetworkError_KeepsDraftThenReusesEarlierCreatedListingOnRetry()
    {
        await _sut.InitializeAsync();
        await ReachReviewAsync();
        _gateway.CreateListingAsync(Arg.Any<UpsertListingRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MyListingDetailDto>(
                new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError)));

        await _sut.SubmitCommand.ExecuteAsync(null);

        var draftAfterNetworkError = await _draftStore.LoadAsync("user-1");
        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsSubmitted, Is.False);
            Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Review));
            Assert.That(_sut.HeaderTitleText, Is.EqualTo(EnglishCopy.HeaderReview));
            Assert.That(_sut.SubmitErrorMessage, Is.EqualTo("No internet connection. Your draft is safe; please try again."));
            Assert.That(_sut.HasSubmitError, Is.True);
            Assert.That(draftAfterNetworkError, Is.Not.Null);
        });
        await _gateway.Received(1).CreateListingAsync(Arg.Any<UpsertListingRequest>(), Arg.Any<CancellationToken>());

        _gateway.ListMyListingsAsync(ListingStatus.Available, 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedMyListings(
                [
                    new MyListingSummaryDto(
                        "room-old", "Phòng sạch gần ICTU", ListingStatus.Available, null, false, true,
                        null, 2_500_000, FixedUtcNow.AddMinutes(-5), FixedUtcNow.AddSeconds(-1)),
                    new MyListingSummaryDto(
                        "room-other", "Phòng khác", ListingStatus.Available, null, false, true,
                        null, 2_000_000, FixedUtcNow.AddMinutes(1), FixedUtcNow.AddMinutes(1)),
                    new MyListingSummaryDto(
                        "room-existing", "Phòng sạch gần ICTU", ListingStatus.Available, null, false, true,
                        null, 2_500_000, FixedUtcNow.AddMinutes(1), FixedUtcNow.AddMinutes(1))
                ],
                3, 1, 20, new Dictionary<ListingStatus, int>()));

        await _sut.SubmitCommand.ExecuteAsync(null);

        await _gateway.Received(1).ListMyListingsAsync(ListingStatus.Available, 1, 20, Arg.Any<CancellationToken>());
        await _gateway.Received(1).CreateListingAsync(Arg.Any<UpsertListingRequest>(), Arg.Any<CancellationToken>());
        var draftAfterRetry = await _draftStore.LoadAsync("user-1");
        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsSubmitted, Is.True);
            Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Submitted));
            Assert.That(_sut.SubmittedListingId, Is.EqualTo("room-existing"));
            Assert.That(_sut.SubmittedListingTitle, Is.EqualTo("Phòng sạch gần ICTU"));
            Assert.That(_sut.SubmitErrorMessage, Is.Empty);
            Assert.That(draftAfterRetry, Is.Null);
        });
    }

    [Test]
    public void SafetyChecklist_DirectPublishWithUnverifiedSafety_StaysUnverifiedInEnglishAndVietnamese()
    {
        // ADR-011 / AC-09: a directly published listing keeps IsSafetyVerified = false, so landlord-declared criteria stay unverified.
        var unverifiedSafety = new SafetyDto(
            Score: 2,
            IsVerified: false,
            Features: [SafetyFeature.Cctv, SafetyFeature.FireSafety]);

        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
        var (englishScore, englishItems) = RoomDetailSectionMapper.BuildSafetyChecklist(unverifiedSafety);
        var englishCompare = AppResources.GetString("Compare_SafetyUnverified");

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        var (vietnameseScore, vietnameseItems) = RoomDetailSectionMapper.BuildSafetyChecklist(unverifiedSafety);
        var vietnameseCompare = AppResources.GetString("Compare_SafetyUnverified");

        Assert.Multiple(() =>
        {
            Assert.That(englishScore, Is.EqualTo("2/5 · Unverified"));
            Assert.That(vietnameseScore, Is.EqualTo("2/5 · Chưa xác minh"));
            Assert.That(englishCompare, Is.EqualTo("Unverified"));
            Assert.That(vietnameseCompare, Is.EqualTo("Chưa xác minh"));
            Assert.That(englishItems, Has.Count.EqualTo(5));
            Assert.That(vietnameseItems, Has.Count.EqualTo(5));
            Assert.That(
                englishItems.Single(item => item.Feature == SafetyFeature.Cctv).Description,
                Is.EqualTo("CCTV at the entrance"));
            Assert.That(
                vietnameseItems.Single(item => item.Feature == SafetyFeature.Cctv).Description,
                Is.EqualTo("Camera giám sát tại lối vào"));
            Assert.That(englishItems.Single(item => item.Feature == SafetyFeature.FireSafety).IsVerified, Is.True);
            Assert.That(vietnameseItems.Single(item => item.Feature == SafetyFeature.FireSafety).IsVerified, Is.True);
        });
    }

    // ----- Helpers ----------------------------------------------------------------------------------

    private void AssertCopy(ExpectedCopy copy, ListingEditorStep step)
    {
        Assert.Multiple(() =>
        {
            Assert.That(_sut.SubmitText, Is.EqualTo(copy.Submit));
            Assert.That(_sut.SubmitButtonText, Is.EqualTo(copy.Submit));
            Assert.That(_sut.ReviewSubmitHintText, Is.EqualTo(copy.Hint));
            Assert.That(_sut.ReviewPublishStatusText, Is.EqualTo(copy.Status));
            Assert.That(_sut.SuccessTitleText, Is.EqualTo(copy.SuccessTitle));
            Assert.That(_sut.SuccessMessageText, Is.EqualTo(copy.SuccessMessage));
            Assert.That(_sut.UnverifiedMessageText, Is.EqualTo(copy.Unverified));
            Assert.That(
                _sut.HeaderTitleText,
                Is.EqualTo(step == ListingEditorStep.Review ? copy.HeaderReview : copy.HeaderSubmitted));
        });
        AssertNoLegacyReviewPhrases(
        [
            _sut.SubmitText,
            _sut.SubmitButtonText,
            _sut.HeaderTitleText,
            _sut.ReviewSubmitHintText,
            _sut.ReviewPublishStatusText,
            _sut.SuccessTitleText,
            _sut.SuccessMessageText,
            _sut.UnverifiedMessageText
        ]);
    }

    private void AssertCultureLabels(ExpectedCopy before, ExpectedCopy after, ListingEditorStep step)
    {
        var beforeHeader = step == ListingEditorStep.Review ? before.HeaderReview : before.HeaderSubmitted;
        var afterHeader = step == ListingEditorStep.Review ? after.HeaderReview : after.HeaderSubmitted;
        Assert.That(beforeHeader, Is.Not.EqualTo(afterHeader));
        Assert.Multiple(() =>
        {
            Assert.That(_sut.ReviewPublishStatusText, Is.EqualTo(after.Status));
            Assert.That(_sut.SubmitText, Is.EqualTo(after.Submit));
            Assert.That(_sut.SubmitButtonText, Is.EqualTo(after.Submit));
            Assert.That(_sut.HeaderTitleText, Is.EqualTo(afterHeader));
            Assert.That(_sut.ReviewSubmitHintText, Is.EqualTo(after.Hint));
            Assert.That(_sut.SuccessTitleText, Is.EqualTo(after.SuccessTitle));
            Assert.That(_sut.SuccessMessageText, Is.EqualTo(after.SuccessMessage));
        });
    }

    private static void AssertAllPropertiesInvalidated(IReadOnlyCollection<string?> changedPropertyNames)
    {
        Assert.That(changedPropertyNames, Is.Not.Empty, "A culture switch must raise PropertyChanged.");
        Assert.That(changedPropertyNames.Any(string.IsNullOrEmpty), Is.True,
            "OnPropertyChanged(string.Empty) invalidates all localized bindings at once.");
    }

    private static void AssertNoLegacyReviewPhrases(IEnumerable<string> texts)
    {
        foreach (var text in texts)
        {
            foreach (var phrase in LegacyReviewPhrases)
            {
                Assert.That(text, Does.Not.Contain(phrase).IgnoreCase,
                    $"Direct-publish copy must not mention '{phrase}'.");
            }
        }
    }

    private ListingEditorPageModel CreateSut() =>
        new(_gateway, _sessionStore, _draftStore, _photoPicker, _campusSelection, _navigation, _addressCatalog, _time);

    private static UserProfileDto CreateProfile(string role = "Landlord", bool isVerified = true) => new(
        "user-1", "landlord@ictu.edu.vn", "Nguyễn Văn Chủ Trọ", role, "Password", null, null, isVerified,
        new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

    private static MyListingDetailDto CreateDirectPublishDetail(string id, UpsertListingRequest request) => new(
        Id: id,
        Status: ListingStatus.Available,
        StatusReason: null,
        NeedsReReview: false,
        IsVerified: true,
        IsSafetyVerified: false,
        Version: 1,
        Listing: request,
        Photos: [],
        HouseRules: null,
        PublishedAtUtc: FixedUtcNow,
        LastUpdatedAtUtc: FixedUtcNow,
        CreatedAtUtc: FixedUtcNow);

    private void StubCreateListingReturnsDirectPublish(string id) =>
        _gateway.CreateListingAsync(Arg.Any<UpsertListingRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => CreateDirectPublishDetail(id, call.Arg<UpsertListingRequest>()));

    private PickedPhotoFile CreatePickedPhoto(
        string fileName, int width = 1200, int height = 800, string contentType = "image/jpeg")
    {
        var path = Path.Combine(_pickRoot, $"{Guid.NewGuid():N}-{fileName}");
        var bytes = contentType == "image/png"
            ? ImageFixtures.Png(width, height)
            : ImageFixtures.Jpeg(width, height);
        File.WriteAllBytes(path, bytes);
        return new PickedPhotoFile(path, fileName, contentType, bytes.LongLength, width, height);
    }

    private async Task PickPhotosAsync(int count)
    {
        _pickedFiles.AddRange(Enumerable.Range(0, count).Select(index => CreatePickedPhoto($"photo-{index}.jpg")));
        await _sut.PickPhotosCommand.ExecuteAsync(null);
        await _sut.WaitForUploadsAsync();
    }

    private async Task ReachReviewAsync()
    {
        await PickPhotosAsync(3);
        await _sut.ContinueCommand.ExecuteAsync(null);

        _sut.TitleText = "Phòng sạch gần ICTU";
        _sut.DescriptionText = "Có ban công và chỗ để xe.";
        _sut.SelectedRoomType = RoomType.BoardingRoom;
        _sut.SelectedFurnishing = Furnishing.Basic;
        _sut.RentText = "2500000";
        _sut.DepositText = "2500000";
        _sut.AreaText = "25";
        _sut.MaxOccupants = 2;
        await _sut.ContinueCommand.ExecuteAsync(null);

        _sut.AddressLine = "12 Chu Văn An";
        await SelectAddressAsync(_sut.OpenProvincePickerCommand, "19");
        await SelectAddressAsync(_sut.OpenWardPickerCommand, "W1");
        _sut.TapMapCommand.Execute(new MapTap(new GeoPoint(21.5851, 105.8066), 50));
        _sut.ConfirmPinCommand.Execute(null);
        await _sut.ContinueCommand.ExecuteAsync(null);

        _sut.ElectricityText = "3500";
        _sut.WaterText = "25000";
        _sut.InternetText = "100000";
        _sut.ParkingText = "50000";
        await _sut.ContinueCommand.ExecuteAsync(null);
    }

    private async Task SelectAddressAsync(IAsyncRelayCommand openPicker, string optionId)
    {
        await openPicker.ExecuteAsync(null);
        var option = _sut.AddressPickerOptions.First(item => item.Id == optionId);
        await _sut.SelectAddressPickerOptionCommand.ExecuteAsync(option);
    }

    private sealed record ExpectedCopy(
        string Submit,
        string Submitting,
        string HeaderReview,
        string HeaderSubmitted,
        string Hint,
        string Status,
        string SuccessTitle,
        string SuccessMessage,
        string Unverified);

    private sealed class FixedTimeProvider : TimeProvider
    {
        public DateTime UtcNowValue { get; set; }

        public override DateTimeOffset GetUtcNow() => new(UtcNowValue, TimeSpan.Zero);
    }
}
