@echo off
cd /d "%~dp0"
set PYTHONDONTWRITEBYTECODE=1
where py >nul 2>nul
if errorlevel 1 goto usepython
py -3 -B -m prototype.server --open
goto done
:usepython
python -B -m prototype.server --open
:done
if errorlevel 1 pause
