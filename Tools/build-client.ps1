# Baut den Unity-Client.  .\Tools\build-client.ps1 -Target Windows | Linux | WebGL | All
param([ValidateSet('Windows', 'Linux', 'WebGL', 'All')][string]$Target = 'All')
$names = @{ Windows = 'Win64'; Linux = 'Linux64'; WebGL = 'WebGL' }
foreach ($t in $(if ($Target -eq 'All') { 'Windows', 'Linux', 'WebGL' } else { $Target })) {
    & "$PSScriptRoot\unity.ps1" -Method "ChessMaster.EditorTools.BuildScript.$t" -Target $names[$t] -Log "build-$($t.ToLower())"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
