@echo off
setlocal

echo ============================================================
echo   Building ProjectExporter (win-x64, single-file, WinExe)
echo ============================================================
echo.

dotnet publish "%~dp0ProjectExporter.csproj" ^
  -c Release ^
  -r win-x64 ^
  --self-contained true ^
  -p:PublishSingleFile=true ^
  -p:IncludeNativeLibrariesForSelfExtract=true ^
  -p:EnableCompressionInSingleFile=true ^
  -o "%~dp0publish"

if %ERRORLEVEL% NEQ 0 (
    echo.
    echo [ERROR] Build failed with exit code %ERRORLEVEL%.
    exit /b %ERRORLEVEL%
)

echo.
echo ============================================================
echo   BUILD SUCCEEDED!
echo   Standalone executable:
echo     %~dp0publish\ProjectExporter.exe
echo ============================================================
echo.
endlocal
