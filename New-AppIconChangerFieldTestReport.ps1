param(
    [string]$PackageRoot,
    [string]$PackageZip,
    [string]$InstallerPath,
    [string]$OutputRoot,
    [string]$TesterName,
    [string]$DeviceLabel
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$ScriptRoot = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$BuildsRoot = Join-Path $ScriptRoot 'Builds'
$Desktop = [Environment]::GetFolderPath('Desktop')
if ([string]::IsNullOrWhiteSpace($Desktop)) {
    $Desktop = $ScriptRoot
}
if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
    $OutputRoot = Join-Path $BuildsRoot 'FieldTests'
}
if ([string]::IsNullOrWhiteSpace($DeviceLabel)) {
    $DeviceLabel = $env:COMPUTERNAME
}
if ([string]::IsNullOrWhiteSpace($TesterName)) {
    $TesterName = $env:USERNAME
}

function Resolve-LatestDirectory {
    param([string]$Filter)

    $directory = Get-ChildItem -LiteralPath $BuildsRoot -Directory -Filter $Filter -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1
    if ($directory) {
        return $directory.FullName
    }
    return ''
}

if ([string]::IsNullOrWhiteSpace($PackageRoot)) {
    $PackageRoot = Resolve-LatestDirectory -Filter 'AppIconChanger-Exe-*'
    if ([string]::IsNullOrWhiteSpace($PackageRoot)) {
        $PackageRoot = Join-Path $Desktop 'AppIconChanger-Exe-20260611-145018'
    }
}
if ([string]::IsNullOrWhiteSpace($PackageZip)) {
    $PackageZip = "$PackageRoot.zip"
}
if ([string]::IsNullOrWhiteSpace($InstallerPath)) {
    $latestInstallerRoot = Resolve-LatestDirectory -Filter 'AppIconChanger-Installer-*'
    if (-not [string]::IsNullOrWhiteSpace($latestInstallerRoot)) {
        $candidateInstaller = Join-Path $latestInstallerRoot 'AppIconChangerSetup.exe'
        if (Test-Path -LiteralPath $candidateInstaller -PathType Leaf) {
            $InstallerPath = $candidateInstaller
        }
    }
}

function Test-IsAdmin {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-OsInfo {
    try {
        $os = Get-CimInstance Win32_OperatingSystem -ErrorAction Stop
        return [pscustomobject]@{
            Caption = $os.Caption
            Version = $os.Version
            BuildNumber = $os.BuildNumber
            Architecture = $os.OSArchitecture
        }
    }
    catch {
        return [pscustomobject]@{
            Caption = [System.Environment]::OSVersion.VersionString
            Version = [System.Environment]::OSVersion.Version.ToString()
            BuildNumber = [System.Environment]::OSVersion.Version.Build
            Architecture = if ([Environment]::Is64BitOperatingSystem) { '64-bit' } else { '32-bit' }
        }
    }
}

function Get-CommandInfoRows {
    param([string]$CommandName)

    $rows = New-Object System.Collections.Generic.List[object]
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

        $rows.Add([pscustomobject]@{
            Source = $source
            Version = $version
        }) | Out-Null
    }

    if ($rows.Count -eq 0) {
        $rows.Add([pscustomobject]@{
            Source = '<not found>'
            Version = '<not found>'
        }) | Out-Null
    }

    return @($rows.ToArray())
}

function Get-FileSummary {
    param([string]$Path)

    if ([string]::IsNullOrWhiteSpace($Path) -or -not (Test-Path -LiteralPath $Path)) {
        return [pscustomobject]@{
            Path = $Path
            Exists = $false
            Kind = '<missing>'
            Length = $null
            LastWriteTime = $null
            Sha256 = $null
        }
    }

    $item = Get-Item -LiteralPath $Path
    $hash = $null
    if (-not $item.PSIsContainer) {
        try {
            $hash = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
        }
        catch {
            $hash = '<hash failed>'
        }
    }

    return [pscustomobject]@{
        Path = $item.FullName
        Exists = $true
        Kind = if ($item.PSIsContainer) { 'directory' } else { 'file' }
        Length = if ($item.PSIsContainer) { $null } else { $item.Length }
        LastWriteTime = $item.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss')
        Sha256 = $hash
    }
}

function Get-PackageFileMatrix {
    param([string]$Root)

    $required = @(
        'AppIconChanger.exe',
        'AppIconChanger-SelfTest.exe',
        'Change-App-Icon.exe',
        'Patch-Exe-Icon.exe',
        'AppIconChanger-Diagnostics.exe',
        'AppIconChanger-IssuePackage.exe',
        'Resolve-AppIconChangerFailure.exe',
        'New-AppIconChangerRegressionCase.exe',
        'Test-AppIconChangerFieldEvidence.exe',
        'Merge-AppIconChangerFieldReports.exe',
        'Test-AppIconChangerReleaseReadiness.exe',
        'AppIconChanger-Updater.exe',
        'README_zh-CN.md',
        'VALIDATION_zh-CN.md',
        'KNOWN_LIMITATIONS.md',
        'Resources\ProductIcon.ico',
        'Resources\Fonts\OFL-MaoKenTangYuan.txt'
    )

    $rows = New-Object System.Collections.Generic.List[object]
    foreach ($name in $required) {
        $path = Join-Path $Root $name
        $summary = Get-FileSummary -Path $path
        $rows.Add([pscustomobject]@{
            Name = $name
            Exists = $summary.Exists
            Length = $summary.Length
            LastWriteTime = $summary.LastWriteTime
        }) | Out-Null
    }
    return @($rows.ToArray())
}

function Add-MarkdownTable {
    param(
        [System.Collections.Generic.List[string]]$Lines,
        [string[]]$Headers,
        [object[]]$Rows
    )

    $Lines.Add('| ' + ($Headers -join ' | ') + ' |')
    $Lines.Add('| ' + (($Headers | ForEach-Object { '---' }) -join ' | ') + ' |')
    foreach ($row in $Rows) {
        $values = foreach ($header in $Headers) {
            $value = $row.$header
            if ($null -eq $value -or [string]::IsNullOrWhiteSpace([string]$value)) {
                ''
            }
            else {
                ([string]$value).Replace('|', '\|').Replace("`r`n", '<br>').Replace("`n", '<br>')
            }
        }
        $Lines.Add('| ' + ($values -join ' | ') + ' |')
    }
    $Lines.Add('')
}

$osInfo = Get-OsInfo
$packageSummary = Get-FileSummary -Path $PackageRoot
$zipSummary = Get-FileSummary -Path $PackageZip
$installerSummary = Get-FileSummary -Path $InstallerPath
$packageFiles = Get-PackageFileMatrix -Root $PackageRoot
$ps1Count = if (Test-Path -LiteralPath $PackageRoot -PathType Container) {
    @(Get-ChildItem -LiteralPath $PackageRoot -Recurse -Filter *.ps1 -File -ErrorAction SilentlyContinue).Count
}
else {
    $null
}

$pwshRows = @(Get-CommandInfoRows -CommandName 'pwsh.exe')
$powershellRows = @(Get-CommandInfoRows -CommandName 'powershell.exe')
$hasPowerShell7 = @($pwshRows | Where-Object { $_.Source -ne '<not found>' }).Count -gt 0

$deviceMatrix = @(
    [pscustomobject]@{
        Device = '设备 1 / 本机'
        ComputerName = $env:COMPUTERNAME
        Windows = "$($osInfo.Caption) $($osInfo.Version) build $($osInfo.BuildNumber)"
        PowerShell7 = if ($hasPowerShell7) { '有 / Present' } else { '无 / Missing' }
        Permission = if (Test-IsAdmin) { '管理员 / Admin' } else { '普通用户 / Standard user' }
        SmartScreen = '待记录 / Pending'
        SelfTest = '待运行或填入报告 / Pending'
        InstallerSelfTest = '待运行或填入报告 / Pending'
        Result = '待定 / Pending'
        Evidence = '填入存在的本地绝对路径或 http/https 链接'
    },
    [pscustomobject]@{
        Device = '设备 2'
        ComputerName = ''
        Windows = ''
        PowerShell7 = ''
        Permission = ''
        SmartScreen = ''
        SelfTest = ''
        InstallerSelfTest = ''
        Result = ''
        Evidence = ''
    },
    [pscustomobject]@{
        Device = '设备 3'
        ComputerName = ''
        Windows = ''
        PowerShell7 = ''
        Permission = ''
        SmartScreen = ''
        SelfTest = ''
        InstallerSelfTest = ''
        Result = ''
        Evidence = ''
    }
)

$appMatrix = @(
    [pscustomobject]@{
        Type = '普通软件 / Normal shortcut'
        Example = '任意绿色软件或桌面 .lnk'
        ExpectedDetection = 'standard-lnk 或 standard-exe'
        RequiredChecks = '基础 .lnk；预检查；应用；刷新缓存；回滚最近'
        PassCriteria = '桌面图标稳定；删除工具包不影响图标；诊断可导出'
        Result = '待测 / Pending'
        Evidence = ''
    },
    [pscustomobject]@{
        Type = 'Flutter'
        Example = 'iKuuuVPN 或 Flutter-like 应用'
        ExpectedDetection = 'flutter 或 generic-assets'
        RequiredChecks = 'EXE 图标资源；运行时 icon*；刷新缓存；回滚选中'
        PassCriteria = '预检查列出运行时资产；任务栏/托盘行为可解释'
        Result = '待测 / Pending'
        Evidence = ''
    },
    [pscustomobject]@{
        Type = 'Electron / Squirrel'
        Example = 'Discord、飞书等 Update.exe --processStart'
        ExpectedDetection = 'squirrel 或 electron-*'
        RequiredChecks = '定位 app-* EXE；同步 app.ico；提示更新可能覆盖'
        PassCriteria = '不修改 Update.exe 宿主；回滚恢复备份'
        Result = '待测 / Pending'
        Evidence = ''
    },
    [pscustomobject]@{
        Type = 'Chrome / Edge PWA'
        Example = '浏览器安装的网页应用'
        ExpectedDetection = 'chrome-pwa 或 edge-pwa'
        RequiredChecks = '禁用浏览器 EXE；同步 Web Applications 图标源和 .md5'
        PassCriteria = '浏览器宿主不被修改；源图标可回滚'
        Result = '待测 / Pending'
        Evidence = ''
    },
    [pscustomobject]@{
        Type = 'WSL / system launcher'
        Example = 'OpenClaw、Ollama、wsl.exe 启动器'
        ExpectedDetection = 'wsl-ollama 或 system-launcher'
        RequiredChecks = '自动禁用 EXE 和运行时资产；只改快捷方式'
        PassCriteria = '不寻找 System32 EXE 备份；回滚只恢复 .lnk'
        Result = '待测 / Pending'
        Evidence = ''
    },
    [pscustomobject]@{
        Type = 'Program Files / protected app'
        Example = '安装在 Program Files 的普通应用'
        ExpectedDetection = 'standard-exe 或 generic-assets'
        RequiredChecks = '预检查显示可能需要管理员；UAC 取消不继续修改'
        PassCriteria = '无半成品修改；失败弹窗说明权限和下一步'
        Result = '待测 / Pending'
        Evidence = ''
    }
)

$dpiMatrix = @(
    [pscustomobject]@{
        Scale = '100%'
        RequiredChecks = '打开主界面；查看顶部标题、目标输入框、方案卡片、日志区；导出截图'
        PassCriteria = '中英双语文字无截断；按钮不重叠；日志区可滚动；截图可追溯'
        Result = '待测 / Pending'
        Evidence = ''
    },
    [pscustomobject]@{
        Scale = '125%'
        RequiredChecks = '打开主界面；执行预检查；查看识别结果和禁用原因；导出截图'
        PassCriteria = '识别结果完整显示；禁用项原因不被裁切；主按钮可点击'
        Result = '待测 / Pending'
        Evidence = ''
    },
    [pscustomobject]@{
        Scale = '150%'
        RequiredChecks = '打开主界面；切换增强/实验选项；查看回滚区域和日志区；导出截图'
        PassCriteria = '页面可滚动；卡片不互相覆盖；输入框和按钮仍可操作'
        Result = '待测 / Pending'
        Evidence = ''
    },
    [pscustomobject]@{
        Scale = '200%'
        RequiredChecks = '打开主界面；缩小窗口后滚动检查主要区域；导出截图'
        PassCriteria = '无关键文字被永久遮挡；可通过滚动访问主要操作；不出现控件重叠'
        Result = '待测 / Pending'
        Evidence = ''
    }
)

$report = [pscustomobject]@{
    Tool = 'AppIconChanger field test report'
    GeneratedAt = (Get-Date).ToString('o')
    TesterName = $TesterName
    DeviceLabel = $DeviceLabel
    Environment = [pscustomobject]@{
        ComputerName = $env:COMPUTERNAME
        UserName = $env:USERNAME
        IsAdmin = Test-IsAdmin
        OS = $osInfo
        CurrentPowerShellPath = (Get-Process -Id $PID).Path
        CurrentPowerShellVersion = $PSVersionTable.PSVersion.ToString()
        Is64BitProcess = [Environment]::Is64BitProcess
        Is64BitOperatingSystem = [Environment]::Is64BitOperatingSystem
        Pwsh = $pwshRows
        WindowsPowerShell = $powershellRows
    }
    EvidencePolicy = [pscustomobject]@{
        Required = 'Evidence fields must point to an existing local file/folder path or an http/https URL.'
        LocalPathExamples = @('C:\Path\To\AppIconChanger-SelfTest.json', 'C:\Path\To\DPI-150.png')
        UrlExample = 'https://example.com/shared-evidence'
        NarrativeOnlyAccepted = $false
    }
    Package = [pscustomobject]@{
        PackageRoot = $packageSummary
        PackageZip = $zipSummary
        Installer = $installerSummary
        PackagePs1Count = $ps1Count
        RequiredFiles = $packageFiles
    }
    DeviceMatrix = $deviceMatrix
    AppMatrix = $appMatrix
    DpiMatrix = $dpiMatrix
}

New-Item -ItemType Directory -Force -Path $OutputRoot | Out-Null
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$safeComputer = ($env:COMPUTERNAME -replace '[^A-Za-z0-9_.-]+', '-').Trim('-')
if ([string]::IsNullOrWhiteSpace($safeComputer)) {
    $safeComputer = 'Device'
}
$jsonPath = Join-Path $OutputRoot "AppIconChanger-FieldTest-$safeComputer-$stamp.json"
$mdPath = Join-Path $OutputRoot "AppIconChanger-FieldTest-$safeComputer-$stamp.md"

$lines = New-Object System.Collections.Generic.List[string]
$lines.Add('# AppIconChanger 跨设备 / 真实应用现场测试报告')
$lines.Add('')
$lines.Add("- 生成时间：$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')")
$lines.Add("- 测试者：$TesterName")
$lines.Add("- 设备标签：$DeviceLabel")
$lines.Add('')
$lines.Add('## 本机自动采集')
$lines.Add('')
$lines.Add("- 电脑名：$env:COMPUTERNAME")
$lines.Add("- Windows：$($osInfo.Caption) $($osInfo.Version) build $($osInfo.BuildNumber) $($osInfo.Architecture)")
$lines.Add("- 当前用户：$env:USERNAME")
$lines.Add("- 当前是否管理员：$(Test-IsAdmin)")
$lines.Add("- 当前 PowerShell：$((Get-Process -Id $PID).Path)")
$lines.Add("- 当前 PowerShell 版本：$($PSVersionTable.PSVersion)")
$lines.Add("- 64 位系统 / 64 位进程：$([Environment]::Is64BitOperatingSystem) / $([Environment]::Is64BitProcess)")
$lines.Add('')
$lines.Add('## 证据填写规则')
$lines.Add('')
$lines.Add('- `Evidence` 必须填写存在的本地文件/文件夹绝对路径，或 `http/https` 链接。')
$lines.Add('- 只写“已截图”“已测试”“见桌面”不会通过发布门禁。')
$lines.Add('- 推荐把 self-test JSON、诊断 TXT、问题包 ZIP、DPI 截图 PNG/JPG 的路径写进去。')
$lines.Add('')
$lines.Add('### PowerShell 7 / pwsh.exe')
$lines.Add('')
foreach ($row in $pwshRows) {
    $lines.Add('- `' + $row.Source + '` : ' + $row.Version)
}
$lines.Add('')
$lines.Add('### Windows PowerShell / powershell.exe')
$lines.Add('')
foreach ($row in $powershellRows) {
    $lines.Add('- `' + $row.Source + '` : ' + $row.Version)
}
$lines.Add('')
$lines.Add('## 待测包信息')
$lines.Add('')
$lines.Add('- PackageRoot：`' + $packageSummary.Path + '`')
$lines.Add("- PackageRoot 存在：$($packageSummary.Exists)")
$lines.Add('- PackageZip：`' + $zipSummary.Path + '`')
$lines.Add("- PackageZip 存在：$($zipSummary.Exists)")
$lines.Add('- PackageZip SHA256：`' + $zipSummary.Sha256 + '`')
$lines.Add('- Installer：`' + $installerSummary.Path + '`')
$lines.Add("- Installer 存在：$($installerSummary.Exists)")
$lines.Add('- Installer SHA256：`' + $installerSummary.Sha256 + '`')
$lines.Add("- 包内 .ps1 数量：$ps1Count")
$lines.Add('')
$lines.Add('### 包内关键文件')
$lines.Add('')
Add-MarkdownTable -Lines $lines -Headers @('Name', 'Exists', 'Length', 'LastWriteTime') -Rows $packageFiles
$lines.Add('## 推荐执行命令')
$lines.Add('')
$lines.Add('```powershell')
$lines.Add('& ".\AppIconChanger.exe" -SelfTest')
$lines.Add('& ".\AppIconChanger-SelfTest.exe" -ReportPath "$env:TEMP\AppIconChanger-SelfTest.json"')
if ($installerSummary.Exists) {
    $lines.Add('& "' + $installerSummary.Path + '" /quiet /dir="$env:TEMP\AppIconChanger-InstallTest"')
}
$lines.Add('```')
$lines.Add('')
$lines.Add('## 三台设备验收矩阵')
$lines.Add('')
Add-MarkdownTable -Lines $lines -Headers @('Device', 'ComputerName', 'Windows', 'PowerShell7', 'Permission', 'SmartScreen', 'SelfTest', 'InstallerSelfTest', 'Result', 'Evidence') -Rows $deviceMatrix
$lines.Add('## 六类真实应用测试矩阵')
$lines.Add('')
Add-MarkdownTable -Lines $lines -Headers @('Type', 'Example', 'ExpectedDetection', 'RequiredChecks', 'PassCriteria', 'Result', 'Evidence') -Rows $appMatrix
$lines.Add('## DPI / 布局截图验收矩阵')
$lines.Add('')
Add-MarkdownTable -Lines $lines -Headers @('Scale', 'RequiredChecks', 'PassCriteria', 'Result', 'Evidence') -Rows $dpiMatrix
$lines.Add('## 失败记录规则')
$lines.Add('')
$lines.Add('- 失败时先导出诊断信息和问题包，再截图。')
$lines.Add('- 记录应用类型、预检查输出、失败弹窗、是否需要管理员权限、是否有备份目录。')
$lines.Add('- 不把用户图片、EXE、快捷方式或私有应用数据复制进报告；只记录路径和摘要。')
$lines.Add('- 如果是任务栏旧图，记录是否取消固定后重新固定、重启 Explorer 或重新登录后恢复。')
$lines.Add('- 如果是 UWP / MSIX / Store 应用，记录诊断结论即可，不要求强行修改成功。')
$lines.Add('')
$lines.Add('## 最终结论')
$lines.Add('')
$lines.Add('- 是否达到 3 台设备启动通过：待填写')
$lines.Add('- 是否达到 6 类真实应用覆盖：待填写')
$lines.Add('- 是否达到 100/125/150/200% DPI 布局截图验收：待填写')
$lines.Add('- 是否发现误删或误改非目标文件：待填写')
$lines.Add('- 是否允许进入下一轮分发：待填写')

$report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $jsonPath -Encoding UTF8
Set-Content -LiteralPath $mdPath -Value $lines -Encoding UTF8

Write-Host "[OK] Field test Markdown report: $mdPath"
Write-Host "[OK] Field test JSON report: $jsonPath"
