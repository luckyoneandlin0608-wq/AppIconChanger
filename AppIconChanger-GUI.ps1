param(
    [switch]$SelfTest,
    [string]$InitialShortcutPath,
    [string]$InitialShortcutImagePath,
    [string]$InitialExePath,
    [string]$InitialExeImagePath,
    [string]$InitialRollbackPath,
    [switch]$AutoApplyShortcut,
    [switch]$AutoPatchExe,
    [switch]$AutoRollback
)

$ErrorActionPreference = 'Stop'

$ToolVersion = '0.3.0-beta-validation'
$ScriptRoot = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$GuiScriptPath = if ($PSCommandPath) { $PSCommandPath } else { $MyInvocation.MyCommand.Path }
$ChangeShortcutScript = Join-Path $ScriptRoot 'Change-App-Icon.ps1'
$PatchExeScript = Join-Path $ScriptRoot 'Patch-Exe-Icon.ps1'
$DiagnosticsScript = Join-Path $ScriptRoot 'AppIconChanger-Diagnostics.ps1'
$UpdaterScript = Join-Path $ScriptRoot 'AppIconChanger-Updater.ps1'
$AppUserModelId = 'AppIconChanger.App'
$LocalAppData = [Environment]::GetFolderPath('LocalApplicationData')
if ([string]::IsNullOrWhiteSpace($LocalAppData)) {
    $LocalAppData = $ScriptRoot
}
$IconStore = Join-Path $LocalAppData 'AppIconChanger\Icons'

$Xaml = @'
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="App Icon Changer / 应用图标更换器" Height="740" Width="980"
        MinHeight="680" MinWidth="900"
        WindowStartupLocation="CenterScreen"
        Background="#F7F7F7"
        FontFamily="Microsoft YaHei UI">
  <Window.Resources>
    <Style TargetType="TextBox">
      <Setter Property="Margin" Value="0,6,8,10"/>
      <Setter Property="Padding" Value="8,5"/>
      <Setter Property="VerticalContentAlignment" Value="Center"/>
    </Style>
    <Style TargetType="Button">
      <Setter Property="Margin" Value="0,6,0,10"/>
      <Setter Property="Padding" Value="14,6"/>
      <Setter Property="MinHeight" Value="30"/>
    </Style>
    <Style TargetType="TextBlock">
      <Setter Property="TextWrapping" Value="Wrap"/>
    </Style>
  </Window.Resources>

  <Grid Margin="18">
    <Grid.RowDefinitions>
      <RowDefinition Height="Auto"/>
      <RowDefinition Height="*"/>
      <RowDefinition Height="125"/>
      <RowDefinition Height="Auto"/>
    </Grid.RowDefinitions>

    <StackPanel Grid.Row="0" Margin="0,0,0,12">
      <TextBlock Text="App Icon Changer / 应用图标更换器" FontSize="22" FontWeight="SemiBold"/>
      <TextBlock Text="更换 Windows 快捷方式图标；高级模式可同步修复桌面、任务栏和运行时图标。/ Change Windows shortcut icons; enhanced mode can sync desktop, taskbar and runtime icons. 支持直接拖入快捷方式、EXE 或图片。/ Drag in shortcuts, EXE files or images." Foreground="#555" Margin="0,4,0,0"/>
    </StackPanel>

    <ScrollViewer Grid.Row="1" VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Disabled">
      <Grid Margin="4,0,4,0">
        <Grid.RowDefinitions>
          <RowDefinition Height="Auto"/>
          <RowDefinition Height="Auto"/>
          <RowDefinition Height="Auto"/>
          <RowDefinition Height="Auto"/>
          <RowDefinition Height="Auto"/>
          <RowDefinition Height="*"/>
        </Grid.RowDefinitions>

        <Border Grid.Row="0" Background="#FFFFFF" BorderBrush="#D0D0D0" BorderThickness="1" Padding="12" Margin="0,0,0,12">
          <TextBlock Foreground="#444"
                     Text="基础功能只修改快捷方式图标。/ Basic mode only changes shortcut icons. 勾选增强项后，会自动同步 EXE 图标资源、运行时图标资产和图标缓存。/ Enhanced options sync EXE resources, runtime icon assets and icon cache. 建议优先拖入桌面快捷方式。/ Drag a desktop shortcut first."/>
        </Border>

        <StackPanel Grid.Row="1">
          <TextBlock Text="快捷方式 .lnk 或程序 EXE / Shortcut .lnk or program EXE"/>
          <Grid>
            <Grid.ColumnDefinitions>
              <ColumnDefinition Width="*"/>
              <ColumnDefinition Width="Auto"/>
            </Grid.ColumnDefinitions>
            <TextBox x:Name="ShortcutBox" Grid.Column="0"/>
            <Button x:Name="BrowseShortcutButton" Grid.Column="1" Content="浏览 / Browse"/>
          </Grid>
        </StackPanel>

        <StackPanel Grid.Row="2">
          <TextBlock Text="图片或 ICO / Image or ICO"/>
          <Grid>
            <Grid.ColumnDefinitions>
              <ColumnDefinition Width="*"/>
              <ColumnDefinition Width="Auto"/>
            </Grid.ColumnDefinitions>
            <TextBox x:Name="ShortcutImageBox" Grid.Column="0"/>
            <Button x:Name="BrowseShortcutImageButton" Grid.Column="1" Content="浏览 / Browse"/>
          </Grid>
        </StackPanel>

        <Border Grid.Row="3" Background="#FDFDFD" BorderBrush="#D8D8D8" BorderThickness="1" Padding="10" Margin="0,4,0,8">
          <StackPanel>
            <DockPanel>
              <TextBlock DockPanel.Dock="Left" Text="增强选项 / Enhanced options" FontWeight="SemiBold" Margin="0,0,12,0"/>
              <CheckBox x:Name="SelectAllEnhancementsCheckBox" Content="一键全选 / Select all" HorizontalAlignment="Left"/>
            </DockPanel>
            <UniformGrid Columns="2" Margin="0,8,0,0">
              <CheckBox x:Name="PatchExeResourceCheckBox" Content="同步 EXE 图标资源（任务栏 / Alt+Tab） / Sync EXE icon resource" Margin="0,4,16,4"/>
              <CheckBox x:Name="PatchRuntimeAssetsCheckBox" Content="同步运行时图标资产（托盘 / 小任务框） / Sync runtime icon assets" Margin="0,4,16,4"/>
              <CheckBox x:Name="RefreshIconCacheCheckBox" Content="刷新 Windows 图标缓存（增强必选） / Refresh Windows icon cache (required)" IsChecked="True" Margin="0,4,16,4"/>
            </UniformGrid>
          </StackPanel>
        </Border>

        <WrapPanel Grid.Row="4">
          <Button x:Name="PrecheckButton" Content="预检查 / Plan" Width="130" Margin="0,8,10,0"/>
          <Button x:Name="ApplyShortcutButton" Content="应用方案 / Apply" Width="150" Margin="0,8,10,0"/>
          <Button x:Name="RollbackButton" Content="回滚最近 / Restore latest" Width="190" Margin="0,8,10,0"/>
          <Button x:Name="ExportDiagnosticsButton" Content="导出诊断 / Diagnostics" Width="190" Margin="0,8,10,0"/>
          <Button x:Name="SelfIconButton" Content="本工具图标 / Self icon" Width="180" Margin="0,8,10,0"/>
          <Button x:Name="OpenExeFolderButton" Content="打开 EXE 文件夹 / Open EXE folder" Width="240" Margin="0,8,10,0"/>
          <Button x:Name="OpenIconFolderButton" Content="打开 Icons 文件夹 / Open Icons" Width="220" Margin="0,8,0,0"/>
        </WrapPanel>

        <Expander x:Name="RollbackOptionsExpander" Grid.Row="5" Header="备份管理：选择旧备份（可选） / Backup manager: select an old backup (optional)" Margin="0,8,0,0" IsExpanded="False">
          <StackPanel Margin="0,8,0,0">
            <WrapPanel>
              <Button x:Name="RefreshBackupsButton" Content="刷新列表 / Refresh" Width="150" Margin="0,0,10,6"/>
              <Button x:Name="RollbackSelectedButton" Content="回滚选中 / Restore selected" Width="210" Margin="0,0,10,6"/>
            </WrapPanel>
            <ListBox x:Name="BackupListBox" Height="110" Margin="0,0,0,8"/>
            <TextBlock Text="列表显示最近备份；如果列表为空，可使用下面的手动选择入口。/ The list shows recent backups. If it is empty, use the manual picker below." Foreground="#666" Margin="0,0,0,6"/>
            <Grid>
              <Grid.ColumnDefinitions>
                <ColumnDefinition Width="*"/>
                <ColumnDefinition Width="Auto"/>
              </Grid.ColumnDefinitions>
              <TextBox x:Name="RollbackSourceBox" Grid.Column="0"/>
              <Button x:Name="BrowseRollbackSourceButton" Grid.Column="1" Content="浏览 / Browse"/>
            </Grid>
            <TextBlock Text="也可手动选择备份 EXE、backup-info.txt 或备份文件夹。/ You can also select a backup EXE, backup-info.txt or backup folder manually." Foreground="#666" Margin="0,-4,0,4"/>
          </StackPanel>
        </Expander>
      </Grid>
    </ScrollViewer>

    <DockPanel Grid.Row="2" Margin="0,12,0,0">
      <TextBlock DockPanel.Dock="Top" Text="日志 / Log" FontWeight="SemiBold" Margin="0,0,0,4"/>
      <TextBox x:Name="LogBox" IsReadOnly="True" TextWrapping="Wrap" AcceptsReturn="True"
               VerticalScrollBarVisibility="Auto" FontFamily="Consolas" FontSize="12"
               Background="#FFFFFF"/>
    </DockPanel>

    <DockPanel Grid.Row="3" Margin="0,10,0,0">
      <TextBlock x:Name="StatusText" Text="就绪 / Ready" Foreground="#444"/>
    </DockPanel>
  </Grid>
</Window>
'@

function Assert-ToolFiles {
    if (-not (Test-Path -LiteralPath $ChangeShortcutScript)) {
        throw "Missing script: $ChangeShortcutScript"
    }
    if (-not (Test-Path -LiteralPath $PatchExeScript)) {
        throw "Missing script: $PatchExeScript"
    }
    if (-not (Test-Path -LiteralPath $DiagnosticsScript)) {
        throw "Missing script: $DiagnosticsScript"
    }
    if (-not (Test-Path -LiteralPath $UpdaterScript)) {
        throw "Missing script: $UpdaterScript"
    }
}

function Quote-Arg {
    param([string]$Value)
    if ($null -eq $Value) {
        return '""'
    }

    return '"' + ($Value -replace '"', '\"') + '"'
}

function Normalize-UserPath {
    param([string]$Path)

    if ($null -eq $Path) {
        return $null
    }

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

function Test-ShortcutLikelyNeedsAdmin {
    param([string]$Path)

    $cleanPath = Normalize-UserPath $Path
    if ([string]::IsNullOrWhiteSpace($cleanPath)) {
        return $false
    }

    $commonDesktop = [Environment]::GetFolderPath('CommonDesktopDirectory')
    $commonStartMenu = [Environment]::GetFolderPath('CommonStartMenu')
    foreach ($protectedRoot in @($commonDesktop, $commonStartMenu)) {
        if ([string]::IsNullOrWhiteSpace($protectedRoot)) {
            continue
        }

        $root = $protectedRoot.TrimEnd('\') + '\'
        if ($cleanPath.StartsWith($root, [System.StringComparison]::OrdinalIgnoreCase)) {
            return $true
        }
    }

    return $false
}

function Get-PowerShellHostPath {
    param([switch]$RequireGui)

    $candidateNames = @('pwsh.exe', 'powershell.exe')
    $seen = @{}

    foreach ($name in $candidateNames) {
        $commands = @(Get-Command $name -All -ErrorAction SilentlyContinue)
        foreach ($command in $commands) {
            $source = $command.Source
            if ([string]::IsNullOrWhiteSpace($source)) {
                continue
            }
            if ($seen.ContainsKey($source.ToLowerInvariant())) {
                continue
            }
            $seen[$source.ToLowerInvariant()] = $true

            if ($RequireGui) {
                $selfTest = New-Object System.Diagnostics.ProcessStartInfo
                $selfTest.FileName = $source
                $selfTest.Arguments = "-NoProfile -STA -ExecutionPolicy Bypass -File $(Quote-Arg $GuiScriptPath) -SelfTest"
                $selfTest.UseShellExecute = $false
                $selfTest.RedirectStandardOutput = $true
                $selfTest.RedirectStandardError = $true
                $selfTest.CreateNoWindow = $true

                $process = New-Object System.Diagnostics.Process
                $process.StartInfo = $selfTest
                try {
                    [void]$process.Start()
                    $process.WaitForExit()
                    if ($process.ExitCode -eq 0) {
                        return $source
                    }
                }
                catch {
                    continue
                }
            }
            else {
                return $source
            }
        }
    }

    return 'powershell.exe'
}

function Select-File {
    param(
        [string]$Title,
        [string]$Filter,
        [string]$InitialDirectory
    )

    Add-Type -AssemblyName System.Windows.Forms | Out-Null
    $dialog = New-Object System.Windows.Forms.OpenFileDialog
    $dialog.Title = $Title
    $dialog.Filter = $Filter
    $dialog.CheckFileExists = $true
    $dialog.Multiselect = $false
    if ($InitialDirectory -and (Test-Path -LiteralPath $InitialDirectory)) {
        $dialog.InitialDirectory = $InitialDirectory
    }

    if ($dialog.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) {
        return $dialog.FileName
    }

    return $null
}

function Select-Folder {
    param(
        [string]$Description,
        [string]$SelectedPath
    )

    Add-Type -AssemblyName System.Windows.Forms | Out-Null
    $dialog = New-Object System.Windows.Forms.FolderBrowserDialog
    $dialog.Description = $Description
    if ($SelectedPath -and (Test-Path -LiteralPath $SelectedPath -PathType Container)) {
        $dialog.SelectedPath = $SelectedPath
    }

    if ($dialog.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) {
        return $dialog.SelectedPath
    }

    return $null
}

function Get-BackupBrowseDirectory {
    $current = Normalize-UserPath $RollbackSourceBox.Text
    if (-not [string]::IsNullOrWhiteSpace($current) -and (Test-Path -LiteralPath $current)) {
        $item = Get-Item -LiteralPath $current -ErrorAction SilentlyContinue
        if ($item) {
            if ($item.PSIsContainer) {
                return $item.FullName
            }
            return (Split-Path -Parent $item.FullName)
        }
    }

    try {
        $resolvedExe = Resolve-AppPathForUi -Path $ExeBox.Text
        $backupRoot = Join-Path (Split-Path -Parent $resolvedExe) 'AppIconChanger_Backups'
        if (Test-Path -LiteralPath $backupRoot -PathType Container) {
            return $backupRoot
        }
        return (Split-Path -Parent $resolvedExe)
    }
    catch {
        return 'C:\'
    }
}

function Resolve-AppPathForUi {
    param([string]$Path)

    $Path = Normalize-UserPath $Path

    if ([string]::IsNullOrWhiteSpace($Path)) {
        throw '请先选择或填写程序 EXE / 快捷方式。'
    }

    $item = Get-Item -LiteralPath $Path -ErrorAction Stop
    if ($item.PSIsContainer) {
        throw "请选择文件，不是文件夹：$Path"
    }

    $extension = $item.Extension.ToLowerInvariant()
    if ($extension -eq '.lnk') {
        $shell = New-Object -ComObject WScript.Shell
        $shortcut = $shell.CreateShortcut($item.FullName)
        $target = [Environment]::ExpandEnvironmentVariables($shortcut.TargetPath)
        if ([string]::IsNullOrWhiteSpace($target)) {
            throw "快捷方式没有目标：$($item.FullName)"
        }
        $item = Get-Item -LiteralPath $target -ErrorAction Stop
        $extension = $item.Extension.ToLowerInvariant()
    }

    if ($extension -ne '.exe') {
        throw "请选择 EXE 或指向 EXE 的快捷方式：$($item.FullName)"
    }

    $directory = Split-Path -Parent $item.FullName
    $baseName = [System.IO.Path]::GetFileNameWithoutExtension($item.FullName)
    $appSubfolderExe = Join-Path $directory "app\$baseName.exe"
    if (Test-Path -LiteralPath $appSubfolderExe -PathType Leaf) {
        return (Get-Item -LiteralPath $appSubfolderExe).FullName
    }

    return $item.FullName
}

function Invoke-ToolScript {
    param(
        [string]$ScriptPath,
        [string[]]$ScriptArguments,
        [switch]$Elevated
    )

    $powerShellExe = Get-PowerShellHostPath
    if ($Elevated) {
        $runId = [Guid]::NewGuid().ToString('N')
        $tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) "AppIconChanger-$runId"
        New-Item -ItemType Directory -Force -Path $tempRoot | Out-Null

        $requestPath = Join-Path $tempRoot 'request.clixml'
        $wrapperPath = Join-Path $tempRoot 'run-elevated.ps1'
        $stdoutPath = Join-Path $tempRoot 'stdout.txt'
        $stderrPath = Join-Path $tempRoot 'stderr.txt'
        $exitPath = Join-Path $tempRoot 'exit.txt'

        [pscustomobject]@{
            ScriptPath = $ScriptPath
            ScriptArguments = @($ScriptArguments)
            StdoutPath = $stdoutPath
            StderrPath = $stderrPath
            ExitPath = $exitPath
        } | Export-Clixml -LiteralPath $requestPath

        @'
param([string]$RequestPath)

$ErrorActionPreference = 'Stop'

function Quote-ChildArg {
    param([string]$Value)
    if ($null -eq $Value) {
        return '""'
    }

    return '"' + ($Value -replace '"', '\"') + '"'
}

$request = Import-Clixml -LiteralPath $RequestPath
$childPowerShell = (Get-Process -Id $PID).Path
$argText = "-NoProfile -ExecutionPolicy Bypass -File $(Quote-ChildArg $request.ScriptPath)"
foreach ($arg in @($request.ScriptArguments)) {
    $argText += " $(Quote-ChildArg $arg)"
}

$startInfo = New-Object System.Diagnostics.ProcessStartInfo
$startInfo.FileName = $childPowerShell
$startInfo.Arguments = $argText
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

Set-Content -LiteralPath $request.StdoutPath -Value $stdout -Encoding UTF8
Set-Content -LiteralPath $request.StderrPath -Value $stderr -Encoding UTF8
Set-Content -LiteralPath $request.ExitPath -Value ([string]$process.ExitCode) -Encoding ASCII
exit $process.ExitCode
'@ | Set-Content -LiteralPath $wrapperPath -Encoding UTF8

        $adminArguments = "-NoProfile -ExecutionPolicy Bypass -File $(Quote-Arg $wrapperPath) -RequestPath $(Quote-Arg $requestPath)"

        try {
            Add-Log '[INFO] 正在请求一次管理员权限并执行当前操作。'
            $adminProcess = Start-Process -FilePath $powerShellExe -ArgumentList $adminArguments -Verb RunAs -WindowStyle Hidden -Wait -PassThru
        }
        catch {
            Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
            throw '用户取消了管理员权限请求，或 UAC 未批准。'
        }

        $stdout = if (Test-Path -LiteralPath $stdoutPath -PathType Leaf) { Get-Content -LiteralPath $stdoutPath -Raw } else { '' }
        $stderr = if (Test-Path -LiteralPath $stderrPath -PathType Leaf) { Get-Content -LiteralPath $stderrPath -Raw } else { '' }
        $exitCode = if (Test-Path -LiteralPath $exitPath -PathType Leaf) { [int](Get-Content -LiteralPath $exitPath -Raw) } elseif ($adminProcess) { $adminProcess.ExitCode } else { 1 }

        Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue

        $combined = ($stdout + "`r`n" + $stderr).Trim()
        if ($exitCode -ne 0) {
            throw "Elevated command failed with exit code $exitCode.`r`n$combined"
        }

        return $combined
    }

    $argText = "-NoProfile -ExecutionPolicy Bypass -File $(Quote-Arg $ScriptPath)"
    foreach ($arg in $ScriptArguments) {
        $argText += " $(Quote-Arg $arg)"
    }

    $startInfo = New-Object System.Diagnostics.ProcessStartInfo
    $startInfo.FileName = $powerShellExe
    $startInfo.Arguments = $argText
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
        throw "Command failed with exit code $($process.ExitCode).`r`n$combined"
    }

    return $combined
}

function Initialize-AppTaskbarIdentity {
    try {
        if (-not ('AppIconChanger.WindowNativeMethods' -as [type])) {
            Add-Type @'
using System;
using System.Runtime.InteropServices;

namespace AppIconChanger {
    public static class WindowNativeMethods {
        public const uint WM_SETICON = 0x0080;
        public const uint IMAGE_ICON = 1;
        public const uint LR_LOADFROMFILE = 0x00000010;
        public const int ICON_SMALL = 0;
        public const int ICON_BIG = 1;
        public const int ICON_SMALL2 = 2;
        public const int SM_CXICON = 11;
        public const int SM_CYICON = 12;
        public const int SM_CXSMICON = 49;
        public const int SM_CYSMICON = 50;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr LoadImage(IntPtr hinst, string lpszName, uint uType, int cxDesired, int cyDesired, uint fuLoad);

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int nIndex);
    }
}
'@
        }

        [void][AppIconChanger.WindowNativeMethods]::SetCurrentProcessExplicitAppUserModelID($AppUserModelId)
    }
    catch {
        # AppUserModelID affects taskbar grouping only; keep the app usable if unavailable.
    }
}

function Resolve-WindowIconPath {
    $candidates = New-Object System.Collections.Generic.List[string]

    $launcherExe = Normalize-UserPath $env:APPICONCHANGER_LAUNCHER_EXE
    if (-not [string]::IsNullOrWhiteSpace($launcherExe) -and (Test-Path -LiteralPath $launcherExe -PathType Leaf)) {
        $launcherDir = Split-Path -Parent ([System.IO.Path]::GetFullPath($launcherExe))
        $candidates.Add((Join-Path $launcherDir 'Resources\ProductIcon.ico'))
    }

    $candidates.Add((Join-Path $ScriptRoot 'Resources\ProductIcon.ico'))

    try {
        $registryPath = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\AppIconChanger'
        if (Test-Path -LiteralPath $registryPath) {
            $registeredDir = (Get-ItemProperty -LiteralPath $registryPath -Name InstallLocation -ErrorAction Stop).InstallLocation
            if (-not [string]::IsNullOrWhiteSpace($registeredDir)) {
                $candidates.Add((Join-Path $registeredDir 'Resources\ProductIcon.ico'))
            }
        }
    }
    catch {
    }

    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            return $candidate
        }
    }

    return $null
}

function Set-NativeWindowIcon {
    param(
        [IntPtr]$WindowHandle,
        [string]$IconPath
    )

    if ($WindowHandle -eq [IntPtr]::Zero -or [string]::IsNullOrWhiteSpace($IconPath) -or -not (Test-Path -LiteralPath $IconPath -PathType Leaf)) {
        return
    }

    try {
        $bigWidth = [AppIconChanger.WindowNativeMethods]::GetSystemMetrics([AppIconChanger.WindowNativeMethods]::SM_CXICON)
        $bigHeight = [AppIconChanger.WindowNativeMethods]::GetSystemMetrics([AppIconChanger.WindowNativeMethods]::SM_CYICON)
        $smallWidth = [AppIconChanger.WindowNativeMethods]::GetSystemMetrics([AppIconChanger.WindowNativeMethods]::SM_CXSMICON)
        $smallHeight = [AppIconChanger.WindowNativeMethods]::GetSystemMetrics([AppIconChanger.WindowNativeMethods]::SM_CYSMICON)
        if ($bigWidth -le 0) { $bigWidth = 32 }
        if ($bigHeight -le 0) { $bigHeight = 32 }
        if ($smallWidth -le 0) { $smallWidth = 16 }
        if ($smallHeight -le 0) { $smallHeight = 16 }

        $bigIcon = [AppIconChanger.WindowNativeMethods]::LoadImage([IntPtr]::Zero, $IconPath, [AppIconChanger.WindowNativeMethods]::IMAGE_ICON, $bigWidth, $bigHeight, [AppIconChanger.WindowNativeMethods]::LR_LOADFROMFILE)
        $smallIcon = [AppIconChanger.WindowNativeMethods]::LoadImage([IntPtr]::Zero, $IconPath, [AppIconChanger.WindowNativeMethods]::IMAGE_ICON, $smallWidth, $smallHeight, [AppIconChanger.WindowNativeMethods]::LR_LOADFROMFILE)

        if ($bigIcon -ne [IntPtr]::Zero) {
            [void][AppIconChanger.WindowNativeMethods]::SendMessage($WindowHandle, [AppIconChanger.WindowNativeMethods]::WM_SETICON, [IntPtr][AppIconChanger.WindowNativeMethods]::ICON_BIG, $bigIcon)
        }
        if ($smallIcon -ne [IntPtr]::Zero) {
            [void][AppIconChanger.WindowNativeMethods]::SendMessage($WindowHandle, [AppIconChanger.WindowNativeMethods]::WM_SETICON, [IntPtr][AppIconChanger.WindowNativeMethods]::ICON_SMALL, $smallIcon)
            [void][AppIconChanger.WindowNativeMethods]::SendMessage($WindowHandle, [AppIconChanger.WindowNativeMethods]::WM_SETICON, [IntPtr][AppIconChanger.WindowNativeMethods]::ICON_SMALL2, $smallIcon)
        }
    }
    catch {
    }
}

function Set-WindowProductIcon {
    param($Window)

    $iconPath = Resolve-WindowIconPath
    if ([string]::IsNullOrWhiteSpace($iconPath)) {
        return
    }

    try {
        $stream = [System.IO.File]::OpenRead($iconPath)
        try {
            $decoder = New-Object System.Windows.Media.Imaging.IconBitmapDecoder(
                $stream,
                [System.Windows.Media.Imaging.BitmapCreateOptions]::PreservePixelFormat,
                [System.Windows.Media.Imaging.BitmapCacheOption]::OnLoad
            )
            if ($decoder.Frames.Count -gt 0) {
                $Window.Icon = $decoder.Frames[0]
            }
        }
        finally {
            $stream.Dispose()
        }

        $iconPathForEvent = $iconPath
        $Window.Add_SourceInitialized({
            param($sender, $eventArgs)
            try {
                $interopHelper = New-Object -TypeName System.Windows.Interop.WindowInteropHelper -ArgumentList $sender
                $handle = $interopHelper.Handle
                Set-NativeWindowIcon -WindowHandle $handle -IconPath $iconPathForEvent
            }
            catch {
            }
        }.GetNewClosure())
    }
    catch {
        # Window icon is cosmetic; do not block the app if a custom icon is unreadable.
    }
}

function Load-Window {
    Initialize-AppTaskbarIdentity
    Add-Type -AssemblyName PresentationFramework | Out-Null
    Add-Type -AssemblyName PresentationCore | Out-Null
    Add-Type -AssemblyName WindowsBase | Out-Null

    $xml = New-Object System.Xml.XmlDocument
    $xml.LoadXml($Xaml)
    $reader = New-Object System.Xml.XmlNodeReader($xml)
    $loadedWindow = [Windows.Markup.XamlReader]::Load($reader)
    Set-WindowProductIcon -Window $loadedWindow
    return $loadedWindow
}

if ($SelfTest) {
    Assert-ToolFiles
    $window = Load-Window
    if (-not $window.Icon) {
        throw 'GUI self-test failed: missing Window.Icon.'
    }
    if (-not $window.FindName('ApplyShortcutButton')) {
        throw 'GUI self-test failed: missing ApplyShortcutButton.'
    }
    if (-not $window.FindName('PrecheckButton')) {
        throw 'GUI self-test failed: missing PrecheckButton.'
    }
    if (-not $window.FindName('ExportDiagnosticsButton')) {
        throw 'GUI self-test failed: missing ExportDiagnosticsButton.'
    }
    if (-not $window.FindName('SelfIconButton')) {
        throw 'GUI self-test failed: missing SelfIconButton.'
    }
    if (-not $window.FindName('RollbackButton')) {
        throw 'GUI self-test failed: missing RollbackButton.'
    }
    if (-not $window.FindName('PatchExeResourceCheckBox')) {
        throw 'GUI self-test failed: missing PatchExeResourceCheckBox.'
    }
    if (-not $window.FindName('RefreshIconCacheCheckBox')) {
        throw 'GUI self-test failed: missing RefreshIconCacheCheckBox.'
    }
    if (-not $window.FindName('SelectAllEnhancementsCheckBox')) {
        throw 'GUI self-test failed: missing SelectAllEnhancementsCheckBox.'
    }
    if (-not $window.FindName('RollbackSelectedButton')) {
        throw 'GUI self-test failed: missing RollbackSelectedButton.'
    }
    if (-not $window.FindName('RefreshBackupsButton')) {
        throw 'GUI self-test failed: missing RefreshBackupsButton.'
    }
    if (-not $window.FindName('BackupListBox')) {
        throw 'GUI self-test failed: missing BackupListBox.'
    }
    if (-not $window.FindName('RollbackSourceBox')) {
        throw 'GUI self-test failed: missing RollbackSourceBox.'
    }
    if (-not $window.FindName('RollbackOptionsExpander')) {
        throw 'GUI self-test failed: missing RollbackOptionsExpander.'
    }
    if (-not $window.FindName('PatchRuntimeAssetsCheckBox')) {
        throw 'GUI self-test failed: missing PatchRuntimeAssetsCheckBox.'
    }
    Write-Host 'GUI self-test passed.'
    exit 0
}

Assert-ToolFiles
$window = Load-Window

$ShortcutBox = $window.FindName('ShortcutBox')
$ShortcutImageBox = $window.FindName('ShortcutImageBox')
$BrowseShortcutButton = $window.FindName('BrowseShortcutButton')
$BrowseShortcutImageButton = $window.FindName('BrowseShortcutImageButton')
$PrecheckButton = $window.FindName('PrecheckButton')
$ApplyShortcutButton = $window.FindName('ApplyShortcutButton')
$ExportDiagnosticsButton = $window.FindName('ExportDiagnosticsButton')
$SelfIconButton = $window.FindName('SelfIconButton')
$OpenIconFolderButton = $window.FindName('OpenIconFolderButton')

$ExeBox = $ShortcutBox
$ExeImageBox = $ShortcutImageBox
$RollbackOptionsExpander = $window.FindName('RollbackOptionsExpander')
$RollbackSourceBox = $window.FindName('RollbackSourceBox')
$BrowseRollbackSourceButton = $window.FindName('BrowseRollbackSourceButton')
$PatchExeResourceCheckBox = $window.FindName('PatchExeResourceCheckBox')
$PatchRuntimeAssetsCheckBox = $window.FindName('PatchRuntimeAssetsCheckBox')
$RefreshIconCacheCheckBox = $window.FindName('RefreshIconCacheCheckBox')
$SelectAllEnhancementsCheckBox = $window.FindName('SelectAllEnhancementsCheckBox')
$RollbackButton = $window.FindName('RollbackButton')
$RollbackSelectedButton = $window.FindName('RollbackSelectedButton')
$RefreshBackupsButton = $window.FindName('RefreshBackupsButton')
$BackupListBox = $window.FindName('BackupListBox')
$OpenExeFolderButton = $window.FindName('OpenExeFolderButton')

$LogBox = $window.FindName('LogBox')
$StatusText = $window.FindName('StatusText')

if (-not [string]::IsNullOrWhiteSpace($InitialShortcutPath)) {
    $ShortcutBox.Text = Normalize-UserPath $InitialShortcutPath
}
if (-not [string]::IsNullOrWhiteSpace($InitialShortcutImagePath)) {
    $ShortcutImageBox.Text = Normalize-UserPath $InitialShortcutImagePath
}
if (-not [string]::IsNullOrWhiteSpace($InitialExePath)) {
    $ExeBox.Text = Normalize-UserPath $InitialExePath
}
if (-not [string]::IsNullOrWhiteSpace($InitialExeImagePath)) {
    $ExeImageBox.Text = Normalize-UserPath $InitialExeImagePath
}
if (-not [string]::IsNullOrWhiteSpace($InitialRollbackPath)) {
    $RollbackSourceBox.Text = Normalize-UserPath $InitialRollbackPath
    $RollbackOptionsExpander.IsExpanded = $true
}

function Add-Log {
    param([string]$Message)
    if ([string]::IsNullOrWhiteSpace($Message)) {
        return
    }

    $LogBox.AppendText($Message.TrimEnd() + "`r`n")
    $LogBox.ScrollToEnd()
}

function Set-Status {
    param([string]$Message)
    $StatusText.Text = $Message
}

function Get-PathKind {
    param([string]$Path)

    $clean = Normalize-UserPath $Path
    $extension = [System.IO.Path]::GetExtension($clean).ToLowerInvariant()
    if ($extension -eq '.lnk') {
        return 'Shortcut'
    }
    if ($extension -eq '.exe') {
        return 'Exe'
    }
    if ($extension -in @('.png', '.jpg', '.jpeg', '.bmp', '.gif', '.tif', '.tiff', '.ico', '.webp')) {
        return 'Image'
    }

    return 'Unknown'
}

function Set-DroppedPath {
    param(
        [string]$Path,
        [string]$Target
    )

    $clean = Normalize-UserPath $Path
    if ([string]::IsNullOrWhiteSpace($clean)) {
        return
    }

    $item = Get-Item -LiteralPath $clean -ErrorAction SilentlyContinue
    $kind = Get-PathKind -Path $clean
    switch ($Target) {
        'ShortcutPath' {
            if ($kind -notin @('Shortcut', 'Exe')) { throw '这里需要拖入 .lnk 快捷方式或 EXE。' }
            $ShortcutBox.Text = $clean
            Add-Log "[INFO] 已拖入应用入口：$clean"
        }
        'ShortcutImage' {
            if ($kind -ne 'Image') { throw '这里需要拖入图片或 ICO。' }
            $ShortcutImageBox.Text = $clean
            Add-Log "[INFO] 已拖入快捷方式图标图片：$clean"
        }
        'ExePath' {
            if ($kind -notin @('Exe', 'Shortcut')) { throw '这里需要拖入 EXE 或快捷方式。' }
            $ShortcutBox.Text = $clean
            Add-Log "[INFO] 已拖入应用路径：$clean"
        }
        'ExeImage' {
            if ($kind -ne 'Image') { throw '这里需要拖入图片或 ICO。' }
            $ShortcutImageBox.Text = $clean
            Add-Log "[INFO] 已拖入 EXE 图标图片：$clean"
        }
        'RollbackSource' {
            if ($item -and $item.PSIsContainer) {
                $RollbackSourceBox.Text = $clean
                $RollbackOptionsExpander.IsExpanded = $true
                Add-Log "[INFO] 已拖入回滚备份文件夹：$clean"
                break
            }

            if ($kind -notin @('Exe', 'Unknown')) { throw '这里需要拖入备份 EXE、backup-info.txt 或备份文件夹。' }
            $RollbackSourceBox.Text = $clean
            $RollbackOptionsExpander.IsExpanded = $true
            Add-Log "[INFO] 已拖入回滚备份：$clean"
        }
        default {
            if ($kind -eq 'Exe') {
                $ShortcutBox.Text = $clean
                Add-Log "[INFO] 已识别 EXE：$clean"
            }
            elseif ($kind -eq 'Shortcut') {
                $ShortcutBox.Text = $clean
                Add-Log "[INFO] 已识别快捷方式：$clean"
            }
            elseif ($kind -eq 'Image') {
                $ShortcutImageBox.Text = $clean
                Add-Log "[INFO] 已识别图片：$clean"
            }
            else {
                throw "不支持的文件类型：$clean"
            }
        }
    }
}

function Set-DroppedPaths {
    param(
        [string[]]$Paths,
        [string]$Target
    )

    $handledCount = 0
    $errors = New-Object System.Collections.Generic.List[string]
    foreach ($path in $Paths) {
        try {
            Set-DroppedPath -Path $path -Target $Target
            $handledCount++
        }
        catch {
            $errors.Add($_.Exception.Message)
        }
    }

    if ($errors.Count -gt 0) {
        foreach ($message in $errors) {
            Add-Log "[WARN] 已跳过拖入文件：$message"
        }
    }

    if ($handledCount -eq 0 -and $errors.Count -gt 0) {
        throw ($errors -join "`r`n")
    }
}

function Register-FileDropTarget {
    param(
        [object]$Control,
        [string]$Target
    )

    if (-not $Control) {
        return
    }

    $Control.AllowDrop = $true

    $dragHandler = {
        param($sender, $eventArgs)
        if ($eventArgs.Data.GetDataPresent([System.Windows.DataFormats]::FileDrop)) {
            $eventArgs.Effects = [System.Windows.DragDropEffects]::Copy
            $eventArgs.Handled = $true
        }
    }.GetNewClosure()

    $dropHandler = {
        param($sender, $eventArgs)
        if ($eventArgs.Data.GetDataPresent([System.Windows.DataFormats]::FileDrop)) {
            try {
                $paths = [string[]]$eventArgs.Data.GetData([System.Windows.DataFormats]::FileDrop)
                Set-DroppedPaths -Paths $paths -Target $Target
            }
            catch {
                Add-Log "[ERROR] $($_.Exception.Message)"
                [System.Windows.MessageBox]::Show($_.Exception.Message, 'App Icon Changer / 应用图标更换器', 'OK', 'Error') | Out-Null
            }
            $eventArgs.Handled = $true
        }
    }.GetNewClosure()

    $Control.Add_PreviewDragOver($dragHandler)
    $Control.Add_PreviewDrop($dropHandler)
}

Register-FileDropTarget -Control $ShortcutBox -Target 'ShortcutPath'
Register-FileDropTarget -Control $ShortcutImageBox -Target 'ShortcutImage'
Register-FileDropTarget -Control $RollbackSourceBox -Target 'RollbackSource'

function Test-PathLikelyNeedsAdminForUi {
    param([string]$Path)

    $cleanPath = Normalize-UserPath $Path
    if ([string]::IsNullOrWhiteSpace($cleanPath)) {
        return $false
    }

    $resolved = Resolve-Path -LiteralPath $cleanPath -ErrorAction SilentlyContinue
    if ($resolved) {
        $cleanPath = $resolved.Path
    }

    $protectedRoots = @(
        [Environment]::GetFolderPath('ProgramFiles'),
        [Environment]::GetFolderPath('ProgramFilesX86'),
        [Environment]::GetFolderPath('CommonDesktopDirectory'),
        [Environment]::GetFolderPath('CommonStartMenu'),
        $env:windir
    ) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }

    foreach ($root in $protectedRoots) {
        $normalizedRoot = $root.TrimEnd('\') + '\'
        if ($cleanPath.StartsWith($normalizedRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
            return $true
        }
    }

    return $false
}

function Get-ImageSignatureSummaryForUi {
    param([string]$Path)

    $cleanPath = Normalize-UserPath $Path
    if ([string]::IsNullOrWhiteSpace($cleanPath)) {
        return '<未选择>'
    }
    if (-not (Test-Path -LiteralPath $cleanPath -PathType Leaf)) {
        return '<文件不存在>'
    }

    try {
        [byte[]]$bytes = [System.IO.File]::ReadAllBytes($cleanPath)
        if ($bytes.Length -ge 4 -and $bytes[0] -eq 0 -and $bytes[1] -eq 0 -and $bytes[2] -eq 1 -and $bytes[3] -eq 0) { return 'ICO' }
        if ($bytes.Length -ge 8 -and $bytes[0] -eq 0x89 -and $bytes[1] -eq 0x50 -and $bytes[2] -eq 0x4E -and $bytes[3] -eq 0x47) { return 'PNG' }
        if ($bytes.Length -ge 2 -and $bytes[0] -eq 0xFF -and $bytes[1] -eq 0xD8) { return 'JPEG' }
        if ($bytes.Length -ge 2 -and $bytes[0] -eq 0x42 -and $bytes[1] -eq 0x4D) { return 'BMP' }
        return '未知或不推荐的图片头'
    }
    catch {
        return "读取失败：$($_.Exception.Message)"
    }
}

function Get-BasicPlanText {
    $appPath = Normalize-UserPath $ShortcutBox.Text
    $imagePath = Normalize-UserPath $ShortcutImageBox.Text
    if ([string]::IsNullOrWhiteSpace($appPath)) {
        throw '请先选择快捷方式 / EXE。'
    }

    $kind = Get-PathKind -Path $appPath
    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add('')
    $lines.Add('AppIconChanger 预检查')
    $lines.Add('====================')
    $lines.Add("输入入口：$appPath")
    $lines.Add("图片：$(if ([string]::IsNullOrWhiteSpace($imagePath)) { '<未选择>' } else { $imagePath })")
    $lines.Add("图片文件头：$(Get-ImageSignatureSummaryForUi -Path $imagePath)")
    $lines.Add("刷新图标缓存：$(if ($RefreshIconCacheCheckBox.IsChecked) { '是' } else { '否' })")
    $lines.Add('')

    if ($kind -eq 'Shortcut') {
        $shortcutItem = Get-Item -LiteralPath $appPath -ErrorAction Stop
        $shell = New-Object -ComObject WScript.Shell
        $shortcut = $shell.CreateShortcut($shortcutItem.FullName)
        $target = [Environment]::ExpandEnvironmentVariables($shortcut.TargetPath)
        $needsAdmin = Test-PathLikelyNeedsAdminForUi -Path $shortcutItem.FullName
        $lines.Add('将执行：只改桌面 / 开始菜单快捷方式图标。')
        $lines.Add("将修改 .lnk：$($shortcutItem.FullName)")
        $lines.Add("快捷方式目标：$(if ([string]::IsNullOrWhiteSpace($target)) { '<空>' } else { $target })")
        $lines.Add("图标保存目录：$IconStore")
        $lines.Add("是否可能需要管理员权限：$(if ($needsAdmin) { '是' } else { '通常不需要' })")
        $lines.Add('')
        $lines.Add('结论：安全。不会修改软件本体；公共桌面或系统开始菜单快捷方式可能需要 UAC。')
        if ([string]::IsNullOrWhiteSpace($imagePath)) {
            $lines.Add('提示：当前缺少图片，真正应用前需要选择图片或 ICO。')
        }
        return ($lines -join "`r`n")
    }

    if ($kind -eq 'Exe') {
        $lines.Add('将执行：基础模式不会修改 EXE。')
        $lines.Add('结论：不支持或不建议。要处理任务栏 / Alt+Tab 图标，请勾选“同步 EXE 图标资源”。')
        return ($lines -join "`r`n")
    }

    $lines.Add("结论：不支持的入口类型。请拖入 .lnk 快捷方式或 .exe。")
    return ($lines -join "`r`n")
}

function New-PatchExeArguments {
    param([switch]$PlanOnly)

    $appPath = Normalize-UserPath $ShortcutBox.Text
    $imagePath = Normalize-UserPath $ShortcutImageBox.Text
    if ([string]::IsNullOrWhiteSpace($appPath)) {
        throw '请先选择快捷方式 / EXE。'
    }

    $arguments = @($appPath)
    if (-not [string]::IsNullOrWhiteSpace($imagePath)) {
        $arguments += $imagePath
    }
    elseif (-not $PlanOnly) {
        throw '请先选择图片或 ICO。'
    }

    $arguments += '-NoDialogs'
    if ($PlanOnly) {
        $arguments += '-PlanOnly'
    }
    else {
        $arguments += '-Force'
        $requiresRefresh = [bool]$PatchExeResourceCheckBox.IsChecked -or [bool]$PatchRuntimeAssetsCheckBox.IsChecked
        if (-not $requiresRefresh -and -not $RefreshIconCacheCheckBox.IsChecked) {
            $arguments += '-NoRefresh'
        }
    }

    if ($PatchRuntimeAssetsCheckBox.IsChecked) {
        $arguments += '-PatchRuntimeAssets'
    }

    return $arguments
}

function Get-CurrentPlanText {
    $useAdvancedPatch = [bool]$PatchExeResourceCheckBox.IsChecked -or [bool]$PatchRuntimeAssetsCheckBox.IsChecked
    if ($useAdvancedPatch) {
        $scriptArguments = New-PatchExeArguments -PlanOnly
        return (Invoke-ToolScript -ScriptPath $PatchExeScript -ScriptArguments $scriptArguments)
    }

    return (Get-BasicPlanText)
}

function Invoke-PrecheckFlow {
    Invoke-WithUi -BusyText '正在预检查...' -DoneText '预检查完成' -Action {
        $planText = Get-CurrentPlanText
        Add-Log $planText
        $message = $planText
        if ($message.Length -gt 4000) {
            $message = $message.Substring(0, 4000) + "`r`n..."
        }
        [System.Windows.MessageBox]::Show($message, '预检查结果 / Plan result', 'OK', 'Information') | Out-Null
    }
}

function Read-BackupInfoForUi {
    param([string]$BackupFolder)

    $result = @{}
    $infoPath = Join-Path $BackupFolder 'backup-info.txt'
    if (-not (Test-Path -LiteralPath $infoPath -PathType Leaf)) {
        return $result
    }

    foreach ($line in Get-Content -LiteralPath $infoPath -ErrorAction SilentlyContinue) {
        if ($line -match '^([^:]+):\s*(.*)$') {
            $result[$matches[1].Trim()] = $matches[2].Trim()
        }
    }

    return $result
}

function Get-BackupRecordsForUi {
    $resolvedExe = Resolve-AppPathForUi -Path $ExeBox.Text
    $backupRoot = Join-Path (Split-Path -Parent $resolvedExe) 'AppIconChanger_Backups'
    $exeFileName = [System.IO.Path]::GetFileName($resolvedExe)
    if (-not (Test-Path -LiteralPath $backupRoot -PathType Container)) {
        return @()
    }

    $records = foreach ($folder in Get-ChildItem -LiteralPath $backupRoot -Directory | Sort-Object Name -Descending) {
        $backupExe = Join-Path $folder.FullName $exeFileName
        if (-not (Test-Path -LiteralPath $backupExe -PathType Leaf)) {
            continue
        }

        $info = Read-BackupInfoForUi -BackupFolder $folder.FullName
        [pscustomobject]@{
            Created = if ($info.ContainsKey('Created')) { $info['Created'] } else { $folder.Name }
            TargetExe = if ($info.ContainsKey('Resolved EXE')) { $info['Resolved EXE'] } else { $resolvedExe }
            ShortcutSync = if ($info.ContainsKey('Shortcut sync target')) { $info['Shortcut sync target'] } else { '<none>' }
            HasRuntimeAssets = (Test-Path -LiteralPath (Join-Path $folder.FullName 'runtime-assets-info.txt') -PathType Leaf)
            Folder = $folder.FullName
        }
    }

    return @($records)
}

function Refresh-BackupList {
    $BackupListBox.Items.Clear()
    $records = @(Get-BackupRecordsForUi)

    if ($records.Count -eq 0) {
        $emptyItem = New-Object System.Windows.Controls.ListBoxItem
        $emptyItem.Content = '没有找到可回滚备份。'
        $emptyItem.IsEnabled = $false
        [void]$BackupListBox.Items.Add($emptyItem)
        Add-Log '[INFO] 没有找到可回滚备份。'
        return
    }

    foreach ($record in $records) {
        $shortcutText = if ($record.ShortcutSync -and $record.ShortcutSync -ne '<none>') { '是' } else { '否' }
        $runtimeText = if ($record.HasRuntimeAssets) { '是' } else { '否' }
        $display = "$($record.Created) | 快捷方式同步：$shortcutText | 运行时资产：$runtimeText | $($record.Folder)"
        $item = New-Object System.Windows.Controls.ListBoxItem
        $item.Content = $display
        $item.Tag = $record.Folder
        $item.ToolTip = "目标 EXE：$($record.TargetExe)`r`n备份：$($record.Folder)"
        [void]$BackupListBox.Items.Add($item)
    }

    $BackupListBox.SelectedIndex = 0
    Add-Log "[INFO] 已刷新备份列表：$($records.Count) 个。"
}

function Invoke-ExportDiagnosticsFlow {
    Invoke-WithUi -BusyText '正在导出诊断信息...' -DoneText '诊断信息已导出' -Action {
        $desktop = [Environment]::GetFolderPath('Desktop')
        if ([string]::IsNullOrWhiteSpace($desktop)) {
            $desktop = $ScriptRoot
        }

        $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
        $tempLogPath = Join-Path ([System.IO.Path]::GetTempPath()) "AppIconChanger-GuiLog-$stamp.txt"
        $outputPath = Join-Path $desktop "AppIconChanger-Diagnostics-$stamp.txt"
        Set-Content -LiteralPath $tempLogPath -Value $LogBox.Text -Encoding UTF8

        $scriptArguments = @(
            '-ApplicationPath', (Normalize-UserPath $ShortcutBox.Text),
            '-ImagePath', (Normalize-UserPath $ShortcutImageBox.Text),
            '-LogPath', $tempLogPath,
            '-OutputPath', $outputPath
        )
        $output = Invoke-ToolScript -ScriptPath $DiagnosticsScript -ScriptArguments $scriptArguments
        Remove-Item -LiteralPath $tempLogPath -Force -ErrorAction SilentlyContinue
        Add-Log "[INFO] 诊断信息已导出：$output"
        Start-Process explorer.exe -ArgumentList "/select,`"$outputPath`""
        [System.Windows.MessageBox]::Show("诊断信息已导出 / Diagnostics exported:`r`n$outputPath", 'App Icon Changer / 应用图标更换器', 'OK', 'Information') | Out-Null
    }
}

function Join-ProcessArgumentsForUi {
    param([string[]]$Arguments)

    $parts = New-Object System.Collections.Generic.List[string]
    foreach ($argument in @($Arguments)) {
        $parts.Add((Quote-Arg $argument))
    }

    return ($parts -join ' ')
}

function Get-InstalledDirFromRegistryForUi {
    $registryPath = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\AppIconChanger'
    try {
        if (Test-Path -LiteralPath $registryPath) {
            $installLocation = (Get-ItemProperty -LiteralPath $registryPath -Name InstallLocation -ErrorAction Stop).InstallLocation
            if (-not [string]::IsNullOrWhiteSpace($installLocation) -and (Test-Path -LiteralPath $installLocation -PathType Container)) {
                return [System.IO.Path]::GetFullPath($installLocation)
            }
        }
    }
    catch {
    }

    return $null
}

function Get-LauncherExePathForUi {
    $candidate = Normalize-UserPath $env:APPICONCHANGER_LAUNCHER_EXE
    if (-not [string]::IsNullOrWhiteSpace($candidate) -and (Test-Path -LiteralPath $candidate -PathType Leaf)) {
        return [System.IO.Path]::GetFullPath($candidate)
    }

    return $null
}

function Get-LauncherProcessIdForUi {
    $value = $env:APPICONCHANGER_LAUNCHER_PID
    $id = 0
    if ([int]::TryParse($value, [ref]$id)) {
        return $id
    }

    return 0
}

function Resolve-SelfInstallDirForUi {
    $launcherExe = Get-LauncherExePathForUi
    if ($launcherExe) {
        $launcherDir = Split-Path -Parent $launcherExe
        if (Test-Path -LiteralPath (Join-Path $launcherDir 'AppIconChanger.exe') -PathType Leaf) {
            return $launcherDir
        }
    }

    $registeredDir = Get-InstalledDirFromRegistryForUi
    if ($registeredDir) {
        return $registeredDir
    }

    if (Test-Path -LiteralPath (Join-Path $ScriptRoot 'AppIconChanger.exe') -PathType Leaf) {
        return $ScriptRoot
    }

    throw '无法定位已安装的 AppIconChanger。请先安装 EXE 版，再使用“更换本工具图标”。'
}

function Resolve-SelfUpdaterEntryForUi {
    param([string]$InstallDir)

    $updaterExe = Join-Path $InstallDir 'AppIconChanger-Updater.exe'
    if (Test-Path -LiteralPath $updaterExe -PathType Leaf) {
        return [pscustomobject]@{
            Kind = 'Exe'
            Path = $updaterExe
        }
    }

    if (Get-LauncherExePathForUi) {
        throw '当前安装版本缺少 AppIconChanger-Updater.exe。请先用新版安装包覆盖安装后再使用这个功能。'
    }

    if (Test-Path -LiteralPath $UpdaterScript -PathType Leaf) {
        return [pscustomobject]@{
            Kind = 'Script'
            Path = $UpdaterScript
        }
    }

    throw "缺少 Updater 入口：$updaterExe"
}

function Invoke-SelfIconChangeFlow {
    Invoke-WithUi -BusyText '正在准备更换本工具图标...' -DoneText '已交给 Updater 处理' -Action {
        $imagePath = Normalize-UserPath $ShortcutImageBox.Text
        if ([string]::IsNullOrWhiteSpace($imagePath) -or -not (Test-Path -LiteralPath $imagePath -PathType Leaf)) {
            throw '请先在“图片或 ICO”里选择要作为本工具图标的图片。'
        }

        $installDir = Resolve-SelfInstallDirForUi
        $updaterEntry = Resolve-SelfUpdaterEntryForUi -InstallDir $installDir
        $appExePath = Join-Path $installDir 'AppIconChanger.exe'

        $answer = [System.Windows.MessageBox]::Show(
            "将关闭当前 AppIconChanger，由独立 Updater 替换本工具的 EXE、卸载器和快捷方式图标，然后重新打开。`r`n`r`n安装目录：`r`n$installDir`r`n`r`n继续？",
            '更换本工具图标 / Change this tool icon',
            'YesNo',
            'Warning'
        )
        if ($answer -ne 'Yes') {
            Add-Log '[INFO] 用户取消更换本工具图标。'
            return
        }

        $scriptArguments = @(
            '-SelfIcon',
            '-ImagePath', $imagePath,
            '-InstallDir', $installDir,
            '-AppExePath', $appExePath,
            '-WaitForProcessId', [string]$PID,
            '-Relaunch'
        )

        $launcherPid = Get-LauncherProcessIdForUi
        if ($launcherPid -gt 0) {
            $scriptArguments += @('-WaitForLauncherProcessId', [string]$launcherPid)
        }

        if ($updaterEntry.Kind -eq 'Exe') {
            Add-Log "[INFO] 启动 Updater：$($updaterEntry.Path)"
            Start-Process -FilePath $updaterEntry.Path -ArgumentList (Join-ProcessArgumentsForUi -Arguments $scriptArguments) -WindowStyle Hidden | Out-Null
        }
        else {
            $powerShellExe = Get-PowerShellHostPath -RequireGui
            $launcherArguments = @('-NoProfile', '-STA', '-ExecutionPolicy', 'Bypass', '-File', $updaterEntry.Path) + $scriptArguments
            Add-Log "[INFO] 启动 Updater 脚本：$($updaterEntry.Path)"
            Start-Process -FilePath $powerShellExe -ArgumentList (Join-ProcessArgumentsForUi -Arguments $launcherArguments) -WindowStyle Hidden | Out-Null
        }

        Add-Log '[INFO] 当前窗口即将关闭，等待 Updater 完成后会自动重新打开。'
        $window.Close()
    }
}

function Invoke-WithUi {
    param(
        [scriptblock]$Action,
        [string]$BusyText,
        [string]$DoneText
    )

    Set-Status $BusyText
    $window.Cursor = [System.Windows.Input.Cursors]::Wait
    try {
        & $Action
        Set-Status $DoneText
    }
    catch {
        Add-Log "[ERROR] $($_.Exception.Message)"
        Set-Status '失败'
        [System.Windows.MessageBox]::Show($_.Exception.Message, 'App Icon Changer / 应用图标更换器', 'OK', 'Error') | Out-Null
    }
    finally {
        $window.Cursor = $null
    }
}

$BrowseShortcutButton.Add_Click({
    $path = Select-File -Title '选择快捷方式或程序 EXE' -Filter 'Shortcut or program (*.lnk;*.exe)|*.lnk;*.exe|Shortcut (*.lnk)|*.lnk|Program (*.exe)|*.exe' -InitialDirectory ([Environment]::GetFolderPath('Desktop'))
    if ($path) { $ShortcutBox.Text = $path }
})

$BrowseShortcutImageButton.Add_Click({
    $path = Select-File -Title '选择图片或 ICO' -Filter 'Images and icons (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.ico)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.ico|All files (*.*)|*.*' -InitialDirectory ([Environment]::GetFolderPath('MyPictures'))
    if ($path) { $ShortcutImageBox.Text = $path }
})

$PrecheckButton.Add_Click({
    Invoke-PrecheckFlow
})

$ExportDiagnosticsButton.Add_Click({
    Invoke-ExportDiagnosticsFlow
})

$SelfIconButton.Add_Click({
    Invoke-SelfIconChangeFlow
})

function Update-RefreshCacheRequirement {
    $requiresRefresh = [bool]$PatchExeResourceCheckBox.IsChecked -or [bool]$PatchRuntimeAssetsCheckBox.IsChecked
    if ($requiresRefresh) {
        $RefreshIconCacheCheckBox.IsChecked = $true
        $RefreshIconCacheCheckBox.IsEnabled = $false
        $RefreshIconCacheCheckBox.ToolTip = '增强模式会修改 EXE 或运行时图标；必须刷新缓存，避免 Windows 继续显示旧图标。'
        return
    }

    $RefreshIconCacheCheckBox.IsEnabled = $true
    $RefreshIconCacheCheckBox.ToolTip = '基础模式可按需关闭；增强模式会自动启用。'
}

$SelectAllEnhancementsCheckBox.Add_Checked({
    $PatchExeResourceCheckBox.IsChecked = $true
    $PatchRuntimeAssetsCheckBox.IsChecked = $true
    $RefreshIconCacheCheckBox.IsChecked = $true
    Update-RefreshCacheRequirement
})

$SelectAllEnhancementsCheckBox.Add_Unchecked({
    $PatchExeResourceCheckBox.IsChecked = $false
    $PatchRuntimeAssetsCheckBox.IsChecked = $false
    $RefreshIconCacheCheckBox.IsChecked = $false
    Update-RefreshCacheRequirement
})

$PatchExeResourceCheckBox.Add_Checked({
    Update-RefreshCacheRequirement
})

$PatchRuntimeAssetsCheckBox.Add_Checked({
    $PatchExeResourceCheckBox.IsChecked = $true
    Update-RefreshCacheRequirement
})

$PatchExeResourceCheckBox.Add_Unchecked({
    $PatchRuntimeAssetsCheckBox.IsChecked = $false
    Update-RefreshCacheRequirement
})

$PatchRuntimeAssetsCheckBox.Add_Unchecked({
    Update-RefreshCacheRequirement
})

Update-RefreshCacheRequirement

function Invoke-ShortcutApplyFlow {
    param([switch]$FromAdminRestart)

    Invoke-WithUi -BusyText '正在应用所选方案...' -DoneText '图标已处理' -Action {
        if ([string]::IsNullOrWhiteSpace($ShortcutBox.Text) -or [string]::IsNullOrWhiteSpace($ShortcutImageBox.Text)) {
            throw '请先选择快捷方式 / EXE 和图片。'
        }

        $ShortcutBox.Text = Normalize-UserPath $ShortcutBox.Text
        $ShortcutImageBox.Text = Normalize-UserPath $ShortcutImageBox.Text
        $useAdvancedPatch = [bool]$PatchExeResourceCheckBox.IsChecked -or [bool]$PatchRuntimeAssetsCheckBox.IsChecked
        $planText = Get-CurrentPlanText
        Add-Log $planText

        if ($useAdvancedPatch) {
            $runtimeAssetText = if ($PatchRuntimeAssetsCheckBox.IsChecked) { '，并同步修复运行时图标资产' } else { '' }
            $answer = [System.Windows.MessageBox]::Show(
                "增强方案会修改 EXE 图标资源并先创建备份；如果输入的是 .lnk，还会同步更新这个快捷方式图标$runtimeAssetText。`r`n`r`n如果目标程序正在运行，工具会先关闭它，未保存的数据可能丢失。继续？`r`n`r`nEnhanced mode patches EXE icon resources after creating a backup. If the target app is running, it will be closed first and unsaved data may be lost. Continue?",
                '确认应用增强方案 / Confirm enhanced apply',
                'YesNo',
                'Warning'
            )
            if ($answer -ne 'Yes') {
                Add-Log '[INFO] 用户取消增强方案。'
                return
            }

            $scriptArguments = New-PatchExeArguments

            if (-not (Test-IsAdmin)) {
                $adminAnswer = [System.Windows.MessageBox]::Show(
                    '增强方案通常需要管理员权限。是否申请一次管理员权限并直接执行当前修复？',
                    '需要管理员权限 / Administrator permission required',
                    'YesNo',
                    'Warning'
                )
                if ($adminAnswer -ne 'Yes') {
                    Add-Log '[INFO] 用户取消管理员权限请求。'
                    return
                }
            }

            $output = Invoke-ToolScript -ScriptPath $PatchExeScript -ScriptArguments $scriptArguments -Elevated:(-not (Test-IsAdmin))
            Add-Log $output
            [System.Windows.MessageBox]::Show('图标处理完成。请重新启动应用；必要时取消固定后重新固定任务栏或托盘图标。 / Done. Restart the app; if needed, unpin and re-pin the taskbar or tray icon.', 'App Icon Changer / 应用图标更换器', 'OK', 'Information') | Out-Null
            return
        }

        if ((Get-PathKind -Path $ShortcutBox.Text) -ne 'Shortcut') {
            throw '基础方案只支持 .lnk 快捷方式。要处理 EXE，请勾选“同步 EXE 图标资源”。'
        }

        $scriptArguments = @($ShortcutBox.Text, $ShortcutImageBox.Text, '-NoDialogs')
        if (-not $RefreshIconCacheCheckBox.IsChecked) {
            $scriptArguments += '-NoRefresh'
        }

        if (-not (Test-IsAdmin) -and (Test-ShortcutLikelyNeedsAdmin -Path $ShortcutBox.Text)) {
            $adminAnswer = [System.Windows.MessageBox]::Show(
                '这个快捷方式位于公共桌面或系统开始菜单，通常需要管理员权限。是否申请一次管理员权限并直接应用图标？',
                '需要管理员权限 / Administrator permission required',
                'YesNo',
                'Warning'
            )
            if ($adminAnswer -eq 'Yes') {
                $output = Invoke-ToolScript -ScriptPath $ChangeShortcutScript -ScriptArguments $scriptArguments -Elevated
                Add-Log $output
                [System.Windows.MessageBox]::Show('快捷方式图标处理完成。 / Shortcut icon processed.', 'App Icon Changer / 应用图标更换器', 'OK', 'Information') | Out-Null
            }
            else {
                Add-Log '[INFO] 用户取消管理员权限请求。'
            }
            return
        }

        if ($FromAdminRestart) {
            Add-Log '[INFO] 已以管理员身份重新打开，准备继续应用快捷方式图标。'
        }

        try {
            $output = Invoke-ToolScript -ScriptPath $ChangeShortcutScript -ScriptArguments $scriptArguments
        }
        catch {
            $message = $_.Exception.Message
            if (-not (Test-IsAdmin) -and $message -match 'Could not save|无法保存|Access.*denied|denied|拒绝访问') {
                $adminAnswer = [System.Windows.MessageBox]::Show(
                    '保存快捷方式失败，可能需要管理员权限。是否申请一次管理员权限并直接重试？',
                    '需要管理员权限 / Administrator permission required',
                    'YesNo',
                    'Warning'
                )
                if ($adminAnswer -eq 'Yes') {
                    $output = Invoke-ToolScript -ScriptPath $ChangeShortcutScript -ScriptArguments $scriptArguments -Elevated
                    Add-Log $output
                    [System.Windows.MessageBox]::Show('快捷方式图标处理完成。 / Shortcut icon processed.', 'App Icon Changer / 应用图标更换器', 'OK', 'Information') | Out-Null
                }
                else {
                    Add-Log '[INFO] 用户取消管理员权限请求。'
                }
                return
            }

            throw
        }

        Add-Log $output
        [System.Windows.MessageBox]::Show('快捷方式图标处理完成。 / Shortcut icon processed.', 'App Icon Changer / 应用图标更换器', 'OK', 'Information') | Out-Null
    }
}

$ApplyShortcutButton.Add_Click({
    Invoke-ShortcutApplyFlow
})

$OpenIconFolderButton.Add_Click({
    New-Item -ItemType Directory -Force -Path $IconStore | Out-Null
    Start-Process explorer.exe -ArgumentList (Quote-Arg $IconStore)
})

$BrowseRollbackSourceButton.Add_Click({
    $initialDirectory = Get-BackupBrowseDirectory
    $path = Select-File -Title '选择回滚备份文件' -Filter 'Backup files (*.exe;*.txt)|*.exe;*.txt|All files (*.*)|*.*' -InitialDirectory $initialDirectory
    if ($path) {
        $RollbackSourceBox.Text = $path
        $RollbackOptionsExpander.IsExpanded = $true
        return
    }

    $folder = Select-Folder -Description '也可以直接选择回滚备份文件夹' -SelectedPath $initialDirectory
    if ($folder) {
        $RollbackSourceBox.Text = $folder
        $RollbackOptionsExpander.IsExpanded = $true
    }
})

function Invoke-RollbackFlow {
    param(
        [switch]$FromAdminRestart,
        [switch]$UseSelectedBackup
    )

    $busyText = if ($UseSelectedBackup) { '正在回滚所选备份...' } else { '正在回滚最近备份...' }
    $doneText = if ($UseSelectedBackup) { '所选备份已回滚' } else { '最近备份已回滚' }

    Invoke-WithUi -BusyText $busyText -DoneText $doneText -Action {
        if ([string]::IsNullOrWhiteSpace($ExeBox.Text)) {
            throw '请先选择程序 EXE 或快捷方式。'
        }

        if ($UseSelectedBackup -and [string]::IsNullOrWhiteSpace($RollbackSourceBox.Text)) {
            throw '请先选择回滚备份文件或文件夹。'
        }

        if ($FromAdminRestart) {
            Add-Log '[INFO] 已以管理员身份重新打开，准备继续回滚。'
        }

        $RollbackSourceBox.Text = Normalize-UserPath $RollbackSourceBox.Text
        $answer = [System.Windows.MessageBox]::Show(
            $(if ($UseSelectedBackup) {
                "将使用所选备份覆盖当前 EXE。回滚前会先保存一份当前 EXE。`r`n`r`n备份：$($RollbackSourceBox.Text)`r`n继续？"
            }
            else {
                '将使用最近一次 AppIconChanger 备份覆盖当前 EXE。回滚前会先保存一份当前 EXE。继续？'
            }),
            $(if ($UseSelectedBackup) { '确认回滚所选备份 / Confirm selected restore' } else { '确认回滚最近备份 / Confirm latest restore' }),
            'YesNo',
            'Warning'
        )
        if ($answer -ne 'Yes') {
            Add-Log '[INFO] 用户取消回滚。'
            return
        }

        $ExeBox.Text = Normalize-UserPath $ExeBox.Text

        $scriptArguments = @($ExeBox.Text, '-NoDialogs', '-Force')
        if ($UseSelectedBackup) {
            $scriptArguments += @('-RestoreBackupPath', $RollbackSourceBox.Text)
        }
        else {
            $scriptArguments += '-RestoreLatest'
        }

        if (-not (Test-IsAdmin)) {
            $adminAnswer = [System.Windows.MessageBox]::Show(
                '回滚 EXE 需要写入程序文件，通常需要管理员权限。是否申请一次管理员权限并直接执行回滚？',
                '需要管理员权限 / Administrator permission required',
                'YesNo',
                'Warning'
            )
            if ($adminAnswer -ne 'Yes') {
                Add-Log '[INFO] 用户取消管理员权限请求。'
                return
            }
        }

        $output = Invoke-ToolScript -ScriptPath $PatchExeScript -ScriptArguments $scriptArguments -Elevated:(-not (Test-IsAdmin))
        Add-Log $output
        [System.Windows.MessageBox]::Show(
            $(if ($UseSelectedBackup) {
                '所选备份已回滚。请重新启动应用；必要时取消固定后重新固定任务栏。'
            }
            else {
                '最近备份已回滚。请重新启动应用；必要时取消固定后重新固定任务栏。'
            }),
            'App Icon Changer / 应用图标更换器',
            'OK',
            'Information'
        ) | Out-Null
    }
}

$RollbackButton.Add_Click({
    Invoke-RollbackFlow
})

$RefreshBackupsButton.Add_Click({
    Invoke-WithUi -BusyText '正在刷新备份列表...' -DoneText '备份列表已刷新' -Action {
        Refresh-BackupList
        $RollbackOptionsExpander.IsExpanded = $true
    }
})

$RollbackSelectedButton.Add_Click({
    $selected = $BackupListBox.SelectedItem
    if ($selected -and $selected.Tag) {
        $RollbackSourceBox.Text = [string]$selected.Tag
    }
    Invoke-RollbackFlow -UseSelectedBackup
})

$OpenExeFolderButton.Add_Click({
    Invoke-WithUi -BusyText '正在打开 EXE 所在文件夹...' -DoneText '已打开 EXE 所在文件夹' -Action {
        $resolvedExe = Resolve-AppPathForUi -Path $ExeBox.Text
        Add-Log "[INFO] 识别到 EXE：$resolvedExe"
        Start-Process explorer.exe -ArgumentList "/select,`"$resolvedExe`""
    }
})

Add-Log '[INFO] GUI 已启动。'
Add-Log "[INFO] 工具目录：$ScriptRoot"
Add-Log "[INFO] 工具版本：$ToolVersion"
Add-Log "[INFO] 图标保存目录：$IconStore"
Add-Log "[INFO] 当前 PowerShell：$((Get-Process -Id $PID).Path)"
Add-Log "[INFO] PowerShell 版本：$($PSVersionTable.PSVersion)"
if (-not [string]::IsNullOrWhiteSpace($RollbackSourceBox.Text)) {
    Add-Log "[INFO] 当前回滚备份：$($RollbackSourceBox.Text)"
}

if ($AutoApplyShortcut) {
    $window.Add_Loaded({
        $action = [Action]{
            Invoke-ShortcutApplyFlow -FromAdminRestart
        }
        [void]$window.Dispatcher.BeginInvoke($action, [System.Windows.Threading.DispatcherPriority]::Background)
    })
}
elseif ($AutoPatchExe) {
    $PatchExeResourceCheckBox.IsChecked = $true
    $window.Add_Loaded({
        $action = [Action]{
            Invoke-ShortcutApplyFlow -FromAdminRestart
        }
        [void]$window.Dispatcher.BeginInvoke($action, [System.Windows.Threading.DispatcherPriority]::Background)
    })
}
elseif ($AutoRollback) {
    $window.Add_Loaded({
        $action = [Action]{
            if ([string]::IsNullOrWhiteSpace($RollbackSourceBox.Text)) {
                Invoke-RollbackFlow -FromAdminRestart
            }
            else {
                Invoke-RollbackFlow -FromAdminRestart -UseSelectedBackup
            }
        }
        [void]$window.Dispatcher.BeginInvoke($action, [System.Windows.Threading.DispatcherPriority]::Background)
    })
}

[void]$window.ShowDialog()
