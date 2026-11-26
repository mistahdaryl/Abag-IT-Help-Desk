@echo off
rem Runs the Playwright UI tests (Abag.UiTests) against the running app.
rem Start the app first (F5 in Visual Studio). Output is written to ui-test.log.
cd /d "%~dp0"
echo Running UI tests against https://localhost:7180 ... (see ui-test.log)
dotnet run --project Abag.UiTests\Abag.UiTests.csproj -- https://localhost:7180 > ui-test.log 2>&1
echo EXIT CODE %ERRORLEVEL% >> ui-test.log
echo Done. Exit code %ERRORLEVEL%
timeout /t 3 >nul
