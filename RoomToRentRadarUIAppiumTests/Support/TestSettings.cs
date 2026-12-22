using System.Text.Json;

namespace RoomToRentRadarUIAppiumTests.Support;

public sealed record DemoCredentials(string Email, string Password);

public sealed class TestSettings
{
    public string AppiumUrl { get; }
    public string PackageName { get; }
    public string? ActivityOverride { get; }
    public string ApiBaseUrl { get; }
    public TimeSpan ExplicitWaitTimeout { get; }
    public TimeSpan InitialLaunchTimeout { get; }

    private TestSettings(
        string appiumUrl,
        string packageName,
        string? activityOverride,
        string apiBaseUrl)
    {
        AppiumUrl = appiumUrl;
        PackageName = packageName;
        ActivityOverride = activityOverride;
        ApiBaseUrl = apiBaseUrl;
        ExplicitWaitTimeout = TimeSpan.FromSeconds(20);
        InitialLaunchTimeout = TimeSpan.FromSeconds(60);
    }

    public static TestSettings LoadFromEnvironment()
    {
        var appiumUrl = ReadEnv("APPIUM_URL", "http://127.0.0.1:4723").TrimEnd('/');
        var packageName = ReadEnv("RTRR_PACKAGE", "com.companyname.roomtorentradar");
        var activity = Environment.GetEnvironmentVariable("RTRR_ACTIVITY");
        var apiBaseUrl = ReadEnv("RTRR_API", "http://localhost:5000").TrimEnd('/');

        return new TestSettings(
            appiumUrl,
            packageName,
            string.IsNullOrWhiteSpace(activity) ? null : activity.Trim(),
            apiBaseUrl);
    }

    public DemoCredentials LoadDemoStudentCredentials()
    {
        var rootDir = FindRepositoryRoot();
        var devSettingsPath = Path.Combine(rootDir, "RoomToRentRadar.Api", "appsettings.Development.json");
        if (!File.Exists(devSettingsPath))
        {
            throw new FileNotFoundException(
                $"Could not find '{devSettingsPath}' to load demo student credentials.",
                devSettingsPath);
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(devSettingsPath));
        if (!doc.RootElement.TryGetProperty("DemoData", out var demoData) ||
            !demoData.TryGetProperty("Accounts", out var accounts) ||
            accounts.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException(
                "appsettings.Development.json does not contain DemoData:Accounts.");
        }

        JsonElement? studentMatch = null;
        foreach (var account in accounts.EnumerateArray())
        {
            var id = account.TryGetProperty("Id", out var idProp) ? idProp.GetString() : null;
            if (string.Equals(id, "seed-student", StringComparison.OrdinalIgnoreCase))
            {
                studentMatch = account;
                break;
            }

            var role = account.TryGetProperty("Role", out var roleProp) ? roleProp.GetString() : null;
            if (studentMatch is null && string.Equals(role, "Student", StringComparison.OrdinalIgnoreCase))
            {
                studentMatch = account;
            }
        }

        if (studentMatch is null)
        {
            throw new InvalidOperationException(
                "Could not find a Student demo account in DemoData:Accounts.");
        }

        var email = studentMatch.Value.TryGetProperty("Email", out var emailProp)
            ? emailProp.GetString()
            : null;
        var password = studentMatch.Value.TryGetProperty("Password", out var passProp)
            ? passProp.GetString()
            : null;

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException(
                "Demo student account in appsettings.Development.json is missing Email or Password.");
        }

        return new DemoCredentials(email, password);
    }

    public DemoCredentials LoadDemoAdminCredentials()
    {
        var rootDir = FindRepositoryRoot();
        var devSettingsPath = Path.Combine(rootDir, "RoomToRentRadar.Api", "appsettings.Development.json");
        if (!File.Exists(devSettingsPath))
        {
            throw new FileNotFoundException(
                $"Could not find '{devSettingsPath}' to load demo admin credentials.",
                devSettingsPath);
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(devSettingsPath));
        if (!doc.RootElement.TryGetProperty("Admin", out var adminSection) ||
            !adminSection.TryGetProperty("SeedAccounts", out var accounts) ||
            accounts.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException(
                "appsettings.Development.json does not contain Admin:SeedAccounts.");
        }

        foreach (var account in accounts.EnumerateArray())
        {
            var email = account.TryGetProperty("Email", out var emailProp) ? emailProp.GetString() : null;
            var password = account.TryGetProperty("Password", out var passProp) ? passProp.GetString() : null;
            if (!string.IsNullOrWhiteSpace(email) && !string.IsNullOrWhiteSpace(password))
            {
                return new DemoCredentials(email, password);
            }
        }

        throw new InvalidOperationException(
            "Could not find a valid Admin seed account with Email and Password in appsettings.Development.json.");
    }

    public string LoadDemoStudentId()
    {
        var rootDir = FindRepositoryRoot();
        var devSettingsPath = Path.Combine(rootDir, "RoomToRentRadar.Api", "appsettings.Development.json");
        if (!File.Exists(devSettingsPath))
        {
            throw new FileNotFoundException(
                $"Could not find '{devSettingsPath}' to load demo student id.",
                devSettingsPath);
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(devSettingsPath));
        if (doc.RootElement.TryGetProperty("DemoData", out var demoData) &&
            demoData.TryGetProperty("Accounts", out var accounts) &&
            accounts.ValueKind == JsonValueKind.Array)
        {
            foreach (var account in accounts.EnumerateArray())
            {
                var id = account.TryGetProperty("Id", out var idProp) ? idProp.GetString() : null;
                if (string.Equals(id, "seed-student", StringComparison.OrdinalIgnoreCase))
                {
                    return id!;
                }
            }
        }

        return "seed-student";
    }

    public static string ResolveAdbExecutable()
    {
        var androidHome = Environment.GetEnvironmentVariable("ANDROID_HOME");
        if (!string.IsNullOrWhiteSpace(androidHome))
        {
            var candidate = Path.Combine(androidHome, "platform-tools", OperatingSystem.IsWindows() ? "adb.exe" : "adb");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        if (OperatingSystem.IsWindows())
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(localAppData))
            {
                var candidate = Path.Combine(localAppData, "Android", "Sdk", "platform-tools", "adb.exe");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return "adb";
    }

    public static string FindRepositoryRoot()
    {
        var searchStarts = new[]
        {
            AppContext.BaseDirectory,
            TestContext.CurrentContext.WorkDirectory,
            Directory.GetCurrentDirectory()
        };

        foreach (var start in searchStarts)
        {
            if (string.IsNullOrWhiteSpace(start))
            {
                continue;
            }

            var current = new DirectoryInfo(start);
            while (current is not null)
            {
                if (File.Exists(Path.Combine(current.FullName, "RoomToRentRadar.slnx")))
                {
                    return current.FullName;
                }

                current = current.Parent;
            }
        }

        throw new DirectoryNotFoundException(
            "Could not locate repository root containing RoomToRentRadar.slnx.");
    }

    private static string ReadEnv(string name, string fallback)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }
}
