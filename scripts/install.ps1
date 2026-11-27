# Builds Linkroute, installs it per-user, registers it as a browser, and starts it.
# Usage (from the repo root):  powershell -ExecutionPolicy Bypass -File scripts\install.ps1
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$dest = Join-Path $env:LOCALAPPDATA 'Programs\Linkroute'
$rid = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'win-arm64' } else { 'win-x64' }

# A running copy holds the exe open.
Get-Process Linkroute -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 300

# ReadyToRun + single file keeps startup short: Windows starts a new process for every link clicked.
dotnet publish (Join-Path $root 'src\Linkroute\Linkroute.csproj') `
    -c Release -r $rid --self-contained false `
    -p:PublishSingleFile=true -p:PublishReadyToRun=true `
    -o $dest
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

$exe = Join-Path $dest 'Linkroute.exe'
& $exe --register | Out-Null
Start-Process $exe

Write-Host "Installed to $dest"
Write-Host 'Next: open the tray icon (look in the ^ overflow) and choose "Make Linkroute the Default Browser..."'
