param(
    [string]$Version
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$csprojPath = Join-Path $repoRoot "src\LaunchDeck.UI\LaunchDeck.UI.csproj"

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$csproj = Get-Content $csprojPath -Raw
    $Version = ($csproj.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1)
    if ([string]::IsNullOrWhiteSpace($Version)) {
        throw "Could not resolve <Version> from $csprojPath"
    }
}

$distRoot = Join-Path $repoRoot "dist"
$publishDir = Join-Path $distRoot "publish-win-x64"
$zipName = "LaunchDeck-v$Version-win-x64.zip"
$zipPath = Join-Path $distRoot $zipName

if (Test-Path $publishDir) {
    Remove-Item $publishDir -Recurse -Force
}
New-Item -ItemType Directory -Path $publishDir -Force | Out-Null

Write-Host "Publishing LaunchDeck v$Version (win-x64 self-contained single-file)..."
dotnet publish $csprojPath `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -o $publishDir

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

$exePath = Join-Path $publishDir "LaunchDeck.UI.exe"
if (-not (Test-Path $exePath)) {
    throw "Expected executable not found at $exePath"
}

if (Test-Path $zipPath) {
    Remove-Item $zipPath -Force
}

Compress-Archive -Path (Join-Path $publishDir "*") -DestinationPath $zipPath -Force

$zipInfo = Get-Item $zipPath
$hash = (Get-FileHash $zipPath -Algorithm SHA256).Hash
Write-Host "Created: $zipPath ($([Math]::Round($zipInfo.Length / 1MB, 2)) MB)"
Write-Host "SHA256:  $hash"
