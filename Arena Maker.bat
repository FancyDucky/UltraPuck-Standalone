@echo off
title Ultra Puck - Arena maker
cd /d "%~dp0"
echo Opening the arena maker in your browser. Keep this window open for "Test in game"; close it to stop.
python -I "%~dp0Tools\arena_maker.py"
if errorlevel 1 pause
