# Tests gegen die echte Stockfish-Engine (vorher Tools\fetch-stockfish.ps1).
#   .\Tools\test-engine.ps1         alle Stufen, Staerkeordnung bis "Schwer", Analyse
#   .\Tools\test-engine.ps1 -Long   Staerkevergleich Experte und Meister (Dauer im Bereich von Viertelstunden)
param([switch]$Long, [Parameter(ValueFromRemainingArguments)][string[]]$Rest = @())
. "$PSScriptRoot\env.ps1"
$filter = if ($Rest -contains '--filter') { @() } elseif ($Long) { @('--filter', 'Category=Long') } else { @('--filter', 'Category!=Long') }
dotnet test (Join-Path $env:CHESS_ROOT 'Tests\EngineTests\EngineTests.csproj') -c Release --logger "console;verbosity=normal" @filter @Rest
exit $LASTEXITCODE
