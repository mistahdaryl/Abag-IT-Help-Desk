@echo off
rem Runs the unit tests (Abag.Tests). Stop the app in Visual Studio first.
rem Output is written to test.log next to this file.
cd /d "%~dp0"
echo Running unit tests... (see test.log)
dotnet test Abag.Tests\Abag.Tests.csproj -nologo --logger "console;verbosity=normal" > test.log 2>&1
echo EXIT CODE %ERRORLEVEL% >> test.log
echo Done. Exit code %ERRORLEVEL%
timeout /t 3 >nul
