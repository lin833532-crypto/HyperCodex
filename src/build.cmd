@echo off
setlocal
set ROOT=%~dp0..
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe

taskkill /f /im HyperCodex.exe >nul 2>&1

"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ ^
 /win32icon:"%ROOT%\assets\app.ico" ^
 /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
 /out:"%ROOT%\HyperCodex.exe" "%ROOT%\src\Program.cs" "%ROOT%\src\AssemblyInfo.cs"

echo exit=%ERRORLEVEL%
pause
