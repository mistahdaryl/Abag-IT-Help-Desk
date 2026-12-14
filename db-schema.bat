@echo off
rem ---------------------------------------------------------------------------
rem Creates the EF Core migration for the Abag database and writes an SQL script
rem that you can open and run in MySQL Workbench against abag_db.
rem Run this from the Abag folder. Set the connection string in user secrets first
rem (see Program.cs). Nothing here changes the database itself.
rem ---------------------------------------------------------------------------
cd /d "%~dp0"

echo [1/3] Installing the EF Core command-line tool (version 9.0.10)...
dotnet tool install --global dotnet-ef --version 9.0.10 >nul 2>&1
dotnet tool update --global dotnet-ef --version 9.0.10 >nul 2>&1

echo [2/3] Creating the InitialCreate migration (skipped if it already exists)...
if exist "Abag\Migrations\*InitialCreate.cs" (
    echo        Migration already exists, skipping.
) else (
    dotnet ef migrations add InitialCreate --project Abag\Abag.csproj --startup-project Abag\Abag.csproj --output-dir Migrations
    if errorlevel 1 goto :fail
)

echo [3/3] Writing the SQL script to Docs\abag_schema.sql...
if not exist Docs mkdir Docs
dotnet ef migrations script --idempotent --project Abag\Abag.csproj --startup-project Abag\Abag.csproj -o Docs\abag_schema.sql
if errorlevel 1 goto :fail

echo.
echo Done. Open Docs\abag_schema.sql in MySQL Workbench, select abag_db, and run it.
echo EXIT CODE 0
pause
exit /b 0

:fail
echo.
echo FAILED. Copy the messages above and send them back.
echo EXIT CODE 1
pause
exit /b 1
