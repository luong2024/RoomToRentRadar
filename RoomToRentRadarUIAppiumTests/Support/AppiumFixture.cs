using System.Diagnostics;
using System.Text;
using OpenQA.Selenium.Appium;
using OpenQA.Selenium.Appium.Android;
using OpenQA.Selenium.Appium.Enums;

namespace RoomToRentRadarUIAppiumTests.Support;

public static class AppiumFixture
{
    private static readonly HttpClient ProbeClient = new()
    {
        Timeout = TimeSpan.FromSeconds(5)
    };

    public static void EnsureAppiumAvailable(TestSettings settings)
    {
        try
        {
            using var response = ProbeClient.GetAsync($"{settings.AppiumUrl}/status").GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
            {
                Assert.Ignore(
                    $"Appium server at {settings.AppiumUrl}/status returned {(int)response.StatusCode}. " +
                    "Start Appium (see RoomToRentRadarUIAppiumTests/README.md) to run E2E tests.");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Assert.Ignore(
                $"Appium server is not running at {settings.AppiumUrl} ({ex.Message}). " +
                "Start Appium (see RoomToRentRadarUIAppiumTests/README.md) to run E2E tests.");
        }
    }

    public static void EnsureApiReachable(TestSettings settings)
    {
        try
        {
            using var response = ProbeClient.GetAsync($"{settings.ApiBaseUrl}/api/health").GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
            {
                Assert.Fail(
                    $"RoomToRentRadar API health check at {settings.ApiBaseUrl}/api/health returned HTTP {(int)response.StatusCode}. " +
                    "Start the API before running Appium journeys.");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Assert.Fail(
                $"RoomToRentRadar API is unreachable at {settings.ApiBaseUrl}/api/health: {ex.Message}. " +
                "Start the API before running Appium journeys.");
        }
    }

    public static string ResolveMainActivity(TestSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.ActivityOverride))
        {
            return settings.ActivityOverride;
        }

        var adbPath = TestSettings.ResolveAdbExecutable();
        var psi = new ProcessStartInfo
        {
            FileName = adbPath,
            Arguments = $"shell cmd package resolve-activity --brief {settings.PackageName}",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to start '{adbPath}'.");
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit(10_000);

        if (process.ExitCode != 0)
        {
            Assert.Fail(
                $"adb resolve-activity failed (exit {process.ExitCode}) for '{settings.PackageName}': {stderr.Trim()} {stdout.Trim()}");
        }

        var lines = stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var resolvedLine = lines.LastOrDefault(l => l.Contains('/', StringComparison.Ordinal));
        if (string.IsNullOrWhiteSpace(resolvedLine))
        {
            Assert.Fail(
                $"Package '{settings.PackageName}' is not installed on the Android device/emulator (resolve-activity output: '{stdout.Trim()}'). " +
                "Install it first with: dotnet build RoomToRentRadar/RoomToRentRadar.csproj -f net10.0-android -t:Install -c Debug");
        }

        var slashIndex = resolvedLine!.IndexOf('/', StringComparison.Ordinal);
        return resolvedLine[(slashIndex + 1)..];
    }

    public static AndroidDriver CreateDriver(TestSettings settings)
    {
        EnsureAppiumAvailable(settings);
        EnsureApiReachable(settings);
        var activity = ResolveMainActivity(settings);

        var options = new AppiumOptions
        {
            PlatformName = "Android",
            AutomationName = AutomationName.AndroidUIAutomator2
        };

        // Never set options.App and always enforce noReset=true / fullReset=false so Fast Deployment is preserved.
        options.AddAdditionalAppiumOption(AndroidMobileCapabilityType.AppPackage, settings.PackageName);
        options.AddAdditionalAppiumOption(AndroidMobileCapabilityType.AppActivity, activity);
        options.AddAdditionalAppiumOption("appium:noReset", true);
        options.AddAdditionalAppiumOption("appium:fullReset", false);
        options.AddAdditionalAppiumOption("appium:newCommandTimeout", 180);

        var driver = new AndroidDriver(new Uri(settings.AppiumUrl), options, TimeSpan.FromSeconds(120));
        driver.Manage().Timeouts().ImplicitWait = TimeSpan.Zero;
        return driver;
    }

    public static void CaptureFailureArtifacts(AndroidDriver? driver, string testName)
    {
        if (driver is null)
        {
            return;
        }

        try
        {
            var outputDir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "appium-failure-artifacts");
            Directory.CreateDirectory(outputDir);

            var safeName = SanitizeFileName(testName);
            var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");

            var screenshotPath = Path.Combine(outputDir, $"{safeName}-{stamp}.png");
            driver.GetScreenshot().SaveAsFile(screenshotPath);
            TestContext.AddTestAttachment(screenshotPath, "Failure screenshot");

            var pageSourcePath = Path.Combine(outputDir, $"{safeName}-{stamp}.xml");
            File.WriteAllText(pageSourcePath, driver.PageSource, Encoding.UTF8);
            TestContext.AddTestAttachment(pageSourcePath, "Failure page source");
        }
        catch (Exception ex)
        {
            TestContext.Progress.WriteLine($"Warning: failed to capture Appium failure artifacts: {ex.Message}");
        }
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        return new string(chars);
    }
}
