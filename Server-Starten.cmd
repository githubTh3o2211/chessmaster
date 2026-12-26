@echo off
title ChessMaster-Server
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Tools\start-server.ps1"
pause
