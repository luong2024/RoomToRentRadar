using NUnit.Framework.Interfaces;
using OpenQA.Selenium.Support.UI;
using RoomToRentRadarUIAppiumTests.Support;

namespace RoomToRentRadarUIAppiumTests.Journeys;

[TestFixture]
public sealed class AppSmokeTests
{
    private AppDriver? _app;

    [SetUp]
    public void SetUp()
    {
        _app = AppDriver.Launch();
    }

    [TearDown]
    public void TearDown()
    {
        if (_app is not null && TestContext.CurrentContext.Result.Outcome.Status == TestStatus.Failed)
        {
            AppiumFixture.CaptureFailureArtifacts(_app.Driver, TestContext.CurrentContext.Test.Name);
        }

        _app?.Dispose();
        _app = null;
    }

    [Test]
    public void Smoke_LaunchApp_SessionOpensAndPageSourceIsReadable()
    {
        Assert.That(_app, Is.Not.Null);

        var wait = new WebDriverWait(_app!.Driver, _app.Settings.InitialLaunchTimeout);
        var loaded = wait.Until(driver =>
        {
            var source = driver.PageSource;
            return !string.IsNullOrWhiteSpace(source) &&
                   source.Contains(_app.Settings.PackageName, StringComparison.Ordinal);
        });

        Assert.That(loaded, Is.True);
        Assert.That(_app.Driver.CurrentPackage, Is.EqualTo(_app.Settings.PackageName));
    }
}
