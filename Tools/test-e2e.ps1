# Plattformtests mit echten Builds. Voraussetzung: alle drei Builds und laufender Stack (docker compose up -d).
#   .\Tools\test-e2e.ps1            alles
#   .\Tools\test-e2e.ps1 online     nur eine Gruppe: input, engine, online, lan, tour
. "$PSScriptRoot\env.ps1"
$dir = Join-Path $env:CHESS_ROOT 'Tests\EndToEnd'
if (-not (Test-Path (Join-Path $dir 'node_modules'))) { npm install --prefix $dir --no-audit --no-fund }
docker image inspect chessmaster/e2e-linux *> $null
if ($LASTEXITCODE -ne 0) { docker build -t chessmaster/e2e-linux -f (Join-Path $dir 'linux.Dockerfile') $dir }
node (Join-Path $dir 'run.mjs') @args
exit $LASTEXITCODE
