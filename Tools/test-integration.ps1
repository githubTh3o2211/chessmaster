# Startet einen eigenen, wegwerfbaren Docker-Stack (Projekt chessmaster-test, Ports 18080/18443),
# testet dagegen und entfernt ihn samt seinen Volumes. Der normale Stack und seine Daten bleiben unberuehrt.
param([switch]$Keep, [switch]$NoBuild)
. "$PSScriptRoot\env.ps1"
Set-Location $env:CHESS_ROOT
$env:COMPOSE_PROJECT_NAME = 'chessmaster-test'
$env:COMPOSE_FILE = 'docker-compose.yml;Infrastructure\Docker\docker-compose.test.yml'
$env:HTTP_PORT = '18080'; $env:HTTPS_PORT = '18443'
$env:POSTGRES_PASSWORD = 'test-postgres'; $env:REDIS_PASSWORD = 'test-redis'; $env:JWT_SECRET = 'nur-fuer-tests-nur-fuer-tests-nur-fuer-tests'
$env:ADMIN_USERNAME = 'admin'; $env:ADMIN_PASSWORD = 'admin-test-1234'
$env:RATE_LIMIT_AUTH = '200'; $env:RATE_LIMIT_API = '3000'; $env:CONNECTIONS_PER_ADDRESS = '200'; $env:RECONNECT_GRACE_SECONDS = '5'
$env:CHESS_SERVER = 'http://localhost:18080'; $env:CHESS_SERVER_TLS = 'https://localhost:18443'
$code = 1
try {
    docker compose down -v 2>$null
    if ($NoBuild) { docker compose up -d --wait } else { docker compose up -d --build --wait }
    if ($LASTEXITCODE -ne 0) { docker compose logs --tail 40; throw 'Der Stack startet nicht.' }
    $project = Join-Path $env:CHESS_ROOT 'Tests\IntegrationTests\IntegrationTests.csproj'
    dotnet test $project -c Release --filter 'Category!=Disruptive' --logger 'console;verbosity=normal'
    $code = $LASTEXITCODE
    # Eigene Frist fuer den Neustart: 30 s statt 5 s
    $env:RECONNECT_GRACE_SECONDS = '30'
    docker compose up -d --wait multiplayer
    dotnet test $project -c Release --no-build --filter 'Category=Disruptive' --logger 'console;verbosity=normal'
    if ($LASTEXITCODE -ne 0) { $code = 1 }
    docker compose logs --no-color | Out-File -Encoding utf8 Logs\integration-stack.log
}
finally { if (-not $Keep) { docker compose down -v } }
exit $code
