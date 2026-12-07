@echo off
setlocal enabledelayedexpansion

cd /d "%~dp0"
title RoomToRentRadar - Windows Machine

echo ============================================================
echo  RoomToRentRadar - Backend API + Windows Machine UI
echo ============================================================

call :EnsureBackend
if errorlevel 1 goto :fail

echo.
echo [2/2] Dang build va chay MAUI Windows (net10.0-windows10.0.19041.0)...
dotnet run --project "RoomToRentRadar\RoomToRentRadar.csproj" -f net10.0-windows10.0.19041.0
if errorlevel 1 goto :fail

echo.
echo [OK] Da thoat ung dung Windows.
pause
exit /b 0

:EnsureBackend
echo [1/2] Kiem tra Backend API tren cong 5000...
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
