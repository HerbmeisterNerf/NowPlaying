Set oShell = CreateObject("WScript.Shell")
oShell.Run "taskkill /F /IM NowPlaying.exe", 0, True
oShell.Run "cmd /c cd /d ""C:\GITHUB\NowPlaying"" && dotnet run --configuration Release", 0, False
