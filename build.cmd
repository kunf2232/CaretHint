@echo off
cd /d "%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File interop.ps1
if errorlevel 1 exit /b 1
set "fx=%windir%\Microsoft.NET\Framework64\v4.0.30319"
"%fx%\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /win32manifest:app.manifest /win32icon:hint.ico /lib:"%fx%\WPF" /link:NativeUIA.dll /r:Accessibility.dll /out:CaretHint.exe CaretHint.cs

