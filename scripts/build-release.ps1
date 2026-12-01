[CmdletBinding()]
param(
    [ValidatePattern('^v[0-9]+\.[0-9]+\.[0-9]+$')][string]$Version='v3.3.0',
    [string]$OutputRoot
)
$ErrorActionPreference='Stop'
$repoRoot=Split-Path -Parent $PSScriptRoot
if(-not $OutputRoot){$OutputRoot=Join-Path $repoRoot 'artifacts'}
$OutputRoot=[IO.Path]::GetFullPath($OutputRoot)
$publish=Join-Path $OutputRoot "publish-$Version-win-x64"
$archive=Join-Path $OutputRoot "DeskMe-$Version-win-x64.zip"
New-Item -ItemType Directory -Path $OutputRoot -Force | Out-Null
if(Test-Path -LiteralPath $publish){throw "Publish directory already exists. Choose a fresh OutputRoot: $publish"}
& dotnet run --project (Join-Path $repoRoot 'tests/TeaseCheck/TeaseCheck.csproj') -c Release
if($LASTEXITCODE -ne 0){throw 'Interaction tests failed.'}
& dotnet run --project (Join-Path $repoRoot 'tests/DragCheck/DragCheck.csproj') -c Release
if($LASTEXITCODE -ne 0){throw 'Drag recognition tests failed.'}
& dotnet publish (Join-Path $repoRoot 'src/DeskMe.csproj') -c Release -r win-x64 --self-contained true -p:Version=$($Version.TrimStart('v')) -p:PublishTrimmed=false -p:DebugType=None -p:DebugSymbols=false -o $publish
if($LASTEXITCODE -ne 0){throw 'Self-contained publish failed.'}
Copy-Item -LiteralPath (Join-Path $repoRoot 'docs/PORTABLE_README.txt') -Destination (Join-Path $publish 'README.txt')
if(-not (Test-Path -LiteralPath (Join-Path $publish 'coreclr.dll'))){throw 'The self-contained runtime is missing.'}
if(-not (Test-Path -LiteralPath (Join-Path $publish 'PresentationFramework.dll'))){throw 'The WPF runtime is missing.'}
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($publish,$archive,[IO.Compression.CompressionLevel]::Optimal,$false)
$hash=(Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'install.ps1') -Destination (Join-Path $OutputRoot 'install.ps1')
$installerHash=(Get-FileHash -LiteralPath (Join-Path $OutputRoot 'install.ps1') -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText((Join-Path $OutputRoot 'SHA256SUMS.txt'),"$hash  $([IO.Path]::GetFileName($archive))`n$installerHash  install.ps1`n",[Text.UTF8Encoding]::new($false))
Write-Output "Created: $archive"
Write-Output "SHA256: $hash"
