@echo off
rem Build, install and start HA AOD Panel over adb, then enable its accessibility service
rem (Android turns the service off after every reinstall). Usage: aod-install.bat [device]
set PATH=%PATH%;C:\Program Files (x86)\Android\android-sdk\platform-tools;%LOCALAPPDATA%\Android\Sdk\platform-tools
if not "%~1"=="" set ANDROID_SERIAL=%~1
set PKG=io.github.sashko2000.haaodpanel
rem Wireless debugging drops after sleep. adb usually finds the phone again by mDNS within seconds;
rem otherwise it asks for IP:port (or just the port: the IP is taken from AOD_HOST in aod-local.bat).
set AOD_HOST=
if exist "%~dp0aod-local.bat" call "%~dp0aod-local.bat"
for /l %%i in (1,1,5) do (
  adb devices | findstr /r "device$" >nul && goto :build
  timeout /t 2 /nobreak >nul
)
echo No device. On the phone: Developer options - Wireless debugging - IP address and port.
set /p AOD_IP=IP:port (or port): 
if "%AOD_IP%"=="" exit /b 1
echo %AOD_IP% | findstr ":" >nul || set AOD_IP=%AOD_HOST%:%AOD_IP%
adb connect %AOD_IP%
adb devices | findstr /r "device$" >nul || (echo Still no device. & exit /b 1)
:build

dotnet build -t:Run -c Debug -f net10.0-android
if errorlevel 1 exit /b 1
adb shell settings put secure accessibility_enabled 0
adb shell settings put secure enabled_accessibility_services %PKG%/%PKG%.PanelService
adb shell settings put secure accessibility_enabled 1
adb shell am start -n %PKG%/%PKG%.MainActivity >nul
echo Installed. The app must show: service running, HA connected.
