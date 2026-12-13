@echo off
rem Send the HA address and a long-lived token to the phone. The token is not saved in any file here.
rem Usage: aod-config.bat ha_url [dashboard] [device]
set PATH=%PATH%;C:\Program Files (x86)\Android\android-sdk\platform-tools;%LOCALAPPDATA%\Android\Sdk\platform-tools
set PKG=io.github.sashko2000.haaodpanel
if "%~1"=="" (echo Usage: aod-config.bat http://ha-address:8123 [dashboard-url-path] [adb device] & exit /b 1)
set HA_URL=%~1
set DASH=%~2
if "%DASH%"=="" set DASH=dashboard-aod
if not "%~3"=="" set ANDROID_SERIAL=%~3

set /p HA_TOKEN=Paste the HA long-lived token and press Enter: 
adb shell am start -n %PKG%/%PKG%.MainActivity --es ha_url %HA_URL% --es ha_token %HA_TOKEN% --es dashboard %DASH% >nul
set HA_TOKEN=
cls
echo Sent: %HA_URL%, dashboard %DASH%, token. Check the status line in the app.
