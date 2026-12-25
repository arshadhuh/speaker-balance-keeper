@echo off
setlocal
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo Could not find the .NET Framework 4.x compiler at "%CSC%".
  exit /b 1
)
"%CSC%" /nologo /target:winexe /optimize+ /out:"%~dp0SpeakerBalanceKeeper.exe" "%~dp0SpeakerBalanceKeeper.cs"
if errorlevel 1 exit /b 1
echo Built %~dp0SpeakerBalanceKeeper.exe
