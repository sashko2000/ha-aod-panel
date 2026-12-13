@echo off
rem Creates the release signing key ONCE. Keep the .jks file and the password outside the repository
rem and back them up: an app update on Google Play or on a phone must be signed with the same key.
rem Usage: aod-keygen.bat C:\path\to\ha-aod-panel.jks
setlocal
cd /d "%~dp0"
if "%~1"=="" (echo Usage: aod-keygen.bat C:\path\to\ha-aod-panel.jks & exit /b 1)

rem Find keytool: the JDK the .NET Android workload uses, then common JDK folders
set KEYTOOL=
for /f "usebackq delims=" %%j in (`dotnet msbuild HaAodPanel.csproj -getProperty:JavaSdkDirectory -p:TargetFramework=net10.0-android -nologo 2^>nul`) do (
  if exist "%%~j\bin\keytool.exe" set "KEYTOOL=%%~j\bin\keytool.exe"
)
if not defined KEYTOOL for /d %%d in ("%ProgramFiles%\Android\openjdk\jdk-*" "%ProgramFiles%\Microsoft\jdk-*" "%ProgramFiles%\Eclipse Adoptium\jdk-*" "%ProgramFiles%\Java\jdk-*" "%ProgramFiles%\Android\jdk\*") do (
  if exist "%%~d\bin\keytool.exe" set "KEYTOOL=%%~d\bin\keytool.exe"
)
if not defined KEYTOOL (
  echo keytool.exe not found. Install the .NET Android workload or a JDK, or run keytool by its full path.
  exit /b 1
)
echo Using %KEYTOOL%

"%KEYTOOL%" -genkeypair -v -keystore "%~1" -alias haaodpanel -keyalg RSA -keysize 2048 -validity 10000 -dname "CN=HA AOD Panel, O=sashko2000"
if errorlevel 1 (echo keytool failed. & exit /b 1)
echo.
echo Key created: %~1 (alias haaodpanel). Store the password in a safe place.
endlocal
