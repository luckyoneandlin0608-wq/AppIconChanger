param(
    [switch]$SelfIcon,
    [switch]$Worker,
    [string]$ImagePath,
    [string]$InstallDir,
    [string]$AppExePath,
    [int]$WaitForProcessId,
    [int]$WaitForLauncherProcessId,
    [int]$WaitForUpdaterProcessId,
    [switch]$Relaunch,
    [switch]$Quiet
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$ScriptRoot = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$PatchExeScript = Join-Path $ScriptRoot 'Patch-Exe-Icon.ps1'
$ToolVersion = '0.3.0-beta-validation'

function Write-Step {
    param([string]$Message)
    Write-Host "[UPDATE] $Message"
}

function Quote-Arg {
    param([string]$Value)
    if ($null -eq $Value) {
        return '""'
    }

    return '"' + ($Value -replace '"', '\"') + '"'
}

function Show-Message {
    param(
        [string]$Message,
        [string]$Title,
        [string]$Icon
    )

    if ($Quiet) {
        return
    }

    try {
        Add-Type -AssemblyName System.Windows.Forms | Out-Null
        [System.Windows.Forms.MessageBox]::Show($Message, $Title, 'OK', $Icon) | Out-Null
    }
    catch {
    }
}

function Resolve-FullPath {
    param([string]$Path)

    if ([string]::IsNullOrWhiteSpace($Path)) {
        return $null
    }

    return [System.IO.Path]::GetFullPath($Path.Trim().Trim('"'))
}

function Get-InstalledDirFromRegistry {
    $registryPath = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\AppIconChanger'
    try {
        if (Test-Path -LiteralPath $registryPath) {
            $value = (Get-ItemProperty -LiteralPath $registryPath -Name InstallLocation -ErrorAction Stop).InstallLocation
            if (-not [string]::IsNullOrWhiteSpace($value) -and (Test-Path -LiteralPath $value -PathType Container)) {
                return (Resolve-FullPath $value)
            }
        }
    }
    catch {
    }

    return $null
}

function Test-SamePath {
    param(
        [string]$Left,
        [string]$Right
    )

    if ([string]::IsNullOrWhiteSpace($Left) -or [string]::IsNullOrWhiteSpace($Right)) {
        return $false
    }

    $leftFull = (Resolve-FullPath $Left).TrimEnd('\')
    $rightFull = (Resolve-FullPath $Right).TrimEnd('\')
    return [string]::Equals($leftFull, $rightFull, [System.StringComparison]::OrdinalIgnoreCase)
}

function Confirm-InstallDirectory {
    param([string]$Candidate)

    $resolved = Resolve-FullPath $Candidate
    if ([string]::IsNullOrWhiteSpace($resolved) -or -not (Test-Path -LiteralPath $resolved -PathType Container)) {
        throw "安装目录不存在：$Candidate"
    }

    $leaf = Split-Path -Leaf $resolved
    if ($leaf -ine 'AppIconChanger') {
        throw "拒绝修改非 AppIconChanger 安装目录：$resolved"
    }

    if (-not (Test-Path -LiteralPath (Join-Path $resolved 'AppIconChanger.exe') -PathType Leaf)) {
        throw "安装目录中找不到 AppIconChanger.exe：$resolved"
    }

    $registeredDir = Get-InstalledDirFromRegistry
    if ($registeredDir -and -not (Test-SamePath -Left $resolved -Right $registeredDir)) {
        throw "拒绝修改非当前注册安装目录：$resolved`r`n当前注册安装目录：$registeredDir"
    }

    return $resolved
}

function Resolve-InstallDirectory {
    $candidate = Resolve-FullPath $InstallDir
    if ($candidate -and (Test-Path -LiteralPath $candidate -PathType Container)) {
        return (Confirm-InstallDirectory -Candidate $candidate)
    }

    $candidateExe = Resolve-FullPath $AppExePath
    if ($candidateExe -and (Test-Path -LiteralPath $candidateExe -PathType Leaf)) {
        return (Confirm-InstallDirectory -Candidate (Split-Path -Parent $candidateExe))
    }

    $launcherExe = Resolve-FullPath $env:APPICONCHANGER_LAUNCHER_EXE
    if ($launcherExe -and (Test-Path -LiteralPath $launcherExe -PathType Leaf)) {
        $launcherDir = Split-Path -Parent $launcherExe
        if (Test-Path -LiteralPath (Join-Path $launcherDir 'AppIconChanger.exe') -PathType Leaf) {
            return (Confirm-InstallDirectory -Candidate $launcherDir)
        }
    }

    $registeredDir = Get-InstalledDirFromRegistry
    if ($registeredDir) {
        return (Confirm-InstallDirectory -Candidate $registeredDir)
    }

    if (Test-Path -LiteralPath (Join-Path $ScriptRoot 'AppIconChanger.exe') -PathType Leaf) {
        return (Confirm-InstallDirectory -Candidate $ScriptRoot)
    }

    throw '无法定位 AppIconChanger 安装目录。请先安装 EXE 版，再使用“更换本工具图标”。'
}

function Test-RealIco {
    param([string]$Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        return $false
    }

    [byte[]]$bytes = [System.IO.File]::ReadAllBytes($Path)
    return ($bytes.Length -ge 4 -and $bytes[0] -eq 0 -and $bytes[1] -eq 0 -and $bytes[2] -eq 1 -and $bytes[3] -eq 0)
}

function Resolve-ImagePath {
    $candidate = Resolve-FullPath $ImagePath
    if (-not $candidate -or -not (Test-Path -LiteralPath $candidate -PathType Leaf)) {
        throw '请先选择要作为本工具图标的图片或 ICO。'
    }

    $extension = [System.IO.Path]::GetExtension($candidate).ToLowerInvariant()
    $supported = @('.png', '.jpg', '.jpeg', '.bmp', '.gif', '.tif', '.tiff', '.ico', '.webp')
    if ($extension -notin $supported) {
        throw "不支持的图片格式：$extension"
    }

    if ($extension -eq '.ico' -and -not (Test-RealIco -Path $candidate)) {
        throw '这个文件扩展名是 .ico，但不是有效 Windows ICO 文件。请使用真实 ICO 或 PNG/JPG。'
    }

    return $candidate
}

function Get-CurrentLauncherExe {
    $launcherExe = Resolve-FullPath $env:APPICONCHANGER_LAUNCHER_EXE
    if ($launcherExe -and (Test-Path -LiteralPath $launcherExe -PathType Leaf) -and
        [System.IO.Path]::GetExtension($launcherExe).Equals('.exe', [System.StringComparison]::OrdinalIgnoreCase)) {
        return $launcherExe
    }

    return $null
}

function Join-ArgumentList {
    param([string[]]$Arguments)

    $parts = New-Object System.Collections.Generic.List[string]
    foreach ($argument in @($Arguments)) {
        $parts.Add((Quote-Arg $argument))
    }

    return ($parts -join ' ')
}

function Start-WorkerCopyIfNeeded {
    if ($Worker) {
        return $false
    }

    $currentLauncher = Get-CurrentLauncherExe
    if (-not $currentLauncher) {
        return $false
    }

    $tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("AppIconChanger-SelfIconUpdater-" + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force -Path $tempRoot | Out-Null
    $workerExe = Join-Path $tempRoot 'AppIconChanger-Updater-Worker.exe'
    Copy-Item -LiteralPath $currentLauncher -Destination $workerExe -Force

    $arguments = @(
        '-SelfIcon',
        '-Worker',
        '-ImagePath', (Resolve-ImagePath),
        '-InstallDir', (Resolve-InstallDirectory)
    )

    $currentUpdaterPid = 0
    if ([int]::TryParse($env:APPICONCHANGER_LAUNCHER_PID, [ref]$currentUpdaterPid) -and $currentUpdaterPid -gt 0) {
        $arguments += @('-WaitForUpdaterProcessId', [string]$currentUpdaterPid)
    }

    if ($WaitForProcessId -gt 0) {
        $arguments += @('-WaitForProcessId', [string]$WaitForProcessId)
    }
    if ($WaitForLauncherProcessId -gt 0) {
        $arguments += @('-WaitForLauncherProcessId', [string]$WaitForLauncherProcessId)
    }
    if ($Relaunch) {
        $arguments += '-Relaunch'
    }
    if ($Quiet) {
        $arguments += '-Quiet'
    }

    Write-Step "Starting worker copy: $workerExe"
    Start-Process -FilePath $workerExe -ArgumentList (Join-ArgumentList -Arguments $arguments) -WindowStyle Hidden | Out-Null
    return $true
}

function Wait-ForProcessExit {
    param(
        [int]$ProcessId,
        [string]$Name,
        [int]$TimeoutSeconds = 45
    )

    if ($ProcessId -le 0 -or $ProcessId -eq $PID) {
        return
    }

    $process = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
    if (-not $process) {
        return
    }

    Write-Step "Waiting for $Name to exit: PID $ProcessId"
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    while ([DateTime]::UtcNow -lt $deadline) {
        $process = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
        if (-not $process) {
            return
        }

        Start-Sleep -Milliseconds 250
    }

    throw "$Name 仍在运行，无法安全替换图标资源。请关闭 AppIconChanger 后重试。"
}

function Invoke-ChildPowerShell {
    param([string[]]$Arguments)

    $hostPath = (Get-Process -Id $PID).Path
    $argumentText = '-NoProfile -ExecutionPolicy Bypass'
    foreach ($argument in @($Arguments)) {
        $argumentText += ' ' + (Quote-Arg $argument)
    }

    $startInfo = New-Object System.Diagnostics.ProcessStartInfo
    $startInfo.FileName = $hostPath
    $startInfo.Arguments = $argumentText
    $startInfo.WorkingDirectory = $ScriptRoot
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

    $combined = ($stdout + "`r`n" + $stderr).Trim()
    if ($process.ExitCode -ne 0) {
        throw "子命令失败，退出码 $($process.ExitCode)。`r`n$combined"
    }

    return $combined
}

function Invoke-ExeIconPatch {
    param(
        [string]$TargetExe,
        [string]$SourceImage,
        [string]$OutputIconPath
    )

    if (-not (Test-Path -LiteralPath $TargetExe -PathType Leaf)) {
        return $null
    }

    $arguments = @(
        '-File', $PatchExeScript,
        $TargetExe,
        $SourceImage,
        '-NoDialogs',
        '-Force',
        '-NoRefresh'
    )

    if (-not [string]::IsNullOrWhiteSpace($OutputIconPath)) {
        $arguments += @('-OutputIconPath', $OutputIconPath)
    }

    Write-Step "Patching icon resource: $TargetExe"
    return (Invoke-ChildPowerShell -Arguments $arguments)
}

function Get-SelfIconTargets {
    param([string]$Directory)

    $targetNames = @(
        'AppIconChanger.exe',
        'AppIconChanger-SelfTest.exe',
        'AppIconChanger-Diagnostics.exe',
        'Change-App-Icon.exe',
        'Patch-Exe-Icon.exe',
        'AppIconChanger-Updater.exe',
        'Uninstall-AppIconChanger.exe'
    )

    $targets = foreach ($name in $targetNames) {
        $path = Join-Path $Directory $name
        if (Test-Path -LiteralPath $path -PathType Leaf) {
            $path
        }
    }

    return @($targets)
}

function Save-SelfIconBackup {
    param(
        [string]$Directory,
        [string[]]$Targets,
        [string]$SourceImage
    )

    $backupRoot = Join-Path $Directory 'AppIconChanger_SelfIconBackups'
    $backupFolder = Join-Path $backupRoot (Get-Date -Format 'yyyyMMdd-HHmmss')
    New-Item -ItemType Directory -Force -Path $backupFolder | Out-Null

    foreach ($target in @($Targets)) {
        Copy-Item -LiteralPath $target -Destination (Join-Path $backupFolder ([System.IO.Path]::GetFileName($target))) -Force
    }

    @(
        'AppIconChanger self icon backup'
        "Created: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
        "Tool version: $ToolVersion"
        "Install dir: $Directory"
        "Source image: $SourceImage"
        'Targets:'
    ) + (@($Targets) | ForEach-Object { "- $_" }) | Set-Content -LiteralPath (Join-Path $backupFolder 'backup-info.txt') -Encoding UTF8

    return $backupFolder
}

function Set-Shortcut {
    param(
        [string]$ShortcutPath,
        [string]$TargetPath,
        [string]$WorkingDirectory,
        [string]$Description,
        [string]$Arguments
    )

    $parent = Split-Path -Parent $ShortcutPath
    if ($parent) {
        New-Item -ItemType Directory -Force -Path $parent | Out-Null
    }

    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($ShortcutPath)
    $shortcut.TargetPath = $TargetPath
    $shortcut.Arguments = if ($Arguments) { $Arguments } else { '' }
    $shortcut.WorkingDirectory = $WorkingDirectory
    $shortcut.Description = $Description
    $shortcut.IconLocation = "$TargetPath,0"
    $shortcut.Save()
}

function Repair-AppShortcuts {
    param([string]$Directory)

    $desktop = [Environment]::GetFolderPath('DesktopDirectory')
    if (-not [string]::IsNullOrWhiteSpace($desktop)) {
        Set-Shortcut `
            -ShortcutPath (Join-Path $desktop 'App Icon Changer.lnk') `
            -TargetPath (Join-Path $Directory 'AppIconChanger.exe') `
            -WorkingDirectory $Directory `
            -Description '更换 Windows 应用图标' `
            -Arguments ''
    }

    $programs = [Environment]::GetFolderPath('Programs')
    if (-not [string]::IsNullOrWhiteSpace($programs)) {
        $folder = Join-Path $programs 'App Icon Changer'
        Set-Shortcut `
            -ShortcutPath (Join-Path $folder 'App Icon Changer.lnk') `
            -TargetPath (Join-Path $Directory 'AppIconChanger.exe') `
            -WorkingDirectory $Directory `
            -Description '更换 Windows 应用图标' `
            -Arguments ''

        if (Test-Path -LiteralPath (Join-Path $Directory 'AppIconChanger-SelfTest.exe') -PathType Leaf) {
            Set-Shortcut `
                -ShortcutPath (Join-Path $folder 'Run Self Test.lnk') `
                -TargetPath (Join-Path $Directory 'AppIconChanger-SelfTest.exe') `
                -WorkingDirectory $Directory `
                -Description '运行 App Icon Changer 自检' `
                -Arguments ''
        }

        if (Test-Path -LiteralPath (Join-Path $Directory 'Uninstall-AppIconChanger.exe') -PathType Leaf) {
            Set-Shortcut `
                -ShortcutPath (Join-Path $folder 'Uninstall App Icon Changer.lnk') `
                -TargetPath (Join-Path $Directory 'Uninstall-AppIconChanger.exe') `
                -WorkingDirectory $Directory `
                -Description '卸载 App Icon Changer' `
                -Arguments '/uninstall'
        }
    }
}

function Refresh-ShellIconCache {
    try {
        if (-not ('AppIconChanger.ShellNotify' -as [type])) {
            Add-Type @'
using System;
using System.Runtime.InteropServices;

namespace AppIconChanger {
    public static class ShellNotify {
        [DllImport("shell32.dll")]
        public static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);
    }
}
'@
        }

        [AppIconChanger.ShellNotify]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)
    }
    catch {
    }

    $ie4uinit = Join-Path $env:windir 'System32\ie4uinit.exe'
    if (Test-Path -LiteralPath $ie4uinit -PathType Leaf) {
        Start-Process -FilePath $ie4uinit -ArgumentList '-show' -WindowStyle Hidden -Wait -ErrorAction SilentlyContinue | Out-Null
    }
}

function Start-DelayedWorkerCleanup {
    $launcherExe = Get-CurrentLauncherExe
    if (-not $launcherExe) {
        return
    }

    $folder = Split-Path -Parent $launcherExe
    $name = Split-Path -Leaf $folder
    if ($name -notlike 'AppIconChanger-SelfIconUpdater-*') {
        return
    }

    $command = '/c timeout /t 2 /nobreak >nul & rmdir /s /q ' + (Quote-Arg $folder)
    Start-Process -FilePath 'cmd.exe' -ArgumentList $command -WindowStyle Hidden | Out-Null
}

function Invoke-SelfIconWorker {
    if (-not (Test-Path -LiteralPath $PatchExeScript -PathType Leaf)) {
        throw "缺少核心脚本：$PatchExeScript"
    }

    $resolvedImage = Resolve-ImagePath
    $resolvedInstallDir = Resolve-InstallDirectory
    $appExe = Join-Path $resolvedInstallDir 'AppIconChanger.exe'
    if (-not (Test-Path -LiteralPath $appExe -PathType Leaf)) {
        throw "安装目录中找不到 AppIconChanger.exe：$resolvedInstallDir"
    }

    Wait-ForProcessExit -ProcessId $WaitForProcessId -Name 'GUI PowerShell'
    Wait-ForProcessExit -ProcessId $WaitForLauncherProcessId -Name 'AppIconChanger.exe'
    Wait-ForProcessExit -ProcessId $WaitForUpdaterProcessId -Name 'AppIconChanger-Updater.exe'

    $targets = @(Get-SelfIconTargets -Directory $resolvedInstallDir)
    if ($targets.Count -eq 0) {
        throw "没有找到可更新的 AppIconChanger EXE：$resolvedInstallDir"
    }

    $backupFolder = Save-SelfIconBackup -Directory $resolvedInstallDir -Targets $targets -SourceImage $resolvedImage
    Write-Step "Backup: $backupFolder"

    $resourceFolder = Join-Path $resolvedInstallDir 'Resources'
    New-Item -ItemType Directory -Force -Path $resourceFolder | Out-Null
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $convertedIconPath = Join-Path $resourceFolder "ProductIcon-$stamp.ico"
    $stableIconPath = Join-Path $resourceFolder 'ProductIcon.ico'

    $firstTarget = $targets | Where-Object { [System.IO.Path]::GetFileName($_) -ieq 'AppIconChanger.exe' } | Select-Object -First 1
    if (-not $firstTarget) {
        $firstTarget = $targets[0]
    }

    $null = Invoke-ExeIconPatch -TargetExe $firstTarget -SourceImage $resolvedImage -OutputIconPath $convertedIconPath
    Copy-Item -LiteralPath $convertedIconPath -Destination $stableIconPath -Force

    foreach ($target in @($targets | Where-Object { $_ -ine $firstTarget })) {
        $null = Invoke-ExeIconPatch -TargetExe $target -SourceImage $stableIconPath -OutputIconPath $null
    }

    Repair-AppShortcuts -Directory $resolvedInstallDir
    Refresh-ShellIconCache

    if ($Relaunch) {
        Start-Process -FilePath $appExe -WorkingDirectory $resolvedInstallDir | Out-Null
    }

    Show-Message -Title 'App Icon Changer / 应用图标更换器' -Icon 'Information' -Message "本工具图标已更新。`r`n`r`nThis tool icon has been updated.`r`n`r`n备份位置 / Backup folder：`r`n$backupFolder`r`n`r`n如果桌面仍显示旧图标，刷新桌面或重启资源管理器。`r`nIf the desktop still shows the old icon, refresh the desktop or restart Explorer."
    Start-DelayedWorkerCleanup
}

try {
    if (-not $SelfIcon) {
        throw 'Updater 当前只支持 -SelfIcon。'
    }

    if (Start-WorkerCopyIfNeeded) {
        exit 0
    }

    Invoke-SelfIconWorker
    exit 0
}
catch {
    $message = $_.Exception.Message
    Write-Host "[ERROR] $message"
    Show-Message -Title 'App Icon Changer Updater' -Icon 'Error' -Message $message
    exit 1
}
