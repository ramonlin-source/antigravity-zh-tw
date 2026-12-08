# Compatibility entrypoint: the current release is the embedded plugin.
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'Make-PluginRelease.ps1')
if ($LASTEXITCODE) { exit $LASTEXITCODE }
