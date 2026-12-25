# Laedt Stockfish 19 (Windows, Linux) und Stockfish.js (Browser) mit fester SHA-256-Pruefung nach AI/Stockfish/bin.
. "$PSScriptRoot\env.ps1"
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$dl = Join-Path $env:CHESS_ROOT '.cache\downloads'
$out = Join-Path $env:CHESS_ROOT 'AI\Stockfish\bin'
$items = @(
  @{ Url='https://github.com/official-stockfish/Stockfish/releases/download/sf_19/stockfish-windows-x86-64-universal.zip'; File='sf-win.zip'; Hash='3C8BF1F9EA66A09350A40DF4F632288285AC206D99F33AB5842C408FC30B48A7' },
  @{ Url='https://github.com/official-stockfish/Stockfish/releases/download/sf_19/stockfish-linux-x86-64-universal.tar.gz'; File='sf-linux.tar.gz'; Hash='9DEFC0D4E55D49C65A6D042F3E571A39FCEA499ADE6DBE741B53B8C65E03611F' },
  @{ Url='https://registry.npmjs.org/stockfish/-/stockfish-19.0.2.tgz'; File='stockfish-19.0.2.tgz'; Hash='0B56A53AAC1F99C7581B04DE1B0F9A0A34DE4A85193691B1DCE613AA43938CBE' })
foreach ($i in $items) {
    $f = Join-Path $dl $i.File
    if (-not (Test-Path $f)) { Invoke-WebRequest -UseBasicParsing $i.Url -OutFile $f }
    if ((Get-FileHash $f -Algorithm SHA256).Hash -ne $i.Hash) { throw "Pruefsumme falsch: $($i.File)" }
    $x = Join-Path $dl ('x-' + $i.File); New-Item -ItemType Directory -Force $x | Out-Null
    & "$env:SystemRoot\System32\tar.exe" -xf $f -C $x
}
foreach ($d in 'windows','linux','web') { New-Item -ItemType Directory -Force (Join-Path $out $d) | Out-Null }
Copy-Item "$dl\x-sf-win.zip\stockfish\stockfish-windows-x86-64-universal.exe" "$out\windows\stockfish.exe" -Force
Copy-Item "$dl\x-sf-linux.tar.gz\stockfish\stockfish-linux-x86-64-universal" "$out\linux\stockfish" -Force
Copy-Item "$dl\x-stockfish-19.0.2.tgz\package\bin\stockfish-19-lite-single.js" "$out\web\stockfish.js" -Force
Copy-Item "$dl\x-stockfish-19.0.2.tgz\package\bin\stockfish-19-lite-single.wasm" "$out\web\stockfish.wasm" -Force
foreach ($d in 'windows','linux','web') { Copy-Item "$dl\x-sf-win.zip\stockfish\Copying.txt" "$out\$d\STOCKFISH-LICENSE-GPLv3.txt" -Force }
Get-ChildItem $out -Recurse -File | Select-Object FullName, Length
