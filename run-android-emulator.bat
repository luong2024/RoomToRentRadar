@echo off
setlocal enabledelayedexpansion

cd /d "%~dp0"
title RoomToRentRadar - Android Emulator + Backend

echo ============================================================
echo  RoomToRentRadar - Android Emulator + Backend API
echo ============================================================

set "PATH=C:\Program Files (x86)\Android\android-sdk\platform-tools;C:\Program Files (x86)\Android\android-sdk\emulator;%LOCALAPPDATA%\Android\Sdk\platform-tools;%LOCALAPPDATA%\Android\Sdk\emulator;%PATH%"

where adb >nul 2>&1
if errorlevel 1 (
    echo [LOI] Khong tim thay adb. Hay cai Android SDK Platform-Tools hoac them vao PATH.
    goto :fail
)

where emulator >nul 2>&1
if errorlevel 1 (
    echo [LOI] Khong tim thay Android Emulator - emulator.exe.
    goto :fail
)

call :EnsureBackend
if errorlevel 1 goto :fail

echo.
echo [2/4] Kiem tra Android Emulator...
adb start-server >nul 2>&1
set "EMU_SERIAL="
for /f "skip=1 tokens=1,2" %%A in ('adb devices') do (
    if "%%B"=="device" (
        echo %%A | findstr /B /C:"emulator-" >nul 2>&1
        if not errorlevel 1 (
            if not defined EMU_SERIAL set "EMU_SERIAL=%%A"
        )
    )
)

if defined EMU_SERIAL goto :EmuReady

set "AVD_NAME=%~1"
if not defined AVD_NAME (
    for /f "delims=" %%V in ('emulator -list-avds') do (
        if not defined AVD_NAME set "AVD_NAME=%%V"
    )
)
if not defined AVD_NAME (
    echo [LOI] Khong tim thay AVD nao. Hay tao may ao trong Android Studio / Device Manager.
    goto :fail
)

set "SYSDIR="
set "AVD_CONFIG=%USERPROFILE%\.android\avd\%AVD_NAME%.avd\config.ini"
if exist "%AVD_CONFIG%" (
    for /f "tokens=1,* delims==" %%K in ('findstr /B /C:"image.sysdir.1" "%AVD_CONFIG%"') do (
        set "SYSDIR=%%L"
    )
    if defined SYSDIR set "SYSDIR=!SYSDIR: =!"
)

set "SDK_ROOT="
if defined SYSDIR (
    if exist "C:\Program Files (x86)\Android\android-sdk\!SYSDIR!" set "SDK_ROOT=C:\Program Files (x86)\Android\android-sdk"
    if not defined SDK_ROOT if exist "%LOCALAPPDATA%\Android\Sdk\!SYSDIR!" set "SDK_ROOT=%LOCALAPPDATA%\Android\Sdk"
    if not defined SDK_ROOT if defined ANDROID_SDK_ROOT if exist "%ANDROID_SDK_ROOT%\!SYSDIR!" set "SDK_ROOT=%ANDROID_SDK_ROOT%"
    if not defined SDK_ROOT if defined ANDROID_HOME if exist "%ANDROID_HOME%\!SYSDIR!" set "SDK_ROOT=%ANDROID_HOME%"
)
if defined SDK_ROOT (
    set "ANDROID_SDK_ROOT=!SDK_ROOT!"
    set "ANDROID_HOME=!SDK_ROOT!"
    echo     Su dung Android SDK: !SDK_ROOT!
)

echo     Dang khoi dong may ao Android: !AVD_NAME!...
start "Android Emulator (!AVD_NAME!)" emulator -avd "!AVD_NAME!" -no-snapshot-save

echo     Dang cho may ao khoi dong hoan tat...
set /a EMU_WAIT=0
:WaitEmuLoop
for /f "skip=1 tokens=1,2" %%A in ('adb devices') do (
    if "%%B"=="device" (
        echo %%A | findstr /B /C:"emulator-" >nul 2>&1
        if not errorlevel 1 set "EMU_SERIAL=%%A"
    )
)
if defined EMU_SERIAL (
    for /f "delims=" %%B in ('adb -s !EMU_SERIAL! shell getprop sys.boot_completed 2^>nul') do (
        if "%%B"=="1" goto :EmuReady
    )
)
if !EMU_WAIT! GEQ 180 (
    echo [LOI] May ao Android chua khoi dong xong sau 180 giay.
    goto :fail
)
timeout /t 3 /nobreak >nul
set /a EMU_WAIT+=3
goto :WaitEmuLoop

:EmuReady
echo     May ao Android san sang: %EMU_SERIAL%

echo.
echo [3/4] Cho Backend API san sang...
set /a WAIT_SEC=0
:WaitApiReady
netstat -ano | findstr /R /C:":5000 .*LISTENING" >nul 2>&1
if not errorlevel 1 goto :RunApp
if !WAIT_SEC! GEQ 45 (
    echo [LOI] Backend API chua mo cong 5000 sau 45 giay.
    goto :fail
)
timeout /t 2 /nobreak >nul
set /a WAIT_SEC+=2
goto :WaitApiReady

:RunApp
echo.
echo [4/4] Dang build va chay MAUI Android tren %EMU_SERIAL%...
dotnet build "RoomToRentRadar\RoomToRentRadar.csproj" -t:Run -f net10.0-android -p:AdbTarget="-s %EMU_SERIAL%"
if errorlevel 1 goto :fail

echo.
echo [OK] Da trien khai va mo RoomToRentRadar tren %EMU_SERIAL%.
echo      Backend API: http://localhost:5000 (Emulator goi qua http://10.0.2.2:5000)
pause
exit /b 0

:EnsureBackend
echo [1/4] Kiem tra Backend API tren cong 5000...
netstat -ano | findstr /R /C:":5000 .*LISTENING" >nul 2>&1
if not errorlevel 1 (
    echo     Backend API da dang chay tai http://localhost:5000
    exit /b 0
)

echo     Dang khoi dong Backend API o cua so moi...
start "RoomToRentRadar API (http://localhost:5000)" cmd /k "cd /d ""%~dp0"" && dotnet run --project RoomToRentRadar.Api --launch-profile http"
exit /b 0

:fail
echo.
echo [THAT BAI] Qua trinh chay gap loi. Xem thong bao phia tren.
pause
exit /b 1
