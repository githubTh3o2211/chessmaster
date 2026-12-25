# Startet Unity ohne Oberflaeche. Beispiel: .\Tools\unity.ps1 -Method ChessMaster.EditorTools.ProjectSetup.Run -Target Win64
param([string]$Method, [string]$Target = 'Win64', [string]$Log = 'unity', [string]$Project = 'Client\UnityProject', [string[]]$Extra = @(), [switch]$NoGraphics)
. "$PSScriptRoot\env.ps1"
$log = Join-Path $env:CHESS_ROOT "Logs\$Log.log"
$a = @('-batchmode', '-quit', '-projectPath', "`"$(Join-Path $env:CHESS_ROOT $Project)`"", '-buildTarget', $Target, '-logFile', "`"$log`"")
if ($NoGraphics) { $a += '-nographics' }
if ($Method) { $a += @('-executeMethod', $Method) }
# Eine zweite Instanz im selben Projekt bricht sofort ab; deshalb auf die vorige warten.
$lock = Join-Path $env:CHESS_ROOT "$Project\Temp\UnityLockfile"
for ($i = 0; $i -lt 1800 -and (Test-Path $lock); $i++) { try { [IO.File]::Open($lock, 'Open', 'ReadWrite', 'None').Dispose(); break } catch { Start-Sleep 1 } }
# Gelegentlich bleibt Unity beim Start direkt nach der Lizenzpruefung stehen. Nur dieser Fall wird erkannt und neu gestartet.
for ($try = 1; ; $try++) {
    $p = Start-Process -FilePath $env:UNITY_EDITOR -ArgumentList ($a + $Extra) -PassThru -NoNewWindow
    $null = $p.Handle # sonst fehlt spaeter der ExitCode
    $stuck = $false
    while (-not $p.WaitForExit(5000)) {
        $file = Get-Item $log -ErrorAction SilentlyContinue
        if ($try -ge 3 -or -not $file -or ((Get-Date) - $file.LastWriteTime).TotalSeconds -lt 90) { continue }
        if ((Get-Content $log -Tail 1) -notmatch 'Successfully resolved entitlement details') { continue }
        $stuck = $true
        taskkill /PID $p.Id /T /F | Out-Null
        [void]$p.WaitForExit(20000)
        Write-Output "Unity hing beim Start, Versuch $($try + 1)"
        break
    }
    if (-not $stuck) { break }
}
Write-Output "Unity beendet mit Code $($p.ExitCode), Protokoll: $log"
exit $p.ExitCode
