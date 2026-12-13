@echo off
rem Builds the signed Release files: an APK (GitHub release, sideload) and an AAB (Google Play).
rem Usage: aod-release.bat C:\path\to\ha-aod-panel.jks
rem Asks for the keystore password (not echoed); it lives only in this window's environment.
setlocal
cd /d "%~dp0"
if "%~1"=="" (echo Usage: aod-release.bat C:\path\to\ha-aod-panel.jks & exit /b 1)
if not exist "%~1" (echo Keystore not found: %~1 & exit /b 1)
set AOD_KEYSTORE=%~f1
set AOD_KEY_ALIAS=haaodpanel
for /f "usebackq delims=" %%p in (`powershell -NoProfile -Command "$s = Read-Host -AsSecureString 'Keystore password'; [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($s))"`) do set "AOD_STORE_PASS=%%p"
if not defined AOD_STORE_PASS (echo No password given. & exit /b 1)
set AOD_KEY_PASS=%AOD_STORE_PASS%

echo Building APK...
dotnet publish HaAodPanel.csproj -c Release -f net10.0-android -p:AndroidPackageFormat=apk -o release
if errorlevel 1 goto fail
echo Building AAB...
dotnet publish HaAodPanel.csproj -c Release -f net10.0-android -p:AndroidPackageFormat=aab -o release
if errorlevel 1 goto fail
echo.
echo Done. Files in release\:
dir /b release\*-Signed.apk release\*-Signed.aab
endlocal
exit /b 0
:fail
echo Build failed.
endlocal
exit /b 1
