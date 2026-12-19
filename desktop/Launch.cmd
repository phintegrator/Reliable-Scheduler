@echo off
setlocal
cd /d "%~dp0"
call "%~dp0..\agent\Launch.cmd" %*
if errorlevel 1 (
    echo.
    echo Could not launch Reliable Scheduler. See the error above.
    pause
    exit /b 1
)
