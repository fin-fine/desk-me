[CmdletBinding()]
param(
    [string]$ExecutablePath,
    [string]$OutputDirectory,
    [ValidateRange(10, 300)][int]$ObserveSeconds = 60
)

# Read-only evidence collection. An absent DeskMe may be launched normally;
# this script never closes it, changes preferences, or changes shortcuts.
$ErrorActionPreference = 'Stop'
$warnings = New-Object 'System.Collections.Generic.List[object]'
$samples = New-Object 'System.Collections.Generic.List[object]'
$started = [DateTime]::UtcNow
$folderName = 'DeskMe-diagnosis-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 6)
$desktop = [Environment]::GetFolderPath([Environment+SpecialFolder]::DesktopDirectory)
try {
    $reportParent = if ($OutputDirectory) { [IO.Path]::GetFullPath($OutputDirectory) } else { $desktop }
    if (-not $reportParent) { throw 'Report directory is unavailable.' }
    $reportDirectory = Join-Path $reportParent $folderName
    [IO.Directory]::CreateDirectory($reportDirectory) | Out-Null
} catch {
    $warnings.Add([pscustomobject]@{ Stage='ReportDirectory'; Detail='无法写入指定报告目录，报告改存临时目录。' })
    $reportDirectory = Join-Path ([IO.Path]::GetTempPath()) $folderName
    [IO.Directory]::CreateDirectory($reportDirectory) | Out-Null
}
$reportPath = Join-Path $reportDirectory 'summary.json'
$diagnosticsPath = Join-Path $reportDirectory 'status.json'
$dataDirectory = Join-Path $env:LOCALAPPDATA 'DeskMe'
$report = [ordered]@{
    FormatVersion=1; StartedUtc=$started.ToString('o'); ObserveSeconds=$ObserveSeconds
    ReportDirectory=$reportDirectory; OperatingSystem=$null; Executable=$null
    ExistingProcesses=@(); Shortcuts=@(); StartedByThisScript=$false; LaunchArguments=$null
    Notes=@('本报告收集现象，不能仅凭退出或退出码判定崩溃原因。', '观察结束不会关闭桌宠。新启动的桌宠自身可能正常保存设置。')
    StateBefore=$null; StateAfter=$null; ErrorLogBefore=@(); ErrorLogAfter=@()
    Samples=@(); WindowsEvents=@(); Warnings=@(); FinishedUtc=$null
}
function Add-DiagnosticWarning([string]$Stage, [string]$Detail) {
    $warnings.Add([pscustomobject]@{ Stage=$Stage; Detail=$Detail })
}
function Save-Report {
    $report.Samples = @($samples.ToArray())
    $report.Warnings = @($warnings.ToArray())
    $json = $report | ConvertTo-Json -Depth 10
    [IO.File]::WriteAllText($reportPath, $json, [Text.UTF8Encoding]::new($true))
}
function Read-SelectedProperties($Object, [string[]]$Names) {
    $selected = [ordered]@{}
    foreach ($name in $Names) {
        if ($null -ne $Object -and $null -ne $Object.PSObject.Properties[$name]) { $selected[$name]=$Object.$name }
    }
    return [pscustomobject]$selected
}
function Read-StateSwitches {
    try {
        $path=Join-Path $dataDirectory 'state.json'
        if (-not (Test-Path -LiteralPath $path)) { return $null }
        if ((Get-Item -LiteralPath $path).Length -gt 131072) { throw 'State exceeds reading limit.' }
        $state=Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json
        return Read-SelectedProperties $state @('Version','Outfit','MouseEnabled','PlayEnabled','KeyboardEnabled','MediaEnabled','WindowFollowEnabled','AutoQuietFullscreen','ManualFocus','ClickThrough','Size')
    } catch { Add-DiagnosticWarning 'State' ('无法读取设置摘要：' + $_.Exception.GetType().Name); return $null }
}
function Read-ErrorTail {
    $stream=$null
    $reader=$null
    try {
        $path=Join-Path $dataDirectory 'errors.log'
        if (-not (Test-Path -LiteralPath $path)) { return @() }
        # Avoid Get-Content line metadata: Windows PowerShell 5.1 may expand
        # PSProvider / PSDrive recursively when serializing those strings.
        $stream=[IO.FileStream]::new($path,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::ReadWrite)
        $startAt=[Math]::Max([long]0, $stream.Length-262144)
        if ($startAt -gt 0) { [void]$stream.Seek($startAt,[IO.SeekOrigin]::Begin) }
        $reader=[IO.StreamReader]::new($stream,[Text.Encoding]::UTF8,$true)
        if ($startAt -gt 0) { [void]$reader.ReadLine() }
        $lines=New-Object 'System.Collections.Generic.Queue[string]'
        while ($null -ne ($line=$reader.ReadLine())) {
            if ($line.Length -gt 2000) { $line=$line.Substring(0,2000) + ' [truncated]' }
            if ($lines.Count -ge 40) { [void]$lines.Dequeue() }
            $lines.Enqueue($line)
        }
        return @($lines.ToArray())
    } catch { Add-DiagnosticWarning 'ErrorsLog' ('无法读取 errors.log：' + $_.Exception.GetType().Name); return @() }
    finally {
        if ($null -ne $reader) { $reader.Dispose() }
        elseif ($null -ne $stream) { $stream.Dispose() }
    }
}

try {
    $os=Get-CimInstance Win32_OperatingSystem
    $report.OperatingSystem=Read-SelectedProperties $os @('Caption','Version','BuildNumber','OSArchitecture')
} catch { Add-DiagnosticWarning 'OS' $_.Exception.Message }
try {
    $report.ExistingProcesses=@(Get-CimInstance Win32_Process -Filter "Name='DeskMe.exe'" | Select-Object ProcessId,ExecutablePath,CommandLine,CreationDate)
} catch { Add-DiagnosticWarning 'ProcessCommandLine' $_.Exception.Message }
$shortcutRecords=New-Object 'System.Collections.Generic.List[object]'
$shell=$null
try {
    $shell=New-Object -ComObject WScript.Shell
    $desktopFolders=@($desktop, [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonDesktopDirectory)) | Where-Object { $_ } | Select-Object -Unique
    foreach ($folder in $desktopFolders) {
        try {
            foreach ($file in @(Get-ChildItem -LiteralPath $folder -Filter '*.lnk' -File | Where-Object { $_.Name -eq '桌角的我.lnk' -or $_.Name -like 'DeskMe*.lnk' })) {
                $shortcut=$null
                try {
                    $shortcut=$shell.CreateShortcut($file.FullName)
                    if ([IO.Path]::GetFileName($shortcut.TargetPath) -ieq 'DeskMe.exe') {
                        $shortcutRecords.Add([pscustomobject]@{ Path=$file.FullName; TargetPath=$shortcut.TargetPath; Arguments=$shortcut.Arguments; WorkingDirectory=$shortcut.WorkingDirectory })
                    }
                } catch { Add-DiagnosticWarning 'ShortcutRead' $_.Exception.GetType().Name }
                finally { if ($null -ne $shortcut) { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($shortcut) } }
            }
        } catch { Add-DiagnosticWarning 'ShortcutDirectory' $_.Exception.Message }
    }
} catch { Add-DiagnosticWarning 'Shortcuts' $_.Exception.Message }
finally { if ($null -ne $shell) { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell) } }
$report.Shortcuts=@($shortcutRecords.ToArray())
$report.StateBefore=Read-StateSwitches
$report.ErrorLogBefore=@(Read-ErrorTail)
$tracked=@()
try { $tracked=@(Get-Process -Name DeskMe -ErrorAction SilentlyContinue) }
catch { Add-DiagnosticWarning 'ProcessObservation' $_.Exception.Message }
if ($tracked.Count -gt 0) {
    $report.Notes += '桌宠已在运行：仅观察现有进程；不能为它追加 --diagnostics 参数，因此本次没有附加状态文件。'
    if ($report.ExistingProcesses.Count -eq 0) {
        $report.ExistingProcesses=@($tracked | Select-Object @{n='ProcessId';e={$_.Id}},ProcessName)
    }
    try {
        $existingPath=$tracked[0].Path
        if ($existingPath) {
            $info=[Diagnostics.FileVersionInfo]::GetVersionInfo($existingPath)
            $report.Executable=[pscustomobject]@{Path=$existingPath;FileVersion=$info.FileVersion;ProductVersion=$info.ProductVersion}
        }
    } catch { Add-DiagnosticWarning 'ExecutableVersion' $_.Exception.Message }
} else {
    try {
        if (-not $ExecutablePath) {
            $candidate=@($shortcutRecords | Where-Object { Test-Path -LiteralPath $_.TargetPath -PathType Leaf } | Select-Object -First 1)
            if ($candidate.Count) { $ExecutablePath=$candidate[0].TargetPath }
            else {
                foreach($version in @('v3.3.0','v3.2.0','v3.1.0')) {
                    $official=Join-Path $env:LOCALAPPDATA "Programs\DeskMe\versions\$version\DeskMe.exe"
                    if(Test-Path -LiteralPath $official -PathType Leaf){$ExecutablePath=$official;break}
                }
            }
        }
        if (-not $ExecutablePath) { throw '未找到 DeskMe.exe。请通过 -ExecutablePath 指定已安装程序。' }
        $ExecutablePath=(Resolve-Path -LiteralPath $ExecutablePath).ProviderPath
        if ([IO.Path]::GetFileName($ExecutablePath) -ine 'DeskMe.exe') { throw 'ExecutablePath 必须指向 DeskMe.exe。' }
        $info=[Diagnostics.FileVersionInfo]::GetVersionInfo($ExecutablePath)
        $report.Executable=[pscustomobject]@{Path=$ExecutablePath;FileVersion=$info.FileVersion;ProductVersion=$info.ProductVersion}
        $launchArguments='--diagnostics "' + $diagnosticsPath + '"'
        $pet=Start-Process -FilePath $ExecutablePath -ArgumentList $launchArguments -WorkingDirectory (Split-Path -Parent $ExecutablePath) -WindowStyle Hidden -PassThru
        $tracked=@($pet)
        $report.StartedByThisScript=$true
        $report.LaunchArguments=$launchArguments
        $report.Notes += '新启动只附带诊断输出参数，没有 --exit-after 或 --runtime-check；脚本不会结束该进程。'
    } catch { Add-DiagnosticWarning 'Launch' $_.Exception.Message }
}
foreach ($process in $tracked) { try { $null=$process.Handle } catch { Add-DiagnosticWarning 'ProcessHandle' $_.Exception.Message } }
Save-Report
Write-Host "正在观察 $ObserveSeconds 秒。报告位置：$reportPath"
try {
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $lastSample=-5
    while ($tracked.Count -gt 0 -and $watch.Elapsed.TotalSeconds -le $ObserveSeconds) {
        $observations=@()
        $allExited=$true
        foreach ($process in $tracked) {
            $item=[ordered]@{Pid=$process.Id;Alive=$null;ExitCode=$null}
            try {
                $process.Refresh()
                $item.Alive=-not $process.HasExited
                if ($item.Alive) { $allExited=$false }
                else { try { $item.ExitCode=$process.ExitCode } catch { Add-DiagnosticWarning 'ExitCode' $_.Exception.Message } }
            } catch { $allExited=$false; Add-DiagnosticWarning 'ProcessRefresh' $_.Exception.Message }
            $observations += [pscustomobject]$item
        }
        $elapsed=[Math]::Round($watch.Elapsed.TotalSeconds,1)
        if ($elapsed-$lastSample -ge 5 -or $allExited -or $elapsed -ge $ObserveSeconds-1) {
            $status=$null
            if ($report.StartedByThisScript -and (Test-Path -LiteralPath $diagnosticsPath)) {
                try {
                    $raw=Get-Content -LiteralPath $diagnosticsPath -Raw -Encoding UTF8 | ConvertFrom-Json
                    $status=Read-SelectedProperties $raw @('Pid','Visible','SystemQuiet','ManualFocus','Action','PlayMode','FrameChanges','LastSystemEvent','InputAvailable','MediaAvailable')
                } catch { Add-DiagnosticWarning 'StatusSnapshot' $_.Exception.GetType().Name }
            }
            $samples.Add([pscustomobject]@{ElapsedSeconds=$elapsed;Processes=$observations;Status=$status})
            $lastSample=$elapsed
            Save-Report
        }
        if ($allExited) { break }
        Start-Sleep -Seconds 1
    }
} catch { Add-DiagnosticWarning 'Observe' $_.Exception.Message }
finally {
    $report.StateAfter=Read-StateSwitches
    $report.ErrorLogAfter=@(Read-ErrorTail)
    try {
        $report.WindowsEvents=@(Get-WinEvent -FilterHashtable @{LogName='Application';ProviderName=@('Application Error','.NET Runtime');StartTime=(Get-Date).AddMinutes(-15)} -ErrorAction Stop |
            Where-Object { $_.Message -match '(?i)DeskMe' } | Select-Object -First 10 | ForEach-Object {
                [pscustomobject]@{
                    TimeCreatedUtc=if ($_.TimeCreated) { $_.TimeCreated.ToUniversalTime().ToString('o') } else { $null }
                    Id=[int]$_.Id; ProviderName=[string]$_.ProviderName
                    LevelDisplayName=[string]$_.LevelDisplayName; Message=[string]$_.Message
                }
            })
    } catch { Add-DiagnosticWarning 'WindowsEvents' ('暂无可读事件或查询失败：' + $_.Exception.Message) }
    $report.FinishedUtc=[DateTime]::UtcNow.ToString('o')
    Save-Report
    foreach ($process in $tracked) { try { $process.Dispose() } catch { } }
    Write-Host "诊断完成，请发回此文件：$reportPath"
    Write-Host '桌宠未被此脚本结束；报告包含程序路径、启动参数和相关错误摘要。'
}
