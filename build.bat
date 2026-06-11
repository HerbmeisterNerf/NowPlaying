@echo off
dotnet publish -c Release -r win-arm64 --self-contained true -o out
echo.
echo Done! Run: out\NowPlaying.exe
pause
