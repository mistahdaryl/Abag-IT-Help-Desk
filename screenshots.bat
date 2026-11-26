@echo off
rem Saves screenshots of the key screens (for the presentation). Start the app first.
cd /d "%~dp0"
echo Taking screenshots... (see screenshots.log)
dotnet run --project Abag.UiTests\Abag.UiTests.csproj -- https://localhost:7180 --screenshots > screenshots.log 2>&1
echo EXIT CODE %ERRORLEVEL% >> screenshots.log
timeout /t 3 >nul
