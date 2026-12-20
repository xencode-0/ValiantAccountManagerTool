@echo off
cd /d "%~dp0"
echo Creating your license keys...
echo.
dotnet run --project KeyGen -c Release -- init
echo.
pause
