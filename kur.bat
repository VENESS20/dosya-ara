@echo off
cd /d "%~dp0"
git init -b main
git add -A
git commit -m "init: sartname ve proje iskeleti"
echo.
echo Hazir. Codex'u bu klasorde ac.
pause
