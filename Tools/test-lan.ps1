# LAN-Tests: eingebetteter Host, mDNS, Wiederverbindung (ohne Docker und Internet).
. "$PSScriptRoot\env.ps1"
dotnet test (Join-Path $env:CHESS_ROOT 'Tests\MultiplayerTests\MultiplayerTests.csproj') -c Release --logger "console;verbosity=normal" @args
exit $LASTEXITCODE
