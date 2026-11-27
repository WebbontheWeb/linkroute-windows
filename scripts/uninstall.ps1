# Removes Linkroute's registry entries and installed files. Settings in %APPDATA%\Linkroute are kept.
# Choose another default browser in Settings -> Apps -> Default apps first.
$ErrorActionPreference = 'Stop'

$dest = Join-Path $env:LOCALAPPDATA 'Programs\Linkroute'
$exe = Join-Path $dest 'Linkroute.exe'

Get-Process Linkroute -ErrorAction SilentlyContinue | Stop-Process -Force
if (Test-Path $exe) {
    & $exe --unregister | Out-Null
    Start-Sleep -Milliseconds 300
}
if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }

Write-Host 'Uninstalled. Settings are still in' (Join-Path $env:APPDATA 'Linkroute')
