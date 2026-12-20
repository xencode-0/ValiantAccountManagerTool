@echo off
cd /d "%~dp0ValiantAccountManager"
findstr /c:"NOT_SET" license.pub >nul
if not errorlevel 1 (
  echo You have not created your license keys yet.
  echo Run 1-CreateKeys.bat first, then run this again.
  pause
  exit /b 1
)
dotnet publish -c Release -p:PublishProfile=SingleExe
if errorlevel 1 (
  echo.
  echo Build failed. Scroll up to see why.
  pause
  exit /b 1
)
echo.
echo Done! Send this one file to your friends:
echo   %CD%\bin\Release\publish\ValiantAccountManager.exe
start "" "%CD%\bin\Release\publish"
pause
