$ErrorActionPreference='Stop'
$task=Get-ScheduledTask -TaskName 'AntigravityZhPluginWorker' -ErrorAction SilentlyContinue
if($task){Stop-ScheduledTask -InputObject $task;Unregister-ScheduledTask -InputObject $task -Confirm:$false}
$dest=Join-Path $env:USERPROFILE '.gemini\config\plugins\antigravity-zh-updater'
$marker=Join-Path $dest '.agzh-helper-plugin'
if((Test-Path $marker) -and (Get-Content $marker -Raw).Trim() -eq 'AntigravityZhUpdater:local-plugin:v1'){Remove-Item $dest -Recurse -Force}
Write-Host '插件已移除。字典與備份保留。此動作不還原中文化；需要還原時，請先在插件控制台選還原原版。'
