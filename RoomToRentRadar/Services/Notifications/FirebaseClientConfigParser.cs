using System.Text.Json;

namespace RoomToRentRadar.Services.Notifications;

internal sealed record FirebaseClientOptionsData(
    string ProjectId,
    string ApplicationId,
    string ApiKey,
    string? GcmSenderId,
    string? StorageBucket);

internal static class FirebaseClientConfigParser
{
    public static bool TryInitialize(
        Stream? jsonStream,
        string? packageName,
        Action<FirebaseClientOptionsData> initializeApp)
    {
        ArgumentNullException.ThrowIfNull(initializeApp);

        if (jsonStream is null || string.IsNullOrWhiteSpace(packageName))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(jsonStream);
            var options = TryParse(doc.RootElement, packageName);
            if (options is null)
            {
                return false;
            }

            initializeApp(options);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static FirebaseClientOptionsData? TryParse(JsonElement root, string? packageName)
    {
        if (string.IsNullOrWhiteSpace(packageName))
        {
            return null;
        }

        if (!root.TryGetProperty("project_info", out var projectInfo) ||
            projectInfo.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("client", out var clients) ||
            clients.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var projectId = projectInfo.TryGetProperty("project_id", out var pid) ? pid.GetString() : null;
        var senderId = projectInfo.TryGetProperty("project_number", out var pnum) ? pnum.GetString() : null;
        var storageBucket = projectInfo.TryGetProperty("storage_bucket", out var sb) ? sb.GetString() : null;

        JsonElement? matchedClient = null;
        foreach (var client in clients.EnumerateArray())
        {
            if (client.ValueKind == JsonValueKind.Object &&
                client.TryGetProperty("client_info", out var clientInfo) &&
                clientInfo.ValueKind == JsonValueKind.Object &&
                clientInfo.TryGetProperty("android_client_info", out var androidInfo) &&
                androidInfo.ValueKind == JsonValueKind.Object &&
                androidInfo.TryGetProperty("package_name", out var pkg) &&
                string.Equals(pkg.GetString(), packageName, StringComparison.Ordinal))
            {
                matchedClient = client;
                break;
            }
        }

        if (matchedClient is null)
        {
            return null;
        }

        var c = matchedClient.Value;
        var appId = c.TryGetProperty("client_info", out var ci) &&
                    ci.TryGetProperty("mobilesdk_app_id", out var aid)
            ? aid.GetString()
            : null;

        string? apiKey = null;
        if (c.TryGetProperty("api_key", out var apiKeys) &&
            apiKeys.ValueKind == JsonValueKind.Array)
        {
            foreach (var keyEntry in apiKeys.EnumerateArray())
            {
                if (keyEntry.ValueKind == JsonValueKind.Object &&
                    keyEntry.TryGetProperty("current_key", out var keyProp) &&
                    !string.IsNullOrWhiteSpace(keyProp.GetString()))
                {
                    apiKey = keyProp.GetString();
                    break;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(appId) ||
            string.IsNullOrWhiteSpace(apiKey) ||
            string.IsNullOrWhiteSpace(projectId))
        {
            return null;
        }

        return new FirebaseClientOptionsData(
            ProjectId: projectId,
            ApplicationId: appId,
            ApiKey: apiKey,
            GcmSenderId: string.IsNullOrWhiteSpace(senderId) ? null : senderId,
            StorageBucket: string.IsNullOrWhiteSpace(storageBucket) ? null : storageBucket);
    }
}
