namespace RoomToRentRadarUnitTests.TestInfrastructure;

/// <summary>
/// Best-effort cleanup for temporary SQLite database files and their sidecars.
/// </summary>
internal static class SqliteTempFileCleanup
{
    private static readonly string[] SidecarSuffixes = [string.Empty, "-wal", "-shm", "-journal"];

    public static void DeleteWithSidecars(string? databasePath)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
        {
            return;
        }

        foreach (var suffix in SidecarSuffixes)
        {
            var path = databasePath + suffix;
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
                // Best-effort cleanup for temporary SQLite sidecar files.
            }
        }
    }
}
