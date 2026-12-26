using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using RoomToRentRadarUIAppiumTests.Support;

namespace RoomToRentRadarUIAppiumTests.Journeys;

/// <summary>
/// US12 / T12.2 — End-to-end Android UI journeys connecting <c>ReportListingPage</c> (SCR-ROOM-04)
/// to the real <c>POST /api/rooms/{roomId}/reports</c> endpoint (T12.1, UC-15, BR-RPT-01..04, BR-AUTH-07).
/// </summary>
[TestFixture]
public sealed class US12_ReportListingJourney : JourneyBase
{
    private const string DefaultCampusId = "ICTU";
    private const string TestCleanupNote = "Appium US12 E2E test cleanup";
    private const string ListingTitleVi = "Báo cáo tin đăng này";
    private const string AlreadyReportedMessageEn = "You have already reported this listing.";
    private const string AlreadyReportedMessageVi = "Bạn đã báo cáo tin đăng này.";
    private const int ApiPageSize = 50;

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
    public async Task ReportListing_SignedInStudent_ValidatesOtherNoteSubmitsAndRejectsDuplicate()
    {
        var studentCreds = App.Settings.LoadDemoStudentCredentials();
        var adminCreds = App.Settings.LoadDemoAdminCredentials();

        using var http = CreateApiClient(App.Settings.ApiBaseUrl);

        // Snapshot pre-existing Open reports without modifying them (GUARDRAILS §1.5.6, BR-RPT-04/08, UC-42).
        var studentToken = await SignInViaApiAsync(http, studentCreds);
        var preExistingReports = await ListAllMyOpenListingReportsAsync(http, studentToken);
        var preExistingReportIds = preExistingReports.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var preExistingReportedRoomIds = preExistingReports.Select(r => r.TargetId).ToHashSet(StringComparer.Ordinal);

        var availableRooms = await ListAvailableRoomsAsync(http, DefaultCampusId);
        var targetRoom = availableRooms.FirstOrDefault(r => !preExistingReportedRoomIds.Contains(r.Id));
        Assert.That(
            targetRoom,
            Is.Not.Null,
            $"No unreported listing is available on campus '{DefaultCampusId}' for the demo student. " +
            "Run Appium against an isolated SQLite database (see RoomToRentRadarUIAppiumTests/README.md).");

        var runMarker = $"us12-e2e-{Guid.NewGuid():N}";
        var submittedNote = $"E2E automated check [{runMarker}]: price mismatch in description.";

        string? createdReportId = null;
        Exception? testFailure = null;
        try
        {
            GoToExploreAsGuestWithDefaultCampusAndNoFilters();
            SignInAsStudent(studentCreds);

            App.Tap(Locators.TabExplore);
            App.WaitForVisible(Locators.RoomCard);
            OpenRoomCardByTitle(targetRoom!.Title);

            App.ScrollToAndTap(Locators.RoomDetailReportListingButton, maxSwipes: 14);
            var pageTitle = App.WaitForVisible(Locators.ReportPageTitle).Text?.Trim();
            var expectedAlreadyReportedMessage = string.Equals(pageTitle, ListingTitleVi, StringComparison.Ordinal)
                ? AlreadyReportedMessageVi
                : AlreadyReportedMessageEn;

            // 1. BR-RPT-01 / UC-15 E2: Selecting "Other" (6th row) without a note triggers inline error.
            var reasonRows = WaitForReasonRows(expectedMinimum: 6);
            reasonRows[^1].Click();
            App.Tap(Locators.ReportSubmitButton);
            Assert.That(App.ScrollToVisible(Locators.ReportNoteErrorLabel, maxSwipes: 3).Displayed, Is.True);

            // 2. US12 AC2-AC3 / UC-15 Main: Adding a note and submitting hits POST /api/rooms/{roomId}/reports -> 201.
            App.ScrollToVisible(Locators.ReportNoteEditor, maxSwipes: 4);
            App.EnterText(Locators.ReportNoteEditor, submittedNote);
            App.Tap(Locators.ReportSubmitButton);

            Assert.Multiple(() =>
            {
                Assert.That(App.WaitForVisible(Locators.ReportConfirmationTitle).Displayed, Is.True);
                Assert.That(App.WaitForVisible(Locators.ReportConfirmationDoneButton).Displayed, Is.True);
            });

            // Capture the exact report ID created by this run so cleanup only touches this run's data.
            var openAfterFirstSubmit = await ListAllMyOpenListingReportsAsync(http, studentToken);
            var newlyCreatedReports = openAfterFirstSubmit
                .Where(r => !preExistingReportIds.Contains(r.Id))
                .ToList();

            Assert.That(
                newlyCreatedReports,
                Has.Count.EqualTo(1),
                "Expected exactly one new Open listing report to be created by this test run.");

            var createdReport = newlyCreatedReports[0];
            createdReportId = createdReport.Id;

            Assert.Multiple(() =>
            {
                Assert.That(createdReport.TargetId, Is.EqualTo(targetRoom.Id));
                Assert.That(createdReport.Note, Is.EqualTo(submittedNote));
                Assert.That(createdReport.Status, Is.EqualTo("Open"));
            });

            App.Tap(Locators.ReportConfirmationDoneButton);
            App.WaitForVisible(Locators.RoomDetailContent);

            // 3. BR-RPT-02 / UC-15 E1: Reporting the same room again while Open surfaces 409 ALREADY_REPORTED
            //    with the exact localized message and creates no additional report.
            App.ScrollToAndTap(Locators.RoomDetailReportListingButton, maxSwipes: 14);
            App.WaitForVisible(Locators.ReportPageTitle);

            var secondRows = WaitForReasonRows(expectedMinimum: 1);
            secondRows[0].Click();
            App.Tap(Locators.ReportSubmitButton);

            var errorBanner = App.WaitForVisible(Locators.ReportSubmitErrorBanner);
            var errorMessage = App.WaitForVisible(Locators.ReportSubmitErrorMessage);
            Assert.Multiple(() =>
            {
                Assert.That(errorBanner.Displayed, Is.True);
                Assert.That(errorMessage.Displayed, Is.True);
                Assert.That(errorMessage.Text?.Trim(), Is.EqualTo(expectedAlreadyReportedMessage));
            });

            var openAfterDuplicateAttempt = await ListAllMyOpenListingReportsAsync(http, studentToken);
            var newlyCreatedAfterDuplicate = openAfterDuplicateAttempt
                .Where(r => !preExistingReportIds.Contains(r.Id))
                .ToList();

            Assert.Multiple(() =>
            {
                Assert.That(openAfterDuplicateAttempt.Count, Is.EqualTo(openAfterFirstSubmit.Count));
                Assert.That(
                    newlyCreatedAfterDuplicate.Select(r => r.Id).ToArray(),
                    Is.EqualTo(new[] { createdReportId }));
            });

            App.Tap(Locators.ReportCloseButton);
            App.WaitForVisible(Locators.RoomDetailContent);
        }
        catch (Exception ex)
        {
            testFailure = ex;
            throw;
        }
        finally
        {
            try
            {
                if (string.IsNullOrWhiteSpace(createdReportId))
                {
                    var openOnTeardown = await ListAllMyOpenListingReportsAsync(http, studentToken);
                    createdReportId = openOnTeardown
                        .FirstOrDefault(r =>
                            !preExistingReportIds.Contains(r.Id)
                            && string.Equals(r.TargetId, targetRoom!.Id, StringComparison.Ordinal)
                            && string.Equals(r.Note, submittedNote, StringComparison.Ordinal))
                        ?.Id;
                }

                if (!string.IsNullOrWhiteSpace(createdReportId))
                {
                    await DismissCreatedReportAsync(http, adminCreds, createdReportId);
                }
            }
            catch (Exception cleanupEx) when (testFailure is not null)
            {
                throw new AggregateException(
                    $"Test failed and cleanup of report '{createdReportId ?? "<unknown>"}' also failed.",
                    testFailure,
                    cleanupEx);
            }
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

    private void OpenRoomCardByTitle(string targetTitle)
    {
        for (var swipe = 0; swipe <= 10; swipe++)
        {
            var visibleTitles = App.FindAllVisible(Locators.RoomCardTitle);
            var match = visibleTitles.FirstOrDefault(el =>
                string.Equals(el.Text?.Trim(), targetTitle, StringComparison.Ordinal));
            if (match is not null)
            {
                match.Click();
                App.WaitForVisible(Locators.RoomDetailContent);
                var detailTitle = App.WaitForVisible(Locators.RoomDetailTitle).Text?.Trim();
                Assert.That(detailTitle, Is.EqualTo(targetTitle));
                return;
            }

            if (swipe < 10)
            {
                App.ScrollDown(0.55);
            }
        }

        Assert.Fail($"Could not locate listing card '{targetTitle}' on Explore.");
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

    private static HttpClient CreateApiClient(string apiBaseUrl) =>
        new() { BaseAddress = new Uri(apiBaseUrl), Timeout = TimeSpan.FromSeconds(15) };

    private static async Task<string> SignInViaApiAsync(HttpClient http, DemoCredentials creds)
    {
        using var response = await http.PostAsJsonAsync(
            "/api/auth/login",
            new { email = creds.Email, password = creds.Password });
        var body = await ReadSuccessfulBodyAsync(response, $"POST /api/auth/login ({creds.Email})");

        using var doc = JsonDocument.Parse(body);
        var token = doc.RootElement.TryGetProperty("accessToken", out var tokenProp)
            ? tokenProp.GetString()
            : null;
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException(
                $"POST /api/auth/login for '{creds.Email}' returned no accessToken.");
        }

        return token;
    }

    private static async Task<IReadOnlyList<AvailableRoomSummary>> ListAvailableRoomsAsync(
        HttpClient http,
        string campusId)
    {
        using var response = await http.GetAsync(
            $"/api/rooms?campusId={Uri.EscapeDataString(campusId)}&pageNumber=1&pageSize={ApiPageSize}");
        var body = await ReadSuccessfulBodyAsync(response, $"GET /api/rooms?campusId={campusId}");

        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("GET /api/rooms response did not contain an 'items' array.");
        }

        var rooms = new List<AvailableRoomSummary>();
        foreach (var item in items.EnumerateArray())
        {
            var id = item.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
            var title = item.TryGetProperty("title", out var titleProp) ? titleProp.GetString() : null;
            if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(title))
            {
                rooms.Add(new AvailableRoomSummary(id, title));
            }
        }

        return rooms;
    }

    private static async Task<IReadOnlyList<MyOpenReportSummary>> ListAllMyOpenListingReportsAsync(
        HttpClient http,
        string studentAccessToken)
    {
        var results = new List<MyOpenReportSummary>();
        var pageNumber = 1;

        while (true)
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"/api/me/reports?status=Open&targetType=Listing&pageNumber={pageNumber}&pageSize={ApiPageSize}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", studentAccessToken);

            using var response = await http.SendAsync(request);
            var body = await ReadSuccessfulBodyAsync(
                response,
                $"GET /api/me/reports (page {pageNumber})");

            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidOperationException("GET /api/me/reports response did not contain an 'items' array.");
            }

            var totalCount = doc.RootElement.TryGetProperty("totalCount", out var totalProp) && totalProp.TryGetInt32(out var total)
                ? total
                : 0;

            var pageItemCount = 0;
            foreach (var item in items.EnumerateArray())
            {
                pageItemCount++;
                var id = item.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
                var targetId = item.TryGetProperty("targetId", out var targetProp) ? targetProp.GetString() : null;
                var note = item.TryGetProperty("note", out var noteProp) ? noteProp.GetString() : null;
                var status = item.TryGetProperty("status", out var statusProp) ? statusProp.GetString() : null;

                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(targetId))
                {
                    throw new InvalidOperationException("GET /api/me/reports returned a report item without id/targetId.");
                }

                results.Add(new MyOpenReportSummary(id, targetId, note, status ?? string.Empty));
            }

            if (pageItemCount == 0 || results.Count >= totalCount)
            {
                break;
            }

            pageNumber++;
        }

        return results;
    }

    private static async Task DismissCreatedReportAsync(
        HttpClient http,
        DemoCredentials adminCreds,
        string reportId)
    {
        var adminToken = await SignInViaApiAsync(http, adminCreds);

        using var detailRequest = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/admin/reports/{Uri.EscapeDataString(reportId)}");
        detailRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        using var detailResponse = await http.SendAsync(detailRequest);
        var detailBody = await ReadSuccessfulBodyAsync(
            detailResponse,
            $"GET /api/admin/reports/{reportId}");

        using var detailDoc = JsonDocument.Parse(detailBody);
        if (!detailDoc.RootElement.TryGetProperty("version", out var versionProp)
            || !versionProp.TryGetInt32(out var version)
            || version < 1)
        {
            throw new InvalidOperationException(
                $"GET /api/admin/reports/{reportId} did not return a valid concurrency version.");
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
        resolveRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        resolveRequest.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");

        using var resolveResponse = await http.SendAsync(resolveRequest);
        var resolveBody = await ReadSuccessfulBodyAsync(
            resolveResponse,
            $"POST /api/admin/reports/{reportId}/resolve");

        using var resolveDoc = JsonDocument.Parse(resolveBody);
        var resolvedStatus = resolveDoc.RootElement.TryGetProperty("status", out var statusProp)
            ? statusProp.GetString()
            : null;
        if (!string.Equals(resolvedStatus, "Dismissed", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Expected cleanup resolve for report '{reportId}' to return status 'Dismissed', but got '{resolvedStatus ?? "<null>"}'.");
        }
    }

    private static async Task<string> ReadSuccessfulBodyAsync(HttpResponseMessage response, string operation)
    {
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"{operation} failed with HTTP {(int)response.StatusCode} ({response.StatusCode}). Body: {body}",
                inner: null,
                statusCode: response.StatusCode);
        }

        return body;
    }

    private sealed record AvailableRoomSummary(string Id, string Title);

    private sealed record MyOpenReportSummary(string Id, string TargetId, string? Note, string Status);
}
