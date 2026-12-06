using System.Text.Json;
using RoomToRentRadar.Domain.Services;

namespace RoomToRentRadar.Services.Listings.Core;

/// <summary>
/// File-system draft store: <c>{root}/listing-drafts/{userId}/draft.json</c> with the copied photos in
/// <c>photos/</c>. Pure C#: DI passes <c>FileSystem.AppDataDirectory</c> as the root.
/// </summary>
public sealed class FileListingDraftStore : IListingDraftStore
{
    public const string DraftsFolderName = "listing-drafts";
    public const string DraftFileName = "draft.json";
    public const string PhotosFolderName = "photos";

    /// <summary>BR-MED-03: re-upload an unattached photo before its 24 h server lifetime ends.</summary>
    public static readonly TimeSpan UploadExpiryThreshold = TimeSpan.FromHours(23.5);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly string _draftsRoot;

    public FileListingDraftStore(string rootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        _draftsRoot = Path.Combine(rootDirectory, DraftsFolderName);
    }

    /// <summary>True from 23.5 h of age so the PageModel uploads the local copy again before the server expires it.</summary>
    public static bool IsUploadExpired(DateTime uploadedAtUtc, DateTime utcNow) =>
        uploadedAtUtc <= utcNow - UploadExpiryThreshold;

    public async Task<ListingDraftModel?> LoadAsync(string userId, CancellationToken cancellationToken = default)
    {
        var draftPath = GetDraftPath(userId);
        if (!File.Exists(draftPath))
        {
            return null;
        }

        try
        {
            var json = await File.ReadAllTextAsync(draftPath, cancellationToken).ConfigureAwait(false);
            return JsonSerializer.Deserialize<ListingDraftModel>(json, JsonOptions);
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public async Task SaveAsync(string userId, ListingDraftModel draft, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);

        var draftPath = GetDraftPath(userId);
        Directory.CreateDirectory(Path.GetDirectoryName(draftPath)!);

        draft.SavedAtUtc = DateTime.UtcNow;
        var json = JsonSerializer.Serialize(draft, JsonOptions);
        await File.WriteAllTextAsync(draftPath, json, cancellationToken).ConfigureAwait(false);
    }

    public Task DeleteAsync(string userId, CancellationToken cancellationToken = default)
    {
        var userDirectory = GetUserDirectory(userId);
        TryDeleteFile(Path.Combine(userDirectory, DraftFileName));
        TryDeleteDirectory(Path.Combine(userDirectory, PhotosFolderName));
        TryDeleteDirectory(userDirectory);
        return Task.CompletedTask;
    }

    public async Task<string> ImportPhotoAsync(
        string userId,
        string sourceFilePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFilePath);

        var photosDirectory = GetPhotoDirectory(userId);
        var extension = GetSafeExtension(sourceFilePath);
        var storedPath = Path.Combine(photosDirectory, $"{Guid.NewGuid():N}{extension}");

        await using var source = File.OpenRead(sourceFilePath);
        await using var target = new FileStream(
            storedPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 81920,
            useAsync: true);
        await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);

        return storedPath;
    }

    public Task DeletePhotoFileAsync(string storedFilePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(storedFilePath))
        {
            return Task.CompletedTask;
        }

        var draftsRoot = Path.GetFullPath(_draftsRoot) + Path.DirectorySeparatorChar;
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(storedFilePath);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // A corrupted draft.json may hold an invalid path; never fail the user's delete gesture.
            return Task.CompletedTask;
        }

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (fullPath.StartsWith(draftsRoot, comparison))
        {
            TryDeleteFile(fullPath);
        }

        return Task.CompletedTask;
    }

    public string GetPhotoDirectory(string userId)
    {
        var photosDirectory = Path.Combine(GetUserDirectory(userId), PhotosFolderName);
        Directory.CreateDirectory(photosDirectory);
        return photosDirectory;
    }

    private string GetDraftPath(string userId) => Path.Combine(GetUserDirectory(userId), DraftFileName);

    private string GetUserDirectory(string userId) => Path.Combine(_draftsRoot, NormalizeUserId(userId));

    private static string NormalizeUserId(string userId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        var invalidCharacters = Path.GetInvalidFileNameChars();
        var normalized = userId.Trim()
            .Select(character => invalidCharacters.Contains(character) ? '_' : character)
            .ToArray();
        return new string(normalized);
    }

    private static string GetSafeExtension(string sourceFilePath)
    {
        var extension = Path.GetExtension(sourceFilePath);
        if (extension.Length is < 2 or > 10)
        {
            return string.Empty;
        }

        return extension[1..].All(char.IsLetterOrDigit) ? extension.ToLowerInvariant() : string.Empty;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Cleanup failure must never break the editor (UC-30 edge: exit mid-way).
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Cleanup failure must never break the editor (UC-30 edge: exit mid-way).
        }
    }
}
