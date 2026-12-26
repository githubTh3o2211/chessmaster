# Legt die Browser-Version aus Builds\WebGL als einzelnen Commit im Zweig "web" ab. Von dort holen sie install.sh und update.sh.
# Der Arbeitsordner und der aktuelle Zweig bleiben unberuehrt. Hochladen danach mit:  git push --force origin web
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
if (-not (Test-Path 'Builds\WebGL\index.html')) { Write-Output 'Builds\WebGL fehlt. Zuerst bauen: .\Tools\build-client.ps1 -Target WebGL'; exit 1 }
$stage = Join-Path $root '.cache\web'
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item -Recurse 'Builds\WebGL' "$stage\WebGL"
@'
# ChessMaster: Browser-Version

Fertig gebaute Dateien aus dem Zweig `main`. `install.sh` und `update.sh` holen sie auf den Server.

`WebGL/StreamingAssets/Stockfish` enthaelt Stockfish.js 19.0.2 unter der GPLv3 (Lizenztext liegt daneben).
Quelltext: https://github.com/nmrugg/stockfish.js/tree/v19.0.2
'@ | Out-File -Encoding ascii "$stage\README.md"
$env:GIT_INDEX_FILE = Join-Path $root '.cache\web-index'
$env:GIT_DIR = Join-Path $root '.git'
$env:GIT_WORK_TREE = $stage
try {
    if (Test-Path $env:GIT_INDEX_FILE) { Remove-Item $env:GIT_INDEX_FILE }
    git -c core.autocrlf=false add -A . # Dateien unveraendert, ohne Umwandlung der Zeilenenden
    $tree = git write-tree
    $commit = git commit-tree $tree -m "Browser-Version vom $((Get-Item "$root\Builds\WebGL\index.html").LastWriteTime.ToString('dd.MM.yyyy HH:mm'))"
    git update-ref refs/heads/web $commit
    if ($LASTEXITCODE -ne 0) { exit 1 }
}
finally {
    Remove-Item $env:GIT_INDEX_FILE -ErrorAction SilentlyContinue
    Remove-Item Env:GIT_INDEX_FILE, Env:GIT_DIR, Env:GIT_WORK_TREE
    Remove-Item -Recurse -Force $stage
}
Write-Output "Zweig web zeigt auf $commit. Hochladen: git push --force origin web"
