@echo off
rem SECS 시뮬레이터 창 둘(장비, 호스트)을 띄워 서로 붙인다. 더블클릭으로 쓴다. 선택은 Start-SecsPair.ps1에 그대로 넘긴다.
chcp 65001 >nul
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Start-SecsPair.ps1" %*
if errorlevel 1 pause
