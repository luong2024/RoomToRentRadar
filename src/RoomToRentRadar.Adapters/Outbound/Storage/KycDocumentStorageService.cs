using Azure;
using Azure.Storage;
using Azure.Storage.Blobs;
using Azure.Storage.Sas;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Adapters.Outbound.Storage;

public sealed class KycDocumentStorageService : IKycDocumentStorageService
{
    public const string DefaultAzuriteAccountName = "devstoreaccount1";
    public const string DefaultAzuriteAccountKey =
        "Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==";

    private readonly StorageSharedKeyCredential _credential;
    private readonly string _allowedContainer;
    private readonly string _accountName;
    private readonly HashSet<string> _allowedHosts;
    private readonly TimeProvider _timeProvider;
    private readonly bool _isDevelopmentOrTesting;
    private readonly string _blobBaseUri;
    private readonly IKycBlobBackend _blobBackend;
    private readonly ILogger<KycDocumentStorageService>? _logger;
    private readonly IKycUploadRateLimiter _rateLimiter;
    private readonly SimulatedKycBlobStore _simulatedBlobs = new();

    public bool SimulateCopyFailure { get => _simulatedBlobs.SimulateCopyFailure; set => _simulatedBlobs.SimulateCopyFailure = value; }

    public KycDocumentStorageService(
        IConfiguration? configuration = null,
        IHostEnvironment? environment = null,
        TimeProvider? timeProvider = null,
        BlobContainerClient? blobContainerClient = null,
        ILogger<KycDocumentStorageService>? logger = null,
        IKycUploadRateLimiter? rateLimiter = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _allowedContainer = configuration?["KycStorage:ContainerName"] ?? "kyc";
        _isDevelopmentOrTesting = IsDevelopmentOrTestEnvironment(configuration, environment);

        var (accountName, accountKey) = ResolveCredentials(configuration, _isDevelopmentOrTesting);
        _accountName = accountName;
        _credential = new StorageSharedKeyCredential(accountName, accountKey);
        _allowedHosts = ResolveAllowedHosts(configuration, _accountName, _isDevelopmentOrTesting);
        _blobBaseUri = ResolveBlobBaseUri(configuration, accountName, _isDevelopmentOrTesting);
        _blobBackend = blobContainerClient is not null
            ? new AzureKycBlobBackend(() => blobContainerClient)
            : _isDevelopmentOrTesting
                ? _simulatedBlobs
                : new AzureKycBlobBackend(() => new BlobServiceClient(new Uri(_blobBaseUri), _credential).GetBlobContainerClient(_allowedContainer));
        _logger = logger;
        _rateLimiter = rateLimiter ?? new InMemoryKycUploadRateLimiter(_timeProvider, 10, TimeSpan.FromMinutes(5));
    }

    public void RegisterSimulatedBlob(
        string blobName,
        string contentType = "image/jpeg",
        long contentLength = 0,
        byte[]? content = null)
    {
        var data = content ?? CreateMinimalImage(contentType);
        var length = contentLength > 0 ? contentLength : data.Length;
        _simulatedBlobs.Register(blobName, contentType, length, data);
    }

    private static bool IsDevelopmentOrTestEnvironment(IConfiguration? configuration, IHostEnvironment? environment)
    {
        if (environment is not null)
        {
            return environment.IsDevelopment() ||
                   environment.EnvironmentName.Equals("Testing", StringComparison.OrdinalIgnoreCase) ||
                   environment.EnvironmentName.Equals("Test", StringComparison.OrdinalIgnoreCase);
        }

        var envName = configuration?["ASPNETCORE_ENVIRONMENT"]
            ?? configuration?["DOTNET_ENVIRONMENT"]
            ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
            ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");

        if (string.IsNullOrWhiteSpace(envName))
        {
            return false;
        }

        return string.Equals(envName, "Development", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(envName, "Testing", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(envName, "Test", StringComparison.OrdinalIgnoreCase);
    }

    private static (string AccountName, string AccountKey) ResolveCredentials(
        IConfiguration? configuration,
        bool isDevelopmentOrTest)
    {
        var connString = configuration?["AzureStorage:ConnectionString"]
            ?? configuration?["Storage:ConnectionString"]
            ?? configuration?["ConnectionStrings:AzureStorage"]
            ?? configuration?["KycStorage:ConnectionString"];

        if (!string.IsNullOrWhiteSpace(connString))
        {
            if (connString.Equals("UseDevelopmentStorage=true", StringComparison.OrdinalIgnoreCase))
            {
                if (!isDevelopmentOrTest)
                {
                    throw new InvalidOperationException(
                        "Development storage credentials (UseDevelopmentStorage=true) cannot be used in a Production environment. Explicit Azure Storage credentials are required.");
                }

                return (DefaultAzuriteAccountName, DefaultAzuriteAccountKey);
            }

            var parsed = ParseConnectionString(connString);
            if (parsed.HasValue)
            {
                if (!isDevelopmentOrTest &&
                    string.Equals(parsed.Value.AccountName, DefaultAzuriteAccountName, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        "Default Azurite credentials cannot be used in a Production environment. Explicit Azure Storage credentials are required.");
                }

                return parsed.Value;
            }
        }

        var name = configuration?["KycStorage:AccountName"]
            ?? configuration?["AzureStorage:AccountName"]
            ?? configuration?["Storage:AccountName"];

        var key = configuration?["KycStorage:AccountKey"]
            ?? configuration?["AzureStorage:AccountKey"]
            ?? configuration?["Storage:AccountKey"];

        if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(key))
        {
            if (!isDevelopmentOrTest &&
                string.Equals(name, DefaultAzuriteAccountName, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "Default Azurite credentials cannot be used in a Production environment. Explicit Azure Storage credentials are required.");
            }

            return (name, key);
        }

        if (!isDevelopmentOrTest)
        {
            throw new InvalidOperationException(
                "KYC document storage credentials (AzureStorage:ConnectionString or KycStorage:AccountName and KycStorage:AccountKey) must be explicitly configured in Production. Fallback to default Azurite credentials is not permitted in Production.");
        }

        return (DefaultAzuriteAccountName, DefaultAzuriteAccountKey);
    }

    private static HashSet<string> ResolveAllowedHosts(
        IConfiguration? configuration,
        string accountName,
        bool isDevelopmentOrTest)
    {
        var hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Standard Azure Storage account host
        hosts.Add($"{accountName}.blob.core.windows.net");

        // Local development/Azurite hosts
        if (isDevelopmentOrTest || string.Equals(accountName, DefaultAzuriteAccountName, StringComparison.OrdinalIgnoreCase))
        {
            hosts.Add("127.0.0.1");
            hosts.Add("localhost");
            hosts.Add("azurite");
            hosts.Add($"{DefaultAzuriteAccountName}.blob.core.windows.net");
        }

        // Custom domain or configured endpoints
        var allowedHostsConfig = configuration?["KycStorage:AllowedHosts"]
            ?? configuration?["AzureStorage:AllowedHosts"];
        if (!string.IsNullOrWhiteSpace(allowedHostsConfig))
        {
            foreach (var h in allowedHostsConfig.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                hosts.Add(h);
            }
        }

        var customDomain = configuration?["KycStorage:CustomDomain"]
            ?? configuration?["AzureStorage:CustomDomain"];
        if (!string.IsNullOrWhiteSpace(customDomain))
        {
            hosts.Add(customDomain.Trim());
        }

        var blobEndpoint = configuration?["KycStorage:BlobEndpoint"]
            ?? configuration?["AzureStorage:BlobEndpoint"];
        if (!string.IsNullOrWhiteSpace(blobEndpoint) && !Uri.TryCreate(blobEndpoint, UriKind.Absolute, out _))
        {
            if (!isDevelopmentOrTest)
            {
                throw new InvalidOperationException("KycStorage:BlobEndpoint must be an absolute HTTPS URI in Production.");
            }
        }

        if (!string.IsNullOrWhiteSpace(blobEndpoint) && Uri.TryCreate(blobEndpoint, UriKind.Absolute, out var endpointUri))
        {
            hosts.Add(endpointUri.Host);
        }

        return hosts;
    }

    private static string ResolveBlobBaseUri(
        IConfiguration? configuration,
        string accountName,
        bool isDevelopmentOrTest)
    {
        var blobEndpoint = configuration?["KycStorage:BlobEndpoint"]
            ?? configuration?["AzureStorage:BlobEndpoint"];

        if (!string.IsNullOrWhiteSpace(blobEndpoint) && Uri.TryCreate(blobEndpoint, UriKind.Absolute, out var endpointUri))
        {
            if (!isDevelopmentOrTest && !string.Equals(endpointUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("KycStorage:BlobEndpoint must use HTTPS in Production.");
            }

            return endpointUri.ToString().TrimEnd('/');
        }

        if (isDevelopmentOrTest && string.Equals(accountName, DefaultAzuriteAccountName, StringComparison.OrdinalIgnoreCase))
        {
            return $"http://127.0.0.1:10000/{accountName}";
        }

        return $"https://{accountName}.blob.core.windows.net";
    }

    private static (string AccountName, string AccountKey)? ParseConnectionString(string connectionString)
    {
        string? accountName = null;
        string? accountKey = null;

        var parts = connectionString.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var part in parts)
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) continue;

            var key = part[..eq].Trim();
            var val = part[(eq + 1)..].Trim();

            if (key.Equals("AccountName", StringComparison.OrdinalIgnoreCase))
                accountName = val;
            else if (key.Equals("AccountKey", StringComparison.OrdinalIgnoreCase))
                accountKey = val;
        }

        if (!string.IsNullOrWhiteSpace(accountName) && !string.IsNullOrWhiteSpace(accountKey))
            return (accountName, accountKey);

        return null;
    }

    public void ValidateDocumentUrl(string? rawBlobPath)
    {
        if (string.IsNullOrWhiteSpace(rawBlobPath))
        {
            throw new ArgumentException("The blob path cannot be null or empty.", nameof(rawBlobPath));
        }

        if (!Uri.TryCreate(rawBlobPath.Trim(), UriKind.Absolute, out var uri))
        {
            throw new ArgumentException("The provided blob path is not a valid absolute URI.", nameof(rawBlobPath));
        }

        if (!_isDevelopmentOrTesting && !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("KYC document storage requires HTTPS scheme in Production.");
        }

        var blobUriBuilder = new BlobUriBuilder(uri);
        if (string.IsNullOrWhiteSpace(blobUriBuilder.BlobContainerName) || string.IsNullOrWhiteSpace(blobUriBuilder.BlobName))
        {
            throw new ArgumentException("The provided blob URI must contain both a container name and a blob name.", nameof(rawBlobPath));
        }

        // 1. Container validation: EXACT match required (case-insensitive)
        if (!string.Equals(blobUriBuilder.BlobContainerName, _allowedContainer, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Blob container '{blobUriBuilder.BlobContainerName}' is not authorized for KYC documents. Expected '{_allowedContainer}'.");
        }

        // 2. Host validation: Host must be in authorized hosts
        if (!_allowedHosts.Contains(uri.Host))
        {
            throw new InvalidOperationException($"Blob host '{uri.Host}' is not authorized for KYC documents.");
        }

        // 3. Storage account validation: If account is specified in the URI, must match configured account
        if (!string.IsNullOrWhiteSpace(blobUriBuilder.AccountName) &&
            !string.Equals(blobUriBuilder.AccountName, _accountName, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Storage account '{blobUriBuilder.AccountName}' in blob URI does not match configured account '{_accountName}'.");
        }
    }

    public bool IsAuthorizedDocumentUrl(string? rawBlobPath)
    {
        try
        {
            ValidateDocumentUrl(rawBlobPath);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public async Task<KycUploadUrlResponse> GeneratePresignedUploadUrlAsync(
        Guid userId,
        string documentSide,
        string contentType,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            throw new ArgumentException("Content type cannot be empty.", nameof(contentType));
        }

        var normalizedType = contentType.Trim().ToLowerInvariant();
        var ext = normalizedType switch
        {
            "image/jpeg" => ".jpg",
            "image/jpg" => ".jpg",
            "image/png" => ".png",
            _ => throw new InvalidOperationException($"Unsupported content type '{contentType}'. Only image/jpeg and image/png are allowed.")
        };

        var normalizedSide = NormalizeDocumentSide(documentSide);

        // Atomic rate limiting per user (with sliding window and bucket eviction)
        var now = _timeProvider.GetUtcNow();
        await _rateLimiter.CheckAndAcquireAsync(userId, cancellationToken);

        // Clean up previous unpromoted staging uploads for this user and side to avoid orphaned staging storage consumption
        await CleanupStagingBlobsAsync(userId, normalizedSide, cancellationToken);

        // Staging blobs start with staging/{userId:D}/ to allow strict prefix filtering in Storage Lifecycle Policies
        var blobName = $"staging/{userId:D}/{normalizedSide}/{Guid.NewGuid():N}{ext}";
        var expiresOn = now.AddMinutes(10);

        var sasBuilder = new BlobSasBuilder
        {
            BlobContainerName = _allowedContainer,
            BlobName = blobName,
            Resource = "b",
            StartsOn = now.AddMinutes(-5),
            ExpiresOn = expiresOn,
            Protocol = ResolveSasProtocol()
        };

        sasBuilder.SetPermissions(BlobSasPermissions.Create);

        var fullUri = new Uri($"{_blobBaseUri}/{_allowedContainer}/{blobName}");
        var blobUriBuilder = new BlobUriBuilder(fullUri)
        {
            Sas = sasBuilder.ToSasQueryParameters(_credential)
        };

        var uploadUrl = blobUriBuilder.ToUri().ToString();

        return new KycUploadUrlResponse(blobName, uploadUrl, expiresOn);
    }

    public async Task ValidateUploadedDocumentAsync(
        Guid userId,
        string blobName,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(blobName))
        {
            throw new ArgumentException("The blob name cannot be null or empty.", nameof(blobName));
        }

        var expectedPrefix = $"staging/{userId:D}/";
        var legacyPrefix = $"{userId:D}/kyc/staging/";
        if (!blobName.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase) &&
            !blobName.StartsWith(legacyPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The KYC document does not belong to the current user.");
        }

        var ext = Path.GetExtension(blobName);
        if (!string.Equals(ext, ".jpg", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(ext, ".jpeg", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(ext, ".png", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Invalid KYC document file extension '{ext}'. Only JPEG and PNG images are permitted.");
        }

        const long maxSizeBytes = 5 * 1024 * 1024; // 5 MB
        string contentType;
        long contentLength;
        byte[] imageContent;

        try
        {
            var result = await _blobBackend.ReadAsync(blobName, maxSizeBytes, cancellationToken);
            contentType = result.ContentType;
            contentLength = result.ContentLength;
            if (contentLength > maxSizeBytes)
            {
                await TryDeleteBlobAsync(blobName, cancellationToken);
                throw new InvalidOperationException($"KYC document file size ({contentLength} bytes) exceeds the maximum allowed limit of 5 MB.");
            }

            imageContent = result.Content ?? throw new InvalidOperationException("The KYC document content could not be read.");
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            throw new InvalidOperationException("The KYC document blob does not exist in storage.", ex);
        }

        if (!string.Equals(contentType, "image/jpeg", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(contentType, "image/jpg", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(contentType, "image/png", StringComparison.OrdinalIgnoreCase))
        {
            await TryDeleteBlobAsync(blobName, cancellationToken);
            throw new InvalidOperationException($"Invalid KYC document content type '{contentType}'. Only image/jpeg and image/png are permitted.");
        }

        try
        {
            KycImageValidator.ValidateImageContent(imageContent, contentType);
        }
        catch
        {
            await TryDeleteBlobAsync(blobName, cancellationToken);
            throw;
        }
    }

    public async Task<string> ValidateAndPromoteUploadedDocumentAsync(
        Guid userId,
        string documentSide,
        string blobName,
        CancellationToken cancellationToken = default)
    {
        var normalizedSide = NormalizeDocumentSide(documentSide);
        var expectedPrefix = $"staging/{userId:D}/{normalizedSide}/";
        var legacyPrefix = $"{userId:D}/kyc/staging/{normalizedSide}/";
        if (!blobName.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase) &&
            !blobName.StartsWith(legacyPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"The KYC document is not a staging upload for the {normalizedSide} side.");
        }

        await ValidateUploadedDocumentAsync(userId, blobName, cancellationToken);
        var verifiedBlobName = blobName.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase)
            ? blobName.Replace(expectedPrefix, $"verified/{userId:D}/{normalizedSide}/", StringComparison.OrdinalIgnoreCase)
            : blobName.Replace(legacyPrefix, $"{userId:D}/kyc/verified/{normalizedSide}/", StringComparison.OrdinalIgnoreCase);

        await _blobBackend.PromoteAsync(blobName, verifiedBlobName, cancellationToken);

        return verifiedBlobName;
    }

    public Task<string?> GeneratePresignedReadUrlAsync(
        string? rawBlobPath,
        TimeSpan validDuration,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rawBlobPath))
        {
            return Task.FromResult<string?>(null);
        }

        BlobUriBuilder blobUriBuilder;
        if (Uri.TryCreate(rawBlobPath.Trim(), UriKind.Absolute, out var uri))
        {
            ValidateDocumentUrl(rawBlobPath);
            blobUriBuilder = new BlobUriBuilder(uri);
        }
        else
        {
            var cleanBlobName = rawBlobPath.Trim().TrimStart('/');
            var fullUri = new Uri($"{_blobBaseUri}/{_allowedContainer}/{cleanBlobName}");
            blobUriBuilder = new BlobUriBuilder(fullUri);
        }

        var duration = validDuration > TimeSpan.Zero ? validDuration : TimeSpan.FromMinutes(15);
        var now = _timeProvider.GetUtcNow();
        var expiresOn = now.Add(duration);

        var sasBuilder = new BlobSasBuilder
        {
            BlobContainerName = blobUriBuilder.BlobContainerName,
            BlobName = blobUriBuilder.BlobName,
            Resource = "b",
            StartsOn = now.AddMinutes(-5),
            ExpiresOn = expiresOn,
            Protocol = ResolveSasProtocol()
        };
        sasBuilder.SetPermissions(BlobSasPermissions.Read);

        var sasQueryParameters = sasBuilder.ToSasQueryParameters(_credential);
        blobUriBuilder.Sas = sasQueryParameters;

        return Task.FromResult<string?>(blobUriBuilder.ToUri().ToString());
    }

    private SasProtocol ResolveSasProtocol()
    {
        if (!_isDevelopmentOrTesting)
        {
            return SasProtocol.Https; // Production always requires HTTPS
        }

        return _blobBaseUri.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            ? SasProtocol.HttpsAndHttp
            : SasProtocol.Https;
    }

    private static string NormalizeDocumentSide(string documentSide)
    {
        var normalizedSide = documentSide?.Trim().ToLowerInvariant();
        if (normalizedSide is not "front" and not "back")
        {
            throw new InvalidOperationException("Document side must be front or back.");
        }

        return normalizedSide;
    }

    public async Task DeleteBlobIfExistsAsync(string? blobName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(blobName))
        {
            return;
        }

        try
        {
            await _blobBackend.DeleteAsync(blobName, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to delete blob '{BlobName}' from KYC storage.", blobName);
        }
    }

    private async Task TryDeleteBlobAsync(string blobName, CancellationToken cancellationToken)
    {
        await DeleteBlobIfExistsAsync(blobName, cancellationToken);
    }

    private async Task CleanupStagingBlobsAsync(Guid userId, string normalizedSide, CancellationToken cancellationToken)
    {
        var prefixes = new[]
        {
            $"staging/{userId:D}/{normalizedSide}/",
            $"{userId:D}/kyc/staging/{normalizedSide}/"
        };

        foreach (var prefix in prefixes)
        {
            try
            {
                await _blobBackend.DeletePrefixAsync(prefix, cancellationToken);
            }
            catch
            {
                // Non-blocking cleanup
            }
        }
    }

    private static readonly byte[] MinimalValidPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private static readonly byte[] MinimalValidJpeg = Convert.FromBase64String(
        "/9j/4AAQSkZJRgABAQEAYABgAAD/2wBDAAgGBgcGBQgHBwcJCQgKDBQNDAsLDBkSEw8UHRofHh0aHBwgJC4nICIsIxwcKDcpLDAxNDQ0Hyc5PTgyPC4zNDL/2wBDAQkJCQwLDBgNDRgyIRwhMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjL/wAARCAABAAEDASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwD5/ooooA//2Q==");

    public static byte[] CreateMinimalImage(string contentType) =>
        string.Equals(contentType, "image/png", StringComparison.OrdinalIgnoreCase)
            ? (byte[])MinimalValidPng.Clone()
            : (byte[])MinimalValidJpeg.Clone();

}
