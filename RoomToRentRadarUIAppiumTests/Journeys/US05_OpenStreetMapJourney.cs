using System.Diagnostics;
using OpenQA.Selenium.Appium;
using RoomToRentRadarUIAppiumTests.Support;

namespace RoomToRentRadarUIAppiumTests.Journeys;

/// <summary>US05 / T05.7 (ADR-006, ADR-014): the OpenStreetMap surfaces and their tile credit on Android.</summary>
[TestFixture]
public sealed class US05_OpenStreetMapJourney : JourneyBase
{
    private const string Credit = "OpenStreetMap contributors";
    // Skia pins are drawn onto a single canvas without UIAutomator2 nodes, so wait briefly after navigation.
    private static readonly TimeSpan PinCanvasSettleTime = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan TileCachePollTimeout = TimeSpan.FromSeconds(20);

    private bool _airplaneMode;

    [SetUp]
    public void GrantLocation()
    {
        // With the permission already granted the map opens without the explanation card (BR-LOC-01).
        Adb("shell", "pm", "grant", App.Settings.PackageName, "android.permission.ACCESS_FINE_LOCATION");
    }

    [TearDown]
    public void RestoreNetwork()
    {
        if (_airplaneMode)
        {
            SetAirplaneMode(false);
        }
    }

    [Test]
    public void MapTab_SignedInStudent_RendersMapAndVisibleOsmAttribution()
    {
        SignInAsStudent();

        OpenMap();

        var credit = App.WaitForVisible(Locators.MapAttribution);
        var window = App.Driver.Manage().Window.Size;
        Assert.Multiple(() =>
        {
            Assert.That(TextOf(credit), Does.Contain(Credit));
            Assert.That(credit.Size.Width, Is.GreaterThan(0));
            Assert.That(credit.Size.Height, Is.GreaterThan(0));
            Assert.That(credit.Location.Y + credit.Size.Height, Is.LessThanOrEqualTo(window.Height));
        });
    }

    [Test]
    public void MapTab_TapRoomPin_AttributionRemainsClearOfPreviewCard()
    {
        SignInAsStudent();
        App.Tap(Locators.RoomCard);
        App.ScrollToVisible(Locators.MapAttribution, maxSwipes: 8);
        App.Tap(Locators.RoomDetailPreviewMap);
        var map = App.WaitForVisible(Locators.Map);
        Thread.Sleep(PinCanvasSettleTime);

        // The map opened centred on the room, so its pin is in the middle.
        var opened = false;
        for (var attempt = 0; attempt < 3 && !opened; attempt++)
        {
            Click(map.Location.X + map.Size.Width / 2, map.Location.Y + map.Size.Height / 2);
            opened = App.TryWaitForVisible(Locators.MapPreviewCard, TimeSpan.FromSeconds(5));
        }

        Assert.That(opened, Is.True, "Tapping the room's pin did not open its preview card.");
        var card = App.WaitForVisible(Locators.MapPreviewCard);
        var credit = App.WaitForVisible(Locators.MapAttribution);
        var clear = credit.Location.Y + credit.Size.Height <= card.Location.Y ||
                    credit.Location.Y >= card.Location.Y + card.Size.Height;
        Assert.That(clear, Is.True, "The preview card covers the tile credit.");
    }

    [Test]
    public void RoomDetail_DisplaysPreviewMapAndAttributionWithoutBlockingScroll()
    {
        GoToExploreAsGuestWithDefaultCampusAndNoFilters();
        App.Tap(Locators.RoomCard);

        App.ScrollToVisible(Locators.MapAttribution, maxSwipes: 8);
        var preview = App.WaitForVisible(Locators.RoomDetailPreviewMap);
        Assert.That(TextOf(App.WaitForVisible(Locators.MapAttribution)), Does.Contain(Credit));
        var before = preview.Location.Y;

        // A swipe that starts on the map must move the page, not the map.
        App.Driver.ExecuteScript("mobile: swipeGesture", new Dictionary<string, object>
        {
            ["elementId"] = preview.Id,
            ["direction"] = "up",
            ["percent"] = 0.9
        });

        App.CreateWait(App.Settings.ExplicitWaitTimeout).Until(_ =>
            App.FindAllVisible(Locators.RoomDetailPreviewMap) is not [var moved, ..] || moved.Location.Y < before);
    }

    [Test]
    public void MapTab_OfflineAirplaneMode_RendersCachedTilesWithoutCrash()
    {
        SignInAsStudent();
        OpenMap();
        WaitForCachedTilesOnDisk(TileCachePollTimeout);

        SetAirplaneMode(true);
        App.RelaunchFresh();
        App.WaitForVisible(Locators.ExploreMapButton, App.Settings.InitialLaunchTimeout);
        OpenMap();

        Assert.Multiple(() =>
        {
            Assert.That(App.WaitForVisible(Locators.Map).Displayed, Is.True);
            Assert.That(TextOf(App.WaitForVisible(Locators.MapAttribution)), Does.Contain(Credit));
        });
    }

    private void SignInAsStudent()
    {
        var credentials = App.Settings.LoadDemoStudentCredentials();
        EnsureGuestState();
        App.Tap(Locators.AccountSignInButton);
        App.EnterText(Locators.LoginEmailInput, credentials.Email);
        App.EnterText(Locators.LoginPasswordInput, credentials.Password);
        App.Tap(Locators.LoginSignInButton);
        App.WaitUntilGone(Locators.LoginSignInButton, App.Settings.InitialLaunchTimeout);
        App.Tap(Locators.TabExplore);
        App.WaitForVisible(Locators.ExploreRoomsList);
    }

    private void OpenMap()
    {
        App.Tap(Locators.ExploreMapButton);
        App.WaitForVisible(Locators.Map);
    }

    private void Click(int x, int y) =>
        App.Driver.ExecuteScript("mobile: clickGesture", new Dictionary<string, object> { ["x"] = x, ["y"] = y });

    private static string TextOf(AppiumElement element) =>
        $"{element.GetAttribute("content-desc")} {element.Text}";

    private void SetAirplaneMode(bool enabled)
    {
        // Set before the command, so that a failure part way still restores the network.
        _airplaneMode = enabled;
        Adb("shell", "cmd", "connectivity", "airplane-mode", enabled ? "enable" : "disable");
    }

    private void WaitForCachedTilesOnDisk(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (HasCachedTileFiles())
            {
                return;
            }

            Thread.Sleep(TimeSpan.FromMilliseconds(500));
        }

        Assert.Fail($"No cached tile files appeared under cache/map-tiles within {timeout.TotalSeconds:0}s.");
    }

    private bool HasCachedTileFiles()
    {
        var output = TryAdbOutput("shell", "run-as", App.Settings.PackageName, "sh", "-c",
            "find cache/map-tiles -type f -name '*.png' -size +0c 2>/dev/null | head -n 1");
        return !string.IsNullOrWhiteSpace(output);
    }

    private static string TryAdbOutput(params string[] arguments)
    {
        var start = new ProcessStartInfo(TestSettings.ResolveAdbExecutable())
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start);
        if (process is null)
        {
            return string.Empty;
        }

        var outputTask = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(10_000))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }

            return string.Empty;
        }

        var output = outputTask.Wait(2_000) ? outputTask.Result : string.Empty;
        return process.ExitCode == 0 ? output.Trim() : string.Empty;
    }

    private static void Adb(params string[] arguments)
    {
        var start = new ProcessStartInfo(TestSettings.ResolveAdbExecutable()) { UseShellExecute = false };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Failed to start adb.");
        if (!process.WaitForExit(15_000) || process.ExitCode != 0)
        {
            throw new InvalidOperationException($"adb {string.Join(' ', arguments)} failed.");
        }
    }
}
