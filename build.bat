@echo off
rem Restores packages and builds Abag. Output is written to build.log next to this file.
cd /d "%~dp0"
echo Building Abag... (see build.log)
dotnet build Abag.sln -nologo -clp:NoSummary > build.log 2>&1
echo EXIT CODE %ERRORLEVEL% >> build.log
echo Done. Exit code %ERRORLEVEL%
timeout /t 3 >nul
