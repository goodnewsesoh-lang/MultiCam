@echo off
net session >nul 2>&1
if errorlevel 1 goto noadmin
set "DEST=%ProgramFiles%\MultiCam"
set "REG=%SystemRoot%\SysWOW64\regsvr32.exe"
if not exist "%REG%" set "REG=%SystemRoot%\System32\regsvr32.exe"
"%REG%" /u /s "%DEST%\softcam.dll"
if errorlevel 1 goto failed
rmdir /s /q "%DEST%"
if exist "%DEST%" goto failed
netsh advfirewall firewall delete rule name="MultiCam" >nul 2>&1
powershell -NoProfile -Command "Remove-Item ([Environment]::GetFolderPath('CommonDesktopDirectory')+'\MultiCam.lnk') -ErrorAction SilentlyContinue"
echo MultiCam was removed.
pause
exit /b 0
:noadmin
echo Right-click this file and choose "Run as administrator".
pause
exit /b 1
:failed
echo Could not remove MultiCam. Close MultiCam and EasyWorship, then try again.
pause
exit /b 1
