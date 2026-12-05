@echo off
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:winexe /out:FruitTally.exe /win32icon:FruitTally.ico /win32manifest:FruitTally.manifest /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll FruitTally.cs Vision.cs
if errorlevel 1 (pause & exit /b 1)
start "" FruitTally.exe

