@echo off
setlocal
cd /d "%~dp0"
if not defined BLOOD_CMD set "BLOOD_CMD=blood"
call "%BLOOD_CMD%" build --emit cdylib -o scan.dll || exit /b 1
"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /win32icon:scan.ico /out:Scanline.exe /r:System.Management.dll Scan.cs Graphics.cs Demo.cs

