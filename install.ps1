param(
    [string]$InstallDir = (Join-Path $env:USERPROFILE '.gemini\config\plugins\taskbar-badge'),
    [switch]$DryRun,
    [switch]$Help
)

if ($Help -or ($args -contains '--help') -or ($args -contains '-h')) {
    Write-Output "Usage: install.ps1 [-InstallDir <path>] [-DryRun] [-Help]"
    Write-Output "Builds and installs Nanbian Taskbar Badge as a native Antigravity plugin on Windows."
    exit 0
}
if ($args -contains '--dry-run') { $DryRun = $true }

$ErrorActionPreference = 'Stop'
$repoDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc     = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'

if (-not (Test-Path -LiteralPath $csc)) {
    throw "Windows built-in .NET Framework 4.x compiler not found: $csc"
}

Write-Output "=== Nanbian Antigravity Taskbar Badge Installer (DryRun=$DryRun) ==="
Write-Output "Source : $repoDir"
Write-Output "Target : $InstallDir"

if ($DryRun) {
    Write-Output "[DryRun] Would stop existing badge-daemon, copy plugin files, compile bin\badge-daemon.exe & bin\badge-hook.exe, and verify."
    exit 0
}

# 1. Stop any running daemon before replacing binaries
$existingHook = Join-Path $InstallDir 'bin\badge-hook.exe'
if (Test-Path -LiteralPath $existingHook) {
    try { & $existingHook --cmd quit | Out-Null } catch {}
    Start-Sleep -Milliseconds 300
}
Get-Process -Name 'badge-daemon' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 200

# 2. Prepare directories and copy plugin files
$binDir = Join-Path $InstallDir 'bin'
$srcDir = Join-Path $InstallDir 'src'
New-Item -ItemType Directory -Path $binDir, $srcDir -Force | Out-Null

foreach ($f in @('plugin.json', 'hooks.json', 'uninstall.ps1', 'README.md', 'LICENSE')) {
    $srcFile = Join-Path $repoDir $f
    if (Test-Path -LiteralPath $srcFile) {
        Copy-Item -LiteralPath $srcFile -Destination (Join-Path $InstallDir $f) -Force
    }
}

# Preserve existing user config.json on upgrade
$targetCfg = Join-Path $InstallDir 'config.json'
if (-not (Test-Path -LiteralPath $targetCfg)) {
    Copy-Item -LiteralPath (Join-Path $repoDir 'config.json') -Destination $targetCfg -Force
} else {
    Write-Output "Preserved existing config: $targetCfg"
}

Copy-Item -LiteralPath (Join-Path $repoDir 'src\badge-daemon.cs') -Destination (Join-Path $srcDir 'badge-daemon.cs') -Force
Copy-Item -LiteralPath (Join-Path $repoDir 'src\badge-hook.cs')   -Destination (Join-Path $srcDir 'badge-hook.cs')   -Force

# 3. Compile native WinExe binaries locally (zero external dependencies)
$daemonOut = Join-Path $binDir 'badge-daemon.exe'
$hookOut   = Join-Path $binDir 'badge-hook.exe'

& $csc /nologo /target:winexe /optimize+ /platform:x64 `
    /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll `
    /out:$daemonOut (Join-Path $srcDir 'badge-daemon.cs')
if ($LASTEXITCODE -ne 0) { throw "Failed to compile badge-daemon.exe (exit $LASTEXITCODE)" }

& $csc /nologo /target:winexe /optimize+ /platform:x64 `
    /out:$hookOut (Join-Path $srcDir 'badge-hook.cs')
if ($LASTEXITCODE -ne 0) { throw "Failed to compile badge-hook.exe (exit $LASTEXITCODE)" }

# 4. Smoke-verify hook binary
$out = & $hookOut --cmd ping
if ($LASTEXITCODE -ne 0) { throw "Hook verification failed (exit $LASTEXITCODE)" }

Write-Output ""
Write-Output "Installed successfully!"
Get-Item -LiteralPath $daemonOut, $hookOut | Select-Object Name, Length | Format-Table -AutoSize
Write-Output "Plugin directory : $InstallDir"
Write-Output "Tip: Open Antigravity -> Customizations -> Plugins to toggle 'Nanbian Taskbar Badge' anytime."
