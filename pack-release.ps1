<#
.SYNOPSIS
Builds the release zip for the Minimization mod.

.DESCRIPTION
Reads the version from Minimization.csproj, builds the project in Release,
and packs the DLL into a zip with the layout the game expects:
    mods\Minimization\Minimization.dll
The generated zip is written to the repository root as
    Minimization-v<version>.zip
Upload that file as a GitHub / Gitee Release asset. The DLL itself is NOT
tracked by git (see .gitignore).
#>

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$csproj = Join-Path $repoRoot 'src\Minimization\Minimization.csproj'
$dotnet = Join-Path $env:USERPROFILE '.dotnet\dotnet.exe'

if (-not (Test-Path $dotnet)) {
    $dotnet = 'dotnet'
}

# Read <Version> from the csproj.
$version = (Select-String -Path $csproj -Pattern '<Version>([^<]+)</Version>').Matches[0].Groups[1].Value
if (-not $version) { throw 'Could not read <Version> from csproj.' }
Write-Host "Version: $version"

# Build in Release.
Write-Host 'Building Release...'
& $dotnet build $csproj -c Release -t:Rebuild --nologo
if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE." }

$dll = Join-Path $repoRoot 'Minimization.dll'
if (-not (Test-Path $dll)) { throw "Expected DLL not found: $dll" }

# Stage the exact layout the game loads: mods\Minimization\Minimization.dll
$stage = Join-Path $repoRoot '.pack-stage'
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
$modDir = Join-Path $stage 'mods\Minimization'
New-Item -ItemType Directory -Path $modDir -Force | Out-Null
Copy-Item $dll (Join-Path $modDir 'Minimization.dll')

$zip = Join-Path $repoRoot "Minimization-v$version.zip"
if (Test-Path $zip) { Remove-Item -Force $zip }
Compress-Archive -Path (Join-Path $stage 'mods') -DestinationPath $zip -CompressionLevel Optimal
Remove-Item -Recurse -Force $stage

Write-Host "Created: $zip"
Write-Host 'Upload this zip as a Release asset on GitHub and Gitee.'
