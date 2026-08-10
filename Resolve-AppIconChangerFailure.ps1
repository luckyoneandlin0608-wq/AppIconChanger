param(
    [string]$Text,
    [string]$LogPath,
    [string]$OutputPath,
    [switch]$AsJson
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$ToolVersion = '0.3.0-beta-validation'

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
    param([string]$SourceText)

    $findings = New-Object System.Collections.ArrayList
    $source = if ($null -eq $SourceText) { '' } else { $SourceText }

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
    if ($source -match '(?is)not a real Windows ICO|invalid|corrupt|损坏|伪装|Image signature: Other|Image signature: <missing>|Could not read the image') {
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

$sourceText = ''
if (-not [string]::IsNullOrWhiteSpace($Text)) {
    $sourceText += $Text
}
if (-not [string]::IsNullOrWhiteSpace($LogPath)) {
    if (-not (Test-Path -LiteralPath $LogPath -PathType Leaf)) {
        throw "LogPath was not found: $LogPath"
    }
    if ($sourceText.Length -gt 0) {
        $sourceText += "`r`n"
    }
    $sourceText += Get-Content -LiteralPath $LogPath -Raw
}

$findings = @(Get-FailureFindings -SourceText $sourceText)
$result = [pscustomobject]@{
    ToolVersion = $ToolVersion
    Created = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss')
    FindingCount = $findings.Count
    Findings = $findings
}

if ($AsJson) {
    $output = $result | ConvertTo-Json -Depth 6
}
else {
    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add('AppIconChanger Failure Classification')
    $lines.Add('=====================================')
    $lines.Add("Tool version: $ToolVersion")
    $lines.Add("Finding count: $($findings.Count)")
    $lines.Add('')
    foreach ($finding in $findings) {
        $lines.Add("[$($finding.Severity)] $($finding.Id)")
        $lines.Add("Title: $($finding.Title)")
        $lines.Add("Evidence: $($finding.Evidence)")
        $lines.Add("Suggestion: $($finding.Suggestion)")
        $lines.Add('')
    }
    $output = $lines -join "`r`n"
}

if (-not [string]::IsNullOrWhiteSpace($OutputPath)) {
    $parent = Split-Path -Parent $OutputPath
    if (-not [string]::IsNullOrWhiteSpace($parent)) {
        New-Item -ItemType Directory -Force -Path $parent | Out-Null
    }
    $output | Set-Content -LiteralPath $OutputPath -Encoding UTF8
    Write-Host $OutputPath
}
else {
    Write-Output $output
}
