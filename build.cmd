@echo off
setlocal
cd /d "%~dp0"

echo ============================================
echo   DesktopIconFade - build
echo ============================================
echo.

set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FW%\csc.exe" set "FW=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
if not exist "%FW%\csc.exe" goto nofw

echo Compiler: %FW%\csc.exe
echo.

"%FW%\csc.exe" /nologo /target:winexe /platform:anycpu /optimize+ /out:"%~dp0DesktopIconFade.exe" /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll "%~dp0DesktopIconFade.cs"

if errorlevel 1 goto failed

echo.
echo [OK] Build succeeded.
for %%F in ("%~dp0DesktopIconFade.exe") do echo      %%~fF   (%%~zF bytes)
echo.
echo --------------------------------------------
echo How to use
echo --------------------------------------------
echo 1. Double-click DesktopIconFade.exe
echo    A screen icon appears in the notification area (bottom right).
echo    Right-click it for options.
echo.
echo 2. Default behaviour: after 5 s without mouse input the desktop
echo    icons fade out; move the mouse and they fade back in.
echo.
echo 3. Tray menu: enable/disable, idle seconds, fade speed,
echo    show/hide now, start with Windows, exit.
echo.
echo 4. Emergency reset (icons stuck transparent):
echo      DesktopIconFade.exe --reset
echo --------------------------------------------
echo.
goto done

:nofw
echo [FAIL] .NET Framework compiler not found.
echo        Expected under %WINDIR%\Microsoft.NET\Framework64\v4.0.30319
goto done

:failed
echo.
echo [FAIL] Build failed. Copy the messages above.

:done
echo.
pause
