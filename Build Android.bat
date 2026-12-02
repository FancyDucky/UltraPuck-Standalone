@echo off
title Ultra Puck — Build Android
cd /d "%~dp0"
echo Building Ultra Puck (Android APK)… only when you ask: releases don't build it.
echo Close the Unity editor if it has this project open.
echo.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Tools\build-android.ps1"
if errorlevel 1 (
  echo.
  echo Build failed. See build-android.log
  pause
  exit /b 1
)
echo.
pause
