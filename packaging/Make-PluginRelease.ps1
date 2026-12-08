$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$stage=Join-Path $root 'artifacts/plugin-package'
$plugin=Join-Path $stage 'antigravity-zh-updater'
New-Item -ItemType Directory -Path $plugin -Force | Out-Null
Push-Location (Join-Path $root 'plugin-ui')
try {npm ci --no-audit --no-fund;if($LASTEXITCODE -ne 0){throw 'npm ci failed'};npm run build;if($LASTEXITCODE -ne 0){throw 'UI build failed'}} finally{Pop-Location}
Copy-Item -Path (Join-Path $root 'plugin/antigravity-zh-updater/*') -Destination $plugin -Recurse -Force
Copy-Item -LiteralPath (Join-Path $root 'plugin/antigravity-zh-updater/.agzh-helper-plugin') -Destination $plugin -Force
$bin=Join-Path $plugin 'bin'
dotnet publish (Join-Path $root 'src/PluginHost/PluginHost.csproj') -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false -o $bin
if($LASTEXITCODE -ne 0){throw 'Publish failed'}
Copy-Item (Join-Path $root 'plugin-ui/control.html') $bin
Copy-Item (Join-Path $root 'data/dictionary.zh-TW.json') $bin
Copy-Item (Join-Path $root 'LICENSE') $plugin
Copy-Item -Path (Join-Path $root 'packaging/plugin/*') -Destination $stage -Force
Copy-Item (Join-Path $root 'PLUGIN-README.md') (Join-Path $stage '先讀我.md')
Copy-Item (Join-Path $root 'docs/使用教學.html') $stage
Copy-Item (Join-Path $root 'docs/使用教學.md') $stage
Copy-Item (Join-Path $root 'CHANGELOG.md') $stage

# Include upstream runtime license texts from the NuGet cache.
$cache=$env:NUGET_PACKAGES
if(!$cache){$line=(dotnet nuget locals global-packages --list | Select-Object -First 1);$cache=$line.Substring($line.IndexOf(':')+1).Trim()}
foreach($name in @('microsoft.netcore.app.runtime.win-x64','microsoft.netcore.app.host.win-x64')){
 $base=Join-Path $cache $name
 # On Windows the apphost pack may come from the SDK instead of NuGet.
 # The runtime LICENSE and THIRD-PARTY notices still accompany the .NET binary.
 if(!(Test-Path -LiteralPath $base)){
  if($name -eq 'microsoft.netcore.app.host.win-x64'){continue}
  throw ('Missing required runtime licenses: '+$base)
 }
 $version=Get-ChildItem -LiteralPath $base -Directory | Sort-Object {[version]$_.Name} -Descending | Select-Object -First 1
 $dest=Join-Path $plugin ('licenses/'+$name);New-Item -ItemType Directory -Path $dest -Force | Out-Null
 Get-ChildItem $version.FullName -File | Where-Object {$_.Name -like 'LICENSE*' -or $_.Name -like 'THIRD-PARTY*'} | Copy-Item -Destination $dest -Force
}
Get-ChildItem (Join-Path $root 'plugin-ui/node_modules') -Filter package.json -Recurse | ForEach-Object {
 $package=Get-Content $_.FullName -Raw | ConvertFrom-Json
 if(!$package.name -or !$package.version){return}
 $dest=Join-Path $plugin ('licenses/'+$package.name.Replace('/','_')+'-'+$package.version)
 $files=Get-ChildItem $_.DirectoryName -File | Where-Object {$_.Name -match 'license|notice'}
 if($files){New-Item -ItemType Directory -Path $dest -Force | Out-Null;$files | Copy-Item -Destination $dest -Force}
}
$entries=@(Get-ChildItem $plugin -Recurse -File -Force | ForEach-Object {@{path=$_.FullName.Substring($plugin.Length+1).Replace('\','/');sha256=(Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}})
@{version='0.2.2';files=$entries} | ConvertTo-Json -Depth 10 | Set-Content (Join-Path $stage 'manifest.json') -Encoding UTF8
Write-Host ('Package ready: '+$stage)
