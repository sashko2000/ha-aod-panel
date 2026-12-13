@echo off
rem Screen off, wait for the AOD refresh, screenshot the real AOD (panel-aod.png) and save the log.
set PATH=%PATH%;C:\Program Files (x86)\Android\android-sdk\platform-tools;%LOCALAPPDATA%\Android\Sdk\platform-tools
if not "%~1"=="" set ANDROID_SERIAL=%~1

adb shell input keyevent KEYCODE_SLEEP
echo Waiting 70 s for the AOD refresh...
timeout /t 70 /nobreak >nul
adb shell screencap -p /sdcard/panel.png 2>nul
adb pull /sdcard/panel.png panel-aod.png
adb logcat -d -s HaAodPanel > aodlog.txt
echo Done: panel-aod.png, aodlog.txt
