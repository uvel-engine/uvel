@echo off
echo ================================================================
echo   Uvel Engine v4.0 — Standalone Zero-Dotnet Release Publisher
echo ================================================================
echo.
echo Building standalone uvel.exe (Self-Contained win-x64)...
echo End-users will NOT need .NET 8 SDK or .NET Runtime installed!
echo.

dotnet publish "%~dp0Uvel.csproj" ^
  -c Release ^
  -r win-x64 ^
  --self-contained true ^
  -p:PublishSingleFile=true ^
  -p:IncludeNativeLibrariesForSelfExtract=true ^
  -p:EnableCompressionInSingleFile=true ^
  -o "%~dp0dist\win-x64" ^
  --nologo

if %ERRORLEVEL% EQU 0 (
    if exist "%~dp0uvel" xcopy "%~dp0uvel" "%~dp0dist\win-x64\uvel" /E /I /Y >nul
    echo.
    echo ================================================================
    echo   STANDALONE RELEASE READY!
    echo   Output: %~dp0dist\win-x64\uvel.exe
    echo   - Runs on clean Windows 10/11 WITHOUT .NET installed!
    echo   - "uvel build my-app.xml" creates standalone .exe without SDK!
    echo ================================================================
) else (
    echo.
    echo   PUBLISH FAILED! Ensure .NET 8 SDK is installed on build machine.
    exit /b 1
)
