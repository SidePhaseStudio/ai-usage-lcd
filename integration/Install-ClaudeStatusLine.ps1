$ErrorActionPreference = 'Stop'
$configDir = if ($env:CLAUDE_CONFIG_DIR) { $env:CLAUDE_CONFIG_DIR } else { Join-Path $env:USERPROFILE '.claude' }
$settingsPath = Join-Path $configDir 'settings.json'
$targetScript = Join-Path $configDir 'ai-usage-lcd-statusline.cjs'
$nodePath = (Get-Command node.exe -ErrorAction Stop).Source
$command = '"' + $nodePath.Replace('\', '/') + '" "' + $targetScript.Replace('\', '/') + '"'
$original = if (Test-Path -LiteralPath $settingsPath) { [IO.File]::ReadAllText($settingsPath) } else { '{}' }
$settings = $original | ConvertFrom-Json
if ($settings.statusLine -and $settings.statusLine.command -ne $command) {
    throw 'An existing Claude status line needs to be preserved. No settings were changed.'
}
[IO.Directory]::CreateDirectory($configDir) | Out-Null
$sourceScript = Join-Path $PSScriptRoot 'claude-statusline.cjs'
Copy-Item -LiteralPath $sourceScript -Destination $targetScript
if ($settings.statusLine.command -eq $command) { Write-Output 'Claude LCD status line is already configured; helper updated.'; exit 0 }
$backup = $settingsPath + '.ai-usage-lcd-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '.bak'
if (Test-Path -LiteralPath $settingsPath) { Copy-Item -LiteralPath $settingsPath -Destination $backup }
$settings | Add-Member -NotePropertyName statusLine -NotePropertyValue ([pscustomobject]@{ type = 'command'; command = $command; padding = 0 }) -Force
$temporary = $settingsPath + '.ai-usage-lcd.tmp'
[IO.File]::WriteAllText($temporary, ($settings | ConvertTo-Json -Depth 100), [Text.UTF8Encoding]::new($false))
if ((Test-Path -LiteralPath $settingsPath) -and [IO.File]::ReadAllText($settingsPath) -ne $original) {
    Remove-Item -LiteralPath $temporary
    throw 'Claude settings changed during installation; refusing to overwrite them.'
}
Move-Item -LiteralPath $temporary -Destination $settingsPath -Force
Write-Output "Installed Claude LCD status line. Original settings backup: $backup"
