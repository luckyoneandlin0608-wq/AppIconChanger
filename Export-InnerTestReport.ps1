param(
    [string]$PackageRoot,
    [string]$PackageZip,
    [string]$OutputPath,
    [switch]$SkipFullSelfTest
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$ScriptRoot = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$Desktop = [Environment]::GetFolderPath('Desktop')
if ([string]::IsNullOrWhiteSpace($Desktop)) {
    $Desktop = $ScriptRoot
}
$BuildsRoot = Join-Path $ScriptRoot 'Builds'
$ReportsRoot = Join-Path $BuildsRoot 'Reports'

if ([string]::IsNullOrWhiteSpace($PackageRoot)) {
    $latestExePackage = Get-ChildItem -LiteralPath $BuildsRoot -Directory -Filter 'AppIconChanger-Exe-*' -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1
    if ($latestExePackage) {
        $PackageRoot = $latestExePackage.FullName
    }
    else {
        $PackageRoot = Join-Path $Desktop 'AppIconChanger-Exe-20260611-145018'
    }
}
if ([string]::IsNullOrWhiteSpace($PackageZip)) {
    $PackageZip = "$PackageRoot.zip"
}
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    New-Item -ItemType Directory -Force -Path $ReportsRoot | Out-Null
    $OutputPath = Join-Path $ReportsRoot ("AppIconChanger-InnerTest-Report-" + (Get-Date -Format 'yyyyMMdd-HHmmss') + ".md")
}

function Test-IsAdmin {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-OsInfo {
    try {
        $os = Get-CimInstance Win32_OperatingSystem -ErrorAction Stop
        return "$($os.Caption) $($os.Version) build $($os.BuildNumber)"
    }
    catch {
        return [System.Environment]::OSVersion.VersionString
    }
}

function Get-CommandVersions {
    param([string]$CommandName)

    $rows = New-Object System.Collections.Generic.List[string]
    $commands = @(Get-Command $CommandName -All -ErrorAction SilentlyContinue)
    $seen = @{}
    foreach ($command in $commands) {
        $source = $command.Source
        if ([string]::IsNullOrWhiteSpace($source)) {
            continue
        }
        $key = $source.ToLowerInvariant()
        if ($seen.ContainsKey($key)) {
            continue
        }
        $seen[$key] = $true

        $version = '<unknown>'
        try {
            $versionOutput = & $source -NoProfile -ExecutionPolicy Bypass -Command '$PSVersionTable.PSVersion.ToString()' 2>$null
            if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($versionOutput)) {
                $version = [string]$versionOutput
            }
        }
        catch {
            $version = '<failed>'
        }

        $rows.Add('- `' + $source + '` : ' + $version)
    }

    if ($rows.Count -eq 0) {
        $rows.Add("- <not found>")
    }

    return $rows
}

function Get-FileSummary {
    param([string]$Path)

    if (-not (Test-Path -LiteralPath $Path)) {
        return [pscustomobject]@{
            Exists = $false
            Length = '<missing>'
            LastWriteTime = '<missing>'
        }
    }

    $item = Get-Item -LiteralPath $Path
    $length = if ($item.PSIsContainer) { '<dir>' } else { $item.Length }
    return [pscustomobject]@{
        Exists = $true
        Length = $length
        LastWriteTime = $item.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss')
    }
}

function Invoke-ProcessForReport {
    param(
        [string]$FilePath,
        [string]$Arguments,
        [string]$WorkingDirectory
    )

    if (-not (Test-Path -LiteralPath $FilePath -PathType Leaf)) {
        return [pscustomobject]@{
            ExitCode = '<missing>'
            Stdout = ''
            Stderr = "Missing executable: $FilePath"
        }
    }

    $startInfo = New-Object System.Diagnostics.ProcessStartInfo
    $startInfo.FileName = $FilePath
    $startInfo.Arguments = $Arguments
    $startInfo.WorkingDirectory = $WorkingDirectory
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.CreateNoWindow = $true

    $process = New-Object System.Diagnostics.Process
    $process.StartInfo = $startInfo
    [void]$process.Start()
    $stdout = $process.StandardOutput.ReadToEnd()
    $stderr = $process.StandardError.ReadToEnd()
    $process.WaitForExit()

    return [pscustomobject]@{
        ExitCode = $process.ExitCode
        Stdout = $stdout.TrimEnd()
        Stderr = $stderr.TrimEnd()
    }
}

function Add-Block {
    param(
        [System.Collections.Generic.List[string]]$Lines,
        [string]$Title,
        [string]$Body
    )

    $Lines.Add("### $Title")
    $Lines.Add('')
    if ([string]::IsNullOrWhiteSpace($Body)) {
        $Lines.Add('<empty>')
    }
    else {
        $Lines.Add('```text')
        $Lines.Add($Body)
        $Lines.Add('```')
    }
    $Lines.Add('')
}

$packageSummary = Get-FileSummary -Path $PackageRoot
$zipSummary = Get-FileSummary -Path $PackageZip
$requiredFiles = @(
    'AppIconChanger.exe',
    'AppIconChanger-SelfTest.exe',
    'Change-App-Icon.exe',
    'Patch-Exe-Icon.exe',
    'AppIconChanger-Diagnostics.exe',
    'AppIconChanger-Updater.exe',
    'README_zh-CN.md',
    'VALIDATION_zh-CN.md'
)

$fileRows = New-Object System.Collections.Generic.List[string]
foreach ($fileName in $requiredFiles) {
    $path = Join-Path $PackageRoot $fileName
    $summary = Get-FileSummary -Path $path
    $status = if ($summary.Exists) { 'OK' } else { 'MISSING' }
    $fileRows.Add("| $fileName | $status | $($summary.Length) | $($summary.LastWriteTime) |")
}

$ps1Count = 0
if (Test-Path -LiteralPath $PackageRoot -PathType Container) {
    $ps1Count = @(Get-ChildItem -LiteralPath $PackageRoot -Recurse -Filter *.ps1 -ErrorAction SilentlyContinue).Count
}

$quickSelfTest = Invoke-ProcessForReport `
    -FilePath (Join-Path $PackageRoot 'AppIconChanger.exe') `
    -Arguments '-SelfTest' `
    -WorkingDirectory $PackageRoot

$fullSelfTest = $null
if (-not $SkipFullSelfTest) {
    $fullSelfTest = Invoke-ProcessForReport `
        -FilePath (Join-Path $PackageRoot 'AppIconChanger-SelfTest.exe') `
        -Arguments '' `
        -WorkingDirectory $PackageRoot
}

$lines = New-Object System.Collections.Generic.List[string]
$lines.Add('# AppIconChanger 内测记录')
$lines.Add('')
$lines.Add("生成时间：$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')")
$lines.Add('')
$lines.Add('## 环境')
$lines.Add('')
$lines.Add("- 电脑名：$env:COMPUTERNAME")
$lines.Add("- Windows：$(Get-OsInfo)")
$lines.Add("- 当前用户：$env:USERNAME")
$lines.Add("- 当前是否管理员：$(Test-IsAdmin)")
$lines.Add("- 当前 PowerShell：$((Get-Process -Id $PID).Path)")
$lines.Add("- 当前 PowerShell 版本：$($PSVersionTable.PSVersion)")
$lines.Add("- 进程位数：$([IntPtr]::Size * 8)-bit")
$lines.Add('')
$lines.Add('### PowerShell 7 / pwsh.exe')
$lines.Add('')
foreach ($row in Get-CommandVersions -CommandName 'pwsh.exe') {
    $lines.Add($row)
}
$lines.Add('')
$lines.Add('### Windows PowerShell / powershell.exe')
$lines.Add('')
foreach ($row in Get-CommandVersions -CommandName 'powershell.exe') {
    $lines.Add($row)
}
$lines.Add('')
$lines.Add('## 内测包')
$lines.Add('')
$lines.Add('- PackageRoot：`' + $PackageRoot + '`')
$lines.Add("- PackageRoot 存在：$($packageSummary.Exists)")
$lines.Add('- PackageZip：`' + $PackageZip + '`')
$lines.Add("- PackageZip 存在：$($zipSummary.Exists)")
$lines.Add("- PackageZip 大小：$($zipSummary.Length)")
$lines.Add("- PackageZip 修改时间：$($zipSummary.LastWriteTime)")
$lines.Add("- 包内 .ps1 数量：$ps1Count")
$lines.Add('')
$lines.Add('| 文件 | 状态 | 大小 | 修改时间 |')
$lines.Add('| --- | --- | ---: | --- |')
foreach ($row in $fileRows) {
    $lines.Add($row)
}
$lines.Add('')
$lines.Add('## 自动测试')
$lines.Add('')
$lines.Add('- `AppIconChanger.exe -SelfTest` 退出码：' + $quickSelfTest.ExitCode)
if ($fullSelfTest) {
    $lines.Add('- `AppIconChanger-SelfTest.exe` 退出码：' + $fullSelfTest.ExitCode)
}
else {
    $lines.Add('- `AppIconChanger-SelfTest.exe`：已跳过')
}
$lines.Add('')
Add-Block -Lines $lines -Title 'AppIconChanger.exe -SelfTest stdout' -Body $quickSelfTest.Stdout
Add-Block -Lines $lines -Title 'AppIconChanger.exe -SelfTest stderr' -Body $quickSelfTest.Stderr
if ($fullSelfTest) {
    Add-Block -Lines $lines -Title 'AppIconChanger-SelfTest.exe stdout' -Body $fullSelfTest.Stdout
    Add-Block -Lines $lines -Title 'AppIconChanger-SelfTest.exe stderr' -Body $fullSelfTest.Stderr
}
$lines.Add('## 手动测试记录')
$lines.Add('')
$lines.Add('| 项目 | 结果 | 备注 |')
$lines.Add('| --- | --- | --- |')
$lines.Add('| Defender / SmartScreen | 未记录 | 是否拦截、是否需要“仍要运行” |')
$lines.Add('| 公共桌面 UAC 取消 | 未记录 | 取消后是否停止修改 |')
$lines.Add('| 基础 .lnk | 未记录 | 桌面图标是否稳定 |')
$lines.Add('| 小黑课堂 | 未记录 | 是否识别 EXAM.ICO，任务栏是否可解释 |')
$lines.Add('| iKuuuVPN | 未记录 | 桌面/任务栏/托盘表现 |')
$lines.Add('| 绿色软件 | 未记录 | 不在 Program Files 的普通 EXE |')
$lines.Add('| Program Files 软件 | 未记录 | 是否需要管理员权限 |')
$lines.Add('| 回滚最近备份 | 未记录 | EXE、快捷方式、运行时资产是否恢复 |')
$lines.Add('| 诊断导出 | 未记录 | 诊断文本路径 |')
$lines.Add('')
$lines.Add('## 失败附件')
$lines.Add('')
$lines.Add('- 截图路径：')
$lines.Add('- 诊断文本路径：')
$lines.Add('- 复现步骤：')
$lines.Add('')
$lines.Add('## 初步结论')
$lines.Add('')
$lines.Add('- 通过 / 失败 / 待复测：')
$lines.Add('- 是否阻塞内测继续分发：')

$outputDirectory = Split-Path -Parent $OutputPath
if (-not [string]::IsNullOrWhiteSpace($outputDirectory)) {
    New-Item -ItemType Directory -Force -Path $outputDirectory | Out-Null
}

Set-Content -LiteralPath $OutputPath -Value $lines -Encoding UTF8
Write-Host "[OK] Inner test report created: $OutputPath"
