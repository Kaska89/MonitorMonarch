@echo off
rem ##/##/## Monitor Monarch ##/##/## Build Script ##/##/##
rem     ### Kaska Young
rem         ### 12/21/26
rem ## Compile with the C# compiler built into Windows // Nothing to install // Optional: pass a different output path
setlocal

rem ## Pick the output name // Find the compiler
set "OUT=MonitorMonarch.exe"
if not "%~1"=="" set "OUT=%~1"
cd /d "%~dp0"
set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"

rem ## Compile every source file // Add the icon, manifest & Windows libraries // Stop on errors
"%FW%\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /warn:4 /nowarn:649 ^
  /out:%OUT% /win32manifest:src\app.manifest /win32icon:src\app.ico /resource:src\app.ico,app.ico ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:"%FW%\System.Xaml.dll" /r:"%FW%\WPF\UIAutomationClient.dll" /r:"%FW%\WPF\UIAutomationTypes.dll" ^
  /r:"%FW%\WPF\PresentationCore.dll" /r:"%FW%\WPF\WindowsBase.dll" ^
  src\*.cs
if errorlevel 1 exit /b 1
echo Built %OUT%
