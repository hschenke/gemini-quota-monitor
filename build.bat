@echo off
setlocal
echo Compiling GeminiQuotaMonitor.exe...
set "FX=C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
"%FX%\csc.exe" /nologo /codepage:65001 /target:winexe /optimize+ /win32icon:"%~dp0app.ico" /resource:"%~dp0VERSION",VERSION /out:"%~dp0GeminiQuotaMonitor.exe" /reference:"%FX%\WPF\PresentationCore.dll" /reference:"%FX%\WPF\PresentationFramework.dll" /reference:"%FX%\WPF\WindowsBase.dll" /reference:"%FX%\System.Xaml.dll" /reference:"%FX%\System.Management.dll" /reference:"%FX%\System.Web.Extensions.dll" /reference:"%FX%\System.Drawing.dll" "%~dp0GeminiQuotaMonitor.cs"
if %ERRORLEVEL% equ 0 (
    echo Compilation successful!
) else (
    echo Compilation failed.
    exit /b %ERRORLEVEL%
)
