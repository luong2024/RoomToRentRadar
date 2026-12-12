using OpenQA.Selenium;
using OpenQA.Selenium.Appium;
using OpenQA.Selenium.Appium.Android;
using OpenQA.Selenium.Support.UI;

namespace RoomToRentRadarUIAppiumTests.Support;

public sealed class AppDriver : IDisposable
{
    public AndroidDriver Driver { get; }
    public TestSettings Settings { get; }

    public AppDriver(AndroidDriver driver, TestSettings settings)
    {
        Driver = driver ?? throw new ArgumentNullException(nameof(driver));
        Settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    public static AppDriver Launch(TestSettings? settings = null)
    {
        var resolvedSettings = settings ?? TestSettings.LoadFromEnvironment();
        var driver = AppiumFixture.CreateDriver(resolvedSettings);
        return new AppDriver(driver, resolvedSettings);
    }

    public By Id(string automationId) =>
        MobileBy.Id(Locators.ResourceId(Settings.PackageName, automationId));

    public AppiumElement WaitForVisible(string automationId, TimeSpan? timeout = null)
    {
        var wait = CreateWait(timeout ?? Settings.ExplicitWaitTimeout);
        return wait.Until(d =>
        {
            var matches = d.FindElements(Id(automationId));
            foreach (var match in matches)
            {
                if (match.Displayed)
                {
                    return (AppiumElement)match;
                }
            }

            return null;
        }) ?? throw new WebDriverTimeoutException($"Element '{automationId}' was not visible within timeout.");
    }

    public IReadOnlyList<AppiumElement> FindAllVisible(string automationId)
    {
        return Driver.FindElements(Id(automationId))
            .Where(e =>
            {
                try
                {
                    return e.Displayed;
                }
                catch (StaleElementReferenceException)
                {
                    return false;
                }
            })
            .Cast<AppiumElement>()
            .ToList();
    }

    public bool IsVisibleNow(string automationId)
    {
        return FindAllVisible(automationId).Count > 0;
    }

    public bool TryWaitForVisible(string automationId, TimeSpan timeout)
    {
        try
        {
            WaitForVisible(automationId, timeout);
            return true;
        }
        catch (WebDriverTimeoutException)
        {
            return false;
        }
    }

    public void WaitUntilGone(string automationId, TimeSpan? timeout = null)
    {
        var wait = CreateWait(timeout ?? Settings.ExplicitWaitTimeout);
        wait.Until(d =>
        {
            var matches = d.FindElements(Id(automationId));
            foreach (var match in matches)
            {
                try
                {
                    if (match.Displayed)
                    {
                        return false;
                    }
                }
                catch (StaleElementReferenceException)
                {
                    // Stale element means it is already gone.
                }
            }

            return true;
        });
    }

    public AppiumElement WaitForEditable(string automationId, TimeSpan? timeout = null)
    {
        var wait = CreateWait(timeout ?? Settings.ExplicitWaitTimeout);
        return wait.Until(d =>
        {
            var matches = d.FindElements(Id(automationId));
            AppiumElement? fallback = null;
            foreach (var match in matches)
            {
                if (!match.Displayed)
                {
                    continue;
                }

                var cls = match.GetAttribute("class");
                if (string.Equals(cls, "android.widget.EditText", StringComparison.Ordinal))
                {
                    return (AppiumElement)match;
                }

                fallback ??= (AppiumElement)match;
            }

            return fallback;
        }) ?? throw new WebDriverTimeoutException($"Editable element '{automationId}' was not visible within timeout.");
    }

    public AppiumElement WaitForClickable(string automationId, TimeSpan? timeout = null)
    {
        var wait = CreateWait(timeout ?? Settings.ExplicitWaitTimeout);
        return wait.Until(d =>
        {
            var matches = d.FindElements(Id(automationId));
            AppiumElement? fallback = null;
            foreach (var match in matches)
            {
                if (!match.Displayed)
                {
                    continue;
                }

                var clickable = match.GetAttribute("clickable");
                if (string.Equals(clickable, "true", StringComparison.OrdinalIgnoreCase))
                {
                    return (AppiumElement)match;
                }

                fallback ??= (AppiumElement)match;
            }

            return fallback;
        }) ?? throw new WebDriverTimeoutException($"Clickable element '{automationId}' was not visible within timeout.");
    }

    public void Tap(string automationId, TimeSpan? timeout = null)
    {
        WaitForClickable(automationId, timeout).Click();
    }

    public void EnterText(string automationId, string text, TimeSpan? timeout = null)
    {
        var element = WaitForEditable(automationId, timeout);
        element.Click();
        element.Clear();
        element.SendKeys(text);
        HideKeyboardSafely();
    }

    public void HideKeyboardSafely()
    {
        try
        {
            if (Driver.IsKeyboardShown())
            {
                Driver.HideKeyboard();
            }
        }
        catch (WebDriverException)
        {
            // Ignore when keyboard is already hidden or not active.
        }
    }

    public bool ScrollDown(double percent = 0.65)
    {
        var size = Driver.Manage().Window.Size;
        var args = new Dictionary<string, object>
        {
            ["left"] = (int)(size.Width * 0.1),
            ["top"] = (int)(size.Height * 0.30),
            ["width"] = (int)(size.Width * 0.8),
            ["height"] = (int)(size.Height * 0.50),
            ["direction"] = "down",
            ["percent"] = percent
        };

        var canScrollMore = Driver.ExecuteScript("mobile: scrollGesture", args);
        return canScrollMore is bool b && b;
    }

    public void ScrollToAndTap(string automationId, int maxSwipes = 6)
    {
        ScrollToVisible(automationId, maxSwipes);
        Tap(automationId);
    }

    public AppiumElement ScrollToVisible(string automationId, int maxSwipes = 6)
    {
        for (var i = 0; i <= maxSwipes; i++)
        {
            var matches = FindAllVisible(automationId);
            if (matches.Count > 0)
            {
                return matches[0];
            }

            if (i < maxSwipes)
            {
                ScrollDown(0.55);
            }
        }

        return WaitForVisible(automationId);
    }

    public void RelaunchFresh()
    {
        Driver.TerminateApp(Settings.PackageName);
        Driver.ActivateApp(Settings.PackageName);
    }

    public void NavigateBack()
    {
        Driver.Navigate().Back();
    }

    public WebDriverWait CreateWait(TimeSpan timeout)
    {
        var wait = new WebDriverWait(Driver, timeout);
        wait.IgnoreExceptionTypes(
            typeof(NoSuchElementException),
            typeof(StaleElementReferenceException),
            typeof(UnknownErrorException));
        return wait;
    }

    public void Dispose()
    {
        try
        {
            Driver.Quit();
        }
        catch (Exception)
        {
            // Best-effort cleanup during teardown.
        }

        Driver.Dispose();
    }
}
