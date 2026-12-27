namespace RoomToRentRadarUIAppiumTests.Support;

[TestFixture]
public sealed class ReportRunCleanupMatcherTests
{
    private const string TargetRoomId = "seed-z115";
    private const string RunMarker = "us12-e2e-marker-123";
    private const string SubmittedNote = $"E2E automated check [{RunMarker}]: price mismatch in description.";

    [Test]
    public async Task CaptureAndCleanup_SingleNewReportWithWrongRoomAndMarker_FailsAssertionAndNeverCallsDismiss()
    {
        var preExistingIds = new HashSet<string>(StringComparer.Ordinal) { "rpt-existing" };
        IReadOnlyList<MyOpenReportSummary> apiReports =
        [
            new("rpt-existing", "seed-other-0", "Older report", "Open"),
            new("rpt-different", "seed-other-room", "Unrelated concurrent report", "Open")
        ];
        var dismissedIds = new List<string>();
        string? createdReportId = null;

        Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            try
            {
                createdReportId = ReportRunCleanupMatcher.CaptureVerifiedCreatedReportId(
                    apiReports,
                    preExistingIds,
                    TargetRoomId,
                    SubmittedNote,
                    RunMarker);
            }
            finally
            {
                await ReportRunCleanupMatcher.ResolveAndDismissCreatedReportAsync(
                    createdReportId,
                    () => Task.FromResult(apiReports),
                    preExistingIds,
                    TargetRoomId,
                    SubmittedNote,
                    RunMarker,
                    id =>
                    {
                        dismissedIds.Add(id);
                        return Task.CompletedTask;
                    });
            }
        });

        Assert.Multiple(() =>
        {
            Assert.That(createdReportId, Is.Null);
            Assert.That(dismissedIds, Is.Empty);
        });
    }

    [Test]
    public async Task CaptureAndCleanup_SingleNewReportMatchingRoomMarkerAndOpen_DismissesExactId()
    {
        var preExistingIds = new HashSet<string>(StringComparer.Ordinal) { "rpt-existing" };
        IReadOnlyList<MyOpenReportSummary> apiReports =
        [
            new("rpt-existing", "seed-other-0", "Older report", "Open"),
            new("rpt-correct", TargetRoomId, SubmittedNote, "Open")
        ];
        var dismissedIds = new List<string>();
        var teardownFetchCount = 0;
        string? createdReportId = null;

        try
        {
            createdReportId = ReportRunCleanupMatcher.CaptureVerifiedCreatedReportId(
                apiReports,
                preExistingIds,
                TargetRoomId,
                SubmittedNote,
                RunMarker);
        }
        finally
        {
            await ReportRunCleanupMatcher.ResolveAndDismissCreatedReportAsync(
                createdReportId,
                () =>
                {
                    teardownFetchCount++;
                    return Task.FromResult(apiReports);
                },
                preExistingIds,
                TargetRoomId,
                SubmittedNote,
                RunMarker,
                id =>
                {
                    dismissedIds.Add(id);
                    return Task.CompletedTask;
                });
        }

        Assert.Multiple(() =>
        {
            Assert.That(createdReportId, Is.EqualTo("rpt-correct"));
            Assert.That(dismissedIds, Is.EqualTo(new[] { "rpt-correct" }));
            Assert.That(teardownFetchCount, Is.Zero);
        });
    }

    [Test]
    public async Task ResolveAndDismissCreatedReportAsync_EarlyFailureWithMixedReports_DismissesOnlyMatchingRunReport()
    {
        var preExistingIds = new HashSet<string>(StringComparer.Ordinal) { "rpt-existing" };
        IReadOnlyList<MyOpenReportSummary> teardownReports =
        [
            new("rpt-existing", TargetRoomId, SubmittedNote, "Open"),
            new("rpt-wrong-room", "seed-other", SubmittedNote, "Open"),
            new("rpt-wrong-marker", TargetRoomId, "Different note", "Open"),
            new("rpt-closed", TargetRoomId, SubmittedNote, "Dismissed"),
            new("rpt-exact", TargetRoomId, SubmittedNote, "Open")
        ];
        var dismissedIds = new List<string>();

        var dismissed = await ReportRunCleanupMatcher.ResolveAndDismissCreatedReportAsync(
            verifiedCreatedReportId: null,
            () => Task.FromResult(teardownReports),
            preExistingIds,
            TargetRoomId,
            SubmittedNote,
            RunMarker,
            id =>
            {
                dismissedIds.Add(id);
                return Task.CompletedTask;
            });

        Assert.Multiple(() =>
        {
            Assert.That(dismissed, Is.EqualTo("rpt-exact"));
            Assert.That(dismissedIds, Is.EqualTo(new[] { "rpt-exact" }));
        });
    }

    [TestCase("rpt-existing", TargetRoomId, SubmittedNote, "Open")]
    [TestCase("rpt-new", "seed-other-room", SubmittedNote, "Open")]
    [TestCase("rpt-new", TargetRoomId, "Note without run marker", "Open")]
    [TestCase("rpt-new", TargetRoomId, null, "Open")]
    [TestCase("rpt-new", TargetRoomId, SubmittedNote, "Dismissed")]
    public async Task ResolveAndDismissCreatedReportAsync_NonMatchingCandidate_NeverCallsDismiss(
        string id,
        string targetId,
        string? note,
        string status)
    {
        var preExistingIds = new HashSet<string>(StringComparer.Ordinal) { "rpt-existing" };
        IReadOnlyList<MyOpenReportSummary> teardownReports = [new(id, targetId, note, status)];
        var dismissedIds = new List<string>();

        var dismissed = await ReportRunCleanupMatcher.ResolveAndDismissCreatedReportAsync(
            verifiedCreatedReportId: null,
            () => Task.FromResult(teardownReports),
            preExistingIds,
            TargetRoomId,
            SubmittedNote,
            RunMarker,
            dismissId =>
            {
                dismissedIds.Add(dismissId);
                return Task.CompletedTask;
            });

        Assert.Multiple(() =>
        {
            Assert.That(dismissed, Is.Null);
            Assert.That(dismissedIds, Is.Empty);
        });
    }

    [Test]
    public async Task ResolveAndDismissCreatedReportAsync_MultipleMatchingCandidates_DoesNotGuessAndNeverCallsDismiss()
    {
        var preExistingIds = new HashSet<string>(StringComparer.Ordinal);
        IReadOnlyList<MyOpenReportSummary> teardownReports =
        [
            new("rpt-1", TargetRoomId, SubmittedNote, "Open"),
            new("rpt-2", TargetRoomId, SubmittedNote, "Open")
        ];
        var dismissedIds = new List<string>();

        var dismissed = await ReportRunCleanupMatcher.ResolveAndDismissCreatedReportAsync(
            verifiedCreatedReportId: null,
            () => Task.FromResult(teardownReports),
            preExistingIds,
            TargetRoomId,
            SubmittedNote,
            RunMarker,
            id =>
            {
                dismissedIds.Add(id);
                return Task.CompletedTask;
            });

        Assert.Multiple(() =>
        {
            Assert.That(dismissed, Is.Null);
            Assert.That(dismissedIds, Is.Empty);
        });
    }
}
