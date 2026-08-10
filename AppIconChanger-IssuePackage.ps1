param(
    [string]$ApplicationPath,
    [string]$ImagePath,
    [string]$LogPath,
    [string]$OutputPath,
    [ValidateSet('Off', 'Shallow', 'Medium', 'Deep')]
    [string]$ExperimentalAssetScanDepth = 'Off',
    [switch]$ExperimentalStoreApps,
    [switch]$NoZip
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$ToolVersion = '0.3.0-beta-validation'
$ScriptRoot = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }

function Normalize-UserPath {
    param([string]$Path)
    if ($null -eq $Path) { return $null }
    $clean = $Path.Trim()
    if ($clean.Length -ge 2) {
        if (($clean.StartsWith('"') -and $clean.EndsWith('"')) -or ($clean.StartsWith("'") -and $clean.EndsWith("'"))) {
            $clean = $clean.Substring(1, $clean.Length - 2).Trim()
        }
    }
    return $clean
}

function Test-IsAdmin {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-FileSignatureKind {
    param([string]$Path)

    if ([string]::IsNullOrWhiteSpace($Path) -or -not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        return '<missing>'
    }

    try {
        [byte[]]$bytes = [System.IO.File]::ReadAllBytes($Path)
        if ($bytes.Length -ge 4 -and $bytes[0] -eq 0 -and $bytes[1] -eq 0 -and $bytes[2] -eq 1 -and $bytes[3] -eq 0) { return 'ICO' }
        if ($bytes.Length -ge 8 -and $bytes[0] -eq 0x89 -and $bytes[1] -eq 0x50 -and $bytes[2] -eq 0x4E -and $bytes[3] -eq 0x47) { return 'PNG' }
        if ($bytes.Length -ge 2 -and $bytes[0] -eq 0xFF -and $bytes[1] -eq 0xD8) { return 'JPEG' }
        if ($bytes.Length -ge 2 -and $bytes[0] -eq 0x4D -and $bytes[1] -eq 0x5A) { return 'EXE' }
        return 'Other'
    }
    catch {
        return "Unreadable: $($_.Exception.Message)"
    }
}

function Get-FileSummary {
    param([string]$Path)

    if ([string]::IsNullOrWhiteSpace($Path)) {
        return [pscustomobject]@{
            Path = '<empty>'
            Exists = $false
            Type = '<empty>'
            Length = 0
            Signature = '<none>'
            LastWriteTime = '<none>'
        }
    }

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        return [pscustomobject]@{
            Path = $Path
            Exists = $false
            Type = '<missing>'
            Length = 0
            Signature = '<missing>'
            LastWriteTime = '<none>'
        }
    }

    $item = Get-Item -LiteralPath $Path
    return [pscustomobject]@{
        Path = $item.FullName
        Exists = $true
        Type = $item.Extension
        Length = $item.Length
        Signature = Get-FileSignatureKind -Path $item.FullName
        LastWriteTime = $item.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss')
    }
}

function Invoke-TextCommand {
    param(
        [string]$ScriptPath,
        [string[]]$Arguments
    )

    if (-not (Test-Path -LiteralPath $ScriptPath -PathType Leaf)) {
        return "Script missing: $ScriptPath"
    }

    $commandArgs = New-Object System.Collections.Generic.List[string]
    $commandArgs.Add('-NoProfile')
    $commandArgs.Add('-ExecutionPolicy')
    $commandArgs.Add('Bypass')
    $commandArgs.Add('-File')
    $commandArgs.Add($ScriptPath)
    foreach ($argument in @($Arguments)) {
        $commandArgs.Add($argument)
    }

    try {
        return (& powershell.exe @($commandArgs.ToArray()) 2>&1 | Out-String).Trim()
    }
    catch {
        return "Command failed: $($_.Exception.Message)"
    }
}

function New-Finding {
    param(
        [string]$Id,
        [string]$Severity,
        [string]$Title,
        [string]$Evidence,
        [string]$Suggestion
    )

    return [pscustomobject]@{
        Id = $Id
        Severity = $Severity
        Title = $Title
        Evidence = $Evidence
        Suggestion = $Suggestion
    }
}

function Add-FindingIfMissing {
    param(
        [System.Collections.ArrayList]$Findings,
        [psobject]$Finding
    )

    foreach ($existing in @($Findings)) {
        if ($existing.Id -eq $Finding.Id) {
            return
        }
    }

    [void]$Findings.Add($Finding)
}

function Get-FailureFindings {
    param([string]$Text)

    $findings = New-Object System.Collections.ArrayList
    $source = if ($null -eq $Text) { '' } else { $Text }

    if ($source -match '(?is)Access to the path.*denied|UnauthorizedAccessException|拒绝访问|权限') {
        Add-FindingIfMissing $findings (New-Finding 'permission-denied' 'high' '权限不足 / Permission denied' '日志中出现拒绝访问或权限错误。' '关闭目标应用后重试；若目标位于公共桌面、Program Files 或系统目录，请允许一次 Windows UAC。')
    }
    if ($source -match '(?is)wsl-ollama|system-launcher|protected-system-exe|system-exe-write|Windows system launcher|wsl\.exe|cmd\.exe|powershell\.exe') {
        Add-FindingIfMissing $findings (New-Finding 'system-launcher-shortcut-only' 'medium' '系统启动器只建议改快捷方式 / System launcher shortcut-only' '目标看起来由系统启动器承载，直接改系统 EXE 不安全。' '保留快捷方式图标方案；不要回写 C:\Windows 下的 EXE。任务栏图标受宿主进程和 AppUserModelID 限制，必要时取消固定后重新固定。')
    }
    if ($source -match '(?is)No AppIconChanger backup folder|No shortcut-only backup folders|backup folder was found|找不到.*备份|没有找到.*备份') {
        Add-FindingIfMissing $findings (New-Finding 'backup-not-found' 'medium' '没有找到可用备份 / Backup not found' '回滚日志显示没有对应备份目录。' '先确认当前目标路径和当初修改时的目标一致；若是旧版事故备份，使用备份管理刷新列表或指定备份目录。')
    }
    if ($source -match '(?is)does not contain a standard Windows group icon resource|standard Windows group icon resource') {
        Add-FindingIfMissing $findings (New-Finding 'no-standard-group-icon' 'medium' 'EXE 没有标准图标资源 / No standard group icon resource' '目标 EXE 无法按标准 Windows group icon resource 修改。' '改用快捷方式图标、运行时 app.ico/icon.ico 资产，或等待专门适配该应用框架。')
    }
    if ($source -match '(?is)being used by another process|process cannot access|进程无法访问|另一个程序正在使用|file is in use') {
        Add-FindingIfMissing $findings (New-Finding 'file-in-use' 'medium' '文件被占用 / File in use' '目标文件正在运行或被占用。' '完全退出目标应用和托盘进程后再试；必要时重启 Explorer 或重启电脑后立刻回滚。')
    }
    if ($source -match '(?is)taskbar|old icon|unpin|re-pin|icon cache|图标缓存|任务栏|取消固定|重新固定') {
        Add-FindingIfMissing $findings (New-Finding 'icon-cache-or-pin' 'low' 'Windows 图标缓存或固定记录 / Icon cache or pinned shortcut' '日志或提示涉及任务栏旧图标、缓存或固定项。' '勾选刷新缓存；关闭应用重开；仍旧显示时取消固定任务栏后重新固定。')
    }
    if ($source -match '(?is)not a real Windows ICO|invalid|corrupt|损坏|伪装|Image signature: Other|Image signature: <missing>') {
        Add-FindingIfMissing $findings (New-Finding 'invalid-image' 'medium' '图片或 ICO 格式异常 / Invalid image or ICO' '图片签名缺失、损坏或不是标准 ICO/PNG/JPEG。' '使用真实 PNG/JPG 或真实 ICO，不要只改扩展名；建议重新导出一张 256x256 以上方图。')
    }
    if ($source -match '(?is)path is empty|input missing|Shortcut target missing|Cannot find drive|Could not find file|FileNotFoundException|DirectoryNotFoundException|(?:Application|Image|Shortcut|Shortcut target|Input|LogPath).*?(?:was not found|not found|does not exist|missing)|(?:找不到|不存在).*(?:路径|文件|快捷方式|图片)|(?:路径|文件|快捷方式|图片).*(?:找不到|不存在|失效)|<not resolved>') {
        Add-FindingIfMissing $findings (New-Finding 'path-missing' 'medium' '路径失效 / Path missing' '输入路径、快捷方式目标或图片路径无法解析。' '重新拖入桌面快捷方式和图片；不要拖入 .url 或已失效的快捷方式。')
    }
    if ($source -match '(?is)cancelled|canceled|用户取消|UAC') {
        Add-FindingIfMissing $findings (New-Finding 'user-cancelled-uac' 'low' '用户取消或 UAC 中断 / User cancelled or UAC interrupted' '日志中出现取消或 UAC 相关信息。' '如果你信任本工具并确认目标需要权限，请重新执行并允许 Windows 原生管理员弹窗。')
    }

    if ($findings.Count -eq 0) {
        Add-FindingIfMissing $findings (New-Finding 'unknown' 'low' '未归类问题 / Unknown issue' '当前日志没有命中已知失败模式。' '把这个问题包连同失败截图一起保存，后续可用它补充新的回归测试。')
    }

    return @($findings)
}

function Add-Section {
    param(
        [System.Collections.Generic.List[string]]$Lines,
        [string]$Title
    )

    $Lines.Add('')
    $Lines.Add($Title)
    $Lines.Add(('-' * $Title.Length))
}

function Get-FirstLineValueFromText {
    param(
        [string]$Text,
        [string[]]$Names
    )

    if ([string]::IsNullOrWhiteSpace($Text)) {
        return '<unknown>'
    }

    foreach ($name in @($Names)) {
        $pattern = '(?im)^\s*' + [regex]::Escape($name) + '\s*:\s*(.+?)\s*$'
        $match = [regex]::Match($Text, $pattern)
        if ($match.Success) {
            return $match.Groups[1].Value.Trim()
        }
    }

    return '<unknown>'
}

function Get-SeverityRank {
    param([string]$Severity)

    switch -Regex ($Severity) {
        '^high$' { return 3 }
        '^medium$' { return 2 }
        '^low$' { return 1 }
        default { return 0 }
    }
}

function Get-PrimaryFinding {
    param([object[]]$Findings)

    $primary = @($Findings | Sort-Object @{ Expression = { Get-SeverityRank -Severity ([string]$_.Severity) }; Descending = $true }, Id | Select-Object -First 1)
    if ($primary.Count -gt 0) {
        return $primary[0]
    }

    return $null
}

function Resolve-OutputLayout {
    param(
        [string]$RequestedPath,
        [switch]$NoZip
    )

    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    if ([string]::IsNullOrWhiteSpace($RequestedPath)) {
        $desktop = [Environment]::GetFolderPath('Desktop')
        if ([string]::IsNullOrWhiteSpace($desktop)) { $desktop = $ScriptRoot }
        if ($NoZip) {
            $RequestedPath = Join-Path $desktop ("AppIconChanger-IssuePackage-$stamp")
        }
        else {
            $RequestedPath = Join-Path $desktop ("AppIconChanger-IssuePackage-$stamp.zip")
        }
    }

    $extension = [System.IO.Path]::GetExtension($RequestedPath)
    if (-not $NoZip -and $extension -ieq '.zip') {
        $stageRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("AppIconChanger-IssuePackage-" + [Guid]::NewGuid().ToString('N'))
        return [pscustomobject]@{
            PackageRoot = $stageRoot
            FinalPath = $RequestedPath
            Zip = $true
        }
    }

    return [pscustomobject]@{
        PackageRoot = $RequestedPath
        FinalPath = $RequestedPath
        Zip = $false
    }
}

$ApplicationPath = Normalize-UserPath $ApplicationPath
$ImagePath = Normalize-UserPath $ImagePath
$LogPath = Normalize-UserPath $LogPath
$OutputPath = Normalize-UserPath $OutputPath

$layout = Resolve-OutputLayout -RequestedPath $OutputPath -NoZip:$NoZip
New-Item -ItemType Directory -Force -Path $layout.PackageRoot | Out-Null

$logText = '<none>'
if (-not [string]::IsNullOrWhiteSpace($LogPath) -and (Test-Path -LiteralPath $LogPath -PathType Leaf)) {
    $logText = Get-Content -LiteralPath $LogPath -Raw
    $logText | Set-Content -LiteralPath (Join-Path $layout.PackageRoot 'gui-log.txt') -Encoding UTF8
}

$patchScript = Join-Path $ScriptRoot 'Patch-Exe-Icon.ps1'
$diagnosticsScript = Join-Path $ScriptRoot 'AppIconChanger-Diagnostics.ps1'

$detectArguments = @()
if (-not [string]::IsNullOrWhiteSpace($ApplicationPath)) {
    $detectArguments += $ApplicationPath
    $detectArguments += '-NoDialogs'
    $detectArguments += '-DetectOnly'
    $detectArguments += '-ExperimentalAssetScanDepth'
    $detectArguments += $ExperimentalAssetScanDepth
    if ($ExperimentalStoreApps) {
        $detectArguments += '-ExperimentalStoreApps'
    }
}
$detectionText = if ($detectArguments.Count -gt 0) {
    Invoke-TextCommand -ScriptPath $patchScript -Arguments $detectArguments
}
else {
    '<no application path provided>'
}

$diagnosticsPath = Join-Path $layout.PackageRoot 'diagnostics.txt'
$diagnosticsArguments = @(
    '-ApplicationPath', $ApplicationPath,
    '-ImagePath', $ImagePath,
    '-OutputPath', $diagnosticsPath,
    '-ExperimentalAssetScanDepth', $ExperimentalAssetScanDepth
)
if (-not [string]::IsNullOrWhiteSpace($LogPath) -and (Test-Path -LiteralPath $LogPath -PathType Leaf)) {
    $diagnosticsArguments += '-LogPath'
    $diagnosticsArguments += $LogPath
}
if ($ExperimentalStoreApps) {
    $diagnosticsArguments += '-ExperimentalStoreApps'
}
$diagnosticsCommandText = Invoke-TextCommand -ScriptPath $diagnosticsScript -Arguments $diagnosticsArguments
if (-not (Test-Path -LiteralPath $diagnosticsPath -PathType Leaf)) {
    "Diagnostics export failed or did not create the expected file.`r`n$diagnosticsCommandText" | Set-Content -LiteralPath $diagnosticsPath -Encoding UTF8
}
$diagnosticsText = Get-Content -LiteralPath $diagnosticsPath -Raw

$combinedText = @($detectionText, $diagnosticsText, $logText) -join "`r`n"
$findings = @(Get-FailureFindings -Text $combinedText)
$failureResolverScript = Join-Path $ScriptRoot 'Resolve-AppIconChangerFailure.ps1'
$failureClassificationPath = Join-Path $layout.PackageRoot 'failure-classification.json'
if (Test-Path -LiteralPath $failureResolverScript -PathType Leaf) {
    $failureInputPath = Join-Path $layout.PackageRoot 'failure-input.tmp.txt'
    try {
        $combinedText | Set-Content -LiteralPath $failureInputPath -Encoding UTF8
        $resolverText = Invoke-TextCommand -ScriptPath $failureResolverScript -Arguments @(
            '-LogPath', $failureInputPath,
            '-AsJson',
            '-OutputPath', $failureClassificationPath
        )
        if (Test-Path -LiteralPath $failureClassificationPath -PathType Leaf) {
            try {
                $resolved = Get-Content -LiteralPath $failureClassificationPath -Raw | ConvertFrom-Json
                if ($resolved -and $resolved.PSObject.Properties['Findings']) {
                    $findings = @($resolved.Findings)
                }
            }
            catch {
                $findingList = New-Object System.Collections.ArrayList
                foreach ($finding in @($findings)) {
                    [void]$findingList.Add($finding)
                }
                Add-FindingIfMissing $findingList (New-Finding 'failure-classification-json-invalid' 'low' '失败分类 JSON 无法读取 / Failure JSON invalid' "分类器输出无法解析：$($_.Exception.Message)" '保留 issue-report.txt 中的分类结果，并把问题包用于回归修复。')
                $findings = @($findingList)
            }
        }
        else {
            $resolverText | Set-Content -LiteralPath $failureClassificationPath -Encoding UTF8
        }
    }
    finally {
        Remove-Item -LiteralPath $failureInputPath -Force -ErrorAction SilentlyContinue
    }
}

$appSummary = Get-FileSummary -Path $ApplicationPath
$imageSummary = Get-FileSummary -Path $ImagePath
$primaryFinding = Get-PrimaryFinding -Findings $findings
$failureIds = @($findings | ForEach-Object { [string]$_.Id })
$nextActions = @($findings | ForEach-Object { [string]$_.Suggestion } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -Unique)
$failureSummary = [pscustomobject]@{
    Schema = 'appiconchanger.issue-summary.v1'
    Created = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss')
    ToolVersion = $ToolVersion
    Status = if ($findings.Count -gt 0) { 'classified' } else { 'empty' }
    ApplicationPath = if ([string]::IsNullOrWhiteSpace($ApplicationPath)) { '<empty>' } else { $ApplicationPath }
    ImagePath = if ([string]::IsNullOrWhiteSpace($ImagePath)) { '<empty>' } else { $ImagePath }
    LogPath = if ([string]::IsNullOrWhiteSpace($LogPath)) { '<empty>' } else { $LogPath }
    AppKind = Get-FirstLineValueFromText -Text $detectionText -Names @('AppKind', 'App kind')
    MechanismRule = Get-FirstLineValueFromText -Text $detectionText -Names @('MechanismRule', 'Mechanism rule')
    RiskLevel = Get-FirstLineValueFromText -Text $detectionText -Names @('RiskLevel', 'Risk level')
    RecommendedActions = Get-FirstLineValueFromText -Text $detectionText -Names @('RecommendedActions', 'Recommended actions')
    DisabledActions = Get-FirstLineValueFromText -Text $detectionText -Names @('DisabledActions', 'Disabled actions')
    FindingCount = @($findings).Count
    FailureIds = @($failureIds)
    HighestSeverity = if ($primaryFinding) { [string]$primaryFinding.Severity } else { '<none>' }
    PrimaryFinding = $primaryFinding
    NextActions = @($nextActions)
    IncludedFiles = @('issue-report.txt', 'diagnostics.txt', 'failure-classification.json', 'failure-summary.json', 'manifest.json', 'README.txt')
    Privacy = [pscustomobject]@{
        IncludesUserImageContent = $false
        IncludesExeContent = $false
        IncludesShortcutContent = $false
        IncludesPrivateAppData = $false
    }
}
if (-not [string]::IsNullOrWhiteSpace($LogPath) -and (Test-Path -LiteralPath $LogPath -PathType Leaf)) {
    $failureSummary.IncludedFiles += 'gui-log.txt'
}
$failureSummary | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $layout.PackageRoot 'failure-summary.json') -Encoding UTF8

$manifest = [pscustomobject]@{
    Created = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss')
    ToolVersion = $ToolVersion
    ToolRoot = $ScriptRoot
    Windows = [Environment]::OSVersion.VersionString
    PowerShellVersion = $PSVersionTable.PSVersion.ToString()
    PowerShellPath = (Get-Process -Id $PID).Path
    IsAdmin = Test-IsAdmin
    ExperimentalAssetScanDepth = $ExperimentalAssetScanDepth
    ExperimentalStoreApps = [bool]$ExperimentalStoreApps
    Application = $appSummary
    Image = $imageSummary
    IncludedFiles = @('issue-report.txt', 'diagnostics.txt', 'failure-classification.json', 'failure-summary.json', 'manifest.json', 'README.txt')
    IncludesUserImageContent = $false
    IncludesExeContent = $false
    Findings = $findings
}
if (-not [string]::IsNullOrWhiteSpace($LogPath) -and (Test-Path -LiteralPath $LogPath -PathType Leaf)) {
    $manifest.IncludedFiles += 'gui-log.txt'
}

$manifest | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $layout.PackageRoot 'manifest.json') -Encoding UTF8

$report = New-Object System.Collections.Generic.List[string]
$report.Add('AppIconChanger Issue Package')
$report.Add('============================')
$report.Add("Created: $($manifest.Created)")
$report.Add("Tool version: $ToolVersion")
$report.Add("Tool root: $ScriptRoot")
$report.Add("Windows: $($manifest.Windows)")
$report.Add("PowerShell: $($manifest.PowerShellVersion)")
$report.Add("PowerShell path: $($manifest.PowerShellPath)")
$report.Add("Is admin: $($manifest.IsAdmin)")
$report.Add("Experimental asset scan depth: $ExperimentalAssetScanDepth")
$report.Add("Experimental Store/MSIX enabled: $ExperimentalStoreApps")

Add-Section $report 'Privacy'
$report.Add('This package records paths, status, diagnostics and logs only.')
$report.Add('It does not include the selected image file, target EXE, shortcut file, or private application data.')
$report.Add('You can inspect all files in this package before sharing it.')

Add-Section $report 'Input Summary'
$report.Add("Application path: $($appSummary.Path)")
$report.Add("Application exists: $($appSummary.Exists)")
$report.Add("Application signature: $($appSummary.Signature)")
$report.Add("Image path: $($imageSummary.Path)")
$report.Add("Image exists: $($imageSummary.Exists)")
$report.Add("Image signature: $($imageSummary.Signature)")

Add-Section $report 'Failure Classification'
foreach ($finding in $findings) {
    $report.Add("[$($finding.Severity)] $($finding.Id)")
    $report.Add("Title: $($finding.Title)")
    $report.Add("Evidence: $($finding.Evidence)")
    $report.Add("Suggestion: $($finding.Suggestion)")
    $report.Add('')
}

Add-Section $report 'Unified Detection'
if ([string]::IsNullOrWhiteSpace($detectionText)) {
    $report.Add('<none>')
}
else {
    $report.AddRange([string[]]($detectionText -split "`r?`n"))
}

Add-Section $report 'Repro Commands'
$report.Add('Detection:')
$report.Add("powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$patchScript`" `"$ApplicationPath`" -NoDialogs -DetectOnly -ExperimentalAssetScanDepth $ExperimentalAssetScanDepth")
$report.Add('Diagnostics:')
$report.Add("powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$diagnosticsScript`" -ApplicationPath `"$ApplicationPath`" -ImagePath `"$ImagePath`" -OutputPath diagnostics.txt -ExperimentalAssetScanDepth $ExperimentalAssetScanDepth")

Add-Section $report 'GUI Log'
$report.Add($logText.TrimEnd())

$report | Set-Content -LiteralPath (Join-Path $layout.PackageRoot 'issue-report.txt') -Encoding UTF8

@(
    'AppIconChanger Issue Package / 问题包',
    '====================================',
    '',
    'Files:',
    '- issue-report.txt: readable summary, failure classification and next actions.',
    '- diagnostics.txt: full AppIconChanger diagnostics output.',
    '- failure-summary.json: machine-readable failure ids, primary finding and next actions.',
    '- manifest.json: machine-readable metadata.',
    '- gui-log.txt: included only when GUI log was provided.',
    '',
    'Privacy:',
    'This package does not copy the selected image, target EXE, shortcut file, or app private data.',
    'It records paths and detection summaries so failures can be reproduced safely.'
) | Set-Content -LiteralPath (Join-Path $layout.PackageRoot 'README.txt') -Encoding UTF8

if ($layout.Zip) {
    $zipParent = Split-Path -Parent $layout.FinalPath
    if ($zipParent) { New-Item -ItemType Directory -Force -Path $zipParent | Out-Null }
    if (Test-Path -LiteralPath $layout.FinalPath -PathType Leaf) {
        Remove-Item -LiteralPath $layout.FinalPath -Force
    }
    Compress-Archive -Path (Join-Path $layout.PackageRoot '*') -DestinationPath $layout.FinalPath -Force
    Remove-Item -LiteralPath $layout.PackageRoot -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host $layout.FinalPath
}
else {
    Write-Host $layout.PackageRoot
}
