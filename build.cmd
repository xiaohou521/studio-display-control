@echo off
setlocal
cd /d "%~dp0"
set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
"%FW%\csc.exe" /nologo /target:winexe /optimize+ /platform:x64 /codepage:65001 /win32icon:Graphite.ico /out:StudioDisplayControl.exe /resource:Window.xaml,Window.xaml /resource:Graphite.ico,Graphite.ico /reference:"%FW%\WPF\PresentationCore.dll" /reference:"%FW%\WPF\PresentationFramework.dll" /reference:"%FW%\WPF\WindowsBase.dll" /reference:System.Xml.dll /reference:System.Xaml.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll Panel.cs Video.cs Modes.cs Audio.cs Preferences.cs App.cs
exit /b %errorlevel%
