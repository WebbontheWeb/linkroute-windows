# Removes Linkroute's registry entries and installed files. Settings in %APPDATA%\Linkroute are kept.
# Choose another default browser in Settings -> Apps -> Default apps first.
$ErrorActionPreference = 'Stop'

$dest = Join-Path $env:LOCALAPPDATA 'Programs\Linkroute'
$exe = Join-Path $dest 'Linkroute.exe'
$session = (Get-Process -Id $PID).SessionId

if (Test-Path $exe) { & $exe --unregister | Out-Null }

for ($attempt = 1; Test-Path $dest; $attempt++) {
    try {
        # A running copy holds the exe open, and clicking a link starts it again: stop, remove, retry.
        # Only this session's: another signed-in user has their own.
        Get-Process Linkroute -ErrorAction SilentlyContinue |
            Where-Object { $_.SessionId -eq $session } | Stop-Process -Force
        Start-Sleep -Milliseconds 300
        Remove-Item $dest -Recurse -Force
    }
    catch {
        if ($attempt -ge 5) {
            throw "Couldn't remove $dest. If Linkroute is running as administrator, close it and try again. ($_)"
        }
        Start-Sleep -Milliseconds 500
    }
}

Write-Host 'Uninstalled. Settings are still in' (Join-Path $env:APPDATA 'Linkroute')
