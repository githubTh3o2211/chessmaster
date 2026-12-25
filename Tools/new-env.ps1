# Erzeugt .env mit zufaelligen Geheimnissen. Eine vorhandene Datei bleibt unangetastet.
$root = Split-Path -Parent $PSScriptRoot
$target = Join-Path $root '.env'
if (Test-Path $target) { Write-Output '.env ist schon vorhanden.'; exit 0 }
function New-Secret([int]$bytes) {
    $b = New-Object byte[] $bytes
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create(); $rng.GetBytes($b); $rng.Dispose()
    -join ($b | ForEach-Object { $_.ToString('x2') })
}
$lines = Get-Content (Join-Path $root '.env.example') -Encoding UTF8 | ForEach-Object {
    switch -Regex ($_) {
        '^(POSTGRES_PASSWORD|REDIS_PASSWORD)=' { $Matches[1] + '=' + (New-Secret 24); break }
        '^JWT_SECRET=' { 'JWT_SECRET=' + (New-Secret 48); break }
        '^ADMIN_PASSWORD=' { 'ADMIN_PASSWORD=' + (New-Secret 12); break }
        default { $_ }
    }
}
[IO.File]::WriteAllLines($target, $lines)
Write-Output '.env angelegt. Das Verwaltungspasswort steht dort unter ADMIN_PASSWORD.'
