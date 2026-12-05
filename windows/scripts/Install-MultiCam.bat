@echo off
cd /d "%~dp0"
net session >nul 2>&1
if errorlevel 1 goto noadmin
if not exist MultiCam.exe goto notextracted
set "DEST=%ProgramFiles%\MultiCam"
set "OLD=%ProgramFiles%\MultiCamCamera"
set "REG=%SystemRoot%\SysWOW64\regsvr32.exe"
if not exist "%REG%" set "REG=%SystemRoot%\System32\regsvr32.exe"

rem Remove the earlier camera test, if it is installed
if exist "%OLD%\softcam.dll" "%REG%" /u /s "%OLD%\softcam.dll"
if exist "%OLD%" rmdir /s /q "%OLD%"

if not exist "%DEST%" mkdir "%DEST%"
copy /y MultiCam.exe "%DEST%\" >nul
if errorlevel 1 goto failed
copy /y softcam.dll "%DEST%\" >nul
if errorlevel 1 goto failed
copy /y mcrec.dll "%DEST%\" >nul
if errorlevel 1 goto failed
copy /y Softcam-LICENSE.txt "%DEST%\" >nul
"%REG%" /s "%DEST%\softcam.dll"
if errorlevel 1 goto failed

netsh advfirewall firewall delete rule name="MultiCam" >nul 2>&1
netsh advfirewall firewall add rule name="MultiCam" dir=in action=allow program="%DEST%\MultiCam.exe" enable=yes profile=any >nul
if errorlevel 1 echo Note: allow MultiCam if Windows Firewall asks.

powershell -NoProfile -Command "$s=(New-Object -ComObject WScript.Shell).CreateShortcut([Environment]::GetFolderPath('CommonDesktopDirectory')+'\MultiCam.lnk'); $s.TargetPath=$env:DEST+'\MultiCam.exe'; $s.WorkingDirectory=$env:DEST; $s.Save()"

echo.
echo MultiCam is installed. Open it from the desktop icon.
echo Open MultiCam first, then EasyWorship.
pause
exit /b 0

:noadmin
echo Right-click this file and choose "Run as administrator".
pause
exit /b 1
:notextracted
echo Right-click the downloaded zip, choose "Extract All", then run this again.
pause
exit /b 1
:failed
echo.
echo Install failed. Close MultiCam, MultiCamTest and EasyWorship, then try again.
pause
exit /b 1
