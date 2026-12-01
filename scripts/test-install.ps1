[CmdletBinding()]
param([string]$TestRoot)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

if ([string]::IsNullOrWhiteSpace($TestRoot)) {
    $TestRoot = Join-Path ([IO.Path]::GetTempPath()) ('DeskMe-installer-tests-' + [Guid]::NewGuid().ToString('N'))
}
$TestRoot = [IO.Path]::GetFullPath($TestRoot)
if (Test-Path -LiteralPath $TestRoot) { throw 'Use a new TestRoot so existing files cannot affect the results.' }
[IO.Directory]::CreateDirectory($TestRoot) | Out-Null
$installer = Join-Path $PSScriptRoot 'install.ps1'
$assetName = 'DeskMe-v3.1.0-win-x64.zip'
$results = New-Object 'System.Collections.Generic.List[object]'

function Assert([bool]$Condition, [string]$Name) {
    if (-not $Condition) { throw "FAIL: $Name" }
    $results.Add([pscustomobject]@{Name=$Name;Status='pass'})
}

function New-Fixture([string]$DirectoryName, [string[]]$ExtraEntries = @()) {
    $directory = Join-Path $TestRoot $DirectoryName
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    $zip = Join-Path $directory $assetName
    $archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($name in @('DeskMe.exe','coreclr.dll','hostfxr.dll','hostpolicy.dll','Assets/daily/frame_00.png') + $ExtraEntries) {
            $entry = $archive.CreateEntry($name)
            $writer = New-Object IO.StreamWriter($entry.Open(), (New-Object Text.UTF8Encoding($false)))
            try { $writer.Write('fixture-only:' + $name) } finally { $writer.Dispose() }
        }
    } finally { $archive.Dispose() }
    $checksums = Join-Path $directory 'SHA256SUMS.txt'
    ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash + '  ' + $assetName) |
        Set-Content -LiteralPath $checksums -Encoding ASCII
    return [pscustomobject]@{Archive=$zip;Checksums=$checksums}
}

function Expect-Rejection([scriptblock]$Action, [string]$ExpectedMessage, [string]$Name) {
    $caught = $null
    try { & $Action | Out-Null } catch { $caught = $_.Exception.Message }
    Assert ($null -ne $caught -and $caught -like "*$ExpectedMessage*") $Name
}

try {
    $good = New-Fixture 'good'
    $root = Join-Path $TestRoot 'user/Programs/DeskMe'
    $userSave = Join-Path $TestRoot 'user/DeskMe/state.json'
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($userSave)) | Out-Null
    '{"Outfit":"qipao","keep":"existing-user-memory"}' | Set-Content -LiteralPath $userSave -Encoding UTF8
    $saveHash = (Get-FileHash -LiteralPath $userSave -Algorithm SHA256).Hash
    $first = & $installer -ArchivePath $good.Archive -ChecksumPath $good.Checksums -InstallRoot $root -NoLaunch -NoShortcut
    Assert (Test-Path -LiteralPath $first.Executable -PathType Leaf) 'correct checksum installs the payload'
    Assert ($first.InstallDirectory -eq (Join-Path $root 'versions/v3.1.0')) 'all installed files stay in the version directory'
    Assert (-not $first.Started -and $null -eq $first.Shortcut) 'NoLaunch and NoShortcut cause no desktop actions'
    Assert (Test-Path -LiteralPath (Join-Path $first.InstallDirectory '.deskme-install.json')) 'installation manifest records verified contents'
    Assert ((Get-FileHash -LiteralPath $userSave -Algorithm SHA256).Hash -eq $saveHash) 'existing user memory remains unchanged'

    $extra = Join-Path $first.InstallDirectory 'my-note.txt'
    'keep this local file' | Set-Content -LiteralPath $extra -Encoding UTF8
    $manifestHash = (Get-FileHash -LiteralPath (Join-Path $first.InstallDirectory '.deskme-install.json') -Algorithm SHA256).Hash
    $again = & $installer -ArchivePath $good.Archive -ChecksumPath $good.Checksums -InstallRoot $root -NoLaunch -NoShortcut
    Assert $again.Reused 'identical installation is safely reused'
    Assert ((Get-FileHash -LiteralPath (Join-Path $first.InstallDirectory '.deskme-install.json') -Algorithm SHA256).Hash -eq $manifestHash) 'repeat install does not rewrite the old manifest'
    Assert ((Get-Content -LiteralPath $extra -Raw).Trim() -eq 'keep this local file') 'repeat install preserves additional local files'

    $badChecksum = Join-Path $TestRoot 'wrong-SHA256SUMS.txt'
    (('0' * 64) + '  ' + $assetName) | Set-Content -LiteralPath $badChecksum -Encoding ASCII
    $badRoot = Join-Path $TestRoot 'bad-hash-install'
    Expect-Rejection { & $installer -ArchivePath $good.Archive -ChecksumPath $badChecksum -InstallRoot $badRoot -NoLaunch -NoShortcut } 'SHA256 mismatch' 'incorrect hash is rejected before installation'
    Assert (-not (Test-Path -LiteralPath $badRoot)) 'hash failure creates no installation directory'

    $traversal = New-Fixture 'traversal' @('../../escape.txt')
    $traversalRoot = Join-Path $TestRoot 'traversal-install'
    Expect-Rejection { & $installer -ArchivePath $traversal.Archive -ChecksumPath $traversal.Checksums -InstallRoot $traversalRoot -NoLaunch -NoShortcut } 'Unsafe archive entry' 'path traversal is rejected even with a valid archive hash'
    Assert (-not (Test-Path -LiteralPath $traversalRoot)) 'unsafe zip leaves no installation behind'

    $ads = New-Fixture 'alternate-stream' @('file.txt:payload')
    Expect-Rejection { & $installer -ArchivePath $ads.Archive -ChecksumPath $ads.Checksums -InstallRoot (Join-Path $TestRoot 'ads-install') -NoLaunch -NoShortcut } 'Unsafe archive entry' 'NTFS alternate data streams are rejected'
    $duplicate = New-Fixture 'duplicate' @('DESKME.EXE')
    Expect-Rejection { & $installer -ArchivePath $duplicate.Archive -ChecksumPath $duplicate.Checksums -InstallRoot (Join-Path $TestRoot 'duplicate-install') -NoLaunch -NoShortcut } 'Duplicate archive entry' 'case-insensitive duplicate file names are rejected'

    'changed-by-user' | Set-Content -LiteralPath $first.Executable -Encoding UTF8
    $modifiedHash = (Get-FileHash -LiteralPath $first.Executable -Algorithm SHA256).Hash
    Expect-Rejection { & $installer -ArchivePath $good.Archive -ChecksumPath $good.Checksums -InstallRoot $root -NoLaunch -NoShortcut } 'different files' 'changed installed files are not silently overwritten'
    Assert ((Get-FileHash -LiteralPath $first.Executable -Algorithm SHA256).Hash -eq $modifiedHash) 'conflicting installation is preserved'
    Assert ((Get-FileHash -LiteralPath $userSave -Algorithm SHA256).Hash -eq $saveHash) 'user save survives success, rejection, and repeated installation'

    $report = [pscustomobject]@{Passed=$results.Count;Failed=0;TestRoot=$TestRoot;Checks=@($results.ToArray())}
    $report | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $TestRoot 'report.json') -Encoding UTF8
    $report
} catch {
    $report = [pscustomobject]@{Passed=$results.Count;Failed=1;TestRoot=$TestRoot;Error=$_.Exception.Message;Checks=@($results.ToArray())}
    $report | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $TestRoot 'report.json') -Encoding UTF8
    throw
}
