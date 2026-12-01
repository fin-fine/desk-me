[CmdletBinding()]
param(
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9-]*/[A-Za-z0-9][A-Za-z0-9._-]*$')]
    [string]$Repository = 'fin-fine/desk-me',
    [ValidatePattern('^v[0-9]+\.[0-9]+\.[0-9]+(?:-[A-Za-z0-9.-]+)?$')]
    [string]$ReleaseVersion = 'v3.2.0',
    [string]$InstallRoot = (Join-Path $env:LOCALAPPDATA 'Programs\DeskMe'),
    [string]$ArchivePath,
    [string]$ChecksumPath,
    [switch]$NoLaunch,
    [switch]$NoShortcut
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

function Get-AbsolutePath([string]$Path) {
    return [IO.Path]::GetFullPath($Path)
}

function Assert-ChildPath([string]$Path, [string]$Parent) {
    $absolute = Get-AbsolutePath $Path
    $parentAbsolute = (Get-AbsolutePath $Parent).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    if (-not $absolute.StartsWith($parentAbsolute, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Path is outside the intended directory: $absolute"
    }
    return $absolute
}

function Assert-NotReparsePoint([string]$Path) {
    if (Test-Path -LiteralPath $Path) {
        $item = Get-Item -LiteralPath $Path -Force
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "Refusing to use a symbolic link or junction as an installation directory: $Path"
        }
    }
}

function Get-ExpectedHash([string]$Path, [string]$FileName) {
    $matchesForFile = @()
    foreach ($line in [IO.File]::ReadAllLines($Path)) {
        if ($line -match '^([a-fA-F0-9]{64})\s+\*?(.+?)\s*$') {
            if ($Matches[2] -ceq $FileName) { $matchesForFile += $Matches[1].ToUpperInvariant() }
        }
    }
    if ($matchesForFile.Count -ne 1) {
        throw "SHA256SUMS.txt must contain exactly one SHA256 entry for $FileName."
    }
    return $matchesForFile[0]
}

function Expand-CheckedArchive([string]$Path, [string]$Destination) {
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        if ($archive.Entries.Count -gt 10000) { throw 'Archive has too many entries.' }
        $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
        [long]$totalBytes = 0
        foreach ($entry in $archive.Entries) {
            $name = $entry.FullName.Replace('\', '/')
            if ([string]::IsNullOrWhiteSpace($name) -or $name.StartsWith('/') -or [IO.Path]::IsPathRooted($name)) {
                throw "Unsafe archive entry: $name"
            }
            $parts = @($name.TrimEnd('/').Split('/'))
            foreach ($part in $parts) {
                if ([string]::IsNullOrEmpty($part) -or $part -eq '.' -or $part -eq '..' -or
                    $part -match '[<>:"|?*\x00-\x1f]' -or $part -match '[. ]$' -or
                    $part -match '^(?i:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\..*)?$') {
                    throw "Unsafe archive entry: $name"
                }
            }
            $unixKind = ($entry.ExternalAttributes -shr 16) -band 0xF000
            if ($unixKind -eq 0xA000) { throw "Symbolic links are not allowed in the archive: $name" }
            $target = Assert-ChildPath (Join-Path $Destination ($parts -join [IO.Path]::DirectorySeparatorChar)) $Destination
            if (-not $seen.Add($target)) { throw "Duplicate archive entry: $name" }
            $totalBytes += $entry.Length
            if ($totalBytes -gt 2GB) { throw 'Archive expands beyond the allowed size.' }
            if ($name.EndsWith('/')) {
                [IO.Directory]::CreateDirectory($target) | Out-Null
            } else {
                [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $target, $false)
            }
        }
    } finally { $archive.Dispose() }
}

if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT -or -not [Environment]::Is64BitOperatingSystem) {
    throw 'This package requires 64-bit Windows.'
}
$nativeArchitecture = $env:PROCESSOR_ARCHITECTURE
if ($env:PROCESSOR_ARCHITEW6432) { $nativeArchitecture = $env:PROCESSOR_ARCHITEW6432 }
if ($nativeArchitecture -ne 'AMD64') { throw 'This release is for Windows x64 (Intel/AMD); a native ARM64 package is not included.' }
if ([string]::IsNullOrWhiteSpace($InstallRoot)) { throw 'InstallRoot must not be empty.' }
if (([bool]$ArchivePath) -ne ([bool]$ChecksumPath)) { throw 'ArchivePath and ChecksumPath must be supplied together.' }

$root = Get-AbsolutePath $InstallRoot
$versions = Assert-ChildPath (Join-Path $root 'versions') $root
$destination = Assert-ChildPath (Join-Path $versions $ReleaseVersion) $root
Assert-NotReparsePoint $root
Assert-NotReparsePoint $versions
Assert-NotReparsePoint $destination
$assetName = "DeskMe-$ReleaseVersion-win-x64.zip"
$baseUri = "https://github.com/$Repository/releases/download/$ReleaseVersion"
$temporaryParent = Get-AbsolutePath ([IO.Path]::GetTempPath())
$temporaryName = 'DeskMe-install-' + [Guid]::NewGuid().ToString('N')
$temporaryRoot = Assert-ChildPath (Join-Path $temporaryParent $temporaryName) $temporaryParent
if (Test-Path -LiteralPath $temporaryRoot) { throw 'The temporary installation directory already exists.' }
[IO.Directory]::CreateDirectory($temporaryRoot) | Out-Null
$staging = Assert-ChildPath (Join-Path $temporaryRoot 'payload') $temporaryRoot
$reused = $false
$shortcutPath = $null
$started = $false

try {
    if ($ArchivePath) {
        $archive = (Resolve-Path -LiteralPath $ArchivePath).ProviderPath
        $checksums = (Resolve-Path -LiteralPath $ChecksumPath).ProviderPath
        if (-not (Test-Path -LiteralPath $archive -PathType Leaf) -or -not (Test-Path -LiteralPath $checksums -PathType Leaf)) {
            throw 'The local archive and checksum must both be files.'
        }
    } else {
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        $archive = Join-Path $temporaryRoot $assetName
        $checksums = Join-Path $temporaryRoot 'SHA256SUMS.txt'
        Write-Host "Downloading $Repository $ReleaseVersion ..."
        Invoke-WebRequest -UseBasicParsing -Uri "$baseUri/SHA256SUMS.txt" -OutFile $checksums
        Invoke-WebRequest -UseBasicParsing -Uri "$baseUri/$assetName" -OutFile $archive
    }

    $expectedHash = Get-ExpectedHash $checksums $assetName
    $actualHash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToUpperInvariant()
    if ($actualHash -cne $expectedHash) { throw 'SHA256 mismatch. Nothing has been installed.' }
    [IO.Directory]::CreateDirectory($staging) | Out-Null
    Expand-CheckedArchive $archive $staging
    foreach ($required in @('DeskMe.exe', 'coreclr.dll', 'hostfxr.dll', 'hostpolicy.dll')) {
        if (-not (Test-Path -LiteralPath (Join-Path $staging $required) -PathType Leaf)) {
            throw "The self-contained package is missing $required at the ZIP root."
        }
    }
    if (-not (Test-Path -LiteralPath (Join-Path $staging 'Assets') -PathType Container)) { throw 'The package is missing Assets.' }

    $files = @(Get-ChildItem -LiteralPath $staging -File -Recurse | ForEach-Object {
        [pscustomobject]@{
            Path = $_.FullName.Substring($staging.Length + 1).Replace('\', '/')
            SHA256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
        }
    })
    if (Test-Path -LiteralPath $destination) {
        if (-not (Test-Path -LiteralPath $destination -PathType Container)) { throw 'The version destination is not a directory.' }
        foreach ($file in $files) {
            $installed = Assert-ChildPath (Join-Path $destination $file.Path) $destination
            $ancestor = [IO.Path]::GetDirectoryName($installed)
            while ($ancestor.Length -ge $destination.Length) {
                Assert-NotReparsePoint $ancestor
                if ($ancestor -eq $destination) { break }
                $ancestor = [IO.Path]::GetDirectoryName($ancestor)
            }
            Assert-NotReparsePoint $installed
            if (-not (Test-Path -LiteralPath $installed -PathType Leaf) -or
                (Get-FileHash -LiteralPath $installed -Algorithm SHA256).Hash -cne $file.SHA256) {
                throw "This version already exists with different files. It was left unchanged: $destination"
            }
        }
        $reused = $true
        Write-Host 'The same verified version is already installed; reusing it.'
    } else {
        [IO.Directory]::CreateDirectory($versions) | Out-Null
        Assert-NotReparsePoint $root
        Assert-NotReparsePoint $versions
        $manifest = [pscustomobject]@{
            Repository = $Repository; Version = $ReleaseVersion; ArchiveSHA256 = $actualHash
            InstalledAtUtc = [DateTime]::UtcNow.ToString('o'); Files = $files
        }
        $manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $staging '.deskme-install.json') -Encoding UTF8
        $checkedSource = Assert-ChildPath (Resolve-Path -LiteralPath $staging).ProviderPath $temporaryRoot
        $checkedTarget = Assert-ChildPath $destination $root
        Move-Item -LiteralPath $checkedSource -Destination $checkedTarget
    }

    $executable = Join-Path $destination 'DeskMe.exe'
    if (-not $NoShortcut) {
        $desktop = [Environment]::GetFolderPath([Environment+SpecialFolder]::DesktopDirectory)
        if ([string]::IsNullOrWhiteSpace($desktop)) { throw 'Windows did not provide a desktop directory for the shortcut.' }
        $shortcutPath = Join-Path $desktop '桌角的我.lnk'
        $shell = New-Object -ComObject WScript.Shell
        try {
            $shortcut = $shell.CreateShortcut($shortcutPath)
            $shortcut.TargetPath = $executable
            $shortcut.WorkingDirectory = $destination
            $shortcut.IconLocation = "$executable,0"
            $shortcut.Description = '桌角的我 · 个人桌宠'
            $shortcut.Save()
        } finally { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell) }
    }
    if (-not $NoLaunch) {
        $running = @(Get-Process -Name DeskMe -ErrorAction SilentlyContinue)
        if ($running.Count -gt 0) {
            Write-Host 'A DeskMe instance is already running. Exit it from its menu, then use the new desktop shortcut.'
        } else {
            Start-Process -FilePath $executable -WorkingDirectory $destination
            $started = $true
        }
    }
    Write-Host "Installed: $destination"
    Write-Host 'Your existing %LOCALAPPDATA%\DeskMe save was not changed.'
    [pscustomobject]@{ Version=$ReleaseVersion; InstallDirectory=$destination; Executable=$executable; Reused=$reused; Shortcut=$shortcutPath; Started=$started }
} finally {
    if (Test-Path -LiteralPath $temporaryRoot) {
        $resolved = (Resolve-Path -LiteralPath $temporaryRoot).ProviderPath
        $safeCleanup = Assert-ChildPath $resolved $temporaryParent
        Assert-NotReparsePoint $safeCleanup
        if ((Split-Path -Leaf $safeCleanup) -cne $temporaryName) { throw 'Temporary cleanup path changed unexpectedly.' }
        Remove-Item -LiteralPath $safeCleanup -Recurse -Force
    }
}
