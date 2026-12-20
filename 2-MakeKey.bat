@echo off
cd /d "%~dp0"
set /p NAME=Friend name: 
set /p MID=Their Machine ID: 
set /p DAYS=Days the key works (0 = forever): 
echo.
dotnet run --project KeyGen -c Release -- make "%NAME%" "%MID%" %DAYS%
echo.
pause
