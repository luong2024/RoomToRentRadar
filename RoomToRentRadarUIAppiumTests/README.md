# RoomToRentRadarUIAppiumTests (Android E2E)

Appium + UiAutomator2 end-to-end journeys for the .NET MAUI Android app (`T00.23`).

- **No Appium server running:** all tests call `Assert.Ignore` cleanly (`dotnet test` exits `0`), so CI and local unit-test workflows stay green.
- **Appium server running, API or app unavailable:** tests **fail** explicitly with a clear diagnostic message (never ignored).
- **Measured run time:** ~3.1 minutes for all 7 tests on `pixel_7_-_api_36_0` (measured across 3 consecutive runs: 3.19 min, 3.07 min, 3.02 min).

## 1. Prerequisites

1. **Node.js** (tested on `v24.15.0`)
2. **Appium 4.1.0** and **UiAutomator2 driver 10.7.1**:
   ```powershell
   npm install -g appium@4.1.0
   appium driver install uiautomator2@10.7.1
   ```
3. **Java & Android SDK** (set per shell session if not configured globally):
   ```powershell
   $env:JAVA_HOME = "C:\Program Files\Android\openjdk\jdk-21.0.8"
   $env:ANDROID_HOME = "$env:LOCALAPPDATA\Android\Sdk"
   $env:PATH = "$env:JAVA_HOME\bin;$env:ANDROID_HOME\platform-tools;$env:PATH"
   appium driver doctor uiautomator2
   ```
4. **Android Emulator AVD** (e.g. `pixel_7_-_api_36_0`).

## 2. How to run

Follow this order on an 8 GB RAM machine (shut down MSBuild/Roslyn servers before booting the emulator or running tests):

### Step 1 — Start the local API (port `5000`, isolated SQLite DB)
```powershell
$env:Routing__UseMock = "true"
$env:Sqlite__ConnectionString = "Data Source=roomtorentradar-appium.db"
dotnet run --project RoomToRentRadar.Api --launch-profile http
```
Wait until `http://localhost:5000/api/health` returns `Healthy`. Use a dedicated SQLite file so E2E journeys stay isolated from your manual development database.

### Step 2 — Start the Android emulator and wait for boot
```powershell
$sdk = "$env:LOCALAPPDATA\Android\Sdk"
$adb = "$sdk\platform-tools\adb.exe"
& "$sdk\emulator\emulator.exe" -avd pixel_7_-_api_36_0
# Wait until output is 1:
& $adb shell getprop sys.boot_completed
```

### Step 3 — Install the Debug app once
```powershell
dotnet build RoomToRentRadar/RoomToRentRadar.csproj -f net10.0-android -t:Install -c Debug -m:1 -p:BuildInParallel=false
dotnet build-server shutdown
```
> **Important:** Never run `adb shell pm clear com.companyname.roomtorentradar`. Clearing app data deletes MAUI Fast Deployment assemblies and prevents the app from starting. If app data becomes corrupted, run `adb uninstall com.companyname.roomtorentradar` and re-run the `-t:Install` command above.

### Step 4 — Start the Appium server (port `4723`)
In a shell with `JAVA_HOME`, `ANDROID_HOME`, and `platform-tools` on `PATH`:
```powershell
appium --port 4723
```

### Step 5 — Run the Appium journeys
```powershell
dotnet test RoomToRentRadarUIAppiumTests/RoomToRentRadarUIAppiumTests.csproj
```
Failure artifacts (PNG screenshot + XML page source) are saved under `appium-failure-artifacts/` inside `TestContext.CurrentContext.WorkDirectory`.

## 3. Configuration & Credentials

All environment variables are optional and have defaults:

| Variable | Default | Purpose |
|---|---|---|
| `APPIUM_URL` | `http://127.0.0.1:4723` | Appium server endpoint (`/status` probed before driver creation) |
| `RTRR_PACKAGE` | `com.companyname.roomtorentradar` | Target Android package |
| `RTRR_ACTIVITY` | *(auto via `adb shell cmd package resolve-activity --brief`)* | Launch activity override |
| `RTRR_API` | `http://localhost:5000` | API health probe endpoint |

- Demo student credentials are read at runtime from `RoomToRentRadar.Api/appsettings.Development.json` (`DemoData:Accounts`, `seed-student`). Never hard-code passwords or read `appsettings.Development.local.json`.
- Session capabilities enforce `noReset=true`, `fullReset=false`, and **never** set `app` so Appium never reinstalls or clears the Fast Deployment app.

## 4. Journeys & AutomationId Contract

| Test file | Journey |
|---|---|
| `Journeys/AppSmokeTests.cs` | App launches, session connects, `PageSource` readable |
| `Journeys/US13_SignInJourney.cs` | J1a valid student sign-in; J1b wrong password error + remains guest |
| `Journeys/US01_BrowseListingsJourney.cs` | J2 guest Explore list sorted by distance + scroll loads more |
| `Journeys/US04_FilterRoomsJourney.cs` | J3a `<= 1 km` filter + chip; J3b clear filters restores `> 1 km` rooms |
| `Journeys/US02_RoomDetailJourney.cs` | J4 open first card, title matches, price present, navigate back |
| `Journeys/US13_RegisterTermsJourney.cs` | J5a submit without Terms blocked (`BR-AUTH-08`); J5b accept Terms checks box (stops before SMTP submit) |
| `Journeys/US12_ReportListingJourney.cs` | J6a guest report listing shows sign-in prompt (`UC-15 A1`); J6b signed-in student picks an unreported listing, validates `Other` note (`UC-15 E2`), submits `201` with confirmation (`US12 AC1–AC3`), asserts exact `409 ALREADY_REPORTED` text and zero extra reports on duplicate (`UC-15 E1`), then dismisses only the verified report matching new ID + target room + per-run note marker + `Open` status (`ReportRunCleanupMatcher`, covered by `Support/ReportRunCleanupMatcherTests.cs`) |

All locators live in `Support/Locators.cs` using `AutomationId` only (`MobileBy.Id("<pkg>:id/<id>")`). `RoomToRentRadarUnitTests/Architecture/AutomationIdContractTests.cs` runs in CI to ensure every locator constant stays present in MAUI XAML.
