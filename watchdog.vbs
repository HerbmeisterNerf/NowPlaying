Dim oShell, oWMI, oProcesses

Set oShell = CreateObject("WScript.Shell")
Set oWMI = GetObject("winmgmts:\\.\root\cimv2")

oShell.Run "taskkill /F /IM NowPlaying.exe", 0, True
WScript.Sleep 1000
oShell.Run """C:\GITHUB\NowPlaying\bin\Release\net8.0-windows10.0.19041.0\NowPlaying.exe""", 0, False

Do While True
    WScript.Sleep 10000
    Set oProcesses = oWMI.ExecQuery("SELECT * FROM Win32_Process WHERE Name = 'NowPlaying.exe'")
    If oProcesses.Count = 0 Then
        oShell.Run """C:\GITHUB\NowPlaying\bin\Release\net8.0-windows10.0.19041.0\NowPlaying.exe""", 0, False
    End If
Loop
