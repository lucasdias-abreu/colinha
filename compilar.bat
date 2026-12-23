@echo off
rem Compila com o compilador que ja vem no .NET Framework 4.x do Windows.
cd /d "%~dp0src"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
"%CSC%" /nologo /target:winexe /optimize+ /codepage:65001 /win32icon:colinha.ico /resource:base.png,base.png /r:System.Security.dll /r:System.Xml.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /out:..\Colinha.exe Nucleo.cs Svg.cs Personagem.cs App.cs
if errorlevel 1 (echo Falhou.) else (echo Pronto: Colinha.exe)
pause
