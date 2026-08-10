param(
    [switch]$SkipGuiSelfTest,
    [switch]$SkipPowerShell7,
    [switch]$SkipFrozenPackageCheck,
    [switch]$KeepTemp,
    [string]$ReportPath,
    [string]$InstallerPath
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$ScriptRoot = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$ToolVersion = '0.3.0-beta-validation'
$ChangeShortcutScript = Join-Path $ScriptRoot 'Change-App-Icon.ps1'
$PatchExeScript = Join-Path $ScriptRoot 'Patch-Exe-Icon.ps1'
$GuiScript = Join-Path $ScriptRoot 'AppIconChanger-GUI.ps1'
$DiagnosticsScript = Join-Path $ScriptRoot 'AppIconChanger-Diagnostics.ps1'
$IssuePackageScript = Join-Path $ScriptRoot 'AppIconChanger-IssuePackage.ps1'
$FailureResolverScript = Join-Path $ScriptRoot 'Resolve-AppIconChangerFailure.ps1'
$RegressionCaseScript = Join-Path $ScriptRoot 'New-AppIconChangerRegressionCase.ps1'
$RegressionRunnerScript = Join-Path $ScriptRoot 'Test-AppIconChangerRegressionCases.ps1'
$FieldEvidenceScript = Join-Path $ScriptRoot 'Test-AppIconChangerFieldEvidence.ps1'
$ReleaseReadinessScript = Join-Path $ScriptRoot 'Test-AppIconChangerReleaseReadiness.ps1'
$UpdaterScript = Join-Path $ScriptRoot 'AppIconChanger-Updater.ps1'
$BuildExeScript = Join-Path $ScriptRoot 'Build-ExePackage.ps1'
$BuildNativeCmd = Join-Path $ScriptRoot 'Build-Native.cmd'
$NativeSolution = Join-Path $ScriptRoot 'AppIconChanger.Native.sln'
$NativePackageProject = Join-Path $ScriptRoot 'AppIconChanger.Native.proj'
$NativeCommonProps = Join-Path $ScriptRoot 'NativeBuild.Common.props'
$NativeHighDpiConfig = Join-Path $ScriptRoot 'NativeUi.HighDpi.config'
$NativeUiManifest = Join-Path $ScriptRoot 'NativeUi.compat.manifest'
$NativeGuiProject = Join-Path $ScriptRoot 'NativeGui\AppIconChanger.Gui.csproj'
$NativeGuiSource = Join-Path $ScriptRoot 'NativeGui\Program.cs'
$NativeSelfTestProject = Join-Path $ScriptRoot 'NativeSelfTest\AppIconChanger.SelfTest.csproj'
$NativeUpdaterProject = Join-Path $ScriptRoot 'NativeUpdater\AppIconChanger.Updater.csproj'
$NativeInstallerProject = Join-Path $ScriptRoot 'NativeInstaller\AppIconChanger.Installer.csproj'
$NativeInstallerSource = Join-Path $ScriptRoot 'NativeInstaller\Program.cs'
$NativeInstallerManifest = Join-Path $ScriptRoot 'NativeInstaller\AppIconChanger.Installer.manifest'
$NativeBuildToolsProject = Join-Path $ScriptRoot 'NativeBuildTools\AppIconChanger.BuildTools.csproj'
$NativeBuildToolsSource = Join-Path $ScriptRoot 'NativeBuildTools\Program.cs'
$BuildInstallerNativeCmd = Join-Path $ScriptRoot 'Build-Installer-Native.cmd'
$BuildInstallerCmd = Join-Path $ScriptRoot 'Build-InstallerPackage.cmd'
$BuildReleaseNativeCmd = Join-Path $ScriptRoot 'Build-Release-Native.cmd'
$NativeShortcutSource = Join-Path $ScriptRoot 'NativeCore\NativeShortcutService.cs'
$NativeDetectionSource = Join-Path $ScriptRoot 'NativeCore\NativeAppDetectionService.cs'
$NativePwaSource = Join-Path $ScriptRoot 'NativeCore\NativePwaService.cs'
$NativeExeSource = Join-Path $ScriptRoot 'NativeCore\NativeExeIconService.cs'
$NativeDiagnosticsSource = Join-Path $ScriptRoot 'NativeCore\NativeDiagnosticsService.cs'
$NativeDpiSource = Join-Path $ScriptRoot 'NativeCore\NativeDpiService.cs'
$NativeBackupMaintenanceSource = Join-Path $ScriptRoot 'NativeCore\NativeBackupMaintenanceService.cs'
$NativeSelfIconUpdaterSource = Join-Path $ScriptRoot 'NativeCore\NativeSelfIconUpdaterService.cs'
$script:SelfTestStartTime = Get-Date
$script:CurrentSelfTestStep = '<startup>'
$script:SelfTestRecords = New-Object System.Collections.Generic.List[object]
if ([string]::IsNullOrWhiteSpace($ReportPath)) {
    $ReportPath = Join-Path ([System.IO.Path]::GetTempPath()) ("AppIconChanger-SelfTest-Report-{0}.json" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))
}

function Add-SelfTestRecord {
    param(
        [string]$Status,
        [string]$Message,
        [string]$Detail = ''
    )

    $script:SelfTestRecords.Add([pscustomobject]@{
        Time = (Get-Date).ToString('o')
        Status = $Status
        Step = $script:CurrentSelfTestStep
        Message = $Message
        Detail = $Detail
    }) | Out-Null
}

function Write-Step {
    param([string]$Message)
    $script:CurrentSelfTestStep = $Message
    Write-Host "[TEST] $Message" -ForegroundColor Cyan
}

function Write-Pass {
    param([string]$Message)
    Add-SelfTestRecord -Status 'passed' -Message $Message
    Write-Host "[PASS] $Message" -ForegroundColor Green
}

function Write-Skip {
    param([string]$Message)
    Add-SelfTestRecord -Status 'skipped' -Message $Message
    Write-Host "[SKIP] $Message" -ForegroundColor Yellow
}

function Quote-ReproArgument {
    param([string]$Value)

    if ($null -eq $Value) {
        return '""'
    }

    return '"' + ($Value -replace '"', '\"') + '"'
}

function Get-SelfTestReproCommand {
    param([switch]$NewReport)

    $arguments = New-Object System.Collections.Generic.List[string]
    if ($SkipGuiSelfTest) {
        $arguments.Add('-SkipGuiSelfTest') | Out-Null
    }
    if ($SkipPowerShell7) {
        $arguments.Add('-SkipPowerShell7') | Out-Null
    }
    if ($SkipFrozenPackageCheck) {
        $arguments.Add('-SkipFrozenPackageCheck') | Out-Null
    }
    if ($KeepTemp) {
        $arguments.Add('-KeepTemp') | Out-Null
    }
    if (-not [string]::IsNullOrWhiteSpace($InstallerPath)) {
        $arguments.Add('-InstallerPath') | Out-Null
        $arguments.Add($InstallerPath) | Out-Null
    }
    if ($NewReport) {
        $arguments.Add('-ReportPath') | Out-Null
        $arguments.Add('<report.json>') | Out-Null
    }
    elseif (-not [string]::IsNullOrWhiteSpace($ReportPath)) {
        $arguments.Add('-ReportPath') | Out-Null
        $arguments.Add($ReportPath) | Out-Null
    }

    $launcherExe = $env:APPICONCHANGER_LAUNCHER_EXE
    if (-not [string]::IsNullOrWhiteSpace($launcherExe) -and (Test-Path -LiteralPath $launcherExe -PathType Leaf)) {
        return ((@($launcherExe) + @($arguments.ToArray())) | ForEach-Object { Quote-ReproArgument $_ }) -join ' '
    }

    $scriptPath = if (-not [string]::IsNullOrWhiteSpace($PSCommandPath)) {
        $PSCommandPath
    }
    else {
        Join-Path $ScriptRoot 'AppIconChanger-SelfTest.ps1'
    }
    $powerShellPath = (Get-Process -Id $PID).Path
    if ([string]::IsNullOrWhiteSpace($powerShellPath)) {
        $powerShellPath = 'powershell.exe'
    }

    $powerShellArguments = New-Object System.Collections.Generic.List[string]
    foreach ($argument in @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $scriptPath)) {
        $powerShellArguments.Add($argument) | Out-Null
    }
    foreach ($argument in @($arguments.ToArray())) {
        $powerShellArguments.Add($argument) | Out-Null
    }

    return ((@($powerShellPath) + @($powerShellArguments.ToArray())) | ForEach-Object { Quote-ReproArgument $_ }) -join ' '
}

function Save-SelfTestReport {
    param(
        [string]$Status,
        [string]$FailureMessage = ''
    )

    $finishedAt = Get-Date
    $records = @()
    foreach ($record in $script:SelfTestRecords.ToArray()) {
        $records += [pscustomobject]@{
            Time = [string]$record.Time
            Status = [string]$record.Status
            Step = [string]$record.Step
            Message = [string]$record.Message
            Detail = [string]$record.Detail
        }
    }
    $passed = @($records | Where-Object { $_.Status -eq 'passed' })
    $skipped = @($records | Where-Object { $_.Status -eq 'skipped' })
    $failed = @($records | Where-Object { $_.Status -eq 'failed' })
    $exactReproCommand = Get-SelfTestReproCommand
    $report = [pscustomobject]@{
        ReportSchemaVersion = 'appiconchanger.selftest-report.v2'
        ToolVersion = $ToolVersion
        Status = $Status
        StartedAt = $script:SelfTestStartTime.ToString('o')
        FinishedAt = $finishedAt.ToString('o')
        DurationSeconds = [math]::Round(($finishedAt - $script:SelfTestStartTime).TotalSeconds, 3)
        FailureMessage = $FailureMessage
        Environment = [pscustomobject]@{
            OSVersion = [System.Environment]::OSVersion.VersionString
            PowerShellVersion = $PSVersionTable.PSVersion.ToString()
            PSEdition = if ($PSVersionTable.ContainsKey('PSEdition')) { $PSVersionTable.PSEdition } else { 'Desktop' }
            Is64BitOperatingSystem = [System.Environment]::Is64BitOperatingSystem
            Is64BitProcess = [System.Environment]::Is64BitProcess
            ProcessPath = (Get-Process -Id $PID).Path
            LauncherExe = $env:APPICONCHANGER_LAUNCHER_EXE
            LauncherPid = $env:APPICONCHANGER_LAUNCHER_PID
            ScriptRoot = $ScriptRoot
        }
        RunOptions = [pscustomobject]@{
            SkipGuiSelfTest = [bool]$SkipGuiSelfTest
            SkipPowerShell7 = [bool]$SkipPowerShell7
            SkipFrozenPackageCheck = [bool]$SkipFrozenPackageCheck
            KeepTemp = [bool]$KeepTemp
            InstallerPath = $InstallerPath
            ReportPath = $ReportPath
        }
        ReproCommand = $exactReproCommand
        ReproCommands = [pscustomobject]@{
            Exact = $exactReproCommand
            NewReport = Get-SelfTestReproCommand -NewReport
        }
        Counts = [pscustomobject]@{
            Passed = $passed.Count
            Skipped = $skipped.Count
            Failed = $failed.Count
            Total = $records.Count
        }
        Passed = @($passed)
        Skipped = @($skipped)
        Failed = @($failed)
        Records = $records
    }

    $reportParent = Split-Path -Parent $ReportPath
    if (-not [string]::IsNullOrWhiteSpace($reportParent)) {
        New-Item -ItemType Directory -Force -Path $reportParent | Out-Null
    }
    $report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $ReportPath -Encoding UTF8
    Write-Host "[INFO] Self-test report: $ReportPath"
}

function Assert-True {
    param(
        [bool]$Condition,
        [string]$Message
    )
    if (-not $Condition) {
        throw $Message
    }
}

function Assert-FileExists {
    param(
        [string]$Path,
        [string]$Message
    )
    Assert-True -Condition (Test-Path -LiteralPath $Path -PathType Leaf) -Message $Message
}

function Read-BackupInfoForTest {
    param([string]$BackupFolder)

    $infoPath = Join-Path $BackupFolder 'backup-info.txt'
    Assert-FileExists -Path $infoPath -Message "backup-info.txt is missing: $BackupFolder"

    $result = @{}
    foreach ($line in Get-Content -LiteralPath $infoPath -Encoding UTF8) {
        if ($line -match '^([^:]+):\s*(.*)$') {
            $result[$matches[1].Trim()] = $matches[2]
        }
    }

    return $result
}

function Assert-BackupInfoFields {
    param(
        [hashtable]$Info,
        [string[]]$Fields,
        [string]$Label
    )

    foreach ($field in $Fields) {
        Assert-True -Condition ($Info.ContainsKey($field) -and -not [string]::IsNullOrWhiteSpace([string]$Info[$field])) -Message "$Label backup-info is missing required field: $field"
    }
}

function Assert-BackupInfoValue {
    param(
        [hashtable]$Info,
        [string]$Field,
        [string]$Expected,
        [string]$Label
    )

    Assert-True -Condition ($Info.ContainsKey($Field)) -Message "$Label backup-info is missing field: $Field"
    Assert-True -Condition ([string]::Equals([string]$Info[$Field], $Expected, [System.StringComparison]::OrdinalIgnoreCase)) -Message "$Label backup-info field '$Field' expected '$Expected' but got '$($Info[$Field])'"
}

function Get-TestFileSha256 {
    param([string]$Path)

    $stream = [System.IO.File]::OpenRead($Path)
    try {
        $sha256 = [System.Security.Cryptography.SHA256]::Create()
        try {
            $hashBytes = $sha256.ComputeHash($stream)
            return ([System.BitConverter]::ToString($hashBytes) -replace '-', '')
        }
        finally {
            $sha256.Dispose()
        }
    }
    finally {
        $stream.Dispose()
    }
}

function Invoke-CheckedScript {
    param(
        [string]$ScriptPath,
        [string[]]$Arguments
    )

    $startInfo = New-Object System.Diagnostics.ProcessStartInfo
    $startInfo.FileName = (Get-Process -Id $PID).Path
    $startInfo.Arguments = "-NoProfile -ExecutionPolicy Bypass -File $(Quote-ArgForTest $ScriptPath)"
    foreach ($argument in @($Arguments)) {
        $startInfo.Arguments += " $(Quote-ArgForTest $argument)"
    }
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

    if (-not [string]::IsNullOrWhiteSpace($stdout)) {
        Write-Host $stdout.TrimEnd()
    }
    if (-not [string]::IsNullOrWhiteSpace($stderr)) {
        Write-Host $stderr.TrimEnd() -ForegroundColor Red
    }

    if ($process.ExitCode -ne 0) {
        throw "Script failed with exit code $($process.ExitCode): $ScriptPath"
    }
}

function Quote-ArgForTest {
    param([string]$Value)
    if ($null -eq $Value) {
        return '""'
    }

    return '"' + ($Value -replace '"', '\"') + '"'
}

function New-TestImage {
    param(
        [string]$Path,
        [System.Drawing.Color]$Color
    )

    $bitmap = New-Object System.Drawing.Bitmap 128, 128
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $brush = New-Object System.Drawing.SolidBrush $Color
    try {
        $graphics.Clear([System.Drawing.Color]::FromArgb(255, 250, 250, 255))
        $graphics.FillEllipse($brush, 18, 18, 92, 92)
        $bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        $brush.Dispose()
        $graphics.Dispose()
        $bitmap.Dispose()
    }
}

function New-TestShortcut {
    param(
        [string]$ShortcutPath,
        [string]$TargetPath
    )

    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($ShortcutPath)
    $shortcut.TargetPath = $TargetPath
    $shortcut.WorkingDirectory = Split-Path -Parent $TargetPath
    $shortcut.Save()
}

function Get-ShortcutIconLocationForTest {
    param([string]$ShortcutPath)

    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($ShortcutPath)
    return $shortcut.IconLocation
}

function Get-ShortcutInfoForTest {
    param([string]$ShortcutPath)

    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($ShortcutPath)
    return [pscustomobject]@{
        TargetPath = [string]$shortcut.TargetPath
        Arguments = [string]$shortcut.Arguments
        WorkingDirectory = [string]$shortcut.WorkingDirectory
        IconLocation = [string]$shortcut.IconLocation
    }
}

function Assert-ShortcutForTest {
    param(
        [string]$ShortcutPath,
        [string]$ExpectedTarget,
        [string]$ExpectedArguments = ''
    )

    Assert-FileExists -Path $ShortcutPath -Message "Shortcut was not created: $ShortcutPath"
    $shortcut = Get-ShortcutInfoForTest -ShortcutPath $ShortcutPath
    Assert-True -Condition ([string]::Equals($shortcut.TargetPath, $ExpectedTarget, [System.StringComparison]::OrdinalIgnoreCase)) -Message "Shortcut target mismatch: $ShortcutPath -> $($shortcut.TargetPath)"
    Assert-True -Condition ([string]::Equals($shortcut.Arguments, $ExpectedArguments, [System.StringComparison]::OrdinalIgnoreCase)) -Message "Shortcut arguments mismatch: $ShortcutPath -> $($shortcut.Arguments)"
    Assert-True -Condition ([string]::Equals($shortcut.IconLocation, "$ExpectedTarget,0", [System.StringComparison]::OrdinalIgnoreCase)) -Message "Shortcut icon mismatch: $ShortcutPath -> $($shortcut.IconLocation)"
}

function Test-PowerShellFilesParse {
    Write-Step 'Checking PowerShell syntax.'
    foreach ($fileName in @(
        'AppIconChanger-GUI.ps1',
        'Change-App-Icon.ps1',
        'Patch-Exe-Icon.ps1',
        'AppIconChanger-Diagnostics.ps1',
        'AppIconChanger-IssuePackage.ps1',
        'Resolve-AppIconChangerFailure.ps1',
        'New-AppIconChangerRegressionCase.ps1',
        'Test-AppIconChangerRegressionCases.ps1',
        'Test-AppIconChangerFieldEvidence.ps1',
        'Merge-AppIconChangerFieldReports.ps1',
        'Test-AppIconChangerReleaseReadiness.ps1',
        'AppIconChanger-Updater.ps1',
        'AppIconChanger-SelfTest.ps1'
    )) {
        $path = Join-Path $ScriptRoot $fileName
        $tokens = $null
        $errors = $null
        [System.Management.Automation.Language.Parser]::ParseFile($path, [ref]$tokens, [ref]$errors) | Out-Null
        Assert-True -Condition ($errors.Count -eq 0) -Message "Parser errors in $fileName`r`n$($errors | Out-String)"
    }
    Write-Pass 'PowerShell syntax check passed.'
}

function Test-NativeCoreContract {
    Write-Step 'Checking native Core source contract.'
    Assert-FileExists -Path $BuildExeScript -Message 'Build-ExePackage.ps1 is missing.'
    Assert-FileExists -Path $BuildNativeCmd -Message 'Build-Native.cmd is missing.'
    Assert-FileExists -Path $NativeSolution -Message 'Native solution is missing.'
    Assert-FileExists -Path $NativePackageProject -Message 'Native package project is missing.'
    Assert-FileExists -Path $NativeCommonProps -Message 'Native common project properties are missing.'
    Assert-FileExists -Path $NativeHighDpiConfig -Message 'Native high-DPI application configuration is missing.'
    Assert-FileExists -Path $NativeUiManifest -Message 'Native Windows compatibility manifest is missing.'
    Assert-FileExists -Path $NativeGuiProject -Message 'Native GUI project is missing.'
    Assert-FileExists -Path $NativeGuiSource -Message 'Native GUI source is missing.'
    Assert-FileExists -Path $NativeSelfTestProject -Message 'Native self-test project is missing.'
    Assert-FileExists -Path $NativeUpdaterProject -Message 'Native updater project is missing.'
    Assert-FileExists -Path $NativeInstallerProject -Message 'Native installer project is missing.'
    Assert-FileExists -Path $NativeInstallerSource -Message 'Native installer source is missing.'
    Assert-FileExists -Path $NativeInstallerManifest -Message 'Native installer DPI manifest is missing.'
    Assert-FileExists -Path $NativeBuildToolsProject -Message 'Native build-tools project is missing.'
    Assert-FileExists -Path $NativeBuildToolsSource -Message 'Native build-tools source is missing.'
    Assert-FileExists -Path $BuildInstallerNativeCmd -Message 'Native installer build command is missing.'
    Assert-FileExists -Path $BuildInstallerCmd -Message 'Installer compatibility build command is missing.'
    Assert-FileExists -Path $BuildReleaseNativeCmd -Message 'Native versioned release build command is missing.'
    Assert-FileExists -Path $NativeShortcutSource -Message 'Native shortcut Core source is missing.'
    Assert-FileExists -Path $NativeDetectionSource -Message 'Native detection Core source is missing.'
    Assert-FileExists -Path $NativePwaSource -Message 'Native PWA Core source is missing.'
    Assert-FileExists -Path $NativeExeSource -Message 'Native EXE Core source is missing.'
    Assert-FileExists -Path $NativeDiagnosticsSource -Message 'Native diagnostics Core source is missing.'
    Assert-FileExists -Path $NativeDpiSource -Message 'Native DPI Core source is missing.'
    Assert-FileExists -Path $NativeBackupMaintenanceSource -Message 'Native backup maintenance Core source is missing.'
    Assert-FileExists -Path $NativeSelfIconUpdaterSource -Message 'Native self-icon updater Core source is missing.'

    $nativeSource = Get-Content -LiteralPath $NativeShortcutSource -Raw
    $nativeDetectionSourceText = Get-Content -LiteralPath $NativeDetectionSource -Raw
    $nativePwaSourceText = Get-Content -LiteralPath $NativePwaSource -Raw
    $nativeExeSourceText = Get-Content -LiteralPath $NativeExeSource -Raw
    $nativeDiagnosticsSourceText = Get-Content -LiteralPath $NativeDiagnosticsSource -Raw
    $nativeDpiSourceText = Get-Content -LiteralPath $NativeDpiSource -Raw
    $nativeBackupMaintenanceSourceText = Get-Content -LiteralPath $NativeBackupMaintenanceSource -Raw
    $nativeSelfIconUpdaterSourceText = Get-Content -LiteralPath $NativeSelfIconUpdaterSource -Raw
    $nativeGuiSourceText = Get-Content -LiteralPath $NativeGuiSource -Raw
    $nativeGuiProjectText = Get-Content -LiteralPath $NativeGuiProject -Raw
    $nativeSelfTestProjectText = Get-Content -LiteralPath $NativeSelfTestProject -Raw
    $nativeSelfTestSourceText = Get-Content -LiteralPath (Join-Path $ScriptRoot 'NativeSelfTest\Program.cs') -Raw
    $nativeUpdaterProjectText = Get-Content -LiteralPath $NativeUpdaterProject -Raw
    $nativeInstallerProjectText = Get-Content -LiteralPath $NativeInstallerProject -Raw
    $nativeInstallerSourceText = Get-Content -LiteralPath $NativeInstallerSource -Raw
    $nativeBuildToolsProjectText = Get-Content -LiteralPath $NativeBuildToolsProject -Raw
    $nativeBuildToolsSourceText = Get-Content -LiteralPath $NativeBuildToolsSource -Raw
    $nativeCommonPropsText = Get-Content -LiteralPath $NativeCommonProps -Raw
    $nativeHighDpiConfigText = Get-Content -LiteralPath $NativeHighDpiConfig -Raw
    $nativeUiManifestText = Get-Content -LiteralPath $NativeUiManifest -Raw
    $nativeInstallerManifestText = Get-Content -LiteralPath $NativeInstallerManifest -Raw
    $nativePackageProjectText = Get-Content -LiteralPath $NativePackageProject -Raw
    $buildNativeText = Get-Content -LiteralPath $BuildNativeCmd -Raw
    $buildInstallerNativeText = Get-Content -LiteralPath $BuildInstallerNativeCmd -Raw
    $buildInstallerText = Get-Content -LiteralPath $BuildInstallerCmd -Raw
    $buildReleaseNativeText = Get-Content -LiteralPath $BuildReleaseNativeCmd -Raw
    foreach ($marker in @(
        'internal static class NativeShortcutService',
        'NativeShortcutApplyResult Apply',
        'NativeShortcutRestoreResult Restore',
        'Schema: appiconchanger.backup.v1',
        'Backup type: shortcut-only',
        'public static void SelfTest()',
        'SHChangeNotify',
        'WScript.Shell'
    )) {
        Assert-True -Condition $nativeSource.Contains($marker) -Message "Native Core source marker is missing: $marker"
    }
    foreach ($marker in @(
        'internal static class NativeAppDetectionService',
        'public static bool TryDetect',
        'public static void SelfTest()',
        'chrome-pwa',
        'squirrel',
        'system-launcher',
        'flutter'
    )) {
        Assert-True -Condition $nativeDetectionSourceText.Contains($marker) -Message "Native detection source marker is missing: $marker"
    }
    foreach ($marker in @(
        'internal static class NativePwaService',
        'NativePwaResult Apply',
        'NativePwaResult Restore',
        'Backup type: pwa',
        'WriteBinaryMd5',
        'chrome-pwa',
        'edge-pwa',
        'public static void SelfTest()'
    )) {
        Assert-True -Condition $nativePwaSourceText.Contains($marker) -Message "Native PWA source marker is missing: $marker"
    }
    foreach ($marker in @(
        'internal static class NativeExeIconService',
        'NativeExeIconResult Apply',
        'NativeExeIconResult Restore',
        'BeginUpdateResource',
        'UpdateResource',
        'Backup type: "',
        'Native core: exe-resource-runtime-v1',
        'runtime-assets-info.txt',
        'FindRuntimeAssetTargets',
        'public static void SelfTest()'
    )) {
        Assert-True -Condition $nativeExeSourceText.Contains($marker) -Message "Native EXE source marker is missing: $marker"
    }
    foreach ($marker in @(
        'internal static class NativeDiagnosticsService',
        'ExportDiagnostics',
        'ExportIssuePackage',
        'PowerShell process required: no',
        'DPI awareness:',
        'DPI configuration source:',
        'includesUserImageContent',
        'ZipArchive',
        'public static void SelfTest()'
    )) {
        Assert-True -Condition $nativeDiagnosticsSourceText.Contains($marker) -Message "Native diagnostics source marker is missing: $marker"
    }
    foreach ($marker in @(
        'internal static class NativeDpiService',
        'GetThreadDpiAwarenessContext',
        'PerMonitorV2',
        'AssertConfigurationFile',
        'ScaleLogical'
    )) {
        Assert-True -Condition $nativeDpiSourceText.Contains($marker) -Message "Native DPI source marker is missing: $marker"
    }
    foreach ($marker in @(
        'internal static class NativeBackupMaintenanceService',
        'public static string Cleanup',
        'CleanupValidatedFolders',
        'Backup cleanup candidate escaped',
        'public static void SelfTest()'
    )) {
        Assert-True -Condition $nativeBackupMaintenanceSourceText.Contains($marker) -Message "Native backup maintenance source marker is missing: $marker"
    }
    foreach ($marker in @(
        'internal static class NativeSelfIconUpdaterService',
        'NativeExeIconService.PatchExecutableResource',
        'AppIconChanger_SelfIconBackups',
        'Backend: native-csharp',
        'RepairShortcuts',
        'internal static void SelfTest()'
    )) {
        Assert-True -Condition $nativeSelfIconUpdaterSourceText.Contains($marker) -Message "Native self-icon updater source marker is missing: $marker"
    }
    foreach ($marker in @(
        '--native-shortcut-apply',
        '--native-shortcut-restore',
        '--native-pwa-apply',
        '--native-pwa-restore',
        '--native-exe-apply',
        '--native-exe-restore',
        '--native-detect',
        '--native-core-selftest',
        'ApplyBasicShortcut',
        'NativeAppDetectionService.TryDetect',
        'NativePwaService.Apply',
        'NativePwaService.Restore',
        'NativeExeIconService.Apply',
        'NativeExeIconService.Restore',
        'NativeDiagnosticsService.ExportDiagnostics',
        'NativeDiagnosticsService.ExportIssuePackage',
        'NativeBackupMaintenanceService.Cleanup',
        'NativeSelfIconUpdaterService.SelfTest',
        'NativeDpiService.AssertPerMonitorV2(true)',
        'OnDpiChanged',
        'FitWindowToWorkingArea',
        'RuntimeContext.Create()'
    )) {
        Assert-True -Condition $nativeGuiSourceText.Contains($marker) -Message "Native GUI integration marker is missing: $marker"
    }
    foreach ($forbidden in @(
        'RunPowerShell',
        'SelectPowerShellHost',
        'FindPowerShellCandidates',
        'RunScriptElevated',
        'run-elevated.ps1',
        'class Payload',
        'class ScriptResult'
    )) {
        Assert-True -Condition (-not $nativeGuiSourceText.Contains($forbidden)) -Message "Native GUI still contains a legacy PowerShell backend marker: $forbidden"
    }
    Assert-True -Condition $nativeGuiProjectText.Contains('<AssemblyName>AppIconChanger</AssemblyName>') -Message 'Native GUI project assembly name is incorrect.'
    Assert-True -Condition $nativeSelfTestProjectText.Contains('<AssemblyName>AppIconChanger-SelfTest</AssemblyName>') -Message 'Native self-test project assembly name is incorrect.'
    Assert-True -Condition $nativeSelfTestSourceText.Contains('appiconchanger.native-selftest-report.v1') -Message 'Native self-test JSON report schema is missing.'
    Assert-True -Condition $nativeSelfTestSourceText.Contains('PowerShellRequired') -Message 'Native self-test environment report does not declare the PowerShell boundary.'
    Assert-True -Condition $nativeSelfTestSourceText.Contains('RunGuiSelfTest') -Message 'Native self-test does not cover GUI integration and layout.'
    Assert-True -Condition $nativeSelfTestSourceText.Contains('ReproCommand') -Message 'Native self-test report does not include a reproduction command.'
    Assert-True -Condition $nativeUpdaterProjectText.Contains('<AssemblyName>AppIconChanger-Updater</AssemblyName>') -Message 'Native updater project assembly name is incorrect.'
    Assert-True -Condition $nativeInstallerProjectText.Contains('<AssemblyName>AppIconChangerSetup</AssemblyName>') -Message 'Native installer project assembly name is incorrect.'
    Assert-True -Condition $nativeInstallerProjectText.Contains('<LogicalName>AppIconChanger.Payload.zip</LogicalName>') -Message 'Native installer does not embed the package payload resource.'
    Assert-True -Condition $nativeInstallerProjectText.Contains('<ApplicationManifest>AppIconChanger.Installer.manifest</ApplicationManifest>') -Message 'Native installer does not embed its PerMonitorV2 manifest.'
    Assert-True -Condition $nativeInstallerSourceText.Contains('AppIconChanger.Payload.zip') -Message 'Native installer does not read the embedded package payload.'
    Assert-True -Condition $nativeInstallerSourceText.Contains('AutoScaleMode = AutoScaleMode.Dpi') -Message 'Native installer does not enable DPI form scaling.'
    Assert-True -Condition $nativeInstallerSourceText.Contains('AssertDpiLayout') -Message 'Native installer does not run its DPI layout audit.'
    Assert-True -Condition (-not $nativeInstallerSourceText.Contains('PayloadChunks')) -Message 'Native installer still contains generated Base64 payload chunks.'
    Assert-True -Condition $nativeBuildToolsProjectText.Contains('<AssemblyName>AppIconChanger.BuildTools</AssemblyName>') -Message 'Native build-tools project assembly name is incorrect.'
    Assert-True -Condition $nativeBuildToolsSourceText.Contains('ZipArchive') -Message 'Native build tools do not create the installer payload ZIP.'
    Assert-True -Condition $nativeBuildToolsSourceText.Contains('appiconchanger.release-manifest.v1') -Message 'Native build tools do not generate a release manifest.'
    Assert-True -Condition $nativeBuildToolsSourceText.Contains('ComputeSha256') -Message 'Native release manifest does not hash artifacts.'
    Assert-True -Condition $nativeBuildToolsSourceText.Contains('VerifyRelease') -Message 'Native build tools do not verify release ZIP boundaries.'
    Assert-True -Condition $nativeCommonPropsText.Contains('<ApplicationIcon>..\Resources\ProductIcon.ico</ApplicationIcon>') -Message 'Native projects do not embed the product icon.'
    Assert-True -Condition $nativeCommonPropsText.Contains('<ApplicationManifest>..\NativeUi.compat.manifest</ApplicationManifest>') -Message 'Native projects do not embed the Windows compatibility manifest.'
    Assert-True -Condition $nativeCommonPropsText.Contains('<AppConfig>..\NativeUi.HighDpi.config</AppConfig>') -Message 'Native projects do not use the shared high-DPI configuration.'
    Assert-True -Condition ($nativeHighDpiConfigText.Contains('DpiAwareness') -and $nativeHighDpiConfigText.Contains('PerMonitorV2') -and $nativeHighDpiConfigText.Contains('EnableWindowsFormsHighDpiAutoResizing')) -Message 'Native high-DPI application configuration is incomplete.'
    Assert-True -Condition $nativeUiManifestText.Contains('{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}') -Message 'Native compatibility manifest does not declare Windows 10 support.'
    Assert-True -Condition ($nativeInstallerManifestText.Contains('PerMonitorV2') -and $nativeInstallerManifestText.Contains('true/pm')) -Message 'Native installer manifest does not declare PerMonitorV2 with a per-monitor fallback.'
    Assert-True -Condition $nativePackageProjectText.Contains('<Target Name="Package"') -Message 'Native package project target is missing.'
    Assert-True -Condition $nativePackageProjectText.Contains('<Target Name="Installer"') -Message 'Native installer project target is missing.'
    Assert-True -Condition $nativePackageProjectText.Contains('<Target Name="ReleaseArtifacts"') -Message 'Native versioned release target is missing.'
    Assert-True -Condition $nativePackageProjectText.Contains('AppIconChanger-Source-$(ReleaseVersion)-$(ReleaseStamp).zip') -Message 'Native source release artifact is missing.'
    Assert-True -Condition $nativePackageProjectText.Contains('verify-release') -Message 'Native release target does not enforce ZIP boundary verification.'
    Assert-True -Condition $nativePackageProjectText.Contains('AppIconChanger-SelfTest.exe') -Message 'Native package project does not include the self-test executable.'
    Assert-True -Condition $nativePackageProjectText.Contains('AppIconChanger.exe.config') -Message 'Native package project does not include the GUI high-DPI configuration.'
    Assert-True -Condition $nativePackageProjectText.Contains('AppIconChanger-SelfTest.exe.config') -Message 'Native package project does not include the self-test high-DPI configuration.'
    Assert-True -Condition $nativePackageProjectText.Contains('AppIconChanger-Updater.exe.config') -Message 'Native package project does not include the updater high-DPI configuration.'
    Assert-True -Condition $buildNativeText.Contains('AppIconChanger.Native.proj') -Message 'Build-Native.cmd does not invoke the native package project.'
    Assert-True -Condition $buildInstallerNativeText.Contains('/t:Installer') -Message 'Build-Installer-Native.cmd does not invoke the native installer target.'
    Assert-True -Condition $buildInstallerText.Contains('Build-Installer-Native.cmd') -Message 'Build-InstallerPackage.cmd does not delegate to the native installer build.'
    Assert-True -Condition $buildReleaseNativeText.Contains('/t:ReleaseArtifacts') -Message 'Build-Release-Native.cmd does not invoke the native release target.'
    Write-Pass 'Native Core source contract passed.'
}

function Test-GuiSelfTest {
    if ($SkipGuiSelfTest) {
        Write-Skip 'GUI self-test skipped.'
        return
    }

    Write-Step 'Running GUI self-test with Windows PowerShell.'
    powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File $GuiScript -SelfTest
    Assert-True -Condition ($LASTEXITCODE -eq 0) -Message 'Windows PowerShell GUI self-test failed.'
    Write-Pass 'Windows PowerShell GUI self-test passed.'

    if ($SkipPowerShell7) {
        Write-Skip 'PowerShell 7 GUI self-test skipped.'
        return
    }

    $pwsh = Get-Command pwsh.exe -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source
    if (-not $pwsh) {
        Write-Skip 'pwsh.exe was not found.'
        return
    }

    Write-Step 'Running GUI self-test with PowerShell 7.'
    & $pwsh -NoProfile -STA -ExecutionPolicy Bypass -File $GuiScript -SelfTest
    Assert-True -Condition ($LASTEXITCODE -eq 0) -Message 'PowerShell 7 GUI self-test failed.'
    Write-Pass 'PowerShell 7 GUI self-test passed.'
}

function Test-FrozenPackages {
    if ($SkipFrozenPackageCheck) {
        Write-Skip 'Frozen package check skipped.'
        return
    }

    Write-Step 'Checking frozen share packages were not rebuilt.'
    $expectedLength = 24910
    $expectedTime = '2026-06-09 11:15:09'
    $packagePaths = New-Object System.Collections.Generic.List[string]
    $desktop = [Environment]::GetFolderPath('Desktop')
    if (-not [string]::IsNullOrWhiteSpace($desktop)) {
        $packagePaths.Add((Join-Path $desktop 'AppIconChanger.zip')) | Out-Null
    }
    if (-not [string]::IsNullOrWhiteSpace($env:APPICONCHANGER_FROZEN_PACKAGE_PATH)) {
        $packagePaths.Add([System.IO.Path]::GetFullPath($env:APPICONCHANGER_FROZEN_PACKAGE_PATH)) | Out-Null
    }

    foreach ($packagePath in $packagePaths) {
        if (-not (Test-Path -LiteralPath $packagePath -PathType Leaf)) {
            Write-Skip "Package not found: $packagePath"
            continue
        }

        $item = Get-Item -LiteralPath $packagePath
        Assert-True -Condition ($item.Length -eq $expectedLength) -Message "Frozen package size changed: $packagePath"
        Assert-True -Condition ($item.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss') -eq $expectedTime) -Message "Frozen package timestamp changed: $packagePath"
    }

    Write-Pass 'Frozen package check passed.'
}

function Test-InstallerPackage {
    if ([string]::IsNullOrWhiteSpace($InstallerPath)) {
        Write-Skip 'Installer self-test skipped; no -InstallerPath was provided.'
        return
    }

    $setupPath = (Resolve-Path -LiteralPath $InstallerPath -ErrorAction Stop).ProviderPath
    Write-Step "Running installer self-test: $setupPath"

    $installBase = Join-Path ([System.IO.Path]::GetTempPath()) ("AppIconChanger-InstallerSelfTest-" + [Guid]::NewGuid().ToString('N'))
    $installDir = Join-Path $installBase 'AppIconChanger'
    $desktopDir = Join-Path $installBase 'DesktopLinks'
    $startMenuDir = Join-Path $installBase 'StartMenuLinks'
    $installedReport = Join-Path $installBase 'installed-selftest-report.json'

    New-Item -ItemType Directory -Force -Path $installBase, $desktopDir, $startMenuDir | Out-Null
    try {
        $installArgs = @(
            '/quiet',
            "/dir=$installDir",
            "/desktopdir=$desktopDir",
            "/startmenudir=$startMenuDir"
        )
        $installProcess = Start-Process -FilePath $setupPath -ArgumentList $installArgs -Wait -PassThru
        Assert-True -Condition ($installProcess.ExitCode -eq 0) -Message "Installer failed with exit code $($installProcess.ExitCode)."

        $mainExe = Join-Path $installDir 'AppIconChanger.exe'
        $selfTestExe = Join-Path $installDir 'AppIconChanger-SelfTest.exe'
        $updaterExe = Join-Path $installDir 'AppIconChanger-Updater.exe'
        $uninstallExe = Join-Path $installDir 'Uninstall-AppIconChanger.exe'
        Assert-FileExists -Path $mainExe -Message 'Installed AppIconChanger.exe was not found.'
        Assert-FileExists -Path $selfTestExe -Message 'Installed AppIconChanger-SelfTest.exe was not found.'
        Assert-FileExists -Path $updaterExe -Message 'Installed AppIconChanger-Updater.exe was not found.'
        Assert-FileExists -Path $uninstallExe -Message 'Installed Uninstall-AppIconChanger.exe was not found.'
        Assert-True -Condition (@(Get-ChildItem -LiteralPath $installDir -Recurse -File -Filter '*.ps1').Count -eq 0) -Message 'Native production install contains PowerShell scripts.'
        foreach ($legacyName in @('Change-App-Icon.exe', 'Patch-Exe-Icon.exe', 'AppIconChanger-Diagnostics.exe', 'Resolve-AppIconChangerFailure.exe')) {
            Assert-True -Condition (-not (Test-Path -LiteralPath (Join-Path $installDir $legacyName))) -Message "Legacy wrapper should not be present in the native production install: $legacyName"
        }

        Assert-ShortcutForTest -ShortcutPath (Join-Path $desktopDir 'App Icon Changer.lnk') -ExpectedTarget $mainExe
        $startMenuAppDir = Join-Path $startMenuDir 'App Icon Changer'
        Assert-ShortcutForTest -ShortcutPath (Join-Path $startMenuAppDir 'App Icon Changer.lnk') -ExpectedTarget $mainExe
        Assert-ShortcutForTest -ShortcutPath (Join-Path $startMenuAppDir 'Run Self Test.lnk') -ExpectedTarget $selfTestExe
        Assert-ShortcutForTest -ShortcutPath (Join-Path $startMenuAppDir 'Uninstall App Icon Changer.lnk') -ExpectedTarget $uninstallExe -ExpectedArguments '/uninstall'

        $selfTestProcess = Start-Process -FilePath $selfTestExe -ArgumentList @('-SkipGuiSelfTest', '-SkipPowerShell7', '-SkipFrozenPackageCheck', '-ReportPath', $installedReport) -Wait -PassThru
        Assert-True -Condition ($selfTestProcess.ExitCode -eq 0) -Message "Installed self-test failed with exit code $($selfTestProcess.ExitCode)."
        Assert-FileExists -Path $installedReport -Message 'Installed self-test report was not created.'
        $installedSelfTestReport = Get-Content -LiteralPath $installedReport -Raw | ConvertFrom-Json
        Assert-True -Condition ($installedSelfTestReport.ReportSchemaVersion -eq 'appiconchanger.native-selftest-report.v1') -Message 'Installed self-test report schema is incorrect.'
        Assert-True -Condition ($installedSelfTestReport.Status -eq 'passed') -Message 'Installed self-test report did not pass.'
        Assert-True -Condition ([int]$installedSelfTestReport.Counts.Failed -eq 0) -Message 'Installed self-test report contains failed records.'
        Assert-True -Condition ($installedSelfTestReport.Environment.PowerShellRequired -eq $false) -Message 'Installed self-test report incorrectly requires PowerShell.'
        Assert-True -Condition (-not [string]::IsNullOrWhiteSpace([string]$installedSelfTestReport.ReproCommand)) -Message 'Installed self-test report is missing a reproduction command.'

        $uninstallProcess = Start-Process -FilePath $uninstallExe -ArgumentList @('/uninstall', '/quiet') -Wait -PassThru
        Assert-True -Condition ($uninstallProcess.ExitCode -eq 0) -Message "Uninstaller failed with exit code $($uninstallProcess.ExitCode)."
        Write-Pass 'Installer self-test passed.'
    }
    finally {
        if ($KeepTemp) {
            Write-Host "[INFO] Kept installer self-test root: $installBase"
        }
        else {
            Remove-Item -LiteralPath $installBase -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

function Test-ReleaseReadinessSchema {
    Write-Step 'Running release readiness JSON schema smoke test.'

    $testRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("AppIconChanger-ReadinessSelfTest-" + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force -Path $testRoot | Out-Null

    try {
        $artifactPaths = @{}
        foreach ($artifactName in @(
            'Documentation consistency report',
            'Source self-test report',
            'EXE package zip',
            'EXE package self-test report',
            'Failure resolver report',
            'Installer setup',
            'Installer package zip',
            'Installer self-test report',
            'Protected package zip',
            'Protected package self-test report',
            'Merged field evidence JSON'
        )) {
            $safeName = ($artifactName -replace '[^A-Za-z0-9_.-]+', '-').Trim('-')
            $artifactPath = Join-Path $testRoot "$safeName.txt"
            'self-test artifact' | Set-Content -LiteralPath $artifactPath -Encoding UTF8
            $artifactPaths[$artifactName] = $artifactPath
        }

        $acceptancePath = Join-Path $testRoot 'acceptance-report.json'
        $acceptanceArtifacts = foreach ($artifactName in $artifactPaths.Keys) {
            [pscustomobject]@{
                Name = $artifactName
                Kind = 'self-test'
                Path = $artifactPaths[$artifactName]
                Exists = $true
            }
        }
        [pscustomobject]@{
            Status = 'passed'
            Counts = [pscustomobject]@{
                Passed = 10
                Skipped = 0
                Failed = 0
                Total = 10
            }
            Artifacts = @($acceptanceArtifacts)
        } | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $acceptancePath -Encoding UTF8

        $fieldPath = Join-Path $testRoot 'field-evidence.json'
        $fieldEvidenceRoot = Join-Path $testRoot 'field-evidence-files'
        New-Item -ItemType Directory -Force -Path $fieldEvidenceRoot | Out-Null
        function New-SyntheticEvidenceFile {
            param([string]$Name)

            $safeName = ($Name -replace '[^A-Za-z0-9_.-]+', '-').Trim('-')
            if ([string]::IsNullOrWhiteSpace($safeName)) {
                $safeName = [Guid]::NewGuid().ToString('N')
            }
            $path = Join-Path $fieldEvidenceRoot "$safeName.txt"
            "synthetic field evidence: $Name" | Set-Content -LiteralPath $path -Encoding UTF8
            return $path
        }
        $deviceRows = for ($i = 1; $i -le 3; $i++) {
            [pscustomobject]@{
                ComputerName = "Device-$i"
                Windows = 'Windows 11'
                PowerShell7 = 'present'
                Permission = 'standard user'
                SmartScreen = 'recorded'
                SelfTest = 'passed'
                InstallerSelfTest = 'passed'
                Result = 'passed'
                Evidence = (New-SyntheticEvidenceFile -Name "evidence-device-$i")
            }
        }
        $appRows = foreach ($kind in @('normal', 'flutter', 'squirrel', 'pwa', 'wsl', 'program-files')) {
            [pscustomobject]@{
                Kind = $kind
                Example = "$kind example"
                ExpectedDetection = "$kind detection"
                RequiredChecks = "$kind checks"
                PassCriteria = "$kind pass criteria"
                Result = 'passed'
                Evidence = (New-SyntheticEvidenceFile -Name "$kind evidence")
            }
        }
        $dpiRows = foreach ($scale in @('100%', '125%', '150%', '200%')) {
            [pscustomobject]@{
                Scale = $scale
                Result = 'passed'
                Evidence = (New-SyntheticEvidenceFile -Name "$scale screenshot")
            }
        }
        [pscustomobject]@{
            Package = [pscustomobject]@{
                PackageRoot = [pscustomobject]@{ Exists = $true }
                PackageZip = [pscustomobject]@{ Exists = $true }
                Installer = [pscustomobject]@{ Exists = $true }
                PackagePs1Count = 0
                RequiredFiles = @()
            }
            DeviceMatrix = @($deviceRows)
            AppMatrix = @($appRows)
            DpiMatrix = @($dpiRows)
        } | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $fieldPath -Encoding UTF8

        $fieldGatePath = Join-Path $testRoot 'field-evidence-gate.json'
        $fieldGateOutput = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $FieldEvidenceScript -FieldReportPath $fieldPath -ReportPath $fieldGatePath 2>&1 | Out-String
        Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "Field evidence gate schema smoke failed: $fieldGateOutput"
        $fieldGate = Get-Content -LiteralPath $fieldGatePath -Raw | ConvertFrom-Json
        Assert-True -Condition ($fieldGate.FieldEvidencePassed -eq $true) -Message 'Field evidence gate did not accept synthetic existing evidence paths.'

        $readinessPath = Join-Path $testRoot 'release-readiness.json'
        $readinessMarkdown = Join-Path $testRoot 'release-readiness.md'
        $output = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $ReleaseReadinessScript -AcceptanceReportPath $acceptancePath -FieldEvidenceReportPath $fieldPath -ReportPath $readinessPath -MarkdownPath $readinessMarkdown -AllowNotReady 2>&1 | Out-String
        Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "Release readiness schema smoke failed: $output"
        Assert-FileExists -Path $readinessPath -Message 'Release readiness JSON was not created.'
        Assert-FileExists -Path $readinessMarkdown -Message 'Release readiness Markdown was not created.'

        $readiness = Get-Content -LiteralPath $readinessPath -Raw | ConvertFrom-Json
        foreach ($requiredProperty in @('Status', 'ReleaseReady', 'ReadyToPublish', 'GeneratedAt', 'AcceptancePassed', 'FieldEvidencePassed', 'FrozenPackagesUnchanged', 'FailedChecks', 'PassedChecks', 'NextAction', 'NextActions', 'MissingEvidence', 'Summary', 'Checks')) {
            Assert-True -Condition ($readiness.PSObject.Properties.Name -contains $requiredProperty) -Message "Release readiness JSON is missing top-level field: $requiredProperty"
        }
        Assert-True -Condition ($readiness.AcceptancePassed -eq $true) -Message 'Release readiness did not mark synthetic acceptance as passed.'
        Assert-True -Condition ($readiness.FieldEvidencePassed -eq $true) -Message 'Release readiness did not mark synthetic field evidence as passed.'
        Assert-True -Condition ($readiness.ReleaseReady -eq ($readiness.Status -eq 'release-ready')) -Message 'ReleaseReady does not match Status.'
        Assert-True -Condition ($readiness.ReadyToPublish -eq $readiness.ReleaseReady) -Message 'ReadyToPublish does not match ReleaseReady.'
        Assert-True -Condition ([int]$readiness.FailedChecks -ge 0) -Message 'FailedChecks is not numeric.'
        Assert-True -Condition ([int]$readiness.PassedChecks -ge 1) -Message 'PassedChecks was not populated.'
        Assert-True -Condition ($readiness.MissingEvidence.Devices.Remaining -eq 0) -Message 'Synthetic readiness should have no missing device evidence.'
        Assert-True -Condition ($readiness.MissingEvidence.Apps.Remaining -eq 0) -Message 'Synthetic readiness should have no missing app evidence.'
        Assert-True -Condition (@($readiness.MissingEvidence.Dpi.MissingScales).Count -eq 0) -Message 'Synthetic readiness should have no missing DPI evidence.'
        Write-Pass 'Release readiness JSON schema smoke test passed.'
    }
    finally {
        if ($KeepTemp) {
            Write-Host "[INFO] Kept release readiness self-test root: $testRoot"
        }
        else {
            Remove-Item -LiteralPath $testRoot -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

function Test-IconChangerFlows {
    Add-Type -AssemblyName System.Drawing

    $testRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("AppIconChanger-SelfTest-" + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force -Path $testRoot | Out-Null
    $previousIconStoreOverride = $env:APPICONCHANGER_ICON_STORE
    $env:APPICONCHANGER_ICON_STORE = Join-Path $testRoot 'IconStore'

    try {
        Write-Step "Using temp test root: $testRoot"
        $exePath = Join-Path $testRoot '验收 Demo.exe'
        Copy-Item -LiteralPath (Join-Path $env:windir 'System32\notepad.exe') -Destination $exePath -Force

        $basicImage = Join-Path $testRoot '基础 图标.png'
        $advancedImage = Join-Path $testRoot '增强 图标.png'
        $runtimeSeedImage = Join-Path $testRoot '运行时 初始.png'
        New-TestImage -Path $basicImage -Color ([System.Drawing.Color]::FromArgb(255, 80, 130, 230))
        New-TestImage -Path $advancedImage -Color ([System.Drawing.Color]::FromArgb(255, 220, 80, 160))
        New-TestImage -Path $runtimeSeedImage -Color ([System.Drawing.Color]::FromArgb(255, 80, 180, 120))

        $shortcutPath = Join-Path $testRoot '验收 Demo.lnk'
        New-TestShortcut -ShortcutPath $shortcutPath -TargetPath $exePath

        Write-Step 'Running unified detection for a standard shortcut.'
        $standardDetect = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $shortcutPath -NoDialogs -DetectOnly 2>&1 | Out-String
        Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "Standard DetectOnly failed: $standardDetect"
        Assert-True -Condition ($standardDetect.Contains('AppKind:')) -Message 'DetectOnly output did not include AppKind.'
        Assert-True -Condition ($standardDetect.Contains('MechanismRule:')) -Message 'DetectOnly output did not include MechanismRule.'
        Assert-True -Condition ($standardDetect.Contains('RecommendedActions:')) -Message 'DetectOnly output did not include RecommendedActions.'
        Write-Pass 'Standard unified detection passed.'

        Write-Step 'Running Japanese, space and long path compatibility flow.'
        $unicodeDirectoryName = '日本語 パス compatibility'
        $longPrefix = 'long-path-'
        $longestUnicodeFileName = '日文 ショートカット Demo.lnk'
        $fixedPathLength = $testRoot.Length + 1 + $unicodeDirectoryName.Length + 1 + $longPrefix.Length + 1 + $longestUnicodeFileName.Length
        $longBodyLength = [Math]::Max(48, 190 - $fixedPathLength)
        $longSegment = $longPrefix + ('x' * $longBodyLength)
        $unicodeRoot = Join-Path $testRoot $unicodeDirectoryName
        $longPathRoot = Join-Path $unicodeRoot $longSegment
        New-Item -ItemType Directory -Force -Path $longPathRoot | Out-Null
        $unicodeExePath = Join-Path $longPathRoot '日文 アプリ Demo.exe'
        $unicodeImagePath = Join-Path $longPathRoot 'アイコン 画像.png'
        $unicodeShortcutPath = Join-Path $longPathRoot '日文 ショートカット Demo.lnk'
        Copy-Item -LiteralPath (Join-Path $env:windir 'System32\notepad.exe') -Destination $unicodeExePath -Force
        New-TestImage -Path $unicodeImagePath -Color ([System.Drawing.Color]::FromArgb(255, 180, 110, 230))
        New-TestShortcut -ShortcutPath $unicodeShortcutPath -TargetPath $unicodeExePath
        $longestUnicodePathLength = @($unicodeExePath.Length, $unicodeImagePath.Length, $unicodeShortcutPath.Length) | Measure-Object -Maximum | Select-Object -ExpandProperty Maximum
        Assert-True -Condition ($longestUnicodePathLength -ge 180) -Message "Unicode long-path smoke path was too short: $longestUnicodePathLength"
        $unicodeDetect = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $unicodeShortcutPath -NoDialogs -DetectOnly 2>&1 | Out-String
        Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "Japanese/long path DetectOnly failed: $unicodeDetect"
        Assert-True -Condition ($unicodeDetect.Contains('AppKind:')) -Message 'Japanese/long path DetectOnly output did not include AppKind.'
        Invoke-CheckedScript -ScriptPath $ChangeShortcutScript -Arguments @($unicodeShortcutPath, $unicodeImagePath, '-NoDialogs', '-NoRefresh')
        $unicodeIconLocation = Get-ShortcutIconLocationForTest -ShortcutPath $unicodeShortcutPath
        Assert-True -Condition ($unicodeIconLocation -match '\.ico,0$') -Message "Japanese/long path shortcut IconLocation was not updated: $unicodeIconLocation"
        $unicodePlan = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $unicodeShortcutPath $unicodeImagePath -NoDialogs -PlanOnly 2>&1 | Out-String
        Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "Japanese/long path PlanOnly failed: $unicodePlan"
        Assert-True -Condition ($unicodePlan.Contains('Image signature: PNG')) -Message "Japanese/long path plan did not read the PNG image: $unicodePlan"
        Write-Pass 'Japanese, space and long path compatibility flow passed.'

        Write-Step 'Running unified detection for a direct EXE.'
        $directExeDetect = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $exePath -NoDialogs -DetectOnly 2>&1 | Out-String
        Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "Direct EXE DetectOnly failed: $directExeDetect"
        Assert-True -Condition ($directExeDetect.Contains('AppKind: standard-exe')) -Message 'Direct EXE was not classified as standard-exe.'
        Assert-True -Condition ($directExeDetect.Contains('MechanismRule: standard-exe')) -Message 'Direct EXE did not expose the standard-exe mechanism rule.'
        Assert-True -Condition ($directExeDetect.Contains('RecommendedActions: exe-resource, refresh-cache')) -Message 'Direct EXE recommendations were not stable.'
        Write-Pass 'Direct EXE unified detection passed.'

        Write-Step 'Running unified detection for a WSL/system launcher shortcut.'
        $wslExe = Join-Path $env:windir 'System32\wsl.exe'
        if (Test-Path -LiteralPath $wslExe -PathType Leaf) {
            $wslShortcut = Join-Path $testRoot 'WSL OpenClaw Demo.lnk'
            $shell = New-Object -ComObject WScript.Shell
            $shortcut = $shell.CreateShortcut($wslShortcut)
            $shortcut.TargetPath = $wslExe
            $shortcut.Arguments = '-e bash -c "ollama launch openclaw"'
            $shortcut.IconLocation = "$wslExe,0"
            $shortcut.Save()

            $wslDetect = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $wslShortcut -NoDialogs -DetectOnly 2>&1 | Out-String
            Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "WSL DetectOnly failed: $wslDetect"
            Assert-True -Condition ($wslDetect.Contains('AppKind: wsl-ollama')) -Message 'WSL shortcut was not classified as wsl-ollama.'
            Assert-True -Condition ($wslDetect.Contains('MechanismRule: wsl-ollama')) -Message 'WSL shortcut did not expose the wsl-ollama mechanism rule.'
            Assert-True -Condition ($wslDetect.Contains('DisabledActions: exe-resource, runtime-assets, system-exe-write')) -Message 'WSL shortcut did not disable system EXE writes.'
            Write-Pass 'WSL/system launcher unified detection passed.'

            Write-Step 'Running WSL/system launcher shortcut-only patch and rollback.'
            $originalWslIcon = Get-ShortcutIconLocationForTest -ShortcutPath $wslShortcut
            $wslPatch = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $wslShortcut $basicImage -NoDialogs -Force -NoRefresh 2>&1 | Out-String
            Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "WSL shortcut-only patch failed: $wslPatch"
            Assert-True -Condition ($wslPatch.Contains('Windows system launcher shortcut detected')) -Message "WSL patch did not use the system launcher path: $wslPatch"
            Assert-True -Condition ($wslPatch.Contains('Shortcut-only backup folder')) -Message "WSL patch did not create a shortcut-only backup: $wslPatch"
            $patchedWslIcon = Get-ShortcutIconLocationForTest -ShortcutPath $wslShortcut
            Assert-True -Condition ($patchedWslIcon -match '\.ico,0$') -Message "WSL shortcut IconLocation was not updated: $patchedWslIcon"

            $wslRestore = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $wslShortcut -NoDialogs -Force -NoRefresh -RestoreLatest 2>&1 | Out-String
            Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "WSL shortcut-only rollback failed: $wslRestore"
            Assert-True -Condition ($wslRestore.Contains('Shortcut-only rollback done')) -Message "WSL rollback did not use the shortcut-only path: $wslRestore"
            Assert-True -Condition (-not $wslRestore.Contains('No AppIconChanger backup folder was found for')) -Message "WSL rollback still looked for a system EXE backup: $wslRestore"
            $restoredWslIcon = Get-ShortcutIconLocationForTest -ShortcutPath $wslShortcut
            Assert-True -Condition ([string]::Equals($restoredWslIcon, $originalWslIcon, [System.StringComparison]::OrdinalIgnoreCase)) -Message "WSL shortcut IconLocation was not restored. Expected $originalWslIcon, got $restoredWslIcon"
            Write-Pass 'WSL/system launcher shortcut-only patch and rollback passed.'

            Write-Step 'Running direct Windows system EXE protection checks.'
            $directSystemDetect = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $wslExe -NoDialogs -DetectOnly 2>&1 | Out-String
            Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "Direct system EXE DetectOnly failed: $directSystemDetect"
            Assert-True -Condition ($directSystemDetect.Contains('AppKind: protected-system-exe')) -Message "Direct system EXE was not classified as protected-system-exe: $directSystemDetect"
            Assert-True -Condition ($directSystemDetect.Contains('MechanismRule: protected-system-exe')) -Message "Direct system EXE did not expose protected-system-exe mechanism: $directSystemDetect"
            Assert-True -Condition ($directSystemDetect.Contains('RiskLevel: blocked')) -Message "Direct system EXE risk was not blocked: $directSystemDetect"
            Assert-True -Condition ($directSystemDetect.Contains('DisabledActions: exe-resource, runtime-assets, system-exe-write')) -Message "Direct system EXE did not disable write actions: $directSystemDetect"

            $directSystemPlan = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $wslExe $basicImage -NoDialogs -PlanOnly 2>&1 | Out-String
            Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "Direct system EXE PlanOnly failed: $directSystemPlan"
            Assert-True -Condition ($directSystemPlan.Contains('App type: Windows system executable')) -Message "Direct system EXE plan did not show system executable type: $directSystemPlan"
            Assert-True -Condition ($directSystemPlan.Contains('Will patch EXE icon resource: no')) -Message "Direct system EXE plan did not disable EXE patching: $directSystemPlan"

            $directSystemPatch = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $wslExe $basicImage -NoDialogs -Force -NoRefresh 2>&1 | Out-String
            Assert-True -Condition ($LASTEXITCODE -ne 0) -Message "Direct system EXE patch unexpectedly succeeded: $directSystemPatch"
            Assert-True -Condition ($directSystemPatch.Contains('will not patch or restore files under the Windows system directory')) -Message "Direct system EXE patch did not explain protection: $directSystemPatch"
            Assert-True -Condition (-not $directSystemPatch.Contains('[OK] Backup created')) -Message "Direct system EXE patch created a backup unexpectedly: $directSystemPatch"

            $directSystemRestore = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $wslExe -NoDialogs -Force -NoRefresh -RestoreLatest 2>&1 | Out-String
            Assert-True -Condition ($LASTEXITCODE -ne 0) -Message "Direct system EXE latest rollback unexpectedly succeeded: $directSystemRestore"
            Assert-True -Condition ($directSystemRestore.Contains('Windows system executable selected directly')) -Message "Direct system EXE rollback did not explain shortcut-only restore path: $directSystemRestore"
            Assert-True -Condition (-not $directSystemRestore.Contains('Restored EXE:')) -Message "Direct system EXE rollback tried to restore an EXE: $directSystemRestore"
            Write-Pass 'Direct Windows system EXE protection checks passed.'

            Write-Step 'Running legacy system launcher backup migration.'
            $fakeWindowsRoot = Join-Path $testRoot 'FakeWindows'
            $fakeSystem32 = Join-Path $fakeWindowsRoot 'System32'
            New-Item -ItemType Directory -Force -Path $fakeSystem32 | Out-Null
            $fakeWslExe = Join-Path $fakeSystem32 'wsl.exe'
            Copy-Item -LiteralPath (Join-Path $env:windir 'System32\notepad.exe') -Destination $fakeWslExe -Force
            $legacyShortcutName = 'Legacy WSL Migration Demo'
            $legacyShortcut = Join-Path $testRoot "$legacyShortcutName.lnk"
            $shell = New-Object -ComObject WScript.Shell
            $legacyShortcutCom = $shell.CreateShortcut($legacyShortcut)
            $legacyShortcutCom.TargetPath = $fakeWslExe
            $legacyShortcutCom.Arguments = '-e bash -c "ollama launch openclaw"'
            $legacyShortcutCom.IconLocation = "$fakeWslExe,0"
            $legacyShortcutCom.Save()

            $legacyRoot = Join-Path $fakeSystem32 'AppIconChanger_Backups'
            $legacyFolder = Join-Path $legacyRoot '20240101-010101'
            New-Item -ItemType Directory -Force -Path $legacyFolder | Out-Null
            Copy-Item -LiteralPath $fakeWslExe -Destination (Join-Path $legacyFolder 'wsl.exe') -Force
            @(
                'AppIconChanger backup'
                'Created: 2024-01-01 01:01:01'
                "Input app: $legacyShortcut"
                "Resolved EXE: $fakeWslExe"
                "Backup file: $(Join-Path $legacyFolder 'wsl.exe')"
                "Source image: $basicImage"
                "Icon file: $basicImage"
                'Detection reason: shortcut target'
                "Shortcut sync target: $legacyShortcut"
                "Previous shortcut IconLocation: $fakeWslExe,0"
                'Runtime asset sync: enabled'
            ) | Set-Content -LiteralPath (Join-Path $legacyFolder 'backup-info.txt') -Encoding UTF8

            $expectedLocalAppData = if ([string]::IsNullOrWhiteSpace($env:APPICONCHANGER_ICON_STORE)) {
                [Environment]::GetFolderPath('LocalApplicationData')
            }
            else {
                Split-Path -Parent ([System.IO.Path]::GetFullPath($env:APPICONCHANGER_ICON_STORE))
            }
            $expectedMigrationRoot = Join-Path $expectedLocalAppData "AppIconChanger\Backups\SystemLaunchers\$legacyShortcutName"
            if (Test-Path -LiteralPath $expectedMigrationRoot -PathType Container) {
                Remove-Item -LiteralPath $expectedMigrationRoot -Recurse -Force
            }

            $oldWindir = $env:windir
            try {
                $env:windir = $fakeWindowsRoot
                $legacyList = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $legacyShortcut -NoDialogs -ListBackups -BackupType shortcut-only 2>&1 | Out-String
                Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "Legacy system launcher backup listing failed: $legacyList"
                Assert-True -Condition ($legacyList.Contains('shortcut-only')) -Message "Legacy system launcher backup listing did not include shortcut-only records: $legacyList"

                $migratedFolder = Join-Path $expectedMigrationRoot 'legacy-20240101-010101'
                Assert-True -Condition (Test-Path -LiteralPath (Join-Path $migratedFolder 'backup-info.txt') -PathType Leaf) -Message 'Migrated shortcut-only backup-info was not created.'
                Assert-True -Condition (-not (Test-Path -LiteralPath (Join-Path $migratedFolder 'wsl.exe') -PathType Leaf)) -Message 'Legacy migration copied a system EXE unexpectedly.'
                $migratedInfo = Get-Content -LiteralPath (Join-Path $migratedFolder 'backup-info.txt') -Raw -Encoding UTF8
                Assert-True -Condition ($migratedInfo.Contains('Migration note: EXE files from the legacy backup were intentionally not copied or restored.')) -Message 'Migrated backup did not record the EXE safety note.'
                $migratedBackupInfo = Read-BackupInfoForTest -BackupFolder $migratedFolder
                Assert-BackupInfoFields -Info $migratedBackupInfo -Label 'Migrated shortcut-only' -Fields @(
                    'Created',
                    'Input app',
                    'Resolved EXE',
                    'App kind',
                    'Risk level',
                    'Recommended actions',
                    'Disabled actions',
                    'Mechanism catalog version',
                    'Mechanism rule',
                    'Mechanism label',
                    'Mechanism rollback',
                    'Backup file',
                    'Shortcut backup file',
                    'Source image',
                    'Icon file',
                    'Detection reason',
                    'Shortcut sync target',
                    'Previous shortcut IconLocation',
                    'Runtime asset sync',
                    'Migration note'
                )
                Assert-BackupInfoValue -Info $migratedBackupInfo -Field 'App kind' -Expected 'system-launcher' -Label 'Migrated shortcut-only'
                Assert-BackupInfoValue -Info $migratedBackupInfo -Field 'Mechanism rule' -Expected 'system-launcher' -Label 'Migrated shortcut-only'
                Assert-BackupInfoValue -Info $migratedBackupInfo -Field 'Risk level' -Expected 'safe' -Label 'Migrated shortcut-only'
                Assert-BackupInfoValue -Info $migratedBackupInfo -Field 'Backup file' -Expected '<shortcut-only>' -Label 'Migrated shortcut-only'
                Assert-BackupInfoValue -Info $migratedBackupInfo -Field 'Runtime asset sync' -Expected 'disabled' -Label 'Migrated shortcut-only'

                $legacyShortcutCom = $shell.CreateShortcut($legacyShortcut)
                $legacyShortcutCom.IconLocation = "$basicImage,0"
                $legacyShortcutCom.Save()
                $legacyRestore = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $legacyShortcut -NoDialogs -Force -NoRefresh -RestoreLatest 2>&1 | Out-String
                Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "Legacy system launcher migrated rollback failed: $legacyRestore"
                Assert-True -Condition ($legacyRestore.Contains('Shortcut-only rollback done')) -Message "Migrated legacy rollback did not use shortcut-only path: $legacyRestore"
                Assert-True -Condition (-not $legacyRestore.Contains('Restored EXE:')) -Message "Migrated legacy rollback tried to restore an EXE: $legacyRestore"
                $legacyRestoredIcon = Get-ShortcutIconLocationForTest -ShortcutPath $legacyShortcut
                Assert-True -Condition ([string]::Equals($legacyRestoredIcon, "$fakeWslExe,0", [System.StringComparison]::OrdinalIgnoreCase)) -Message "Migrated legacy rollback did not restore shortcut IconLocation. Got: $legacyRestoredIcon"
            }
            finally {
                $env:windir = $oldWindir
                if (Test-Path -LiteralPath $expectedMigrationRoot -PathType Container) {
                    Remove-Item -LiteralPath $expectedMigrationRoot -Recurse -Force
                }
            }
            Write-Pass 'Legacy system launcher backup migration passed.'
        }
        else {
            Write-Skip 'wsl.exe was not found.'
        }

        Write-Step 'Running unified detection for a Flutter-like app.'
        $flutterRoot = Join-Path $testRoot 'Flutter 样例 App'
        $flutterAssets = Join-Path $flutterRoot 'data\flutter_assets\assets\images'
        New-Item -ItemType Directory -Force -Path $flutterAssets | Out-Null
        $flutterExe = Join-Path $flutterRoot 'Flutter 样例.exe'
        Copy-Item -LiteralPath (Join-Path $env:windir 'System32\notepad.exe') -Destination $flutterExe -Force
        Copy-Item -LiteralPath $basicImage -Destination (Join-Path $flutterAssets 'icon.png') -Force
        $flutterShortcut = Join-Path $testRoot 'Flutter 样例.lnk'
        New-TestShortcut -ShortcutPath $flutterShortcut -TargetPath $flutterExe
        $flutterDetect = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $flutterShortcut -NoDialogs -DetectOnly 2>&1 | Out-String
        Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "Flutter DetectOnly failed: $flutterDetect"
        Assert-True -Condition ($flutterDetect.Contains('AppKind: flutter')) -Message 'Flutter-like app was not classified as flutter.'
        Assert-True -Condition ($flutterDetect.Contains('MechanismRule: flutter')) -Message 'Flutter-like app did not expose the flutter mechanism rule.'
        Assert-True -Condition ($flutterDetect.Contains('runtime-assets')) -Message 'Flutter-like app did not recommend runtime assets.'
        Write-Pass 'Flutter-like unified detection passed.'

        Write-Step 'Running unified detection for a Squirrel-like app.'
        $squirrelRoot = Join-Path $testRoot 'Squirrel 样例'
        $squirrelAppDir = Join-Path $squirrelRoot 'app-1.0.0'
        New-Item -ItemType Directory -Force -Path $squirrelAppDir | Out-Null
        $updateExe = Join-Path $squirrelRoot 'Update.exe'
        $squirrelExe = Join-Path $squirrelAppDir 'SquirrelDemo.exe'
        Copy-Item -LiteralPath (Join-Path $env:windir 'System32\notepad.exe') -Destination $updateExe -Force
        Copy-Item -LiteralPath (Join-Path $env:windir 'System32\notepad.exe') -Destination $squirrelExe -Force
        $squirrelIcon = Join-Path $squirrelRoot 'app.ico'
        Invoke-CheckedScript -ScriptPath $ChangeShortcutScript -Arguments @(
            $shortcutPath,
            $basicImage,
            '-OutputIconPath',
            $squirrelIcon,
            '-NoDialogs',
            '-NoRefresh'
        )
        $squirrelShortcut = Join-Path $testRoot 'Squirrel 样例.lnk'
        $shell = New-Object -ComObject WScript.Shell
        $squirrelShortcutObject = $shell.CreateShortcut($squirrelShortcut)
        $squirrelShortcutObject.TargetPath = $updateExe
        $squirrelShortcutObject.Arguments = '--processStart SquirrelDemo.exe'
        $squirrelShortcutObject.WorkingDirectory = $squirrelRoot
        $squirrelShortcutObject.IconLocation = "$squirrelIcon,0"
        $squirrelShortcutObject.Save()
        $squirrelExeHashBefore = Get-TestFileSha256 -Path $squirrelExe
        $squirrelIconHashBefore = Get-TestFileSha256 -Path $squirrelIcon
        $squirrelShortcutIconBefore = Get-ShortcutIconLocationForTest -ShortcutPath $squirrelShortcut
        $squirrelDetect = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $squirrelShortcut -NoDialogs -DetectOnly 2>&1 | Out-String
        Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "Squirrel DetectOnly failed: $squirrelDetect"
        Assert-True -Condition ($squirrelDetect.Contains('AppKind: squirrel')) -Message 'Squirrel-like app was not classified as squirrel.'
        Assert-True -Condition ($squirrelDetect.Contains('MechanismRule: squirrel')) -Message 'Squirrel-like app did not expose the squirrel mechanism rule.'
        Assert-True -Condition ($squirrelDetect.Contains('shortcut-icon-source')) -Message 'Squirrel-like app did not recommend shortcut icon source.'
        Write-Pass 'Squirrel-like unified detection passed.'

        Write-Step 'Running Squirrel EXE + shortcut icon-source patch and rollback.'
        $squirrelPatch = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $squirrelShortcut $advancedImage -NoDialogs -Force -NoRefresh 2>&1 | Out-String
        Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "Squirrel patch failed: $squirrelPatch"
        Assert-True -Condition ($squirrelPatch.Contains('EXE icon resources patched')) -Message "Squirrel patch did not patch the real app EXE: $squirrelPatch"
        Assert-True -Condition ($squirrelPatch.Contains('Squirrel shortcut icon source updated')) -Message "Squirrel patch did not update root app.ico: $squirrelPatch"
        Assert-True -Condition ($squirrelPatch.Contains('Shortcut icon synced to the Squirrel icon source')) -Message "Squirrel patch did not sync shortcut IconLocation: $squirrelPatch"
        Assert-True -Condition ((Get-TestFileSha256 -Path $squirrelExe) -ne $squirrelExeHashBefore) -Message 'Squirrel real app EXE hash did not change.'
        Assert-True -Condition ((Get-TestFileSha256 -Path $squirrelIcon) -ne $squirrelIconHashBefore) -Message 'Squirrel root app.ico hash did not change.'
        Assert-True -Condition ([string]::Equals((Get-ShortcutIconLocationForTest -ShortcutPath $squirrelShortcut), "$squirrelIcon,0", [System.StringComparison]::OrdinalIgnoreCase)) -Message 'Squirrel shortcut was not synced to root app.ico.'
        $squirrelBackupRoot = Join-Path $squirrelRoot 'AppIconChanger_Backups'
        $squirrelBackupFolder = Get-ChildItem -LiteralPath $squirrelBackupRoot -Directory | Sort-Object Name -Descending | Select-Object -First 1
        Assert-True -Condition ($null -ne $squirrelBackupFolder) -Message 'Squirrel backup folder was not created.'
        Assert-FileExists -Path (Join-Path $squirrelBackupFolder.FullName 'SquirrelDemo.exe') -Message 'Squirrel real app EXE backup is missing.'
        Assert-FileExists -Path (Join-Path $squirrelBackupFolder.FullName 'squirrel-root-app.ico') -Message 'Squirrel root app.ico backup is missing.'
        $squirrelBackupInfo = Get-Content -LiteralPath (Join-Path $squirrelBackupFolder.FullName 'backup-info.txt') -Raw -Encoding UTF8
        Assert-True -Condition ($squirrelBackupInfo.Contains('App kind: squirrel')) -Message 'Squirrel backup did not record App kind.'
        Assert-True -Condition ($squirrelBackupInfo.Contains('Squirrel root icon backup:')) -Message 'Squirrel backup did not record root icon backup.'
        $squirrelBackupInfoMap = Read-BackupInfoForTest -BackupFolder $squirrelBackupFolder.FullName
        Assert-BackupInfoFields -Info $squirrelBackupInfoMap -Label 'Squirrel' -Fields @(
            'Created',
            'Input app',
            'Resolved EXE',
            'App kind',
            'Detection confidence',
            'Risk level',
            'Recommended actions',
            'Disabled actions',
            'Mechanism catalog version',
            'Mechanism rule',
            'Mechanism label',
            'Mechanism rollback',
            'Backup file',
            'Source image',
            'Icon file',
            'Detection reason',
            'Shortcut sync target',
            'Previous shortcut IconLocation',
            'Runtime asset sync',
            'Squirrel launcher EXE',
            'Squirrel processStart EXE',
            'Squirrel root directory',
            'Squirrel root icon backup',
            'Squirrel root icon restore target'
        )
        Assert-BackupInfoValue -Info $squirrelBackupInfoMap -Field 'App kind' -Expected 'squirrel' -Label 'Squirrel'
        Assert-BackupInfoValue -Info $squirrelBackupInfoMap -Field 'Mechanism rule' -Expected 'squirrel' -Label 'Squirrel'
        Assert-BackupInfoValue -Info $squirrelBackupInfoMap -Field 'Runtime asset sync' -Expected 'disabled' -Label 'Squirrel'

        $squirrelList = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $squirrelShortcut -NoDialogs -ListBackups -BackupType squirrel 2>&1 | Out-String
        Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "Squirrel backup listing failed: $squirrelList"
        Assert-True -Condition ($squirrelList.Contains('squirrel')) -Message "Squirrel backup listing did not expose squirrel backup type: $squirrelList"

        $squirrelRestore = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $squirrelShortcut -NoDialogs -Force -NoRefresh -RestoreLatest 2>&1 | Out-String
        Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "Squirrel rollback failed: $squirrelRestore"
        Assert-True -Condition ($squirrelRestore.Contains('Rollback done')) -Message "Squirrel rollback did not complete: $squirrelRestore"
        Assert-True -Condition ($squirrelRestore.Contains('Squirrel shortcut icon source restored from backup')) -Message "Squirrel rollback did not restore root app.ico: $squirrelRestore"
        Assert-True -Condition ((Get-TestFileSha256 -Path $squirrelExe) -eq $squirrelExeHashBefore) -Message 'Squirrel real app EXE was not restored.'
        Assert-True -Condition ((Get-TestFileSha256 -Path $squirrelIcon) -eq $squirrelIconHashBefore) -Message 'Squirrel root app.ico was not restored.'
        Assert-True -Condition ([string]::Equals((Get-ShortcutIconLocationForTest -ShortcutPath $squirrelShortcut), $squirrelShortcutIconBefore, [System.StringComparison]::OrdinalIgnoreCase)) -Message 'Squirrel shortcut IconLocation was not restored.'
        Write-Pass 'Squirrel EXE + shortcut icon-source patch and rollback passed.'

        Write-Step 'Running unified detection for a Chrome PWA-like app.'
        $pwaRoot = Join-Path $testRoot 'PWA 样例'
        $pwaAppId = 'abcdefghijklmnopabcdefghijklmnop'
        $pwaWebAppDir = Join-Path $pwaRoot "_crx_$pwaAppId"
        New-Item -ItemType Directory -Force -Path $pwaWebAppDir | Out-Null
        $chromeProxyExe = Join-Path $pwaRoot 'chrome_proxy.exe'
        Copy-Item -LiteralPath (Join-Path $env:windir 'System32\notepad.exe') -Destination $chromeProxyExe -Force
        $pwaIcon = Join-Path $pwaWebAppDir 'app.ico'
        Invoke-CheckedScript -ScriptPath $ChangeShortcutScript -Arguments @(
            $shortcutPath,
            $advancedImage,
            '-OutputIconPath',
            $pwaIcon,
            '-NoDialogs',
            '-NoRefresh'
        )
        $pwaShortcut = Join-Path $testRoot 'PWA 样例.lnk'
        $pwaShortcutObject = $shell.CreateShortcut($pwaShortcut)
        $pwaShortcutObject.TargetPath = $chromeProxyExe
        $pwaShortcutObject.Arguments = "--app-id=$pwaAppId"
        $pwaShortcutObject.WorkingDirectory = $pwaRoot
        $pwaShortcutObject.IconLocation = "$pwaIcon,0"
        $pwaShortcutObject.Save()
        $pwaInternalShortcut = Join-Path $pwaWebAppDir ([System.IO.Path]::GetFileName($pwaShortcut))
        $pwaInternalShortcutObject = $shell.CreateShortcut($pwaInternalShortcut)
        $pwaInternalShortcutObject.TargetPath = $chromeProxyExe
        $pwaInternalShortcutObject.Arguments = "--app-id=$pwaAppId"
        $pwaInternalShortcutObject.WorkingDirectory = $pwaRoot
        $pwaInternalShortcutObject.IconLocation = "$pwaIcon,0"
        $pwaInternalShortcutObject.Save()
        $pwaMd5Path = "$pwaIcon.md5"
        [System.IO.File]::WriteAllBytes($pwaMd5Path, [byte[]](0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15))
        $pwaIconHashBefore = Get-TestFileSha256 -Path $pwaIcon
        $pwaMd5HashBefore = Get-TestFileSha256 -Path $pwaMd5Path
        $pwaDetect = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $pwaShortcut -NoDialogs -DetectOnly 2>&1 | Out-String
        Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "PWA DetectOnly failed: $pwaDetect"
        Assert-True -Condition ($pwaDetect.Contains('AppKind: chrome-pwa')) -Message 'PWA-like app was not classified as chrome-pwa.'
        Assert-True -Condition ($pwaDetect.Contains('MechanismRule: chrome-pwa')) -Message 'PWA-like app did not expose the chrome-pwa mechanism rule.'
        Assert-True -Condition ($pwaDetect.Contains('DisabledActions: host-exe-resource')) -Message 'PWA-like app did not disable host EXE resource.'
        Write-Pass 'Chrome PWA-like unified detection passed.'

        Write-Step 'Running Chrome PWA icon-source patch and rollback.'
        $pwaPatch = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $pwaShortcut $basicImage -NoDialogs -Force -NoRefresh 2>&1 | Out-String
        Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "PWA icon-source patch failed: $pwaPatch"
        Assert-True -Condition ($pwaPatch.Contains('Chrome/PWA source icon updated')) -Message "PWA patch did not update the icon source: $pwaPatch"
        Assert-True -Condition ($pwaPatch.Contains('Skipping Chrome host EXE resource patch')) -Message "PWA patch did not skip the browser host EXE: $pwaPatch"
        Assert-True -Condition ((Get-TestFileSha256 -Path $pwaIcon) -ne $pwaIconHashBefore) -Message 'PWA source icon hash did not change.'
        Assert-True -Condition ((Get-TestFileSha256 -Path $pwaMd5Path) -ne $pwaMd5HashBefore) -Message 'PWA .md5 hash did not change.'
        Assert-True -Condition ([string]::Equals((Get-ShortcutIconLocationForTest -ShortcutPath $pwaShortcut), "$pwaIcon,0", [System.StringComparison]::OrdinalIgnoreCase)) -Message 'PWA desktop shortcut was not synced to icon source.'
        Assert-True -Condition ([string]::Equals((Get-ShortcutIconLocationForTest -ShortcutPath $pwaInternalShortcut), "$pwaIcon,0", [System.StringComparison]::OrdinalIgnoreCase)) -Message 'PWA internal shortcut was not synced to icon source.'
        $pwaBackupRoot = Join-Path $pwaWebAppDir 'AppIconChanger_Backups'
        $pwaBackupFolder = Get-ChildItem -LiteralPath $pwaBackupRoot -Directory | Sort-Object Name -Descending | Select-Object -First 1
        Assert-True -Condition ($null -ne $pwaBackupFolder) -Message 'PWA backup folder was not created.'
        Assert-FileExists -Path (Join-Path $pwaBackupFolder.FullName 'backup-info.txt') -Message 'PWA backup-info is missing.'
        Assert-FileExists -Path (Join-Path $pwaBackupFolder.FullName 'app.ico') -Message 'PWA source icon backup is missing.'
        Assert-FileExists -Path (Join-Path $pwaBackupFolder.FullName 'app.ico.md5') -Message 'PWA md5 backup is missing.'
        Assert-FileExists -Path (Join-Path $pwaBackupFolder.FullName ([System.IO.Path]::GetFileName($pwaShortcut))) -Message 'PWA desktop shortcut backup is missing.'
        Assert-FileExists -Path (Join-Path $pwaBackupFolder.FullName 'internal-shortcut.lnk') -Message 'PWA internal shortcut backup is missing.'
        $pwaBackupInfo = Read-BackupInfoForTest -BackupFolder $pwaBackupFolder.FullName
        Assert-BackupInfoFields -Info $pwaBackupInfo -Label 'Chrome PWA' -Fields @(
            'Created',
            'Input app',
            'Resolved EXE',
            'App kind',
            'Detection confidence',
            'Risk level',
            'Recommended actions',
            'Disabled actions',
            'Mechanism catalog version',
            'Mechanism rule',
            'Mechanism label',
            'Mechanism rollback',
            'Backup file',
            'Shortcut backup file',
            'Source image',
            'Icon file',
            'Detection reason',
            'Shortcut sync target',
            'Previous shortcut IconLocation',
            'Runtime asset sync',
            'PWA app id',
            'PWA web app dir',
            'PWA icon source',
            'PWA md5 file',
            'PWA source icon backup',
            'PWA md5 backup',
            'PWA internal shortcut',
            'PWA internal shortcut backup'
        )
        Assert-BackupInfoValue -Info $pwaBackupInfo -Field 'App kind' -Expected 'chrome-pwa' -Label 'Chrome PWA'
        Assert-BackupInfoValue -Info $pwaBackupInfo -Field 'Mechanism rule' -Expected 'chrome-pwa' -Label 'Chrome PWA'
        Assert-BackupInfoValue -Info $pwaBackupInfo -Field 'Backup file' -Expected '<pwa-icon-source>' -Label 'Chrome PWA'
        Assert-BackupInfoValue -Info $pwaBackupInfo -Field 'Runtime asset sync' -Expected 'disabled' -Label 'Chrome PWA'

        $pwaList = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $pwaShortcut -NoDialogs -ListBackups -BackupType pwa 2>&1 | Out-String
        Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "PWA backup listing failed: $pwaList"
        Assert-True -Condition ($pwaList.Contains('pwa')) -Message "PWA backup listing did not expose PWA backup type: $pwaList"

        $pwaRestore = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $pwaShortcut -NoDialogs -Force -NoRefresh -RestoreLatest 2>&1 | Out-String
        Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "PWA rollback failed: $pwaRestore"
        Assert-True -Condition ($pwaRestore.Contains('Chrome/PWA rollback done')) -Message "PWA rollback did not use PWA path: $pwaRestore"
        Assert-True -Condition ((Get-TestFileSha256 -Path $pwaIcon) -eq $pwaIconHashBefore) -Message 'PWA source icon was not restored.'
        Assert-True -Condition ((Get-TestFileSha256 -Path $pwaMd5Path) -eq $pwaMd5HashBefore) -Message 'PWA .md5 was not restored.'
        Assert-True -Condition ([string]::Equals((Get-ShortcutIconLocationForTest -ShortcutPath $pwaShortcut), "$pwaIcon,0", [System.StringComparison]::OrdinalIgnoreCase)) -Message 'PWA desktop shortcut was not restored to icon source.'
        Assert-True -Condition ([string]::Equals((Get-ShortcutIconLocationForTest -ShortcutPath $pwaInternalShortcut), "$pwaIcon,0", [System.StringComparison]::OrdinalIgnoreCase)) -Message 'PWA internal shortcut was not restored to icon source.'
        Write-Pass 'Chrome PWA icon-source patch and rollback passed.'

        Write-Step 'Running unified detection for an Edge PWA-like app.'
        $edgePwaRoot = Join-Path $testRoot 'Edge PWA 样例'
        $edgePwaAppId = 'ponmlkjihgfedcbaponmlkjihgfedcba'
        $edgePwaWebAppDir = Join-Path $edgePwaRoot "_crx_$edgePwaAppId"
        New-Item -ItemType Directory -Force -Path $edgePwaWebAppDir | Out-Null
        $edgeProxyExe = Join-Path $edgePwaRoot 'msedge_proxy.exe'
        Copy-Item -LiteralPath (Join-Path $env:windir 'System32\notepad.exe') -Destination $edgeProxyExe -Force
        $edgePwaIcon = Join-Path $edgePwaWebAppDir 'app.ico'
        Invoke-CheckedScript -ScriptPath $ChangeShortcutScript -Arguments @(
            $shortcutPath,
            $basicImage,
            '-OutputIconPath',
            $edgePwaIcon,
            '-NoDialogs',
            '-NoRefresh'
        )
        $edgePwaShortcut = Join-Path $testRoot 'Edge PWA 样例.lnk'
        $edgePwaShortcutObject = $shell.CreateShortcut($edgePwaShortcut)
        $edgePwaShortcutObject.TargetPath = $edgeProxyExe
        $edgePwaShortcutObject.Arguments = "--app-id=$edgePwaAppId"
        $edgePwaShortcutObject.WorkingDirectory = $edgePwaRoot
        $edgePwaShortcutObject.IconLocation = "$edgePwaIcon,0"
        $edgePwaShortcutObject.Save()
        $edgePwaInternalShortcut = Join-Path $edgePwaWebAppDir ([System.IO.Path]::GetFileName($edgePwaShortcut))
        $edgePwaInternalShortcutObject = $shell.CreateShortcut($edgePwaInternalShortcut)
        $edgePwaInternalShortcutObject.TargetPath = $edgeProxyExe
        $edgePwaInternalShortcutObject.Arguments = "--app-id=$edgePwaAppId"
        $edgePwaInternalShortcutObject.WorkingDirectory = $edgePwaRoot
        $edgePwaInternalShortcutObject.IconLocation = "$edgePwaIcon,0"
        $edgePwaInternalShortcutObject.Save()
        $edgePwaMd5Path = "$edgePwaIcon.md5"
        [System.IO.File]::WriteAllBytes($edgePwaMd5Path, [byte[]](15, 14, 13, 12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1, 0))
        $edgePwaIconHashBefore = Get-TestFileSha256 -Path $edgePwaIcon
        $edgePwaMd5HashBefore = Get-TestFileSha256 -Path $edgePwaMd5Path
        $edgePwaDetect = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $edgePwaShortcut -NoDialogs -DetectOnly 2>&1 | Out-String
        Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "Edge PWA DetectOnly failed: $edgePwaDetect"
        Assert-True -Condition ($edgePwaDetect.Contains('AppKind: edge-pwa')) -Message 'Edge PWA-like app was not classified as edge-pwa.'
        Assert-True -Condition ($edgePwaDetect.Contains('MechanismRule: edge-pwa')) -Message 'Edge PWA-like app did not expose the edge-pwa mechanism rule.'
        Assert-True -Condition ($edgePwaDetect.Contains('DisabledActions: host-exe-resource')) -Message 'Edge PWA-like app did not disable host EXE resource.'
        Write-Pass 'Edge PWA-like unified detection passed.'

        Write-Step 'Running Edge PWA icon-source patch and rollback.'
        $edgePwaPatch = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $edgePwaShortcut $advancedImage -NoDialogs -Force -NoRefresh 2>&1 | Out-String
        Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "Edge PWA icon-source patch failed: $edgePwaPatch"
        Assert-True -Condition ($edgePwaPatch.Contains('Chrome/PWA source icon updated')) -Message "Edge PWA patch did not update the icon source: $edgePwaPatch"
        Assert-True -Condition ($edgePwaPatch.Contains('Skipping Chrome host EXE resource')) -Message "Edge PWA patch did not skip the browser host EXE: $edgePwaPatch"
        Assert-True -Condition ((Get-TestFileSha256 -Path $edgePwaIcon) -ne $edgePwaIconHashBefore) -Message 'Edge PWA source icon hash did not change.'
        Assert-True -Condition ((Get-TestFileSha256 -Path $edgePwaMd5Path) -ne $edgePwaMd5HashBefore) -Message 'Edge PWA .md5 hash did not change.'
        Assert-True -Condition ([string]::Equals((Get-ShortcutIconLocationForTest -ShortcutPath $edgePwaShortcut), "$edgePwaIcon,0", [System.StringComparison]::OrdinalIgnoreCase)) -Message 'Edge PWA desktop shortcut was not synced to icon source.'
        Assert-True -Condition ([string]::Equals((Get-ShortcutIconLocationForTest -ShortcutPath $edgePwaInternalShortcut), "$edgePwaIcon,0", [System.StringComparison]::OrdinalIgnoreCase)) -Message 'Edge PWA internal shortcut was not synced to icon source.'
        $edgePwaBackupRoot = Join-Path $edgePwaWebAppDir 'AppIconChanger_Backups'
        $edgePwaBackupFolder = Get-ChildItem -LiteralPath $edgePwaBackupRoot -Directory | Sort-Object Name -Descending | Select-Object -First 1
        Assert-True -Condition ($null -ne $edgePwaBackupFolder) -Message 'Edge PWA backup folder was not created.'
        Assert-FileExists -Path (Join-Path $edgePwaBackupFolder.FullName 'backup-info.txt') -Message 'Edge PWA backup-info is missing.'
        Assert-FileExists -Path (Join-Path $edgePwaBackupFolder.FullName 'app.ico') -Message 'Edge PWA source icon backup is missing.'
        Assert-FileExists -Path (Join-Path $edgePwaBackupFolder.FullName 'app.ico.md5') -Message 'Edge PWA md5 backup is missing.'
        Assert-FileExists -Path (Join-Path $edgePwaBackupFolder.FullName ([System.IO.Path]::GetFileName($edgePwaShortcut))) -Message 'Edge PWA desktop shortcut backup is missing.'
        Assert-FileExists -Path (Join-Path $edgePwaBackupFolder.FullName 'internal-shortcut.lnk') -Message 'Edge PWA internal shortcut backup is missing.'
        $edgePwaBackupInfo = Read-BackupInfoForTest -BackupFolder $edgePwaBackupFolder.FullName
        Assert-BackupInfoFields -Info $edgePwaBackupInfo -Label 'Edge PWA' -Fields @(
            'Created',
            'Input app',
            'Resolved EXE',
            'App kind',
            'Detection confidence',
            'Risk level',
            'Recommended actions',
            'Disabled actions',
            'Mechanism catalog version',
            'Mechanism rule',
            'Mechanism label',
            'Mechanism rollback',
            'Backup file',
            'Shortcut backup file',
            'Source image',
            'Icon file',
            'Detection reason',
            'Shortcut sync target',
            'Previous shortcut IconLocation',
            'Runtime asset sync',
            'PWA app id',
            'PWA web app dir',
            'PWA icon source',
            'PWA md5 file',
            'PWA source icon backup',
            'PWA md5 backup',
            'PWA internal shortcut',
            'PWA internal shortcut backup'
        )
        Assert-BackupInfoValue -Info $edgePwaBackupInfo -Field 'App kind' -Expected 'edge-pwa' -Label 'Edge PWA'
        Assert-BackupInfoValue -Info $edgePwaBackupInfo -Field 'Mechanism rule' -Expected 'edge-pwa' -Label 'Edge PWA'
        Assert-BackupInfoValue -Info $edgePwaBackupInfo -Field 'Backup file' -Expected '<pwa-icon-source>' -Label 'Edge PWA'
        Assert-BackupInfoValue -Info $edgePwaBackupInfo -Field 'Runtime asset sync' -Expected 'disabled' -Label 'Edge PWA'

        $edgePwaRestore = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $edgePwaShortcut -NoDialogs -Force -NoRefresh -RestoreLatest 2>&1 | Out-String
        Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "Edge PWA rollback failed: $edgePwaRestore"
        Assert-True -Condition ($edgePwaRestore.Contains('Chrome/PWA rollback done')) -Message "Edge PWA rollback did not use PWA path: $edgePwaRestore"
        Assert-True -Condition ((Get-TestFileSha256 -Path $edgePwaIcon) -eq $edgePwaIconHashBefore) -Message 'Edge PWA source icon was not restored.'
        Assert-True -Condition ((Get-TestFileSha256 -Path $edgePwaMd5Path) -eq $edgePwaMd5HashBefore) -Message 'Edge PWA .md5 was not restored.'
        Assert-True -Condition ([string]::Equals((Get-ShortcutIconLocationForTest -ShortcutPath $edgePwaShortcut), "$edgePwaIcon,0", [System.StringComparison]::OrdinalIgnoreCase)) -Message 'Edge PWA desktop shortcut was not restored to icon source.'
        Assert-True -Condition ([string]::Equals((Get-ShortcutIconLocationForTest -ShortcutPath $edgePwaInternalShortcut), "$edgePwaIcon,0", [System.StringComparison]::OrdinalIgnoreCase)) -Message 'Edge PWA internal shortcut was not restored to icon source.'
        Write-Pass 'Edge PWA icon-source patch and rollback passed.'

        Write-Step 'Checking invalid image handling.'
        $fakeIco = Join-Path $testRoot '伪装.ico'
        'not a real ico' | Set-Content -LiteralPath $fakeIco -Encoding ASCII
        $fakeIcoOutput = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $ChangeShortcutScript $shortcutPath $fakeIco -NoDialogs 2>&1 | Out-String
        Assert-True -Condition ($LASTEXITCODE -ne 0) -Message 'Fake ICO unexpectedly succeeded.'
        Assert-True -Condition ($fakeIcoOutput.Contains('not a real Windows ICO file')) -Message "Fake ICO error was not clear: $fakeIcoOutput"
        $brokenPng = Join-Path $testRoot '损坏.png'
        [System.IO.File]::WriteAllBytes($brokenPng, [byte[]](0x89, 0x50, 0x4E, 0x47, 0x00, 0x00, 0x00, 0x00))
        $brokenPngOutput = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $ChangeShortcutScript $shortcutPath $brokenPng -NoDialogs 2>&1 | Out-String
        Assert-True -Condition ($LASTEXITCODE -ne 0) -Message 'Broken PNG unexpectedly succeeded.'
        Assert-True -Condition ($brokenPngOutput.Contains('Could not read the image')) -Message "Broken PNG error was not clear: $brokenPngOutput"
        Write-Pass 'Invalid image handling passed.'

        Write-Step 'Creating a seed runtime ICO.'
        $runtimeIco = Join-Path $testRoot 'EXAM.ICO'
        Invoke-CheckedScript -ScriptPath $ChangeShortcutScript -Arguments @(
            $shortcutPath,
            $runtimeSeedImage,
            '-OutputIconPath',
            $runtimeIco,
            '-NoDialogs',
            '-NoRefresh'
        )
        Assert-FileExists -Path $runtimeIco -Message 'Seed runtime ICO was not created.'
        $runtimeHashBefore = Get-TestFileSha256 -Path $runtimeIco

        Write-Step 'Running basic shortcut icon flow.'
        Invoke-CheckedScript -ScriptPath $ChangeShortcutScript -Arguments @($shortcutPath, $basicImage, '-NoDialogs')
        $iconLocationAfterBasic = Get-ShortcutIconLocationForTest -ShortcutPath $shortcutPath
        Assert-True -Condition ($iconLocationAfterBasic -match '\.ico,0$') -Message "Shortcut IconLocation was not updated: $iconLocationAfterBasic"
        $basicIconPath = ($iconLocationAfterBasic -split ',')[0]
        Assert-FileExists -Path $basicIconPath -Message 'Generated basic ICO file is missing.'
        Write-Pass 'Basic shortcut icon flow passed.'

        Write-Step 'Running advanced plan with runtime asset discovery.'
        Invoke-CheckedScript -ScriptPath $PatchExeScript -Arguments @($shortcutPath, $advancedImage, '-NoDialogs', '-PlanOnly', '-PatchRuntimeAssets')
        Write-Pass 'Advanced plan flow passed.'

        Write-Step 'Running advanced EXE + runtime asset patch flow.'
        Invoke-CheckedScript -ScriptPath $PatchExeScript -Arguments @($shortcutPath, $advancedImage, '-NoDialogs', '-Force', '-PatchRuntimeAssets')
        $runtimeHashAfterPatch = Get-TestFileSha256 -Path $runtimeIco
        Assert-True -Condition ($runtimeHashAfterPatch -ne $runtimeHashBefore) -Message 'Runtime ICO was not changed by advanced patch.'

        $backupRoot = Join-Path $testRoot 'AppIconChanger_Backups'
        Assert-True -Condition (Test-Path -LiteralPath $backupRoot -PathType Container) -Message 'Backup root was not created.'
        $latestBackup = Get-ChildItem -LiteralPath $backupRoot -Directory | Sort-Object Name -Descending | Select-Object -First 1
        Assert-True -Condition ($null -ne $latestBackup) -Message 'No backup folder was created.'
        Assert-FileExists -Path (Join-Path $latestBackup.FullName 'runtime-assets-info.txt') -Message 'Runtime asset backup info is missing.'
        $advancedBackupInfo = Read-BackupInfoForTest -BackupFolder $latestBackup.FullName
        Assert-BackupInfoFields -Info $advancedBackupInfo -Label 'Advanced EXE runtime' -Fields @(
            'Created',
            'Input app',
            'Resolved EXE',
            'App kind',
            'Detection confidence',
            'Risk level',
            'Recommended actions',
            'Disabled actions',
            'Mechanism catalog version',
            'Mechanism rule',
            'Mechanism label',
            'Mechanism rollback',
            'Backup file',
            'Source image',
            'Icon file',
            'Detection reason',
            'Shortcut sync target',
            'Previous shortcut IconLocation',
            'Runtime asset sync',
            'Runtime asset directory',
            'Runtime asset backup folder',
            'Runtime asset files',
            'Experimental asset scan depth'
        )
        Assert-BackupInfoValue -Info $advancedBackupInfo -Field 'App kind' -Expected 'generic-assets' -Label 'Advanced EXE runtime'
        Assert-BackupInfoValue -Info $advancedBackupInfo -Field 'Mechanism rule' -Expected 'generic-assets' -Label 'Advanced EXE runtime'
        Assert-BackupInfoValue -Info $advancedBackupInfo -Field 'Runtime asset sync' -Expected 'enabled' -Label 'Advanced EXE runtime'
        Write-Pass 'Advanced EXE + runtime asset patch flow passed.'

        Write-Step 'Listing backups.'
        $listBackupsOutput = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $shortcutPath -NoDialogs -ListBackups -BackupType exe 2>&1 | Out-String
        Write-Host $listBackupsOutput.TrimEnd()
        Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "Backup listing failed: $listBackupsOutput"
        Assert-True -Condition ($listBackupsOutput.Contains('BackupType')) -Message 'Backup listing did not include BackupType.'
        Assert-True -Condition ($listBackupsOutput.Contains('AppKind')) -Message 'Backup listing did not include AppKind.'
        Write-Pass 'Backup listing passed.'

        Write-Step 'Exporting diagnostics.'
        $diagnosticsPath = Join-Path $testRoot 'diagnostics.txt'
        Invoke-CheckedScript -ScriptPath $DiagnosticsScript -Arguments @(
            '-ApplicationPath',
            $shortcutPath,
            '-ImagePath',
            $advancedImage,
            '-OutputPath',
            $diagnosticsPath
        )
        Assert-FileExists -Path $diagnosticsPath -Message 'Diagnostics output file is missing.'
        $diagnosticsText = Get-Content -LiteralPath $diagnosticsPath -Raw
        foreach ($requiredText in @('Tool version:', 'Resolved EXE:', 'Image signature:', 'Unified Detection', 'MechanismRule:', 'MechanismRollback:', 'RecommendedActions:', 'Runtime Assets', 'Backups', 'EXAM.ICO')) {
            Assert-True -Condition ($diagnosticsText.Contains($requiredText)) -Message "Diagnostics output is missing: $requiredText"
        }
        Write-Pass 'Diagnostics export passed.'

        Write-Step 'Exporting issue package.'
        $guiLogPath = Join-Path $testRoot 'gui-log.txt'
        @(
            '[ERROR] Access to the path C:\Windows\System32\wsl.exe is denied.',
            '[INFO] taskbar still shows the old icon.',
            '[ERROR] This EXE does not contain a standard Windows group icon resource.',
            '[ERROR] The process cannot access the file because it is being used by another process.',
            '[ERROR] Image path was not found: C:\Missing\AppIconChanger\lost.png'
        ) | Set-Content -LiteralPath $guiLogPath -Encoding UTF8

        Write-Step 'Classifying failure log and repair suggestions.'
        $failureJsonPath = Join-Path $testRoot 'failure-classification.json'
        $failureResolverOutput = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $FailureResolverScript -LogPath $guiLogPath -AsJson -OutputPath $failureJsonPath 2>&1 | Out-String
        Assert-True -Condition ($LASTEXITCODE -eq 0) -Message "Failure resolver failed: $failureResolverOutput"
        Assert-FileExists -Path $failureJsonPath -Message 'Failure classification JSON is missing.'
        $failureClassification = Get-Content -LiteralPath $failureJsonPath -Raw | ConvertFrom-Json
        $failureIds = @($failureClassification.Findings | ForEach-Object { $_.Id })
        Assert-True -Condition ($failureIds -contains 'permission-denied') -Message 'Failure resolver did not classify permission-denied.'
        Assert-True -Condition ($failureIds -contains 'icon-cache-or-pin') -Message 'Failure resolver did not classify icon-cache-or-pin.'
        Assert-True -Condition ($failureIds -contains 'no-standard-group-icon') -Message 'Failure resolver did not classify no-standard-group-icon.'
        Assert-True -Condition ($failureIds -contains 'file-in-use') -Message 'Failure resolver did not classify file-in-use.'
        Assert-True -Condition ($failureIds -contains 'path-missing') -Message 'Failure resolver did not classify path-missing.'
        Write-Pass 'Failure classification and suggestions passed.'

        $issuePackagePath = Join-Path $testRoot 'issue-package.zip'
        Invoke-CheckedScript -ScriptPath $IssuePackageScript -Arguments @(
            '-ApplicationPath',
            $shortcutPath,
            '-ImagePath',
            $advancedImage,
            '-LogPath',
            $guiLogPath,
            '-OutputPath',
            $issuePackagePath
        )
        Assert-FileExists -Path $issuePackagePath -Message 'Issue package zip is missing.'
        $issueExtractRoot = Join-Path $testRoot 'issue-package-extracted'
        Expand-Archive -LiteralPath $issuePackagePath -DestinationPath $issueExtractRoot -Force
        foreach ($requiredIssueFile in @('issue-report.txt', 'diagnostics.txt', 'failure-classification.json', 'failure-summary.json', 'manifest.json', 'README.txt', 'gui-log.txt')) {
            Assert-FileExists -Path (Join-Path $issueExtractRoot $requiredIssueFile) -Message "Issue package is missing: $requiredIssueFile"
        }
        $issueReport = Get-Content -LiteralPath (Join-Path $issueExtractRoot 'issue-report.txt') -Raw
        foreach ($requiredIssueText in @('Failure Classification', 'permission-denied', 'icon-cache-or-pin', 'no-standard-group-icon', 'file-in-use', 'path-missing', 'Unified Detection', 'Privacy')) {
            Assert-True -Condition ($issueReport.Contains($requiredIssueText)) -Message "Issue report is missing: $requiredIssueText"
        }
        $issueFailureJson = Get-Content -LiteralPath (Join-Path $issueExtractRoot 'failure-classification.json') -Raw | ConvertFrom-Json
        $issueFailureIds = @($issueFailureJson.Findings | ForEach-Object { $_.Id })
        Assert-True -Condition ($issueFailureIds -contains 'permission-denied') -Message 'Issue package failure JSON is missing permission-denied.'
        Assert-True -Condition ($issueFailureIds -contains 'icon-cache-or-pin') -Message 'Issue package failure JSON is missing icon-cache-or-pin.'
        Assert-True -Condition ($issueFailureIds -contains 'no-standard-group-icon') -Message 'Issue package failure JSON is missing no-standard-group-icon.'
        Assert-True -Condition ($issueFailureIds -contains 'file-in-use') -Message 'Issue package failure JSON is missing file-in-use.'
        Assert-True -Condition ($issueFailureIds -contains 'path-missing') -Message 'Issue package failure JSON is missing path-missing.'
        $issueFailureSummary = Get-Content -LiteralPath (Join-Path $issueExtractRoot 'failure-summary.json') -Raw | ConvertFrom-Json
        Assert-True -Condition ($issueFailureSummary.Schema -eq 'appiconchanger.issue-summary.v1') -Message 'Issue package failure summary schema is wrong.'
        Assert-True -Condition ($issueFailureSummary.FindingCount -ge 5) -Message 'Issue package failure summary did not record finding count.'
        Assert-True -Condition (@($issueFailureSummary.FailureIds) -contains 'permission-denied') -Message 'Issue package failure summary is missing failure ids.'
        Assert-True -Condition ($issueFailureSummary.PrimaryFinding -and -not [string]::IsNullOrWhiteSpace([string]$issueFailureSummary.PrimaryFinding.Id)) -Message 'Issue package failure summary is missing primary finding.'
        Assert-True -Condition (@($issueFailureSummary.NextActions).Count -ge 1) -Message 'Issue package failure summary is missing next actions.'
        Assert-True -Condition ($issueFailureSummary.Privacy.IncludesUserImageContent -eq $false -and $issueFailureSummary.Privacy.IncludesExeContent -eq $false) -Message 'Issue package failure summary privacy flags are wrong.'
        Write-Pass 'Issue package export passed.'

        Write-Step 'Generating a regression case from the issue package.'
        $regressionOutputRoot = Join-Path $testRoot 'RegressionCases'
        Invoke-CheckedScript -ScriptPath $RegressionCaseScript -Arguments @(
            '-IssuePackagePath',
            $issuePackagePath,
            '-OutputRoot',
            $regressionOutputRoot,
            '-CaseName',
            'selftest permission cache'
        )
        $regressionCaseRoot = Join-Path $regressionOutputRoot 'selftest-permission-cache'
        foreach ($requiredRegressionFile in @('case.json', 'issue-report.redacted.txt', 'diagnostics.redacted.txt', 'gui-log.redacted.txt', 'README.txt')) {
            Assert-FileExists -Path (Join-Path $regressionCaseRoot $requiredRegressionFile) -Message "Regression case is missing: $requiredRegressionFile"
        }
        $regressionCase = Get-Content -LiteralPath (Join-Path $regressionCaseRoot 'case.json') -Raw | ConvertFrom-Json
        Assert-True -Condition ($regressionCase.Schema -eq 'appiconchanger.regression-case.v1') -Message 'Regression case schema is wrong.'
        Assert-True -Condition ($regressionCase.IssueSummaryUsed -eq $true) -Message 'Regression case did not use failure-summary.json.'
        Assert-True -Condition ($regressionCase.IssueSummarySchema -eq 'appiconchanger.issue-summary.v1') -Message 'Regression case did not record the issue summary schema.'
        Assert-True -Condition ($regressionCase.AppKind -and $regressionCase.AppKind -ne '<unknown>') -Message 'Regression case did not capture AppKind.'
        Assert-True -Condition ($regressionCase.MechanismRule -and $regressionCase.MechanismRule -ne '<unknown>') -Message 'Regression case did not capture MechanismRule.'
        Assert-True -Condition ($regressionCase.Assertions.DetectionMustContain -contains "MechanismRule: $($regressionCase.MechanismRule)") -Message 'Regression case did not add MechanismRule to detection assertions.'
        Assert-True -Condition ($regressionCase.FailureIds -contains 'permission-denied') -Message 'Regression case is missing permission-denied finding.'
        Assert-True -Condition ($regressionCase.FailureIds -contains 'icon-cache-or-pin') -Message 'Regression case is missing icon-cache-or-pin finding.'
        Assert-True -Condition ($regressionCase.FailureIds -contains 'no-standard-group-icon') -Message 'Regression case is missing no-standard-group-icon finding.'
        Assert-True -Condition ($regressionCase.FailureIds -contains 'file-in-use') -Message 'Regression case is missing file-in-use finding.'
        Assert-True -Condition ($regressionCase.FailureIds -contains 'path-missing') -Message 'Regression case is missing path-missing finding.'
        Assert-True -Condition ($regressionCase.PrimaryFindingId -and $regressionCase.PrimaryFindingId -ne '<none>') -Message 'Regression case did not record the primary finding.'
        Assert-True -Condition (@($regressionCase.NextActions).Count -ge 1) -Message 'Regression case did not record next actions from failure-summary.json.'
        $redactedIssueReport = Get-Content -LiteralPath (Join-Path $regressionCaseRoot 'issue-report.redacted.txt') -Raw
        Assert-True -Condition (-not $redactedIssueReport.Contains($env:USERPROFILE)) -Message 'Regression case did not redact the user profile path.'
        Write-Pass 'Regression case generation passed.'

        Write-Step 'Running generated regression case runner.'
        $regressionRunnerReport = Join-Path $testRoot 'regression-runner-report.json'
        Invoke-CheckedScript -ScriptPath $RegressionRunnerScript -Arguments @(
            '-CaseRoot',
            $regressionOutputRoot,
            '-ReportPath',
            $regressionRunnerReport
        )
        Assert-FileExists -Path $regressionRunnerReport -Message 'Regression runner report is missing.'
        $regressionRunnerResult = Get-Content -LiteralPath $regressionRunnerReport -Raw | ConvertFrom-Json
        Assert-True -Condition ($regressionRunnerResult.Status -eq 'passed') -Message "Regression runner did not pass: $($regressionRunnerResult.Status)"
        Assert-True -Condition ($regressionRunnerResult.Counts.Passed -ge 1 -and $regressionRunnerResult.Counts.Failed -eq 0) -Message 'Regression runner did not execute the generated case cleanly.'
        Write-Pass 'Generated regression case runner passed.'

        Write-Step 'Restoring latest backup.'
        Invoke-CheckedScript -ScriptPath $PatchExeScript -Arguments @($shortcutPath, '-NoDialogs', '-Force', '-RestoreLatest')
        $runtimeHashAfterLatestRestore = Get-TestFileSha256 -Path $runtimeIco
        Assert-True -Condition ($runtimeHashAfterLatestRestore -eq $runtimeHashBefore) -Message 'Runtime ICO was not restored by latest rollback.'
        Write-Pass 'Latest backup rollback passed.'

        Write-Step 'Running selected backup rollback.'
        Invoke-CheckedScript -ScriptPath $PatchExeScript -Arguments @($shortcutPath, $advancedImage, '-NoDialogs', '-Force', '-PatchRuntimeAssets')
        $selectedBackup = Get-ChildItem -LiteralPath $backupRoot -Directory | Sort-Object Name -Descending | Select-Object -First 1
        Assert-True -Condition ($null -ne $selectedBackup) -Message 'No selected backup candidate was created.'
        Invoke-CheckedScript -ScriptPath $PatchExeScript -Arguments @($shortcutPath, '-NoDialogs', '-Force', '-RestoreBackupPath', $selectedBackup.FullName)
        $runtimeHashAfterSelectedRestore = Get-TestFileSha256 -Path $runtimeIco
        Assert-True -Condition ($runtimeHashAfterSelectedRestore -eq $runtimeHashBefore) -Message 'Runtime ICO was not restored by selected rollback.'
        Write-Pass 'Selected backup rollback passed.'

        Write-Step 'Testing backup cleanup preview and deletion.'
        Invoke-CheckedScript -ScriptPath $PatchExeScript -Arguments @($shortcutPath, $advancedImage, '-NoDialogs', '-Force', '-PatchRuntimeAssets')
        Start-Sleep -Seconds 1
        Invoke-CheckedScript -ScriptPath $PatchExeScript -Arguments @($shortcutPath, $basicImage, '-NoDialogs', '-Force', '-PatchRuntimeAssets')
        $backupCountBeforeCleanup = @(Get-ChildItem -LiteralPath $backupRoot -Directory).Count
        Assert-True -Condition ($backupCountBeforeCleanup -ge 2) -Message 'Not enough backups were created for cleanup test.'
        Invoke-CheckedScript -ScriptPath $PatchExeScript -Arguments @($shortcutPath, '-NoDialogs', '-PreviewCleanup', '-KeepBackups', '1', '-BackupType', 'exe')
        $backupCountAfterPreview = @(Get-ChildItem -LiteralPath $backupRoot -Directory).Count
        Assert-True -Condition ($backupCountAfterPreview -eq $backupCountBeforeCleanup) -Message 'Cleanup preview deleted backups.'
        Invoke-CheckedScript -ScriptPath $PatchExeScript -Arguments @($shortcutPath, '-NoDialogs', '-CleanupBackups', '-KeepBackups', '1', '-BackupType', 'exe')
        $backupCountAfterCleanup = @(Get-ChildItem -LiteralPath $backupRoot -Directory).Count
        Assert-True -Condition ($backupCountAfterCleanup -eq 1) -Message "Cleanup did not keep exactly one backup. Count: $backupCountAfterCleanup"
        Write-Pass 'Backup cleanup preview and deletion passed.'

        Write-Step 'Checking known xiaoheiclass plan, if installed.'
        $desktop = [Environment]::GetFolderPath('Desktop')
        $xiaoheiShortcut = if ([string]::IsNullOrWhiteSpace($desktop)) { '' } else { Join-Path $desktop '小黑课堂计算机一级MsOffice题库.lnk' }
        if (-not [string]::IsNullOrWhiteSpace($xiaoheiShortcut) -and (Test-Path -LiteralPath $xiaoheiShortcut -PathType Leaf)) {
            $xiaoheiPlan = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $PatchExeScript $xiaoheiShortcut $advancedImage -NoDialogs -PlanOnly -PatchRuntimeAssets 2>&1 | Out-String
            if ($LASTEXITCODE -eq 0) {
                Write-Pass 'Known xiaoheiclass plan check passed.'
            }
            else {
                Write-Skip ("Known xiaoheiclass plan is unavailable in this environment: " + (($xiaoheiPlan -split "`r?`n" | Where-Object { $_ -match '\[ERROR\]' } | Select-Object -First 1) -replace '^.*\[ERROR\]\s*', ''))
            }
        }
        else {
            Write-Skip 'Known xiaoheiclass shortcut was not found.'
        }
    }
    finally {
        if ($null -eq $previousIconStoreOverride) {
            Remove-Item Env:APPICONCHANGER_ICON_STORE -ErrorAction SilentlyContinue
        }
        else {
            $env:APPICONCHANGER_ICON_STORE = $previousIconStoreOverride
        }
        if ($KeepTemp) {
            Write-Host "[INFO] Kept temp test root: $testRoot"
        }
        else {
            Remove-Item -LiteralPath $testRoot -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

$exitCode = 0
$failureMessage = ''
$finalStatus = 'passed'

try {
    Write-Host ''
    Write-Host "AppIconChanger Stable Acceptance Self-Test $ToolVersion" -ForegroundColor White
    Write-Host '=====================================================' -ForegroundColor White
    Write-Host ''

    foreach ($script in @($ChangeShortcutScript, $PatchExeScript, $GuiScript, $DiagnosticsScript, $IssuePackageScript, $FailureResolverScript, $RegressionCaseScript, $RegressionRunnerScript, $FieldEvidenceScript, $ReleaseReadinessScript, $UpdaterScript)) {
        Assert-FileExists -Path $script -Message "Required script is missing: $script"
    }

    Test-PowerShellFilesParse
    Test-NativeCoreContract
    Test-GuiSelfTest
    Test-IconChangerFlows
    Test-ReleaseReadinessSchema
    Test-InstallerPackage
    Test-FrozenPackages

    Write-Host ''
    Write-Pass 'All stable acceptance self-tests passed.'
    Write-Host ''
    Write-Host 'Manual acceptance still required for Public Desktop UAC cancellation and live taskbar/window icon refresh behavior.' -ForegroundColor Yellow
}
catch {
    $exitCode = 1
    $finalStatus = 'failed'
    $failureMessage = $_.Exception.Message
    Add-SelfTestRecord -Status 'failed' -Message $script:CurrentSelfTestStep -Detail $failureMessage
    Write-Host "[FAIL] $failureMessage" -ForegroundColor Red
}
finally {
    try {
        Save-SelfTestReport -Status $finalStatus -FailureMessage $failureMessage
    }
    catch {
        Write-Host "[FAIL] Could not write self-test report: $($_.Exception.Message)" -ForegroundColor Red
        $exitCode = 1
    }
}

if ($exitCode -ne 0) {
    exit $exitCode
}
