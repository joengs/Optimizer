$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$publishDir = Join-Path $env:TEMP ('O7OptimizerAppPublish-' + [guid]::NewGuid().ToString('N'))
$setupOutDir = Join-Path $env:TEMP ('O7OptimizerSetupPublish-' + [guid]::NewGuid().ToString('N'))
$setupProject = Join-Path $root 'src\Optimizer.Setup\Optimizer.Setup.csproj'
$payloadZip = Join-Path $root 'src\Optimizer.Setup\payload.zip'
$setupExe = Join-Path $root 'dist\O7OptimizerSetup.exe'
$distPublish = Join-Path $root 'dist\publish'

New-Item -ItemType Directory -Force -Path $publishDir, $setupOutDir, (Split-Path $setupExe) | Out-Null

$markupCache = Join-Path $root 'src\Optimizer.App\obj\Release\net8.0-windows\win-x64\Optimizer_MarkupCompile.cache'
if (Test-Path $markupCache) {
    Remove-Item $markupCache -Force -ErrorAction SilentlyContinue
}

dotnet publish (Join-Path $root 'src\Optimizer.App\Optimizer.App.csproj') -c Release -r win-x64 --self-contained true -o $publishDir
if ($LASTEXITCODE -ne 0) {
    throw 'dotnet publish failed for Optimizer.App.'
}

if (Test-Path $payloadZip) { Remove-Item $payloadZip -Force }
Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $payloadZip -Force

dotnet publish $setupProject -c Release -r win-x64 --self-contained true -o $setupOutDir
if ($LASTEXITCODE -ne 0) {
    throw 'dotnet publish failed for Optimizer.Setup.'
}

$publishedSetup = Join-Path $setupOutDir 'O7OptimizerSetup.exe'
if (-not (Test-Path $publishedSetup)) {
    throw "Setup publish did not produce $publishedSetup"
}

Copy-Item $publishedSetup $setupExe -Force

try {
    if (Test-Path $distPublish) { Remove-Item $distPublish -Recurse -Force -ErrorAction SilentlyContinue }
    New-Item -ItemType Directory -Force -Path $distPublish | Out-Null
    Copy-Item (Join-Path $publishDir '*') $distPublish -Recurse -Force
} catch {
    Write-Output "Published app files remain in $publishDir"
}

Write-Output "Created $setupExe"
