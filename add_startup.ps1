$startup = [System.Environment]::GetFolderPath('Startup')
$shortcut = "$startup\NowPlaying.lnk"
$s = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
$s.TargetPath = "wscript.exe"
$s.Arguments = """C:\GITHUB\NowPlaying\watchdog.vbs"""
$s.Save()
Write-Host "Created: $shortcut"
