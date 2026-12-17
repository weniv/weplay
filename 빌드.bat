@echo off
chcp 65001 > nul
setlocal
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe

cd /d "%~dp0"
"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /out:"weplay.exe" ^
  /win32icon:"assets\weplay.ico" ^
  /resource:"assets\weplay.ico",weplay.ico ^
  /reference:System.dll ^
  /reference:System.Core.dll ^
  /reference:System.Drawing.dll ^
  /reference:System.Windows.Forms.dll ^
  "src\WePlay.cs" "src\Ai.cs" "src\Install.cs"

if errorlevel 1 (
  echo.
  echo 빌드 실패
  if not "%1"=="nopause" pause
  exit /b 1
)
if not exist "engines\mpv\mpv.exe" (
  echo.
  echo 재생 엔진이 없어요. powershell -ExecutionPolicy Bypass -File tools\fetch-mpv.ps1 로 받아 주세요.
)
echo.
echo 빌드 완료: weplay.exe
if not "%1"=="nopause" pause
