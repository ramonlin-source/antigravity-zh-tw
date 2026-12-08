function Write-PluginMcpConfig {
 param([Parameter(Mandatory=$true)][string]$PluginDirectory)
 $exe=[IO.Path]::GetFullPath((Join-Path $PluginDirectory 'bin/AntigravityZhPlugin.exe'))
 if(!(Test-Path -LiteralPath $exe -PathType Leaf)){throw '找不到插件執行檔，未寫入 MCP 設定。'}
 $path=Join-Path $PluginDirectory 'mcp_config.json'
 $config=Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json
 if(!$config.mcpServers.console){throw 'MCP 設定格式不正確。'}
 $config.mcpServers.console.command=$exe
 # JSON serializer handles spaces, Unicode, apostrophes and backslashes.
 $text=$config | ConvertTo-Json -Depth 20
 [IO.File]::WriteAllText($path,$text,(New-Object Text.UTF8Encoding($false)))
 $saved=Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json
 if($saved.mcpServers.console.command -ne $exe){throw 'MCP 路徑寫入驗證失敗。'}
}
