# Setzt alle Caches und temporaeren Pfade auf den Projektordner (nur fuer die aktuelle Shell).
# Aufruf:  . .\Tools\env.ps1
$script:Root = Split-Path -Parent $PSScriptRoot
$env:CHESS_ROOT = $Root
$cache = Join-Path $Root '.cache'
foreach ($d in 'temp','nuget','nuget-http','nuget-plugins','npm','upm','upm-git','dotnet-home','downloads','unity','playwright') {
    New-Item -ItemType Directory -Force (Join-Path $cache $d) | Out-Null
}
$env:TEMP = Join-Path $cache 'temp'
$env:TMP = $env:TEMP
$env:TMPDIR = $env:TEMP
$env:NUGET_PACKAGES = Join-Path $cache 'nuget'
$env:NUGET_HTTP_CACHE_PATH = Join-Path $cache 'nuget-http'
$env:NUGET_PLUGINS_CACHE_PATH = Join-Path $cache 'nuget-plugins'
$env:npm_config_cache = Join-Path $cache 'npm'
$env:PLAYWRIGHT_BROWSERS_PATH = Join-Path $cache 'playwright'
$env:UPM_CACHE_ROOT = Join-Path $cache 'upm'
$env:UPM_GIT_LFS_CACHE = Join-Path $cache 'upm-git'
$env:PIP_CACHE_DIR = Join-Path $cache 'pip'
$env:DOTNET_CLI_HOME = Join-Path $cache 'dotnet-home'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$dotnet = Join-Path $Root 'Tools\bin\dotnet'
if (Test-Path (Join-Path $dotnet 'dotnet.exe')) {
    $env:DOTNET_ROOT = $dotnet
    $env:DOTNET_MULTILEVEL_LOOKUP = '0'
    if (($env:PATH -split ';')[0] -ne $dotnet) { $env:PATH = "$dotnet;$env:PATH" }
}
if (-not $env:UNITY_EDITOR) { $env:UNITY_EDITOR = 'F:\unity\editoren\6000.3.29f1\Editor\Unity.exe' }
