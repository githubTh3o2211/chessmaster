# Baut alle Backend-Dienste in einem Durchgang.
. "$PSScriptRoot\env.ps1"
dotnet build (Join-Path $env:CHESS_ROOT 'Backend\Backend.slnx') -c Release -v q -nologo @args
exit $LASTEXITCODE
