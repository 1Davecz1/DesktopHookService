@echo off
setlocal
title HomeServer - Relay Client
pushd "%~dp0" || exit /b 1
rem Use the Windows trust store when this Node version supports it.
node --use-system-ca -e "" >nul 2>&1
if errorlevel 1 (
  node server.js
) else (
  node --use-system-ca server.js
)
set "relayExit=%errorlevel%"
popd
if not "%relayExit%"=="0" pause
exit /b %relayExit%
