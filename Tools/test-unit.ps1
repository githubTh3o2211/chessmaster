# Fuehrt alle Unit-Tests aus (ohne Docker und Unity).
. "$PSScriptRoot\env.ps1"
dotnet test (Join-Path $env:CHESS_ROOT 'Tests\UnitTests\UnitTests.csproj') -c Release --logger "console;verbosity=minimal" @args
exit $LASTEXITCODE
