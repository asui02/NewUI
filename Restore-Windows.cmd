@echo off
setlocal
set "app=%~dp0bin\Release\net10.0-windows\NewUI.exe"
if not exist "%app%" set "app=%~dp0bin\Debug\net10.0-windows\NewUI.exe"
if not exist "%app%" exit /b 1
"%app%" --restore
