@echo off
setlocal EnableDelayedExpansion
cd /d "%~dp0"

if not exist dist mkdir dist

set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe

set SOURCES=
for %%f in (src\*.cs) do set SOURCES=!SOURCES! "%%f"

"%CSC%" -nologo -target:winexe -optimize+ -platform:anycpu -codepage:65001 ^
  -win32icon:src\app.ico -out:dist\GravSwitch.exe ^
  !SOURCES! ^
  -r:System.dll -r:System.Windows.Forms.dll -r:System.Drawing.dll
if errorlevel 1 exit /b 1

echo Built dist\GravSwitch.exe
