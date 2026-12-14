@echo off
rem Build, install and start HA AOD Panel over adb, then enable its accessibility service
rem (Android turns the service off after every reinstall). Usage: aod-install.bat [device]
set PATH=%PATH%;C:\Program Files (x86)\Android\android-sdk\platform-tools;%LOCALAPPDATA%\Android\Sdk\platform-tools
if not "%~1"=="" set ANDROID_SERIAL=%~1
set PKG=io.github.sashko2000.haaodpanel
rem Wireless debugging drops after sleep: reconnect by the phone's mDNS name when no device is online.
rem Put "set AOD_DEVICE=IP:port" or the adb-...._adb-tls-connect._tcp name into aod-local.bat (not committed).
if exist "%~dp0aod-local.bat" call "%~dp0aod-local.bat"
if not "%AOD_DEVICE%"=="" adb devices | findstr /r "device$" >nul || adb connect %AOD_DEVICE%
adb devices | findstr /r "device$" >nul || (echo No device: enable Wireless debugging on the phone, then adb connect IP:port & exit /b 1)

dotnet build -t:Run -c Debug -f net10.0-android
if errorlevel 1 exit /b 1
adb shell settings put secure accessibility_enabled 0
adb shell settings put secure enabled_accessibility_services %PKG%/%PKG%.PanelService
adb shell settings put secure accessibility_enabled 1
adb shell am start -n %PKG%/%PKG%.MainActivity >nul
echo Installed. The app must show: service running, HA connected.
