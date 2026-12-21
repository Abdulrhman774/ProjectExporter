@echo off
setlocal EnableDelayedExpansion
cd /d "%~dp0"

echo ============================================================
echo   Project Exporter - Release Build and Installer Pipeline
echo ============================================================
echo.

REM 1. Read single-source-of-truth Version from ProjectExporter.csproj
for /f "usebackq delims=" %%V in (`powershell -NoProfile -Command "([xml](Get-Content 'ProjectExporter.csproj')).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1"`) do set "APP_VERSION=%%V"
if "%APP_VERSION%"=="" (
    echo [ERROR] Could not read Version from ProjectExporter.csproj.
    exit /b 1
)
echo Version from csproj: %APP_VERSION%
echo.

REM 2. Build self-contained single-file win-x64 EXE
echo [Step 1/4] Publishing self-contained win-x64 executable...
dotnet publish ProjectExporter.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
if %ERRORLEVEL% NEQ 0 (
    echo [ERROR] dotnet publish failed!
    exit /b %ERRORLEVEL%
)

REM 3. Prepare dist folder and Portable ZIP
if not exist "dist" mkdir "dist"
set "PORTABLE_ZIP=dist\ProjectExporter-%APP_VERSION%-portable.zip"
echo.
echo [Step 2/4] Creating portable ZIP: %PORTABLE_ZIP%
powershell -NoProfile -Command "$stage = Join-Path $env:TEMP ('PE_Portable_' + [guid]::NewGuid().ToString('N').Substring(0,8)); New-Item -ItemType Directory -Force (Join-Path $stage 'docs') | Out-Null; Copy-Item 'publish\ProjectExporter.exe' $stage; if (Test-Path 'README.md') { Copy-Item 'README.md' $stage }; if (Test-Path 'LICENSE.md') { Copy-Item 'LICENSE.md' $stage }; if (Test-Path 'docs\USER_GUIDE.en.md') { Copy-Item 'docs\USER_GUIDE.en.md' (Join-Path $stage 'docs') }; if (Test-Path 'docs\USER_GUIDE.ar.md') { Copy-Item 'docs\USER_GUIDE.ar.md' (Join-Path $stage 'docs') }; if (Test-Path '%PORTABLE_ZIP%') { Remove-Item '%PORTABLE_ZIP%' -Force }; Compress-Archive -Path (Join-Path $stage '*') -DestinationPath '%PORTABLE_ZIP%' -CompressionLevel Optimal; Remove-Item $stage -Recurse -Force"
if %ERRORLEVEL% NEQ 0 (
    echo [ERROR] Failed to create portable ZIP!
    exit /b %ERRORLEVEL%
)

REM 4. Locate Inno Setup 6 ISCC.exe
set "ISCC="
for /f "delims=" %%I in ('where iscc 2^>nul') do if not defined ISCC set "ISCC=%%I"
if not defined ISCC if exist "%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" set "ISCC=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if not defined ISCC if exist "%ProgramFiles%\Inno Setup 6\ISCC.exe" set "ISCC=%ProgramFiles%\Inno Setup 6\ISCC.exe"
if not defined ISCC if exist "%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" set "ISCC=%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe"

set "INSTALLER_EXE=dist\ProjectExporter-Setup-%APP_VERSION%.exe"
if not defined ISCC (
    echo.
    echo [INFO] Inno Setup 6 ISCC.exe is not installed on this machine.
    echo        To install it, run:
    echo          winget install JRSoftware.InnoSetup
    echo        Then re-run build-installer.bat to compile %INSTALLER_EXE%.
    echo.
    goto :checksums
)

echo.
echo [Step 3/4] Compiling Inno Setup installer: %INSTALLER_EXE%
"%ISCC%" /DMyAppVersion=%APP_VERSION% "installer\ProjectExporter.iss"
if %ERRORLEVEL% NEQ 0 (
    echo [ERROR] Inno Setup compilation failed!
    exit /b %ERRORLEVEL%
)

REM ============================================================
REM OPTIONAL CODE SIGNING - DISABLED BY DEFAULT
REM To enable: set SIGN_ENABLE=1, SIGN_CERT_PATH=C:\path\cert.pfx,
REM            and SIGN_CERT_PASSWORD=yourpassword before running.
REM Note: Unsigned installers will trigger a Windows SmartScreen prompt.
REM ============================================================
if "%SIGN_ENABLE%"=="1" (
    if exist "%SIGN_CERT_PATH%" (
        echo [Optional] Signing installer and executable with signtool...
        signtool sign /f "%SIGN_CERT_PATH%" /p "%SIGN_CERT_PASSWORD%" /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 "publish\ProjectExporter.exe" "%INSTALLER_EXE%"
    ) else (
        echo [WARN] SIGN_ENABLE=1 was set, but SIGN_CERT_PATH was not found. Skipping signing.
    )
)

:checksums
echo.
echo [Step 4/4] Generating dist\SHA256SUMS.txt...
powershell -NoProfile -Command "$files = Get-ChildItem 'dist' -File | Where-Object { $_.Name -ne 'SHA256SUMS.txt' } | Sort-Object Name; $lines = foreach ($f in $files) { $h = (Get-FileHash $f.FullName -Algorithm SHA256).Hash.ToLowerInvariant(); \"$h  $($f.Name)\" }; Set-Content -Path 'dist\SHA256SUMS.txt' -Value $lines -Encoding ASCII"

echo.
echo [Step 5/5] Running privacy guard (scripts\privacy-check.ps1)...
powershell -NoProfile -ExecutionPolicy Bypass -File "scripts\privacy-check.ps1"
if %ERRORLEVEL% NEQ 0 (
    echo [ERROR] Privacy check failed! Fix reported hits before distributing.
    exit /b %ERRORLEVEL%
)

echo.
echo ============================================================
echo   DONE! Release artifacts in %CD%\dist\:
dir /b dist
echo ============================================================
exit /b 0