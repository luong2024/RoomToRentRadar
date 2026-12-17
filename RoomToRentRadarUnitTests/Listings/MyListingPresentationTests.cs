using System.Globalization;
using System.Xml.Linq;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Listings.Core;

namespace RoomToRentRadarUnitTests.Listings;

[TestFixture]
public sealed class MyListingPresentationTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    private static readonly DateTime SampleUpdatedUtc = new(2026, 11, 15, 8, 0, 0, DateTimeKind.Utc);

    [SetUp]
    public void SetUp() => AppResources.Culture = English;

    [TearDown]
    public void TearDown() => AppResources.Culture = English;

    // ── State / action matrix (BR-LST-04, ADR-011) ─────────────────────────────

    [TestCase(ListingStatus.Available, MyListingTransitionAction.MarkRented, true)]
    [TestCase(ListingStatus.Available, MyListingTransitionAction.MarkAvailable, false)]
    [TestCase(ListingStatus.Available, MyListingTransitionAction.Unpublish, true)]
    [TestCase(ListingStatus.Available, MyListingTransitionAction.Republish, false)]
    [TestCase(ListingStatus.Rented, MyListingTransitionAction.MarkRented, false)]
    [TestCase(ListingStatus.Rented, MyListingTransitionAction.MarkAvailable, true)]
    [TestCase(ListingStatus.Rented, MyListingTransitionAction.Unpublish, true)]
    [TestCase(ListingStatus.Rented, MyListingTransitionAction.Republish, false)]
    [TestCase(ListingStatus.Unpublished, MyListingTransitionAction.MarkRented, false)]
    [TestCase(ListingStatus.Unpublished, MyListingTransitionAction.MarkAvailable, false)]
    [TestCase(ListingStatus.Unpublished, MyListingTransitionAction.Unpublish, false)]
    [TestCase(ListingStatus.Unpublished, MyListingTransitionAction.Republish, true)]
    [TestCase(ListingStatus.Rejected, MyListingTransitionAction.MarkRented, false)]
    [TestCase(ListingStatus.Rejected, MyListingTransitionAction.MarkAvailable, false)]
    [TestCase(ListingStatus.Rejected, MyListingTransitionAction.Unpublish, false)]
    [TestCase(ListingStatus.Rejected, MyListingTransitionAction.Republish, false)]
    [TestCase(ListingStatus.Suspended, MyListingTransitionAction.MarkRented, false)]
    [TestCase(ListingStatus.Suspended, MyListingTransitionAction.MarkAvailable, false)]
    [TestCase(ListingStatus.Suspended, MyListingTransitionAction.Unpublish, false)]
    [TestCase(ListingStatus.Suspended, MyListingTransitionAction.Republish, false)]
    [TestCase(ListingStatus.PendingReview, MyListingTransitionAction.MarkRented, false)]
    [TestCase(ListingStatus.PendingReview, MyListingTransitionAction.MarkAvailable, false)]
    [TestCase(ListingStatus.PendingReview, MyListingTransitionAction.Unpublish, false)]
    [TestCase(ListingStatus.PendingReview, MyListingTransitionAction.Republish, false)]
    public void CanApply_Matrix_MatchesStateMachine(
        ListingStatus status,
        MyListingTransitionAction action,
        bool expected)
    {
        Assert.That(MyListingStateRules.CanApply(status, action), Is.EqualTo(expected));
    }

    [TestCase(MyListingTransitionAction.MarkRented, false)]
    [TestCase(MyListingTransitionAction.MarkAvailable, true)]
    [TestCase(MyListingTransitionAction.Unpublish, false)]
    [TestCase(MyListingTransitionAction.Republish, true)]
    public void RequiresVerifiedLandlord_ForRepublishAndMarkAvailable(
        MyListingTransitionAction action,
        bool expected)
    {
        Assert.That(MyListingStateRules.RequiresVerifiedLandlord(action), Is.EqualTo(expected));
    }

    // ── "All" chip count ───────────────────────────────────────────────────────

    [Test]
    public void ComputeAllCount_SumsEveryStatus()
    {
        var counts = new Dictionary<ListingStatus, int>
        {
            [ListingStatus.Available] = 3,
            [ListingStatus.Rented] = 2,
            [ListingStatus.PendingReview] = 1
        };

        Assert.That(MyListingStateRules.ComputeAllCount(counts, totalCount: 999, selectedStatus: null), Is.EqualTo(6));
    }

    [Test]
    public void ComputeAllCount_KeepsSumsEvenWhenFiltered()
    {
        var counts = new Dictionary<ListingStatus, int>
        {
            [ListingStatus.Available] = 4,
            [ListingStatus.Rented] = 1
        };

        // The filtered page total (5) must not replace the real all-status sum (5 here happens to match,
        // so use a different total to prove the dictionary wins).
        Assert.That(MyListingStateRules.ComputeAllCount(counts, totalCount: 1, selectedStatus: ListingStatus.Rented), Is.EqualTo(5));
    }

    [Test]
    public void ComputeAllCount_ZeroCountValues_AreSummedAsZero()
    {
        var counts = new Dictionary<ListingStatus, int>
        {
            [ListingStatus.Available] = 0,
            [ListingStatus.Rented] = 0
        };

        Assert.That(MyListingStateRules.ComputeAllCount(counts, totalCount: 50, selectedStatus: ListingStatus.Available), Is.EqualTo(0));
    }

    [Test]
    public void ComputeAllCount_FilteredWithEmptyDictionary_ReturnsZero()
    {
        Assert.That(
            MyListingStateRules.ComputeAllCount(new Dictionary<ListingStatus, int>(), totalCount: 12, selectedStatus: ListingStatus.Available),
            Is.EqualTo(0));
        Assert.That(
            MyListingStateRules.ComputeAllCount(null, totalCount: 12, selectedStatus: ListingStatus.Available),
            Is.EqualTo(0));
    }

    [Test]
    public void ComputeAllCount_UnfilteredEmptyDictionary_FallsBackToTotalCount()
    {
        Assert.That(
            MyListingStateRules.ComputeAllCount(new Dictionary<ListingStatus, int>(), totalCount: 12, selectedStatus: null),
            Is.EqualTo(12));
        Assert.That(
            MyListingStateRules.ComputeAllCount(null, totalCount: 7, selectedStatus: null),
            Is.EqualTo(7));
    }

    // ── Status labels ──────────────────────────────────────────────────────────

    [Test]
    public void StatusLabelKey_UsesExpectedKeys()
    {
        Assert.That(MyListingStateRules.StatusLabelKey(null), Is.EqualTo("MyListings_Filter_All"));
        Assert.That(MyListingStateRules.StatusLabelKey(ListingStatus.Available), Is.EqualTo("MyListings_Status_Available"));
        Assert.That(MyListingStateRules.StatusLabelKey(ListingStatus.PendingReview), Is.EqualTo("MyListings_Status_PendingReview"));
        Assert.That(MyListingStateRules.StatusLabelKey(ListingStatus.Suspended), Is.EqualTo("MyListings_Status_Suspended"));
    }

    // ── Filter chip ────────────────────────────────────────────────────────────

    [Test]
    public void Chip_EnglishLabelAndCountFormat()
    {
        AppResources.Culture = English;
        var chip = new MyListingStatusChipItem(ListingStatus.Available, 3);

        Assert.That(chip.Status, Is.EqualTo(ListingStatus.Available));
        Assert.That(chip.Label, Is.EqualTo("Live"));
        Assert.That(chip.Count, Is.EqualTo(3));
        Assert.That(chip.DisplayText, Is.EqualTo("Live (3)"));
    }

    [Test]
    public void Chip_VietnameseLabelAndCountFormat()
    {
        AppResources.Culture = Vietnamese;
        var chip = new MyListingStatusChipItem(null, 5);
        chip.RefreshLocalized(Vietnamese);

        Assert.That(chip.Status, Is.Null);
        Assert.That(chip.Label, Is.EqualTo("Tất cả"));
        Assert.That(chip.DisplayText, Is.EqualTo("Tất cả (5)"));
    }

    [Test]
    public void Chip_CountChange_NotifiesDisplayText()
    {
        AppResources.Culture = English;
        var chip = new MyListingStatusChipItem(ListingStatus.Rented, 1);
        var raised = new List<string?>();
        chip.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        chip.Count = 9;

        Assert.That(chip.DisplayText, Is.EqualTo("Rented (9)"));
        Assert.That(raised, Does.Contain(nameof(MyListingStatusChipItem.Count)));
        Assert.That(raised, Does.Contain(nameof(MyListingStatusChipItem.DisplayText)));
    }

    [Test]
    public void Chip_IsSelected_RaisesPropertyChanged()
    {
        AppResources.Culture = English;
        var chip = new MyListingStatusChipItem(ListingStatus.Rejected);
        var raised = new List<string?>();
        chip.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        chip.IsSelected = true;

        Assert.That(chip.IsSelected, Is.True);
        Assert.That(raised, Does.Contain(nameof(MyListingStatusChipItem.IsSelected)));
    }

    [Test]
    public void Chip_RefreshLocalized_SwitchesLanguage()
    {
        AppResources.Culture = English;
        var chip = new MyListingStatusChipItem(ListingStatus.Unpublished, 2);

        AppResources.Culture = Vietnamese;
        chip.RefreshLocalized(Vietnamese);

        Assert.That(chip.Label, Is.EqualTo("Đã gỡ đăng"));
        Assert.That(chip.DisplayText, Is.EqualTo("Đã gỡ đăng (2)"));
    }

    // ── Listing card: Available ────────────────────────────────────────────────

    [Test]
    public void Card_Available_ProjectsFieldsAndActions()
    {
        AppResources.Culture = English;
        var card = new MyListingCardItem(
            CreateDto(ListingStatus.Available, statusReason: "Photos need to be clearer"),
            isLandlordVerified: true,
            culture: English);

        Assert.That(card.StatusLabel, Is.EqualTo("Live"));
        Assert.That(card.PriceText, Is.EqualTo("2.5M/mo"));
        Assert.That(card.HasCover, Is.True);
        Assert.That(card.CanMarkRented, Is.True);
        Assert.That(card.CanUnpublish, Is.True);
        Assert.That(card.CanMarkAvailable, Is.False);
        Assert.That(card.CanRepublish, Is.False);
        Assert.That(card.HasAnyAction, Is.True);
        Assert.That(card.ShowRequiresVerifiedHint, Is.False);
        Assert.That(card.Status, Is.EqualTo(ListingStatus.Available));
        Assert.That(card.StatusReasonText, Is.EqualTo("Reason: Photos need to be clearer"));
        Assert.That(card.HasStatusReason, Is.True);
        Assert.That(card.UpdatedText, Does.StartWith("Updated "));
        Assert.That(card.AccessibilityText, Does.Contain("Sunny room"));
        Assert.That(card.AccessibilityText, Does.Contain("Live"));
        Assert.That(card.AccessibilityText, Does.Contain("2.5M/mo"));
    }

    [Test]
    public void Card_MissingCover_HasCoverFalse()
    {
        AppResources.Culture = English;
        var nullCover = CreateDto(ListingStatus.Available, coverUrl: null);
        var emptyCover = CreateDto(ListingStatus.Available, coverUrl: "   ");

        var nullCard = new MyListingCardItem(nullCover, true, English);
        var emptyCard = new MyListingCardItem(emptyCover, true, English);

        Assert.That(nullCard.HasCover, Is.False);
        Assert.That(nullCard.CoverUri, Is.Null);
        Assert.That(emptyCard.HasCover, Is.False);
        Assert.That(emptyCard.CoverUri, Is.Null);
    }

    [Test]
    public void Card_ValidHttpCover_ProjectsAbsoluteUri()
    {
        AppResources.Culture = English;
        var httpsCard = new MyListingCardItem(
            CreateDto(ListingStatus.Available, coverUrl: "https://example.test/cover.jpg"), true, English);
        var httpCard = new MyListingCardItem(
            CreateDto(ListingStatus.Available, coverUrl: "http://media.test/thumb.png"), true, English);

        Assert.That(httpsCard.HasCover, Is.True);
        Assert.That(httpsCard.CoverUri, Is.Not.Null);
        Assert.That(httpsCard.CoverUri!.IsAbsoluteUri, Is.True);
        Assert.That(httpsCard.CoverUri.Scheme, Is.EqualTo(Uri.UriSchemeHttps));

        Assert.That(httpCard.HasCover, Is.True);
        Assert.That(httpCard.CoverUri, Is.Not.Null);
        Assert.That(httpCard.CoverUri!.Scheme, Is.EqualTo(Uri.UriSchemeHttp));
    }

    [TestCase("not a uri")]
    [TestCase("file:///x.jpg")]
    [TestCase("/relative/cover.jpg")]
    public void Card_NonHttpOrRelativeCover_HasCoverFalse(string coverUrl)
    {
        AppResources.Culture = English;
        var card = new MyListingCardItem(
            CreateDto(ListingStatus.Available, coverUrl: coverUrl), true, English);

        Assert.That(card.HasCover, Is.False);
        Assert.That(card.CoverUri, Is.Null);
    }

    [Test]
    public void Card_Vietnamese_ProjectsLocalizedFields()
    {
        AppResources.Culture = Vietnamese;
        var card = new MyListingCardItem(
            CreateDto(ListingStatus.Available, statusReason: "Ảnh mờ"),
            isLandlordVerified: true,
            culture: Vietnamese);

        Assert.That(card.StatusLabel, Is.EqualTo("Đang hiển thị"));
        Assert.That(card.PriceText, Is.EqualTo("2,5 tr/tháng"));
        Assert.That(card.StatusReasonText, Is.EqualTo("Lý do: Ảnh mờ"));
        Assert.That(card.UpdatedText, Does.StartWith("Cập nhật "));
        Assert.That(card.AccessibilityText, Does.Contain("Đang hiển thị"));
        Assert.That(card.AccessibilityText, Does.Contain("2,5 tr/tháng"));
    }

    // ── Listing card: Rented ───────────────────────────────────────────────────

    [Test]
    public void Card_Rented_OffersMarkAvailableAndUnpublish()
    {
        AppResources.Culture = English;
        var card = new MyListingCardItem(CreateDto(ListingStatus.Rented), isLandlordVerified: true, culture: English);

        Assert.That(card.CanMarkAvailable, Is.True);
        Assert.That(card.CanUnpublish, Is.True);
        Assert.That(card.CanMarkRented, Is.False);
        Assert.That(card.CanRepublish, Is.False);
        Assert.That(card.HasAnyAction, Is.True);
        Assert.That(card.IsMarkAvailableEnabled, Is.True);
        Assert.That(card.IsUnpublishEnabled, Is.True);
        Assert.That(card.ShowRequiresVerifiedHint, Is.False);
    }

    [Test]
    public void Card_Rented_UnverifiedLandlord_MarkAvailableLockedAndHintShown()
    {
        AppResources.Culture = English;
        var card = new MyListingCardItem(CreateDto(ListingStatus.Rented), isLandlordVerified: false, culture: English);
        var raised = new List<string?>();
        card.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        Assert.That(card.CanMarkAvailable, Is.True);
        Assert.That(card.IsMarkAvailableEnabled, Is.False);
        Assert.That(card.CanUnpublish, Is.True);
        Assert.That(card.IsUnpublishEnabled, Is.True);
        Assert.That(card.ShowRequiresVerifiedHint, Is.True);

        card.SetLandlordVerified(true);

        Assert.That(card.IsMarkAvailableEnabled, Is.True);
        Assert.That(card.ShowRequiresVerifiedHint, Is.False);
        Assert.That(raised, Does.Contain(nameof(MyListingCardItem.IsMarkAvailableEnabled)));
        Assert.That(raised, Does.Contain(nameof(MyListingCardItem.ShowRequiresVerifiedHint)));
    }

    // ── Listing card: verification-gated actions ───────────────────────────────

    [Test]
    public void Card_Unpublished_RepublishShownButGatedByVerification()
    {
        AppResources.Culture = English;
        var unverified = new MyListingCardItem(CreateDto(ListingStatus.Unpublished), isLandlordVerified: false, culture: English);
        var verified = new MyListingCardItem(CreateDto(ListingStatus.Unpublished), isLandlordVerified: true, culture: English);

        Assert.That(unverified.CanRepublish, Is.True);
        Assert.That(unverified.IsRepublishEnabled, Is.False);
        Assert.That(unverified.ShowRequiresVerifiedHint, Is.True);
        Assert.That(verified.IsRepublishEnabled, Is.True);
        Assert.That(verified.ShowRequiresVerifiedHint, Is.False);
    }

    [Test]
    public void Card_Suspended_ShowsStatusReasonAndExposesZeroActions()
    {
        AppResources.Culture = English;
        var english = new MyListingCardItem(
            CreateDto(ListingStatus.Suspended, statusReason: "Reported as scam"),
            isLandlordVerified: true,
            culture: English);

        Assert.That(english.StatusLabel, Is.EqualTo("Suspended"));
        Assert.That(english.HasStatusReason, Is.True);
        Assert.That(english.StatusReasonText, Is.EqualTo("Reason: Reported as scam"));
        AssertZeroActions(english);

        AppResources.Culture = Vietnamese;
        var vietnamese = new MyListingCardItem(
            CreateDto(ListingStatus.Suspended, statusReason: "Bị báo cáo"),
            isLandlordVerified: true,
            culture: Vietnamese);

        Assert.That(vietnamese.StatusLabel, Is.EqualTo("Tạm đình chỉ"));
        Assert.That(vietnamese.HasStatusReason, Is.True);
        Assert.That(vietnamese.StatusReasonText, Is.EqualTo("Lý do: Bị báo cáo"));
        AssertZeroActions(vietnamese);
    }

    [TestCase(ListingStatus.PendingReview)]
    [TestCase(ListingStatus.Rejected)]
    public void Card_LegacyPendingOrRejected_RendersLocalizedStatusBadgeWithZeroActions(ListingStatus status)
    {
        AppResources.Culture = English;
        var english = new MyListingCardItem(CreateDto(status), isLandlordVerified: true, culture: English);
        var vietnamese = new MyListingCardItem(CreateDto(status), isLandlordVerified: true, culture: Vietnamese);

        Assert.That(english.StatusLabel, Is.EqualTo(AppResources.GetString($"MyListings_Status_{status}", English)));
        Assert.That(vietnamese.StatusLabel, Is.EqualTo(AppResources.GetString($"MyListings_Status_{status}", Vietnamese)));
        Assert.That(english.StatusLabel, Is.Not.EqualTo(vietnamese.StatusLabel));
        AssertZeroActions(english);
        AssertZeroActions(vietnamese);
    }

    [Test]
    public void Card_PendingReview_HasNoActions()
    {
        AppResources.Culture = English;
        var card = new MyListingCardItem(CreateDto(ListingStatus.PendingReview), isLandlordVerified: true, culture: English);

        AssertZeroActions(card);
        Assert.That(card.IsMarkRentedEnabled, Is.False);
    }

    [Test]
    public void Card_IsActionBusy_DisablesAndNotifiesAllEnabledFlags()
    {
        AppResources.Culture = English;
        var card = new MyListingCardItem(CreateDto(ListingStatus.Available), isLandlordVerified: true, culture: English);
        var raised = new List<string?>();
        card.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        card.IsActionBusy = true;

        Assert.That(card.IsActionBusy, Is.True);
        Assert.That(card.IsMarkRentedEnabled, Is.False);
        Assert.That(card.IsMarkAvailableEnabled, Is.False);
        Assert.That(card.IsUnpublishEnabled, Is.False);
        Assert.That(card.IsRepublishEnabled, Is.False);
        Assert.That(raised, Does.Contain(nameof(MyListingCardItem.IsActionBusy)));
        Assert.That(raised, Does.Contain(nameof(MyListingCardItem.IsMarkRentedEnabled)));
        Assert.That(raised, Does.Contain(nameof(MyListingCardItem.IsMarkAvailableEnabled)));
        Assert.That(raised, Does.Contain(nameof(MyListingCardItem.IsUnpublishEnabled)));
        Assert.That(raised, Does.Contain(nameof(MyListingCardItem.IsRepublishEnabled)));
    }

    [Test]
    public void Card_SetLandlordVerified_NotifiesGatedActions()
    {
        AppResources.Culture = English;
        var card = new MyListingCardItem(CreateDto(ListingStatus.Unpublished), isLandlordVerified: false, culture: English);
        var raised = new List<string?>();
        card.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        card.SetLandlordVerified(true);

        Assert.That(card.IsLandlordVerified, Is.True);
        Assert.That(card.IsRepublishEnabled, Is.True);
        Assert.That(card.ShowRequiresVerifiedHint, Is.False);
        Assert.That(raised, Does.Contain(nameof(MyListingCardItem.IsLandlordVerified)));
        Assert.That(raised, Does.Contain(nameof(MyListingCardItem.IsRepublishEnabled)));
        Assert.That(raised, Does.Contain(nameof(MyListingCardItem.ShowRequiresVerifiedHint)));
    }

    // ── Live language switch ───────────────────────────────────────────────────

    [Test]
    public void Card_RefreshLocalized_SwitchesEveryLocalizedText()
    {
        AppResources.Culture = English;
        var card = new MyListingCardItem(
            CreateDto(ListingStatus.Available, statusReason: "Photos need to be clearer"),
            isLandlordVerified: true,
            culture: English);

        AppResources.Culture = Vietnamese;
        card.RefreshLocalized(Vietnamese);

        Assert.That(card.StatusLabel, Is.EqualTo("Đang hiển thị"));
        Assert.That(card.PriceText, Is.EqualTo("2,5 tr/tháng"));
        Assert.That(card.UpdatedText, Does.StartWith("Cập nhật "));
        Assert.That(card.StatusReasonText, Is.EqualTo("Lý do: Photos need to be clearer"));
        Assert.That(card.AccessibilityText, Does.Contain("Đang hiển thị"));
        Assert.That(card.AccessibilityText, Does.Contain("2,5 tr/tháng"));

        AppResources.Culture = English;
        card.RefreshLocalized(English);

        Assert.That(card.StatusLabel, Is.EqualTo("Live"));
        Assert.That(card.PriceText, Is.EqualTo("2.5M/mo"));
        Assert.That(card.UpdatedText, Does.StartWith("Updated "));
        Assert.That(card.StatusReasonText, Is.EqualTo("Reason: Photos need to be clearer"));
    }

    [TestCase(ListingStatus.Available, true)]
    [TestCase(ListingStatus.PendingReview, true)]
    [TestCase(ListingStatus.Rented, true)]
    [TestCase(ListingStatus.Rejected, true)]
    [TestCase(ListingStatus.Unpublished, true)]
    [TestCase(ListingStatus.Suspended, false)]
    public void CanEditHouseRules_TrueForNonSuspendedStatuses_FalseForSuspended(ListingStatus status, bool expected)
    {
        var card = new MyListingCardItem(CreateDto(status), isLandlordVerified: true, English);

        Assert.Multiple(() =>
        {
            Assert.That(card.CanEditHouseRules, Is.EqualTo(expected));
            Assert.That(card.IsEditHouseRulesEnabled, Is.EqualTo(expected));
        });

        card.IsActionBusy = true;
        Assert.That(card.IsEditHouseRulesEnabled, Is.False);
    }

    private static void AssertZeroActions(MyListingCardItem card)
    {
        Assert.That(card.CanMarkRented, Is.False);
        Assert.That(card.CanMarkAvailable, Is.False);
        Assert.That(card.CanUnpublish, Is.False);
        Assert.That(card.CanRepublish, Is.False);
        Assert.That(card.IsMarkRentedEnabled, Is.False);
        Assert.That(card.IsMarkAvailableEnabled, Is.False);
        Assert.That(card.IsUnpublishEnabled, Is.False);
        Assert.That(card.IsRepublishEnabled, Is.False);
        Assert.That(card.HasAnyAction, Is.False);
        Assert.That(card.ShowRequiresVerifiedHint, Is.False);
    }

    // ── Resource vocabulary completeness ───────────────────────────────────────

    private static readonly string[] RequiredResourceKeys =
    [
        "MyListings_Title",
        "MyListings_PostListing",
        "MyListings_PostListingDescription",
        "MyListings_Filter_All",
        "MyListings_Status_Available",
        "MyListings_Status_PendingReview",
        "MyListings_Status_Rented",
        "MyListings_Status_Rejected",
        "MyListings_Status_Unpublished",
        "MyListings_Status_Suspended",
        "MyListings_UpdatedFormat",
        "MyListings_StatusReasonFormat",
        "MyListings_ChipFormat",
        "MyListings_Card_DescriptionFormat",
        "MyListings_EmptyAll_Title",
        "MyListings_EmptyAll_MessageVerified",
        "MyListings_EmptyAll_MessageUnverified",
        "MyListings_EmptyFiltered_Title",
        "MyListings_EmptyFiltered_Message",
        "MyListings_ShowAll",
        "MyListings_Pending_Title",
        "MyListings_Pending_Message",
        "MyListings_CheckContactDetails",
        "MyListings_CachedProfileNotice",
        "MyListings_ProfileError_Message",
        "MyListings_Guest_Title",
        "MyListings_Guest_Message",
        "MyListings_Forbidden_Title",
        "MyListings_Forbidden_Message",
        "MyListings_Action_MarkRented",
        "MyListings_Action_MarkAvailable",
        "MyListings_Action_Unpublish",
        "MyListings_Action_Republish",
        "MyListings_Action_HouseRules",
        "MyListings_Action_View",
        "MyListings_RequiresVerifiedHint",
        "MyListings_FilterDescription",
        "MyListings_Confirm",
        "MyListings_Confirm_MarkRented_Title",
        "MyListings_Confirm_MarkRented_Message",
        "MyListings_Confirm_MarkAvailable_Title",
        "MyListings_Confirm_MarkAvailable_Message",
        "MyListings_Confirm_Unpublish_Title",
        "MyListings_Confirm_Unpublish_Message",
        "MyListings_Confirm_Republish_Title",
        "MyListings_Confirm_Republish_Message"
    ];

    private static readonly string[] RemovedResourceKeys =
    [
        "MyListings_NeedsReReview",
        "MyListings_Action_Resubmit",
        "MyListings_Confirm_Resubmit_Title",
        "MyListings_Confirm_Resubmit_Message",
        "MyListings_Confirm_ResubmitReasonFormat"
    ];

    [Test]
    public void MyListingsKeys_ExistInBothResxFiles()
    {
        var (enKeys, viKeys) = LoadResourceKeys();

        foreach (var key in RequiredResourceKeys)
        {
            Assert.That(enKeys, Does.Contain(key), $"Missing key '{key}' in AppResources.resx");
            Assert.That(viKeys, Does.Contain(key), $"Missing key '{key}' in AppResources.vi.resx");
        }
    }

    [Test]
    public void MyListingsRemovedKeys_AreAbsentFromBothResxFiles()
    {
        var (enKeys, viKeys) = LoadResourceKeys();

        foreach (var key in RemovedResourceKeys)
        {
            Assert.That(enKeys, Does.Not.Contain(key), $"Removed key '{key}' still exists in AppResources.resx");
            Assert.That(viKeys, Does.Not.Contain(key), $"Removed key '{key}' still exists in AppResources.vi.resx");
        }
    }

    [Test]
    public void MyListingsPendingMessage_MentionsAccountVerificationAndNotResubmission()
    {
        var (enValues, viValues) = LoadResourceValues();

        Assert.That(enValues, Does.ContainKey("MyListings_Pending_Message"));
        Assert.That(viValues, Does.ContainKey("MyListings_Pending_Message"));

        var english = enValues["MyListings_Pending_Message"];
        var vietnamese = viValues["MyListings_Pending_Message"];

        Assert.That(english, Does.Contain("verifies your account"));
        Assert.That(english, Does.Contain("marking a room as available"));
        Assert.That(english, Does.Not.Contain("resubmit").IgnoreCase);
        Assert.That(vietnamese, Does.Contain("xác minh tài khoản"));
        Assert.That(vietnamese, Does.Contain("còn trống"));
        Assert.That(vietnamese, Does.Not.Contain("gửi duyệt lại").IgnoreCase);
    }

    private static (HashSet<string> English, HashSet<string> Vietnamese) LoadResourceKeys()
    {
        var (enResx, viResx) = FindResxPaths();
        return (ReadKeys(enResx), ReadKeys(viResx));
    }

    private static (Dictionary<string, string> English, Dictionary<string, string> Vietnamese) LoadResourceValues()
    {
        var (enResx, viResx) = FindResxPaths();
        return (ReadValues(enResx), ReadValues(viResx));
    }

    private static (string English, string Vietnamese) FindResxPaths()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var enCandidate = Path.Combine(dir.FullName, "RoomToRentRadar", "Resources", "Strings", "AppResources.resx");
            var viCandidate = Path.Combine(dir.FullName, "RoomToRentRadar", "Resources", "Strings", "AppResources.vi.resx");
            if (File.Exists(enCandidate) && File.Exists(viCandidate))
            {
                return (enCandidate, viCandidate);
            }

            dir = dir.Parent;
        }

        Assert.Fail("AppResources.resx / AppResources.vi.resx path was not found.");
        return (string.Empty, string.Empty);
    }

    private static HashSet<string> ReadKeys(string path) =>
        XDocument.Load(path)
            .Descendants("data")
            .Select(d => d.Attribute("name")?.Value)
            .Where(k => !string.IsNullOrEmpty(k))
            .Select(k => k!)
            .ToHashSet();

    private static Dictionary<string, string> ReadValues(string path) =>
        XDocument.Load(path)
            .Descendants("data")
            .Where(d => !string.IsNullOrEmpty(d.Attribute("name")?.Value))
            .ToDictionary(
                d => d.Attribute("name")!.Value,
                d => d.Element("value")?.Value ?? string.Empty);

    private static MyListingSummaryDto CreateDto(
        ListingStatus status,
        bool needsReReview = false,
        string? statusReason = null,
        string? coverUrl = "https://example.test/cover.jpg") =>
        new(
            Id: "room-1",
            Title: "Sunny room",
            Status: status,
            StatusReason: statusReason,
            NeedsReReview: needsReReview,
            IsVerified: false,
            CoverThumbUrl: coverUrl,
            MonthlyRentVnd: 2_500_000,
            LastUpdatedAtUtc: SampleUpdatedUtc,
            CreatedAtUtc: SampleUpdatedUtc);
}
