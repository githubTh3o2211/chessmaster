# Startet Docker Desktop bei Bedarf und danach den Schachserver. Zeigt die Adressen fuer diesen PC und das Heimnetz.
# Aufruf: Doppelklick auf Server-Starten.cmd im Projektordner
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

function Test-Docker { docker info *> $null; $LASTEXITCODE -eq 0 }
function Stop-WithMessage([string]$text) { Write-Host "`n$text" -ForegroundColor Red; exit 1 }

if (-not (Get-Command docker -ErrorAction SilentlyContinue)) { Stop-WithMessage 'Docker Desktop ist nicht installiert: https://www.docker.com/products/docker-desktop/' }
if (-not (Test-Path '.env')) { & "$PSScriptRoot\new-env.ps1" }
if (-not (Test-Path 'Builds\WebGL\index.html')) { Write-Host 'Hinweis: Builds\WebGL fehlt, im Browser ist das Spiel deshalb nicht verfügbar.' -ForegroundColor Yellow }

if (-not (Test-Docker)) {
    $desktop = Join-Path $env:ProgramFiles 'Docker\Docker\Docker Desktop.exe'
    if (-not (Test-Path $desktop)) { Stop-WithMessage 'Docker antwortet nicht. Bitte Docker starten und das Skript erneut ausführen.' }
    Write-Host 'Docker Desktop startet, das kann einige Minuten dauern ' -NoNewline
    Start-Process $desktop
    $limit = (Get-Date).AddMinutes(5)
    while (-not (Test-Docker)) {
        if ((Get-Date) -gt $limit) { Stop-WithMessage 'Docker ist nach fünf Minuten noch nicht bereit. Bitte im Fenster von Docker Desktop nachsehen.' }
        Write-Host '.' -NoNewline
        Start-Sleep -Seconds 3
    }
    Write-Host ' bereit'
}

Write-Host 'Schachserver startet ...'
docker compose up -d --wait
if ($LASTEXITCODE -ne 0) {
    docker compose ps -a --format 'table {{.Service}}\t{{.Status}}'
    docker compose logs --tail 15 migrate gateway
    Stop-WithMessage 'Der Server ist nicht vollständig gestartet. Die Ursache steht meist in den Zeilen darüber.'
}

$port = (docker compose port gateway 80 | Select-Object -First 1) -replace '.*:', ''
Write-Host "`nDer Schachserver läuft." -ForegroundColor Green
Write-Host "  An diesem PC:  http://localhost:$port"
Get-NetIPConfiguration | Where-Object { $_.IPv4DefaultGateway } | ForEach-Object { $_.IPv4Address.IPAddress } | ForEach-Object { Write-Host "  Im Heimnetz:   http://${_}:$port" }
Write-Host "  Verwaltung:    http://localhost:$port/admin/"
Write-Host "`nDieses Fenster kann geschlossen werden, der Server läuft weiter."
Write-Host 'Anhalten: im Projektordner "docker compose stop" eingeben oder Docker Desktop beenden.'
