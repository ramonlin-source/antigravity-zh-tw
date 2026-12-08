$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
. (Join-Path $root 'packaging/plugin/Write-McpConfig.ps1')
$testRoot=Join-Path ([IO.Path]::GetTempPath()) ('agzh-config-'+[Guid]::NewGuid().ToString('N'))
try {
 foreach($name in @('Example User','中文使用者',"O'Neil (test)")){
  $plugin=Join-Path $testRoot $name
  New-Item -ItemType Directory (Join-Path $plugin 'bin') -Force | Out-Null
  [IO.File]::WriteAllBytes((Join-Path $plugin 'bin/AntigravityZhPlugin.exe'),[byte[]](77,90))
  $path=Join-Path $plugin 'mcp_config.json'
  [IO.File]::WriteAllText($path,'{"mcpServers":{"console":{"command":"${PLUGIN_ROOT}/bin/AntigravityZhPlugin.exe","args":[],"env":{"KEEP":"unchanged"}},"other":{"command":"other-tool"}}}')
  Write-PluginMcpConfig -PluginDirectory $plugin
  $saved=Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json
  $expected=[IO.Path]::GetFullPath((Join-Path $plugin 'bin/AntigravityZhPlugin.exe'))
  if($saved.mcpServers.console.command -ne $expected -or $saved.mcpServers.console.command.Contains('${PLUGIN_ROOT}')){throw 'Path not resolved'}
  if($saved.mcpServers.console.env.KEEP -ne 'unchanged' -or $saved.mcpServers.other.command -ne 'other-tool'){throw 'Unrelated config changed'}
  Write-PluginMcpConfig -PluginDirectory $plugin
  if(([IO.File]::ReadAllBytes($path))[0] -ne 123){throw 'Unexpected UTF-8 BOM'}
 }
 $missing=Join-Path $testRoot 'missing';New-Item -ItemType Directory $missing | Out-Null
 $failed=$false;try{Write-PluginMcpConfig -PluginDirectory $missing}catch{$failed=$true}
 if(!$failed){throw 'Missing executable accepted'}
 Get-ChildItem (Join-Path $root 'packaging') -Filter '*.ps1' -Recurse | ForEach-Object {
  $tokens=$null;$errors=$null;[void][Management.Automation.Language.Parser]::ParseFile($_.FullName,[ref]$tokens,[ref]$errors)
  if($errors.Count){throw ('Parser error in '+$_.Name+': '+$errors[0].Message)}
 }
 Write-Host 'PASS installer config: spaces, Unicode, apostrophes, roundtrip, idempotency, missing executable refusal, PowerShell syntax'
} finally {Remove-Item -LiteralPath $testRoot -Force -Recurse -ErrorAction SilentlyContinue}
