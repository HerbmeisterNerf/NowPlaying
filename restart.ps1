Stop-Process -Name NowPlaying -Force -ErrorAction SilentlyContinue
Stop-Process -Id 22372,32048 -Force -ErrorAction SilentlyContinue
Start-Sleep -Seconds 1
Set-Location "C:\Users\herbi\Downloads\NowPlaying"
dotnet run --configuration Release
