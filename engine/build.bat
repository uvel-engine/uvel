@echo off
echo ========================================================
echo   Uvel Engine v4.0 (Generative OS Runtime) - Build
echo ========================================================
echo.

where dotnet >nul 2>nul
if %ERRORLEVEL% EQU 0 (
    echo [1/2] Detected modern .NET SDK. Building net8.0-windows with WebView2 + Roslyn...
    dotnet build "%~dp0Uvel.csproj" -c Release -o "%~dp0bin" --nologo
    if %ERRORLEVEL% EQU 0 (
        echo.
        echo ========================================================
        echo   BUILD SUCCESS!  (.NET 8 + WebView2 + Roslyn)
        echo   Output: %~dp0bin\uvel.exe
        echo ========================================================
        exit /b 0
    )
    echo [WARN] dotnet build returned non-zero. Falling back to legacy CSC...
)

set CSC=C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe
set WPF=C:\Windows\Microsoft.NET\Framework\v4.0.30319\WPF

if not exist "%CSC%" (
    echo ERROR: Neither dotnet SDK nor CSC.exe found!
    pause
    exit /b 1
)

if not exist "%WPF%\PresentationCore.dll" (
    set WPF=C:\Windows\Microsoft.NET\Framework\v4.0.30319
)

if not exist "bin" mkdir bin

setlocal EnableDelayedExpansion
set UVEL_LIB_FILES=
if exist "uvel" (
    for /R "uvel" %%f in (*.cs) do (
        set UVEL_LIB_FILES=!UVEL_LIB_FILES! "%%f"
    )
)
set PLUGIN_LIST=
if exist "plugins" (
    for %%f in (plugins\*.cs) do (
        set PLUGIN_LIST=!PLUGIN_LIST! "%%f"
    )
)

"%CSC%" ^
/target:exe ^
/out:bin\uvel.exe ^
/optimize+ ^
/warn:0 ^
/platform:anycpu ^
/win32icon:logo.ico ^
/r:System.dll ^
/r:System.Core.dll ^
/r:System.Data.dll ^
/r:System.Data.DataSetExtensions.dll ^
/r:System.Xml.dll ^
/r:System.Xml.Linq.dll ^
/r:System.Xaml.dll ^
/r:System.Net.dll ^
/r:System.Drawing.dll ^
/r:System.Windows.Forms.dll ^
/r:Microsoft.CSharp.dll ^
/r:"%WPF%\WindowsBase.dll" ^
/r:"%WPF%\PresentationCore.dll" ^
/r:"%WPF%\PresentationFramework.dll" ^
WpfEngine.cs ^
WpfUI.cs ^
XamlRenderer.cs ^
LogicRunner.cs ^
CSharpCompiler.cs ^
XmlParser.cs ^
DevToolsServer.cs ^
UvelBridgeServer.cs ^
UvelSystemApi.cs ^
UvelOsControls.cs ^
UvelLiquidUI.cs ^
UvelDaemonHost.cs ^
Program.cs ^
ComponentSystem.cs ^
!UVEL_LIB_FILES! ^
!PLUGIN_LIST!

endlocal

if %ERRORLEVEL% EQU 0 (
    echo.
    echo ========================================
    echo   LEGACY BUILD SUCCESS! Output: bin\uvel.exe
    echo ========================================
    if exist "bin\uvel" rmdir /s /q "bin\uvel"
    if exist "uvel" xcopy "uvel" "bin\uvel" /E /I /Y >nul
) else (
    echo.
    echo   BUILD FAILED!
)
pause
