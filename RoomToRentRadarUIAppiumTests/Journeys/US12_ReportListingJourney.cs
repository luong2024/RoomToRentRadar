using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using RoomToRentRadarUIAppiumTests.Support;

namespace RoomToRentRadarUIAppiumTests.Journeys;

/// <summary>
/// US12 / T12.2 — End-to-end Android UI journeys connecting <c>ReportListingPage</c> (SCR-ROOM-04)
/// to the real <c>POST /api/rooms/{roomId}/reports</c> endpoint (T12.1, UC-15, BR-RPT-01..03, BR-AUTH-07).
/// </summary>
[TestFixture]
public sealed class US12_ReportListingJourney : JourneyBase
{
    private const string TestCleanupNote = "Appium US12 E2E test cleanup";

    [Test]
    public void ReportListing_AsGuest_ShowsSignInPromptAndClosesBackToDetail()
    {
        GoToExploreAsGuestWithDefaultCampusAndNoFilters();

        App.Tap(Locators.RoomCard);
        App.WaitForVisible(Locators.RoomDetailContent);

        App.ScrollToAndTap(Locators.RoomDetailReportListingButton, maxSwipes: 14);

        Assert.Multiple(() =>
        {
            Assert.That(App.WaitForVisible(Locators.ReportGuestPrompt).Displayed, Is.True);
            Assert.That(App.WaitForVisible(Locators.ReportGuestSignInButton).Displayed, Is.True);
        });

        App.Tap(Locators.ReportGuestNotNowButton);
        App.WaitForVisible(Locators.RoomDetailContent);
    }

    [Test]
    public void ReportListing_SignedInStudent_ValidatesOtherNoteSubmitsAndRejectsDuplicate()
    {
        var studentCreds = App.Settings.LoadDemoStudentCredentials();
        var adminCreds = App.Settings.LoadDemoAdminCredentials();
        var studentId = App.Settings.LoadDemoStudentId();

        // Clear any leftover open reports for the demo student so repeated runs never stall on 409.
        DismissOpenListingReportsForReporter(App.Settings.ApiBaseUrl, adminCreds, studentId);

        try
        {
            SignInAsStudent(studentCreds);

            App.Tap(Locators.TabExplore);
            App.WaitForVisible(Locators.RoomCard);
            App.Tap(Locators.RoomCard);
            App.WaitForVisible(Locators.RoomDetailContent);

            App.ScrollToAndTap(Locators.RoomDetailReportListingButton, maxSwipes: 14);
            App.WaitForVisible(Locators.ReportPageTitle);

            // 1. BR-RPT-01 / UC-15 E2: Selecting "Other" (6th row) without a note triggers inline error.
            var reasonRows = WaitForReasonRows(expectedMinimum: 6);
            reasonRows[^1].Click();
            App.Tap(Locators.ReportSubmitButton);
            Assert.That(App.ScrollToVisible(Locators.ReportNoteErrorLabel, maxSwipes: 3).Displayed, Is.True);

            // 2. US12 AC2-AC3 / UC-15 Main: Adding a note and submitting hits POST /api/rooms/{roomId}/reports -> 201.
            App.ScrollToVisible(Locators.ReportNoteEditor, maxSwipes: 4);
            App.EnterText(Locators.ReportNoteEditor, "E2E automated check: price mismatch in description.");
            App.Tap(Locators.ReportSubmitButton);

            Assert.Multiple(() =>
            {
                Assert.That(App.WaitForVisible(Locators.ReportConfirmationTitle).Displayed, Is.True);
                Assert.That(App.WaitForVisible(Locators.ReportConfirmationDoneButton).Displayed, Is.True);
            });

            App.Tap(Locators.ReportConfirmationDoneButton);
            App.WaitForVisible(Locators.RoomDetailContent);

            // 3. BR-RPT-02 / UC-15 E1: Reporting the same room again while still Open surfaces 409 ALREADY_REPORTED.
            App.ScrollToAndTap(Locators.RoomDetailReportListingButton, maxSwipes: 14);
            App.WaitForVisible(Locators.ReportPageTitle);

            var secondRows = WaitForReasonRows(expectedMinimum: 1);
            secondRows[0].Click();
            App.Tap(Locators.ReportSubmitButton);

            Assert.That(App.WaitForVisible(Locators.ReportSubmitErrorBanner).Displayed, Is.True);

            App.Tap(Locators.ReportCloseButton);
            App.WaitForVisible(Locators.RoomDetailContent);
        }
        finally
        {
            DismissOpenListingReportsForReporter(App.Settings.ApiBaseUrl, adminCreds, studentId);
        }
    }

    private void SignInAsStudent(DemoCredentials creds)
    {
        EnsureGuestState();
        App.Tap(Locators.AccountSignInButton);

        App.EnterText(Locators.LoginEmailInput, creds.Email);
        App.EnterText(Locators.LoginPasswordInput, creds.Password);
        App.Tap(Locators.LoginSignInButton);

        App.WaitUntilGone(Locators.LoginSignInButton, App.Settings.InitialLaunchTimeout);
        App.WaitForVisible(Locators.TabExplore);
    }

    private IReadOnlyList<OpenQA.Selenium.Appium.AppiumElement> WaitForReasonRows(int expectedMinimum)
    {
        var wait = App.CreateWait(App.Settings.ExplicitWaitTimeout);
        return wait.Until(_ =>
        {
            var visible = App.FindAllVisible(Locators.ReportReasonRow);
            return visible.Count >= expectedMinimum ? visible : null;
        }) ?? throw new OpenQA.Selenium.WebDriverTimeoutException(
            $"Expected at least {expectedMinimum} '{Locators.ReportReasonRow}' items to be visible.");
    }

    private static void DismissOpenListingReportsForReporter(
        string apiBaseUrl,
        DemoCredentials adminCreds,
        string reporterUserId)
    {
        using var http = new HttpClient { BaseAddress = new Uri(apiBaseUrl), Timeout = TimeSpan.FromSeconds(15) };

        using var loginResponse = http.PostAsJsonAsync(
            "/api/auth/login",
            new { email = adminCreds.Email, password = adminCreds.Password }).GetAwaiter().GetResult();
        if (!loginResponse.IsSuccessStatusCode)
        {
            return;
        }

        using var loginDoc = JsonDocument.Parse(loginResponse.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        if (!loginDoc.RootElement.TryGetProperty("accessToken", out var tokenProp))
        {
            return;
        }

        var token = tokenProp.GetString();
        if (string.IsNullOrWhiteSpace(token))
        {
            return;
        }

        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var listResponse = http.GetAsync(
            "/api/admin/reports?status=Open&targetType=Listing&pageNumber=1&pageSize=50").GetAwaiter().GetResult();
        if (!listResponse.IsSuccessStatusCode)
        {
            return;
        }

        using var listDoc = JsonDocument.Parse(listResponse.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        if (!listDoc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var item in items.EnumerateArray())
        {
            var itemReporterId = item.TryGetProperty("reporterId", out var rProp) ? rProp.GetString() : null;
            if (!string.Equals(itemReporterId, reporterUserId, StringComparison.Ordinal))
            {
                continue;
            }

            var reportId = item.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
            var version = item.TryGetProperty("version", out var verProp) && verProp.TryGetInt32(out var v) ? v : 1;
            if (string.IsNullOrWhiteSpace(reportId))
            {
                continue;
            }

            using var resolveRequest = new HttpRequestMessage(
                HttpMethod.Post,
                $"/api/admin/reports/{Uri.EscapeDataString(reportId)}/resolve")
            {
                Content = JsonContent.Create(new
                {
                    resolution = "Dismissed",
                    action = (string?)null,
                    note = TestCleanupNote
                })
            };
            resolveRequest.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");

            using var resolveResponse = http.SendAsync(resolveRequest).GetAwaiter().GetResult();
        }
    }
}
