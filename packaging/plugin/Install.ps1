$ErrorActionPreference='Stop'
try {
 if(Get-Process -Name AntigravityZhUpdater -ErrorAction SilentlyContinue){throw '請先在舊助手點「離開助手」，再重新安裝。'}
 $source=Join-Path $PSScriptRoot 'antigravity-zh-updater'
 $manifest=Get-Content (Join-Path $PSScriptRoot 'manifest.json') -Raw | ConvertFrom-Json
 foreach($item in $manifest.files){
  $file=[IO.Path]::GetFullPath((Join-Path $source $item.path))
  if(!$file.StartsWith([IO.Path]::GetFullPath($source)+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw '套件路徑不正確。'}
  if((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant() -ne $item.sha256){throw ('套件驗證失敗：'+$item.path)}
 }
 $dest=Join-Path $env:USERPROFILE '.gemini\config\plugins\antigravity-zh-updater'
 $marker=Join-Path $dest '.agzh-helper-plugin'
 if((Test-Path $dest) -and (!(Test-Path $marker) -or (Get-Content $marker -Raw).Trim() -ne 'AntigravityZhUpdater:local-plugin:v1')){throw '目標位置已有其他插件，未覆蓋。'}
 $taskName='AntigravityZhPluginWorker'
 $old=Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
 if($old){Stop-ScheduledTask -TaskName $taskName;Start-Sleep -Seconds 2}
 New-Item -ItemType Directory -Path $dest -Force | Out-Null
 Copy-Item -Path (Join-Path $source '*') -Destination $dest -Force -Recurse
 Copy-Item -LiteralPath (Join-Path $source '.agzh-helper-plugin') -Destination $marker -Force
 $exe=Join-Path $dest 'bin\AntigravityZhPlugin.exe'
 # Windows 2.39 does not expand PLUGIN_ROOT in the command field.
 . (Join-Path $PSScriptRoot 'Write-McpConfig.ps1')
 Write-PluginMcpConfig -PluginDirectory $dest
 $code="& '"+$exe.Replace("'","''")+"' --worker"
 $encoded=[Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($code))
 $action=New-ScheduledTaskAction -Execute "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -Argument "-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand $encoded"
 $user=[Security.Principal.WindowsIdentity]::GetCurrent().Name
 $principal=New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
 $trigger=New-ScheduledTaskTrigger -AtLogOn -User $user
 $settings=New-ScheduledTaskSettingsSet -Hidden -MultipleInstances IgnoreNew -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
 Register-ScheduledTask -TaskName $taskName -Action $action -Principal $principal -Trigger $trigger -Settings $settings -Description 'Antigravity 非官方中文化背景備份與套用；只在程式關閉後修改。' -Force | Out-Null
 # 接手本專案舊助手的登入啟動項目，避免兩套程式搶用同一份備份。
 $run='HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
 $previous=(Get-ItemProperty -Path $run -Name AntigravityZhUpdater -ErrorAction SilentlyContinue).AntigravityZhUpdater
 $expected=Join-Path $env:LOCALAPPDATA 'Programs\AntigravityZhUpdater\AntigravityZhUpdater.exe'
 if($previous -eq ('"'+$expected+'" --tray')){Remove-ItemProperty -Path $run -Name AntigravityZhUpdater}
 Start-ScheduledTask -TaskName $taskName
 Write-Host '插件已安裝。請重新開啟 Antigravity，在新對話輸入 /zh-updater。' -ForegroundColor Green
 Write-Host '字典與備份會保留；不用再開舊助手。'
} catch {Write-Host ('安裝未完成：'+$_.Exception.Message) -ForegroundColor Red;exit 1}
