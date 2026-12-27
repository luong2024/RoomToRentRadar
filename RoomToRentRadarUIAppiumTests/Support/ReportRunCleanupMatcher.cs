namespace RoomToRentRadarUIAppiumTests.Support;

public sealed record MyOpenReportSummary(string Id, string TargetId, string? Note, string Status);

public static class ReportRunCleanupMatcher
{
    public static bool MatchesRun(
        MyOpenReportSummary report,
        IReadOnlySet<string> preExistingReportIds,
        string expectedRoomId,
        string expectedNote,
        string runMarker)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(preExistingReportIds);

        return !string.IsNullOrWhiteSpace(report.Id)
            && !preExistingReportIds.Contains(report.Id)
            && !string.IsNullOrWhiteSpace(expectedRoomId)
            && string.Equals(report.TargetId, expectedRoomId, StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(runMarker)
            && !string.IsNullOrWhiteSpace(report.Note)
            && report.Note.Contains(runMarker, StringComparison.Ordinal)
            && string.Equals(report.Note, expectedNote, StringComparison.Ordinal)
            && string.Equals(report.Status, "Open", StringComparison.Ordinal);
    }

    public static IReadOnlyList<MyOpenReportSummary> FilterMatchingRunReports(
        IEnumerable<MyOpenReportSummary> reports,
        IReadOnlySet<string> preExistingReportIds,
        string expectedRoomId,
        string expectedNote,
        string runMarker)
    {
        ArgumentNullException.ThrowIfNull(reports);

        return reports
            .Where(report => MatchesRun(report, preExistingReportIds, expectedRoomId, expectedNote, runMarker))
            .ToList();
    }

    public static string CaptureVerifiedCreatedReportId(
        IReadOnlyList<MyOpenReportSummary> openReports,
        IReadOnlySet<string> preExistingReportIds,
        string expectedRoomId,
        string expectedNote,
        string runMarker)
    {
        var matchingReports = FilterMatchingRunReports(
            openReports,
            preExistingReportIds,
            expectedRoomId,
            expectedNote,
            runMarker);

        if (matchingReports.Count != 1)
        {
            throw new InvalidOperationException(
                $"Expected exactly one new Open listing report matching room '{expectedRoomId}' and marker '{runMarker}', but found {matchingReports.Count}.");
        }

        return matchingReports[0].Id;
    }

    public static string? TryFindSingleMatchingReportId(
        IEnumerable<MyOpenReportSummary> openReports,
        IReadOnlySet<string> preExistingReportIds,
        string expectedRoomId,
        string expectedNote,
        string runMarker)
    {
        var matchingReports = FilterMatchingRunReports(
            openReports,
            preExistingReportIds,
            expectedRoomId,
            expectedNote,
            runMarker);

        return matchingReports.Count == 1 ? matchingReports[0].Id : null;
    }

    public static async Task<string?> ResolveAndDismissCreatedReportAsync(
        string? verifiedCreatedReportId,
        Func<Task<IReadOnlyList<MyOpenReportSummary>>> fetchOpenReportsAsync,
        IReadOnlySet<string> preExistingReportIds,
        string expectedRoomId,
        string expectedNote,
        string runMarker,
        Func<string, Task> dismissReportAsync)
    {
        ArgumentNullException.ThrowIfNull(fetchOpenReportsAsync);
        ArgumentNullException.ThrowIfNull(dismissReportAsync);

        var reportIdToDismiss = verifiedCreatedReportId;
        if (string.IsNullOrWhiteSpace(reportIdToDismiss))
        {
            var openOnTeardown = await fetchOpenReportsAsync();
            reportIdToDismiss = TryFindSingleMatchingReportId(
                openOnTeardown,
                preExistingReportIds,
                expectedRoomId,
                expectedNote,
                runMarker);
        }

        if (string.IsNullOrWhiteSpace(reportIdToDismiss))
        {
            return null;
        }

        await dismissReportAsync(reportIdToDismiss);
        return reportIdToDismiss;
    }
}
