$ErrorActionPreference = 'Stop'

function Test-Administrator {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

if (-not (Test-Administrator)) {
    $script = $MyInvocation.MyCommand.Path
    Start-Process -FilePath 'powershell.exe' -Verb RunAs -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$script`""
    exit 0
}

Add-Type -AssemblyName System.Windows.Forms
$confirm = [System.Windows.Forms.MessageBox]::Show('Uninstall O7 Optimizer?', 'O7 Optimizer', 'YesNo')
if ($confirm -ne [System.Windows.Forms.DialogResult]::Yes) {
    exit 0
}

Get-Process Optimizer -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
try {
    $scheduler = New-Object -ComObject Schedule.Service
    $scheduler.Connect()
    $scheduler.GetFolder('\').DeleteTask('O7OptimizerStartup', 0)
} catch {
}
schtasks.exe /Delete /TN 'O7OptimizerStartup' /F 2>$null | Out-Null

$startMenu = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\O7 Optimizer.lnk'
$desktop = Join-Path ([Environment]::GetFolderPath('Desktop')) 'O7 Optimizer.lnk'
Remove-Item $startMenu -Force -ErrorAction SilentlyContinue
Remove-Item $desktop -Force -ErrorAction SilentlyContinue
Remove-Item 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\O7Optimizer' -Recurse -Force -ErrorAction SilentlyContinue

$installDir = Join-Path $env:ProgramFiles 'O7 Optimizer'
if (Test-Path $installDir) {
    Remove-Item $installDir -Recurse -Force
}

[System.Windows.Forms.MessageBox]::Show('O7 Optimizer was uninstalled. Your allowlist and settings in AppData were left in place.', 'O7 Optimizer') | Out-Null
