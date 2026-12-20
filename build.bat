@echo off
setlocal
cd /d "%~dp0"
set "CSC=%SystemRoot%\Microsoft.NET\Framework\v2.0.50727\csc.exe"
if not exist "%CSC%" (
  echo Please install Microsoft .NET Framework 2.0.
  pause
  exit /b 1
)
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /out:HardwareViewer.exe /reference:System.dll,System.Drawing.dll,System.Management.dll,System.Windows.Forms.dll Program.cs Inventory.cs
if errorlevel 1 (
  pause
  exit /b 1
)
echo Created HardwareViewer.exe
pause
