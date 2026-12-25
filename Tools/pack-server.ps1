# Packt alles, was ein Server braucht, nach Builds\ChessMaster-Server.tar.gz (Anleitung: Documentation\Server-Anleitung.pdf).
# Unity, Desktop-Versionen und .env gehoeren nicht dazu.
$root = Split-Path -Parent $PSScriptRoot
$target = Join-Path $root 'Builds\ChessMaster-Server.tar.gz'
if (-not (Test-Path (Join-Path $root 'Builds\WebGL\index.html'))) {
    Write-Output 'Builds\WebGL fehlt. Zuerst die Browser-Version bauen: .\Tools\build-client.ps1 -Target WebGL'; exit 1
}
$content = 'docker-compose.yml', '.env.example', '.dockerignore', 'Directory.Build.props', 'nuget.config',
    'Backend', 'Shared', 'Infrastructure/Config', 'Infrastructure/Database', 'Tools/new-env.sh', 'Tools/backup.sh', 'Builds/WebGL'
# tar aus Windows, nicht das aus Git; ohne Namen des angemeldeten Benutzers
& "$env:SystemRoot\System32\tar.exe" -czf $target -C $root --uid 0 --gid 0 --uname root --gname root --exclude 'bin' --exclude 'obj' --exclude '*.meta' @content
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Output ('Fertig: {0} ({1:N0} MB)' -f $target, ((Get-Item $target).Length / 1MB))
