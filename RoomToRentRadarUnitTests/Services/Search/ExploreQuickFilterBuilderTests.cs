using System.Collections.ObjectModel;
using System.Globalization;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Search.Core;

namespace RoomToRentRadarUnitTests.Services.Search;

[TestFixture]
public class ExploreQuickFilterBuilderTests
{
    private static readonly CultureInfo En = new("en-US");
    private static readonly CultureInfo Vi = new("vi-VN");

    [SetUp]
    public void SetUp() => LocalizedStrings.Instance.SetCulture(En);

    [TearDown]
    public void TearDown() => LocalizedStrings.Instance.SetCulture(En);

    [Test]
    public void Build_DefaultCriteria_ReturnsSixUnselectedLocalizedChips()
    {
        var enChips = ExploreQuickFilterBuilder.Build(RoomSearchCriteria.Default);

        LocalizedStrings.Instance.SetCulture(Vi);
        var viChips = ExploreQuickFilterBuilder.Build(RoomSearchCriteria.Default);

        Assert.Multiple(() =>
        {
            Assert.That(enChips, Has.Count.EqualTo(6));
            Assert.That(viChips, Has.Count.EqualTo(6));
            Assert.That(enChips.All(c => !c.IsSelected), Is.True);
            Assert.That(enChips.All(c => !string.IsNullOrWhiteSpace(c.Label) && !c.Label.StartsWith("[")), Is.True);
            Assert.That(enChips.All(c => !string.IsNullOrWhiteSpace(c.AccessibilityLabel) && !c.AccessibilityLabel.StartsWith("[")), Is.True);
            Assert.That(viChips.All(c => !string.IsNullOrWhiteSpace(c.Label) && !c.Label.StartsWith("[")), Is.True);
            Assert.That(enChips.Select(c => c.Label), Is.Not.EqualTo(viChips.Select(c => c.Label)));
        });
    }

    [TestCase(ExploreQuickFilterKind.Under1_5M)]
    [TestCase(ExploreQuickFilterKind.Under2_5M)]
    [TestCase(ExploreQuickFilterKind.Within1Km)]
    [TestCase(ExploreQuickFilterKind.BoardingRoom)]
    [TestCase(ExploreQuickFilterKind.MiniApartment)]
    [TestCase(ExploreQuickFilterKind.Newest)]
    public void Toggle_EveryPresetOnAndOff_UpdatesExpectedCriteriaAndPreservesCampus(ExploreQuickFilterKind kind)
    {
        var start = RoomSearchCriteria.Default with
        {
            CampusId = "campus-tnut",
            CampusDisplayName = "TNUT"
        };

        var toggledOn = ExploreQuickFilterBuilder.Toggle(start, kind);
        var chipsOn = ExploreQuickFilterBuilder.Build(toggledOn);

        var toggledOff = ExploreQuickFilterBuilder.Toggle(toggledOn, kind);
        var chipsOff = ExploreQuickFilterBuilder.Build(toggledOff);

        Assert.Multiple(() =>
        {
            Assert.That(toggledOn.CampusId, Is.EqualTo("campus-tnut"));
            Assert.That(toggledOn.CampusDisplayName, Is.EqualTo("TNUT"));
            Assert.That(chipsOn.Single(c => c.Kind == kind).IsSelected, Is.True);

            Assert.That(toggledOff.CampusId, Is.EqualTo("campus-tnut"));
            Assert.That(toggledOff.CampusDisplayName, Is.EqualTo("TNUT"));
            Assert.That(chipsOff.Single(c => c.Kind == kind).IsSelected, Is.False);
            Assert.That(toggledOff.IsEquivalentTo(start), Is.True);
        });
    }

    [Test]
    public void Toggle_Under1_5M_WhenMinRentExceedsLimit_ClearsMinRentToAvoidInvalidRange()
    {
        var criteria = RoomSearchCriteria.Default with
        {
            MinRentVnd = 2_000_000,
            MaxRentVnd = 4_000_000
        };

        var updated = ExploreQuickFilterBuilder.Toggle(criteria, ExploreQuickFilterKind.Under1_5M);

        Assert.Multiple(() =>
        {
            Assert.That(updated.MinRentVnd, Is.Null);
            Assert.That(updated.MaxRentVnd, Is.EqualTo(1_500_000));
            Assert.That(ExploreQuickFilterBuilder.Build(updated).Single(c => c.Kind == ExploreQuickFilterKind.Under1_5M).IsSelected, Is.True);
        });
    }

    [Test]
    public void Toggle_PricePresets_SwitchesCleanlyBetweenUnder1_5MAndUnder2_5M()
    {
        var first = ExploreQuickFilterBuilder.Toggle(RoomSearchCriteria.Default, ExploreQuickFilterKind.Under1_5M);
        var switched = ExploreQuickFilterBuilder.Toggle(first, ExploreQuickFilterKind.Under2_5M);
        var chips = ExploreQuickFilterBuilder.Build(switched);

        Assert.Multiple(() =>
        {
            Assert.That(switched.MaxRentVnd, Is.EqualTo(2_500_000));
            Assert.That(switched.MinRentVnd, Is.Null);
            Assert.That(chips.Single(c => c.Kind == ExploreQuickFilterKind.Under1_5M).IsSelected, Is.False);
            Assert.That(chips.Single(c => c.Kind == ExploreQuickFilterKind.Under2_5M).IsSelected, Is.True);
        });
    }

    [Test]
    public void QuickFilterResourceKeys_ExistInBothEnAndVi()
    {
        string[] keys =
        [
            "Explore_QuickFilter_Under1_5M",
            "Explore_QuickFilter_Under2_5M",
            "Explore_QuickFilter_Within1Km",
            "Explore_QuickFilter_BoardingRoom",
            "Explore_QuickFilter_MiniApartment",
            "Explore_QuickFilter_Newest",
            "Explore_QuickFilter_ToggleHint"
        ];

        Assert.Multiple(() =>
        {
            foreach (var key in keys)
            {
                var enValue = AppResources.GetString(key, En);
                var viValue = AppResources.GetString(key, Vi);
                Assert.That(enValue, Is.Not.Empty.And.Not.StartsWith("["), key);
                Assert.That(viValue, Is.Not.Empty.And.Not.StartsWith("["), key);
                Assert.That(viValue, Is.Not.EqualTo(enValue), key);
            }
        });
    }

    [Test]
    public void Sync_ExistingCollection_UpdatesItemsInPlaceWithoutCollectionReset()
    {
        var items = new ObservableCollection<ExploreQuickFilterItem>();
        ExploreQuickFilterBuilder.Sync(items, RoomSearchCriteria.Default);
        var initialRefs = items.ToArray();
        var collectionChanges = 0;
        items.CollectionChanged += (_, _) => collectionChanges++;

        var changedProperties = new List<string?>();
        items[1].PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        var selectedCriteria = ExploreQuickFilterBuilder.Toggle(RoomSearchCriteria.Default, ExploreQuickFilterKind.Under2_5M);
        ExploreQuickFilterBuilder.Sync(items, selectedCriteria);

        LocalizedStrings.Instance.SetCulture(Vi);
        ExploreQuickFilterBuilder.Sync(items, selectedCriteria);

        Assert.Multiple(() =>
        {
            Assert.That(collectionChanges, Is.EqualTo(0));
            Assert.That(items, Has.Count.EqualTo(6));
            for (var i = 0; i < initialRefs.Length; i++)
            {
                Assert.That(items[i], Is.SameAs(initialRefs[i]));
            }

            Assert.That(items[1].IsSelected, Is.True);
            Assert.That(changedProperties, Does.Contain(nameof(ExploreQuickFilterItem.IsSelected)));
            Assert.That(changedProperties, Does.Contain(nameof(ExploreQuickFilterItem.Label)));
            Assert.That(changedProperties, Does.Contain(nameof(ExploreQuickFilterItem.AccessibilityLabel)));
        });
    }

    [Test]
    public void MauiProgram_RegistersAndroidSafeBorderHandlerForDisposedDisconnectGuard()
    {
        var mauiProgram = File.ReadAllText(Locate("RoomToRentRadar/MauiProgram.cs"));
        var handlerSource = File.ReadAllText(Locate("RoomToRentRadar/Platforms/Android/SafeBorderHandler.cs"));

        Assert.Multiple(() =>
        {
            Assert.That(mauiProgram, Does.Contain("AddHandler<Microsoft.Maui.Controls.Border, SafeBorderHandler>()"));
            Assert.That(handlerSource, Does.Contain("class SafeBorderHandler : BorderHandler"));
            Assert.That(handlerSource, Does.Contain("platformView.Handle == IntPtr.Zero"));
            Assert.That(handlerSource, Does.Contain("base.DisconnectHandler(platformView)"));
        });
    }

    private static string Locate(string relativePath)
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, relativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate {relativePath}.");
    }
}
