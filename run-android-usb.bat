@echo off
setlocal enabledelayedexpansion

cd /d "%~dp0"
title RoomToRentRadar - Android USB (Rebuild APK + Backend)

echo ============================================================
echo  RoomToRentRadar - Rebuild APK + Backend qua cap USB Android
echo ============================================================

set "PATH=%LOCALAPPDATA%\Android\Sdk\platform-tools;C:\Program Files (x86)\Android\android-sdk\platform-tools;%PATH%"

where adb >nul 2>&1
if errorlevel 1 (
    echo [LOI] Khong tim thay adb. Hay cai Android SDK Platform-Tools hoac them vao PATH.
    goto :fail
)

echo [1/5] Dang tim thiet bi Android cam cap USB...
adb start-server >nul 2>&1
set "DEVICE_SERIAL="
for /f "skip=1 tokens=1,2" %%A in ('adb devices') do (
    if "%%B"=="device" (
        echo %%A | findstr /B /C:"emulator-" >nul 2>&1
        if errorlevel 1 (
            if not defined DEVICE_SERIAL set "DEVICE_SERIAL=%%A"
        )
    )
)

if not defined DEVICE_SERIAL (
    echo [LOI] Khong tim thay dien thoai Android nao qua cap USB.
    echo       Hay kiem tra:
    echo       1. Da bat USB Debugging tren dien thoai
    echo       2. Da bam "Allow USB debugging" tren man hinh dien thoai
    echo       Danh sach adb devices hien tai:
    adb devices
    goto :fail
)
echo     Da tim thay thiet bi: %DEVICE_SERIAL%

call :EnsureBackend
if errorlevel 1 goto :fail

echo.
echo [3/5] Dang mo ket noi TCP voi Backend (adb reverse tcp:5000 / tcp:5001)...
call :SetupTcpReverse
if errorlevel 1 goto :fail
echo     Dien thoai se ket noi Backend qua http://localhost:5000 (USB TCP tunnel).

echo.
echo [4/5] Dang xac dinh kien truc CPU va rebuild APK (Debug - net10.0-android)...
set "DEVICE_ABI="
for /f "delims=" %%I in ('adb -s %DEVICE_SERIAL% shell getprop ro.product.cpu.abi') do set "DEVICE_ABI=%%I"
set "ANDROID_RID=android-arm64"
if /I "%DEVICE_ABI%"=="arm64-v8a" set "ANDROID_RID=android-arm64"
if /I "%DEVICE_ABI%"=="armeabi-v7a" set "ANDROID_RID=android-arm"
if /I "%DEVICE_ABI%"=="x86_64" set "ANDROID_RID=android-x64"
if /I "%DEVICE_ABI%"=="x86" set "ANDROID_RID=android-x86"
echo     CPU thiet bi: %DEVICE_ABI% - RuntimeIdentifier: %ANDROID_RID%

dotnet build "RoomToRentRadar\RoomToRentRadar.csproj" -f net10.0-android -c Debug -p:RuntimeIdentifier=%ANDROID_RID% -p:AndroidPackageFormat=apk -p:EmbedAssembliesIntoApk=true --no-incremental
if errorlevel 1 goto :fail

set "APK_PATH=%~dp0RoomToRentRadar\bin\Debug\net10.0-android\%ANDROID_RID%\com.companyname.roomtorentradar-Signed.apk"
if not exist "%APK_PATH%" (
    set "APK_PATH=%~dp0RoomToRentRadar\bin\Debug\net10.0-android\com.companyname.roomtorentradar-Signed.apk"
)
if not exist "%APK_PATH%" (
    echo [LOI] Khong tim thay file APK sau khi build: %APK_PATH%
    goto :fail
)

echo.
echo [5/5] Dang cai dat APK, xac nhan TCP tunnel va mo ung dung tren %DEVICE_SERIAL%...
adb -s "%DEVICE_SERIAL%" install -r "%APK_PATH%"
if errorlevel 1 goto :fail

call :SetupTcpReverse
if errorlevel 1 goto :fail

adb -s "%DEVICE_SERIAL%" shell monkey -p com.companyname.roomtorentradar -c android.intent.category.LAUNCHER 1 >nul 2>&1
echo.
echo [OK] Da cai dat va mo RoomToRentRadar tren %DEVICE_SERIAL%.
echo      Backend API: http://localhost:5000
echo      Cac cong TCP dang forward:
adb -s "%DEVICE_SERIAL%" reverse --list
echo.
echo Dang giu ket noi TCP tu dong (neu rut/cam lai cap USB se tu dong noi lai tcp:5000).
echo Nhan Ctrl+C de dung theo doi...

:KeepTcpAlive
timeout /t 5 /nobreak >nul
adb -s "%DEVICE_SERIAL%" get-state >nul 2>&1
if errorlevel 1 goto :KeepTcpAlive
adb -s "%DEVICE_SERIAL%" reverse --list 2>nul | findstr /C:"tcp:5000" >nul 2>&1
if errorlevel 1 (
    echo [TU DONG] Phat hien mat ket noi TCP 5000, dang ket noi lai...
    adb -s "%DEVICE_SERIAL%" reverse tcp:5000 tcp:5000 >nul 2>&1
    adb -s "%DEVICE_SERIAL%" reverse tcp:5001 tcp:5001 >nul 2>&1
    if not errorlevel 1 echo [TU DONG] Da ket noi lai TCP 5000 thanh cong.
)
goto :KeepTcpAlive

:SetupTcpReverse
adb -s "%DEVICE_SERIAL%" reverse tcp:5000 tcp:5000
if errorlevel 1 (
    echo [LOI] Khong the thiet lap adb reverse cong 5000.
    exit /b 1
)
adb -s "%DEVICE_SERIAL%" reverse tcp:5001 tcp:5001 >nul 2>&1
exit /b 0

:EnsureBackend
echo.
echo [2/5] Kiem tra Backend API tren cong 5000...
netstat -ano | findstr /R /C:":5000 .*LISTENING" >nul 2>&1
if not errorlevel 1 (
    echo     Backend API da dang chay tai http://localhost:5000
    exit /b 0
)

echo     Dang khoi dong Backend API o cua so moi...
start "RoomToRentRadar API (http://localhost:5000)" cmd /k "cd /d ""%~dp0"" && dotnet run --project RoomToRentRadar.Api --launch-profile http"

set /a WAIT_SEC=0
:WaitApiLoop
netstat -ano | findstr /R /C:":5000 .*LISTENING" >nul 2>&1
if not errorlevel 1 (
    echo     Backend API san sang tai http://localhost:5000
    exit /b 0
)
if !WAIT_SEC! GEQ 45 (
    echo [LOI] Backend API chua mo cong 5000 sau 45 giay. Kiem tra cua so API.
    exit /b 1
)
timeout /t 2 /nobreak >nul
set /a WAIT_SEC+=2
goto :WaitApiLoop

:fail
echo.
echo [THAT BAI] Qua trinh chay gap loi. Xem thong bao phia tren.
pause
exit /b 1
