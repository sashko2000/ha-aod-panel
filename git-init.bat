@echo off
rem First push of HA AOD Panel to GitHub. Run once from this folder.
cd /d "%~dp0"
git init
git add .
git status --short
git commit -m "HA AOD Panel 3.1" -m "Home Assistant dashboard on top of Samsung Always On Display. Accessibility overlay with a SurfaceView, layout from a Lovelace dashboard, built-in cards and HA AOD Cards." -m "Co-Authored-By: Claude Fable 5.1 <noreply@anthropic.com>" -m "Claude-Session: https://claude.ai/code/session_0167kZWhXycjpetfSCcf8BCq"
git branch -M main
git remote add origin https://github.com/sashko2000/ha-aod-panel.git
git push -u origin main
