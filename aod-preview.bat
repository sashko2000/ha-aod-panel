@echo off
rem Show the panel for 10 s with the screen on and take a screenshot: panel-preview.png
set PATH=%PATH%;C:\Program Files (x86)\Android\android-sdk\platform-tools;%LOCALAPPDATA%\Android\Sdk\platform-tools
if not "%~1"=="" set ANDROID_SERIAL=%~1
set PKG=io.github.sashko2000.haaodpanel

adb shell input keyevent KEYCODE_WAKEUP
adb shell am start -n %PKG%/%PKG%.MainActivity --ez preview true >nul
timeout /t 3 /nobreak >nul
adb shell screencap -p /sdcard/panel.png 2>nul
adb pull /sdcard/panel.png panel-preview.png
echo Done: panel-preview.png
