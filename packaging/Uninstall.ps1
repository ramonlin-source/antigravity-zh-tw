$ErrorActionPreference = 'Stop'
try {
    if (Get-Process -Name 'AntigravityZhUpdater' -ErrorAction SilentlyContinue) { throw 'Restore the official app and exit the updater from its tray menu first.' }
    $data = Join-Path $env:LOCALAPPDATA 'AntigravityZhUpdater'
    $settingsPath = Join-Path $data 'settings.json'
    if (Test-Path -LiteralPath $settingsPath) {
        $settings = Get-Content -LiteralPath $settingsPath -Raw | ConvertFrom-Json
        if ($settings.ArchivePath -and (Test-Path -LiteralPath $settings.ArchivePath)) {
            $currentHash = (Get-FileHash -LiteralPath $settings.ArchivePath -Algorithm SHA256).Hash.ToLowerInvariant()
            $states = Join-Path $data 'states'
            if (Test-Path -LiteralPath $states) {
                foreach ($file in Get-ChildItem -LiteralPath $states -Filter '*.json') {
                    $record = Get-Content -LiteralPath $file.FullName -Raw | ConvertFrom-Json
                    if ($record.PatchedHash -eq $currentHash) { throw 'The current app still uses the updater hook. Restore it using the helper before uninstalling.' }
                }
            }
        }
    }
    $install = Join-Path $env:LOCALAPPDATA 'Programs\AntigravityZhUpdater'
    $plugin = Join-Path $env:USERPROFILE '.gemini\config\plugins\antigravity-zh-updater'
    $marker = Join-Path $plugin '.agzh-helper-plugin'
    if ((Test-Path -LiteralPath $marker) -and (Get-Content -LiteralPath $marker -Raw).Trim() -eq 'AntigravityZhUpdater:local-plugin:v1') {
        Remove-Item -LiteralPath $plugin -Recurse -Force
    }
    $runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
    $value = Get-ItemPropertyValue -LiteralPath $runKey -Name 'AntigravityZhUpdater' -ErrorAction SilentlyContinue
    if ($value -and $value.Contains($install)) { Remove-ItemProperty -LiteralPath $runKey -Name 'AntigravityZhUpdater' }
    if (Test-Path -LiteralPath $install) { Remove-Item -LiteralPath $install -Recurse -Force }
    $shortcut = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Antigravity Chinese Updater.lnk'
    if (Test-Path -LiteralPath $shortcut) { Remove-Item -LiteralPath $shortcut }
    Write-Host 'Removed helper and plugin. Your dictionaries and backups have been kept.'
    exit 0
} catch {
    Write-Host ('ERROR: ' + $_.Exception.Message) -ForegroundColor Red
    exit 1
}
