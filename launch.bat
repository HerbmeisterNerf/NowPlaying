@echo off
cd /d "%~dp0"
start "" dotnet run --configuration Release
