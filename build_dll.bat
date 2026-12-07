@echo off
setlocal EnableExtensions
chcp 65001 >nul

set "MOD_DIR=%~dp0"
set "CSPROJ=%MOD_DIR%src\EasternAutocracy.csproj"
set "OBJ_DIR=%MOD_DIR%src\obj\Release"
set "TARGET_DIR=%MOD_DIR%bin\Win64_Shipping_Client"
set "TARGET_DLL=%TARGET_DIR%\EasternAutocracy.dll"

echo ==================================================
echo   EasternAutocracy DLL Build ^& Deploy (Release)
echo ==================================================
echo Project : "%CSPROJ%"
echo Target  : "%TARGET_DLL%"
echo.

if not exist "%CSPROJ%" (
    echo [ERROR] Project file not found: "%CSPROJ%"
    goto :fail
)

tasklist /FI "IMAGENAME eq Bannerlord.exe" 2>nul | find /I "Bannerlord.exe" >nul
if %errorlevel%==0 (
    echo [WARN] Bannerlord.exe is currently running and may lock the DLL.
)
tasklist /FI "IMAGENAME eq BannerlordLauncher.exe" 2>nul | find /I "BannerlordLauncher.exe" >nul
if %errorlevel%==0 (
    echo [WARN] BannerlordLauncher.exe is currently running and may lock the DLL.
)

if not exist "%TARGET_DIR%" mkdir "%TARGET_DIR%"

echo [1/2] Building Release DLL...
dotnet build "%CSPROJ%" -c Release
if %errorlevel% neq 0 (
    echo.
    echo [ERROR] Build failed with exit code %errorlevel%.
    goto :fail
)

if not exist "%OBJ_DIR%\EasternAutocracy.dll" (
    echo [ERROR] Built DLL not found at "%OBJ_DIR%\EasternAutocracy.dll".
    goto :fail
)

echo.
echo [2/2] Deploying DLL to "%TARGET_DIR%"...
copy /Y "%OBJ_DIR%\EasternAutocracy.dll" "%TARGET_DLL%" >nul
if %errorlevel% neq 0 (
    echo [ERROR] Failed to copy EasternAutocracy.dll to "%TARGET_DIR%".
    goto :fail
)

if exist "%OBJ_DIR%\EasternAutocracy.pdb" (
    copy /Y "%OBJ_DIR%\EasternAutocracy.pdb" "%TARGET_DIR%\EasternAutocracy.pdb" >nul
)

echo.
echo [OK] Build and deploy succeeded!
dir "%TARGET_DLL%"
echo.
if /I not "%~1"=="--nopause" pause
exit /b 0

:fail
echo.
if /I not "%~1"=="--nopause" pause
exit /b 1
