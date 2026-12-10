$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$frontend = Join-Path $root 'frontend\RoomToRentRadar'
$project = Join-Path $frontend 'RoomToRentRadar.csproj'
$framework = 'net10.0-windows10.0.19041.0'
$directory = Join-Path $frontend "bin\Debug\$framework\win-x64"
$executable = Join-Path $directory 'RoomToRentRadar.exe'
$api = 'http://localhost:8080/'
try {
    $null = Invoke-RestMethod ($api + 'api/maps/rooms?pageIndex=0&pageSize=1') -TimeoutSec 5
} catch {
    throw "The expanded API is unavailable at $api. Run the expanded backend task first."
}

dotnet build $project -c Debug -f $framework --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$env:ROOMTORENTRADAR_API_URL = $api
$app = Start-Process -FilePath $executable -WorkingDirectory $directory -PassThru
for ($attempt = 0; $attempt -lt 35; $attempt++) {
    $app.Refresh()
    if ($app.HasExited) { throw "RoomToRentRadar exited with code $($app.ExitCode)." }
    if ($app.MainWindowHandle -ne 0) {
        Write-Output "Opened $($app.MainWindowTitle) from $executable (PID $($app.Id))."
        return
    }
    Start-Sleep -Milliseconds 400
}
throw "The RoomToRentRadar window did not open (PID $($app.Id))."