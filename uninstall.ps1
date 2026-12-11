param(
    [string]$InstallDir = (Join-Path $env:USERPROFILE '.gemini\config\plugins\taskbar-badge'),
    [switch]$DryRun,
    [switch]$Help
)

if ($Help -or ($args -contains '--help') -or ($args -contains '-h')) {
    Write-Output "Usage: uninstall.ps1 [-InstallDir <path>] [-DryRun] [-Help]"
    Write-Output "Stops badge-daemon and cleanly removes the Nanbian Taskbar Badge Antigravity plugin."
    exit 0
}
if ($args -contains '--dry-run') { $DryRun = $true }

$ErrorActionPreference = 'Stop'
Write-Output "=== Nanbian Antigravity Taskbar Badge Uninstaller (DryRun=$DryRun) ==="

$daemons = @(Get-Process -Name 'badge-daemon' -ErrorAction SilentlyContinue)
if ($daemons.Count -gt 0) {
    Write-Output "[1/2] Stopping $($daemons.Count) running badge-daemon process(es)..."
    if (-not $DryRun) {
        $hookExe = Join-Path $InstallDir 'bin\badge-hook.exe'
        if (Test-Path -LiteralPath $hookExe) {
            try { & $hookExe --cmd quit | Out-Null } catch {}
            Start-Sleep -Milliseconds 400
        }
        Get-Process -Name 'badge-daemon' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    }
} else {
    Write-Output "[1/2] No running badge-daemon process."
}

if (Test-Path -LiteralPath $InstallDir) {
    Write-Output "[2/2] Removing plugin directory: $InstallDir"
    if (-not $DryRun) {
        $selfDir = Split-Path -Parent $MyInvocation.MyCommand.Path
        if ($selfDir.TrimEnd('\') -ieq $InstallDir.TrimEnd('\')) {
            $cmd = "timeout /t 1 /nobreak >nul & rmdir /s /q `"$InstallDir`""
            Start-Process -FilePath 'cmd.exe' -ArgumentList '/c', $cmd -WindowStyle Hidden
            Write-Output "      Scheduled clean removal of $InstallDir."
        } else {
            Remove-Item -LiteralPath $InstallDir -Recurse -Force
            Write-Output "      Removed $InstallDir."
        }
    }
} else {
    Write-Output "[2/2] Plugin directory not found: $InstallDir"
}

Write-Output "Done."
