@echo off
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /win32icon:assets\app.ico /win32manifest:app.manifest /resource:assets\icon_128.png,avatar.png /out:CodeLoaderWWM.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll Program.cs
if %ERRORLEVEL% EQU 0 (
  echo Build thanh cong: CodeLoaderWWM.exe
) else (
  echo Build that bai!
  exit /b %ERRORLEVEL%
)
