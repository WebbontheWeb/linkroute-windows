# Builds Linkroute, installs it per-user, registers it as a browser, and starts it.
# Usage (from the repo root):  powershell -ExecutionPolicy Bypass -File scripts\install.ps1
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$dest = Join-Path $env:LOCALAPPDATA 'Programs\Linkroute'
$rid = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'win-arm64' } else { 'win-x64' }

# Build somewhere else first: the installed copy keeps handling links meanwhile, and stays
# as it was if the build fails.
$staging = Join-Path ([IO.Path]::GetTempPath()) ('Linkroute-' + [Guid]::NewGuid().ToString('N'))
try {
    # ReadyToRun + single file keeps startup short: Windows starts a new process for every link clicked.
    dotnet publish (Join-Path $root 'src\Linkroute\Linkroute.csproj') `
        -c Release -r $rid --self-contained false `
        -p:PublishSingleFile=true -p:PublishReadyToRun=true `
        -o $staging
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

    New-Item -ItemType Directory -Path $dest -Force | Out-Null
    for ($attempt = 1; ; $attempt++) {
        # A running copy holds the exe open, and clicking a link starts it again: stop, copy, retry.
        Get-Process Linkroute -ErrorAction SilentlyContinue | Stop-Process -Force
        Start-Sleep -Milliseconds 300
        try {
            Copy-Item (Join-Path $staging '*') $dest -Recurse -Force
            break
        }
        catch {
            if ($attempt -ge 5) { throw }
        }
    }
}
finally {
    if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
}

$exe = Join-Path $dest 'Linkroute.exe'
& $exe --register | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Registering Linkroute failed' }

$principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if ($principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    # Started from here it would run as administrator too, and ordinary apps couldn't pass it links.
    # Explorer starts it with the user's normal rights.
    Start-Process explorer.exe -ArgumentList "`"$exe`""
}
else {
    Start-Process $exe
}

Write-Host "Installed to $dest"
Write-Host 'Next: open the tray icon (look in the ^ overflow) and choose "Make Linkroute the Default Browser..."'
