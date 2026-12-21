@echo off
setlocal

echo ============================================================
echo   Building ProjectExporter (win-x64, framework-dependent, small)
echo   Note: Requires .NET 10 Desktop Runtime installed on Windows.
echo ============================================================
echo.

dotnet publish "%~dp0ProjectExporter.csproj" ^
  -c Release ^
  -r win-x64 ^
  --self-contained false ^
  -p:PublishSingleFile=true ^
  -p:IncludeNativeLibrariesForSelfExtract=true ^
  -p:EnableCompressionInSingleFile=false ^
  -o "%~dp0publish-small"

if %ERRORLEVEL% NEQ 0 (
    echo.
    echo [ERROR] Build failed with exit code %ERRORLEVEL%.
    exit /b %ERRORLEVEL%
)

echo.
echo ============================================================
echo   BUILD SUCCEEDED!
echo   Small single-file executable (requires .NET 10 Desktop Runtime):
echo     %~dp0publish-small\ProjectExporter.exe
echo ============================================================
echo.
endlocal
