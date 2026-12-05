@echo off
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set WPF=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF
"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /win32icon:assets\app.ico /win32manifest:app.manifest /resource:assets\icon_128.png,avatar.png /resource:ui.xaml,ui.xaml /out:CodeLoaderWWM.exe /r:"%WPF%\PresentationFramework.dll" /r:"%WPF%\PresentationCore.dll" /r:"%WPF%\WindowsBase.dll" /r:System.Xaml.dll /r:System.Web.Extensions.dll Program.cs
if %ERRORLEVEL% EQU 0 (
  echo Build thanh cong: CodeLoaderWWM.exe
) else (
  echo Build that bai!
  exit /b %ERRORLEVEL%
)
