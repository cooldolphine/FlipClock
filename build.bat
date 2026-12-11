@echo off
rem Builds FlipClock.exe and FlipClock.scr using the compiler that ships with Windows 10 (no installs needed).
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe

"%CSC%" /nologo /target:winexe /optimize+ /out:FlipClock.exe /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll FlipClock.cs
if errorlevel 1 (
  echo.
  echo Build failed.
  pause
  exit /b 1
)
copy /y FlipClock.exe FlipClock.scr >nul
echo.
echo Built FlipClock.exe and FlipClock.scr
echo Run FlipClock.exe to open the settings.
pause
