@echo off
setlocal
cd /d "%~dp0.."
if not exist tests\bin mkdir tests\bin

set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe

"%CSC%" -nologo -target:exe -codepage:65001 -out:tests\bin\CoreTests.exe ^
  tests\CoreTests.cs src\AccountSwitcher.cs src\ProcessControl.cs -r:System.dll
if errorlevel 1 exit /b 1

tests\bin\CoreTests.exe
