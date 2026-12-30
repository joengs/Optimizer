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
Add-Type -AssemblyName System.Drawing

$source = Split-Path -Parent $MyInvocation.MyCommand.Path
$payload = $source
$zip = Join-Path $source 'payload.zip'
if (Test-Path $zip) {
    $payload = Join-Path $env:TEMP ('O7OptimizerPayload-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force -Path $payload | Out-Null
    Expand-Archive -Path $zip -DestinationPath $payload -Force
}

if (-not (Test-Path (Join-Path $payload 'Optimizer.exe'))) {
    $found = Get-ChildItem $source -Filter 'Optimizer.exe' -Recurse -File | Select-Object -First 1
    if ($found) {
        $payload = $found.DirectoryName
    }
}

if (-not (Test-Path (Join-Path $payload 'Optimizer.exe'))) {
    [System.Windows.Forms.MessageBox]::Show('Optimizer.exe was not found next to the installer.', 'O7 Optimizer Setup') | Out-Null
    exit 1
}

$form = New-Object System.Windows.Forms.Form
$form.Text = 'O7 Optimizer Setup'
$form.Width = 460
$form.Height = 240
$form.StartPosition = 'CenterScreen'
$form.FormBorderStyle = 'FixedDialog'
$form.MaximizeBox = $false
$form.MinimizeBox = $false

$label = New-Object System.Windows.Forms.Label
$label.Text = "Install O7 Optimizer to:`r`n$env:ProgramFiles\O7 Optimizer"
$label.Left = 16
$label.Top = 16
$label.Width = 410
$label.Height = 48

$startupBox = New-Object System.Windows.Forms.CheckBox
$startupBox.Text = 'Start O7 Optimizer when Windows starts'
$startupBox.Left = 16
$startupBox.Top = 78
$startupBox.Width = 400
$startupBox.Checked = $true

$desktopBox = New-Object System.Windows.Forms.CheckBox
$desktopBox.Text = 'Create a desktop shortcut'
$desktopBox.Left = 16
$desktopBox.Top = 108
$desktopBox.Width = 400
$desktopBox.Checked = $true

$installButton = New-Object System.Windows.Forms.Button
$installButton.Text = 'Install'
$installButton.Left = 250
$installButton.Top = 150
$installButton.Width = 80
$installButton.DialogResult = [System.Windows.Forms.DialogResult]::OK

$cancelButton = New-Object System.Windows.Forms.Button
$cancelButton.Text = 'Cancel'
$cancelButton.Left = 340
$cancelButton.Top = 150
$cancelButton.Width = 80
$cancelButton.DialogResult = [System.Windows.Forms.DialogResult]::Cancel

$form.Controls.AddRange(@($label, $startupBox, $desktopBox, $installButton, $cancelButton))
$form.AcceptButton = $installButton
$form.CancelButton = $cancelButton

if ($form.ShowDialog() -ne [System.Windows.Forms.DialogResult]::OK) {
    exit 0
}

$installDir = Join-Path $env:ProgramFiles 'O7 Optimizer'
New-Item -ItemType Directory -Force -Path $installDir | Out-Null
Copy-Item -Path (Join-Path $payload '*') -Destination $installDir -Recurse -Force
Copy-Item -Path (Join-Path $source 'Uninstall-O7Optimizer.ps1') -Destination (Join-Path $installDir 'Uninstall-O7Optimizer.ps1') -Force

$exe = Join-Path $installDir 'Optimizer.exe'
$startMenu = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs'
$shortcutPath = Join-Path $startMenu 'O7 Optimizer.lnk'
$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($shortcutPath)
$shortcut.TargetPath = $exe
$shortcut.WorkingDirectory = $installDir
$shortcut.IconLocation = $exe
$shortcut.Save()

if ($desktopBox.Checked) {
    $desktop = [Environment]::GetFolderPath('Desktop')
    $desktopShortcut = $shell.CreateShortcut((Join-Path $desktop 'O7 Optimizer.lnk'))
    $desktopShortcut.TargetPath = $exe
    $desktopShortcut.WorkingDirectory = $installDir
    $desktopShortcut.IconLocation = $exe
    $desktopShortcut.Save()
}

$profileDir = Join-Path $env:APPDATA 'Optimizer'
$profilePath = Join-Path $profileDir 'profile.json'
New-Item -ItemType Directory -Force -Path $profileDir | Out-Null
if (Test-Path $profilePath) {
    $profile = Get-Content $profilePath -Raw | ConvertFrom-Json
} else {
    $profile = [pscustomobject]@{
        allowlist = @()
        games = @()
        settings = [pscustomobject]@{}
    }
}
if (-not $profile.settings) {
    $profile | Add-Member -NotePropertyName settings -NotePropertyValue ([pscustomobject]@{}) -Force
}
$profile.settings | Add-Member -NotePropertyName startWithWindows -NotePropertyValue ([bool]$startupBox.Checked) -Force
$profile | ConvertTo-Json -Depth 8 | Set-Content -Path $profilePath -Encoding UTF8

$scheduler = New-Object -ComObject Schedule.Service
$scheduler.Connect()
$folder = $scheduler.GetFolder('\')
if ($startupBox.Checked) {
    $task = $scheduler.NewTask(0)
    $task.RegistrationInfo.Description = 'Starts O7 Optimizer when you sign in to Windows.'
    $task.Principal.RunLevel = 1
    $task.Settings.DisallowStartIfOnBatteries = $false
    $task.Settings.StopIfGoingOnBatteries = $false
    $task.Settings.Enabled = $true
    $trigger = $task.Triggers.Create(9)
    $trigger.Enabled = $true
    $action = $task.Actions.Create(0)
    $action.Path = $exe
    $action.Arguments = '--startup'
    $action.WorkingDirectory = Split-Path $exe
    $folder.RegisterTaskDefinition('O7OptimizerStartup', $task, 6, $null, $null, 3) | Out-Null
} else {
    try { $folder.DeleteTask('O7OptimizerStartup', 0) } catch { }
}

$uninstallKey = 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\O7Optimizer'
New-Item -Path $uninstallKey -Force | Out-Null
Set-ItemProperty $uninstallKey -Name DisplayName -Value 'O7 Optimizer'
Set-ItemProperty $uninstallKey -Name Publisher -Value 'O7 Optimizer'
Set-ItemProperty $uninstallKey -Name DisplayIcon -Value $exe
Set-ItemProperty $uninstallKey -Name InstallLocation -Value $installDir
Set-ItemProperty $uninstallKey -Name UninstallString -Value "`"$installDir\O7OptimizerSetup.exe`" /uninstall"
Set-ItemProperty $uninstallKey -Name QuietUninstallString -Value "`"$installDir\O7OptimizerSetup.exe`" /uninstall /quiet"
Set-ItemProperty $uninstallKey -Name NoModify -Value 1 -Type DWord
Set-ItemProperty $uninstallKey -Name NoRepair -Value 1 -Type DWord

$launch = [System.Windows.Forms.MessageBox]::Show('O7 Optimizer is installed. Start it now?', 'O7 Optimizer Setup', 'YesNo')
if ($launch -eq [System.Windows.Forms.DialogResult]::Yes) {
    Start-Process -FilePath $exe
}
