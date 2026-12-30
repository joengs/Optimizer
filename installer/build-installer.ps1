$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$publishDir = Join-Path $env:TEMP ('O7OptimizerAppPublish-' + [guid]::NewGuid().ToString('N'))
$setupOutDir = Join-Path $env:TEMP ('O7OptimizerSetupPublish-' + [guid]::NewGuid().ToString('N'))
$buildRoot = Join-Path $env:TEMP ('O7OptimizerBuild-' + [guid]::NewGuid().ToString('N'))
$setupProject = Join-Path $root 'src\Optimizer.Setup\Optimizer.Setup.csproj'
$payloadZip = Join-Path $env:TEMP ('O7OptimizerPayload-' + [guid]::NewGuid().ToString('N') + '.zip')
$setupExe = Join-Path $root 'dist\O7OptimizerSetup.exe'
$distPublish = Join-Path $root 'dist\publish'
$appObj = Join-Path $buildRoot 'app-obj\'
$appBin = Join-Path $buildRoot 'app-bin\'
$setupObj = Join-Path $buildRoot 'setup-obj\'
$setupBin = Join-Path $buildRoot 'setup-bin\'

New-Item -ItemType Directory -Force -Path $publishDir, $setupOutDir, $buildRoot, (Split-Path $setupExe) | Out-Null

dotnet publish (Join-Path $root 'src\Optimizer.App\Optimizer.App.csproj') -c Release -r win-x64 --self-contained true -o $publishDir -p:BaseIntermediateOutputPath=$appObj -p:BaseOutputPath=$appBin
if ($LASTEXITCODE -ne 0) {
    throw 'dotnet publish failed for Optimizer.App.'
}

Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $payloadZip -Force

dotnet publish $setupProject -c Release -r win-x64 --self-contained true -o $setupOutDir -p:BaseIntermediateOutputPath=$setupObj -p:BaseOutputPath=$setupBin -p:PayloadZip=$payloadZip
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

Remove-Item $buildRoot -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item $payloadZip -Force -ErrorAction SilentlyContinue
Write-Output "Created $setupExe"
