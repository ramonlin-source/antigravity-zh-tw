$ErrorActionPreference = 'Stop'
try {
    if (Get-Process -Name 'AntigravityZhUpdater' -ErrorAction SilentlyContinue) { throw 'Please exit the updater from its tray menu before installing.' }
    $manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'release-manifest.json') -Raw | ConvertFrom-Json
    foreach ($item in $manifest.files) {
        $file = Join-Path $PSScriptRoot $item.path
        if (!(Test-Path -LiteralPath $file) -or (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant() -ne $item.sha256) {
            throw ('Package verification failed: ' + $item.path)
        }
    }
    $install = Join-Path $env:LOCALAPPDATA 'Programs\AntigravityZhUpdater'
    $plugin = Join-Path $env:USERPROFILE '.gemini\config\plugins\antigravity-zh-updater'
    $marker = Join-Path $plugin '.agzh-helper-plugin'
    if ((Test-Path -LiteralPath $plugin) -and (!(Test-Path -LiteralPath $marker) -or (Get-Content -LiteralPath $marker -Raw).Trim() -ne 'AntigravityZhUpdater:local-plugin:v1')) {
        throw 'A different plugin already occupies the destination. It has not been changed.'
    }
    New-Item -ItemType Directory -Path $install -Force | Out-Null
    New-Item -ItemType Directory -Path $plugin -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'App\AntigravityZhUpdater.exe') -Destination (Join-Path $install 'AntigravityZhUpdater.exe') -Force
    Copy-Item -Path (Join-Path $PSScriptRoot 'plugin\antigravity-zh-updater\*') -Destination $plugin -Recurse -Force
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'plugin\antigravity-zh-updater\.agzh-helper-plugin') -Destination $marker -Force
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'LICENSE') -Destination $install -Force
    $shell = New-Object -ComObject WScript.Shell
    $startMenu = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'
    $shortcut = $shell.CreateShortcut((Join-Path $startMenu 'Antigravity Chinese Updater.lnk'))
    $shortcut.TargetPath = Join-Path $install 'AntigravityZhUpdater.exe'
    $shortcut.WorkingDirectory = $install
    $shortcut.Save()
    Write-Host 'Installed updater and local Antigravity management plugin.'
    Write-Host 'Import your previous full dictionary ZIP if the helper only shows the starter dictionary.'
    Start-Process -FilePath (Join-Path $install 'AntigravityZhUpdater.exe')
    exit 0
} catch {
    Write-Host ('ERROR: ' + $_.Exception.Message) -ForegroundColor Red
    exit 1
}
