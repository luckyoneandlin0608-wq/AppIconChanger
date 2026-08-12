param(
    [string]$ReportPath,
    [string]$MarkdownPath
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$ScriptRoot = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$ToolVersion = '0.3.0-beta-validation'
$BuildsRoot = Join-Path $ScriptRoot 'Builds'
if ([string]::IsNullOrWhiteSpace($ReportPath)) {
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $ReportPath = Join-Path $BuildsRoot "GoalCoverage-$stamp.json"
}
if ([string]::IsNullOrWhiteSpace($MarkdownPath)) {
    $MarkdownPath = [System.IO.Path]::ChangeExtension($ReportPath, '.md')
}

$script:StartedAt = Get-Date
$script:Records = New-Object System.Collections.Generic.List[object]
$script:FileCache = @{}
$script:FilePathCache = @{}

function Get-SearchRoots {
    $roots = New-Object System.Collections.Generic.List[string]
    $launcherDirectory = $null
    if (-not [string]::IsNullOrWhiteSpace($env:APPICONCHANGER_LAUNCHER_EXE)) {
        $launcherDirectory = Split-Path -Parent $env:APPICONCHANGER_LAUNCHER_EXE
    }

    foreach ($candidate in @(
        $ScriptRoot,
        (Get-Location).Path,
        [AppDomain]::CurrentDomain.BaseDirectory,
        $launcherDirectory,
        (Split-Path -Parent ([System.Diagnostics.Process]::GetCurrentProcess().MainModule.FileName))
    )) {
        if (-not [string]::IsNullOrWhiteSpace($candidate)) {
            try {
                $full = [System.IO.Path]::GetFullPath($candidate)
                if ((Test-Path -LiteralPath $full -PathType Container) -and -not $roots.Contains($full)) {
                    $roots.Add($full) | Out-Null
                }
            }
            catch {
            }
        }
    }
    return @($roots.ToArray())
}

function Resolve-ProjectFile {
    param([string]$RelativePath)

    if ($script:FilePathCache.ContainsKey($RelativePath)) {
        return $script:FilePathCache[$RelativePath]
    }

    foreach ($root in Get-SearchRoots) {
        $candidate = Join-Path $root $RelativePath
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            $resolved = [System.IO.Path]::GetFullPath($candidate)
            $script:FilePathCache[$RelativePath] = $resolved
            return $resolved
        }
    }

    throw "Required file is missing: $RelativePath"
}

function Test-ProjectFileExists {
    param([string]$RelativePath)

    foreach ($root in Get-SearchRoots) {
        $candidate = Join-Path $root $RelativePath
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            return $true
        }
    }

    return $false
}

function Add-GoalRecord {
    param(
        [string]$Status,
        [string]$Area,
        [string]$Requirement,
        [object]$Evidence = $null,
        [string]$NextAction = ''
    )

    $script:Records.Add([pscustomobject]@{
        Time = (Get-Date).ToString('o')
        Status = $Status
        Area = $Area
        Requirement = $Requirement
        Evidence = $Evidence
        NextAction = $NextAction
    }) | Out-Null
}

function Get-ProjectFileText {
    param([string]$RelativePath)

    if ($script:FileCache.ContainsKey($RelativePath)) {
        return $script:FileCache[$RelativePath]
    }

    $path = Resolve-ProjectFile -RelativePath $RelativePath
    $text = Get-Content -LiteralPath $path -Raw -Encoding UTF8
    $script:FileCache[$RelativePath] = $text
    return $text
}

function Test-TextContains {
    param(
        [string]$Text,
        [string]$Needle
    )

    return $Text.IndexOf($Needle, [StringComparison]::OrdinalIgnoreCase) -ge 0
}

function Invoke-GoalCheck {
    param(
        [string]$Area,
        [string]$Requirement,
        [object[]]$Files,
        [switch]$ManualEvidence,
        [string]$ManualReason = '',
        [string]$NextAction = ''
    )

    $missing = New-Object System.Collections.Generic.List[string]
    $evidence = New-Object System.Collections.Generic.List[object]

    foreach ($fileSpec in $Files) {
        $relativePath = [string]$fileSpec.File
        $text = ''
        try {
            $text = Get-ProjectFileText -RelativePath $relativePath
        }
        catch {
            $missing.Add($_.Exception.Message) | Out-Null
            continue
        }

        foreach ($needle in @($fileSpec.Contains)) {
            if (Test-TextContains -Text $text -Needle $needle) {
                $evidence.Add([pscustomobject]@{ File = $relativePath; Match = $needle }) | Out-Null
            }
            else {
                $missing.Add("$relativePath does not contain: $needle") | Out-Null
            }
        }
    }

    if ($missing.Count -gt 0) {
        Add-GoalRecord -Status 'failed' -Area $Area -Requirement $Requirement -Evidence @($missing.ToArray()) -NextAction $NextAction
        return
    }

    if ($ManualEvidence) {
        Add-GoalRecord -Status 'manual-required' -Area $Area -Requirement $Requirement -Evidence ([pscustomobject]@{
            Anchors = @($evidence.ToArray())
            Reason = $ManualReason
        }) -NextAction $NextAction
        return
    }

    Add-GoalRecord -Status 'passed' -Area $Area -Requirement $Requirement -Evidence @($evidence.ToArray()) -NextAction ''
}

function Get-GoalIdsFromDocument {
    $goals = Get-ProjectFileText -RelativePath 'PROJECT_GOALS_zh-CN.md'
    $matches = [regex]::Matches($goals, '(?m)^###\s+(G-\d{3,4})\b')
    $ids = New-Object System.Collections.Generic.List[string]
    foreach ($match in $matches) {
        $ids.Add($match.Groups[1].Value) | Out-Null
    }
    return @($ids.ToArray() | Select-Object -Unique)
}

function Save-GoalCoverageReport {
    param([string]$Status)

    $finishedAt = Get-Date
    $records = @($script:Records.ToArray())
    $goalIds = @(Get-GoalIdsFromDocument)
    $failed = @($records | Where-Object { $_.Status -eq 'failed' })
    $manual = @($records | Where-Object { $_.Status -eq 'manual-required' })
    $passed = @($records | Where-Object { $_.Status -eq 'passed' })

    $report = [pscustomobject]@{
        Status = $Status
        ToolVersion = $ToolVersion
        StartedAt = $script:StartedAt.ToString('o')
        FinishedAt = $finishedAt.ToString('o')
        DurationSeconds = [math]::Round(($finishedAt - $script:StartedAt).TotalSeconds, 3)
        ScriptRoot = $ScriptRoot
        GoalDocument = Resolve-ProjectFile -RelativePath 'PROJECT_GOALS_zh-CN.md'
        SearchRoots = @(Get-SearchRoots)
        GoalIdCount = $goalIds.Count
        GoalIds = $goalIds
        MachineCoveragePassed = ($failed.Count -eq 0)
        ManualEvidenceRequired = ($manual.Count -gt 0)
        ReleaseCoverageComplete = ($failed.Count -eq 0 -and $manual.Count -eq 0)
        Counts = [pscustomobject]@{
            Passed = $passed.Count
            ManualRequired = $manual.Count
            Failed = $failed.Count
            Total = $records.Count
        }
        Records = $records
    }

    $parent = Split-Path -Parent $ReportPath
    if (-not [string]::IsNullOrWhiteSpace($parent)) {
        New-Item -ItemType Directory -Force -Path $parent | Out-Null
    }
    $report | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $ReportPath -Encoding UTF8

    $mdParent = Split-Path -Parent $MarkdownPath
    if (-not [string]::IsNullOrWhiteSpace($mdParent)) {
        New-Item -ItemType Directory -Force -Path $mdParent | Out-Null
    }

    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add('# AppIconChanger Goal Coverage Audit') | Out-Null
    $lines.Add('') | Out-Null
    $lines.Add('- Status: `' + $Status + '`') | Out-Null
    $lines.Add('- Machine coverage passed: `' + $report.MachineCoveragePassed + '`') | Out-Null
    $lines.Add('- Manual evidence required: `' + $report.ManualEvidenceRequired + '`') | Out-Null
    $lines.Add('- Release coverage complete: `' + $report.ReleaseCoverageComplete + '`') | Out-Null
    $lines.Add('- Goal IDs in document: `' + $goalIds.Count + '`') | Out-Null
    $lines.Add('') | Out-Null
    $lines.Add('| Area | Status | Requirement | Next action |') | Out-Null
    $lines.Add('| --- | --- | --- | --- |') | Out-Null
    foreach ($record in $records) {
        $lines.Add('| ' + $record.Area + ' | ' + $record.Status + ' | ' + ($record.Requirement -replace '\|', '/') + ' | ' + (($record.NextAction -replace '\|', '/') -replace "`r?`n", ' ') + ' |') | Out-Null
    }
    $lines | Set-Content -LiteralPath $MarkdownPath -Encoding UTF8

    Write-Host "[INFO] Goal coverage report: $ReportPath"
    Write-Host "[INFO] Goal coverage markdown: $MarkdownPath"
}

try {
    Write-Host 'AppIconChanger Goal Coverage Audit' -ForegroundColor Cyan
    Write-Host '===================================' -ForegroundColor Cyan

    $requiredRootFiles = @(
        'PROJECT_GOALS_zh-CN.md',
        'README.md',
        'README_zh-CN.md',
        'docs\ARCHITECTURE.md',
        'docs\BUILDING.md',
        'docs\MAINTAINER_REFERENCE.md',
        'docs\RELEASING.md',
        'VALIDATION_zh-CN.md',
        'KNOWN_LIMITATIONS.md',
        'AppIconChanger.Native.proj',
        'NativeCore\NativeAppDetectionService.cs',
        'NativeCore\NativeExeIconService.cs',
        'NativeCore\NativeShortcutService.cs',
        'NativeCore\NativePwaService.cs',
        'NativeCore\NativeIssueWorkflowService.cs',
        'NativeCore\NativeFieldEvidenceService.cs',
        'NativeGui\Program.cs',
        'NativeSelfTest\Program.cs',
        'NativeBuildTools\Program.cs'
    )

    foreach ($file in $requiredRootFiles) {
        $null = Get-ProjectFileText -RelativePath $file
    }

    $goalIds = @(Get-GoalIdsFromDocument)
    if ($goalIds.Count -lt 60) {
        throw "PROJECT_GOALS_zh-CN.md exposes too few goal ids: $($goalIds.Count)"
    }

    Invoke-GoalCheck -Area 'P0 stable-base' -Requirement 'Native detection, typed backups, protected-target guards and explainable failures have machine evidence.' -Files @(
        @{ File = 'NativeCore\NativeAppDetectionService.cs'; Contains = @('AppKind', 'RecommendedActions', 'DisabledActions', 'protected-system-exe', 'system-launcher', 'msix-uwp', 'shell:AppsFolder') },
        @{ File = 'NativeCore\NativeBackupMaintenanceService.cs'; Contains = @('BackupType', 'RiskLevel', 'backup-info.txt', 'Cleanup') },
        @{ File = 'NativeCore\NativeIssueWorkflowService.cs'; Contains = @('permission-required', 'protected-host', 'no-standard-icon-resource', 'icon-cache-stale', 'file-in-use', 'path-missing') },
        @{ File = 'NativeGui\Program.cs'; Contains = @('BuildFailureDialogText', 'L("推荐方案: ", "Recommended: ")', 'L("禁用原因: ", "Disabled: ")') }
    ) -NextAction 'Keep protected Windows, browser host, WSL and system launcher targets shortcut-only unless a new native fixture proves safety.'

    Invoke-GoalCheck -Area 'P1 auto-recommendation' -Requirement 'Native precheck exposes app type, risk, confidence, recommendations, disabled actions and evidence.' -Files @(
        @{ File = 'NativeCore\NativeAppDetectionService.cs'; Contains = @('RiskLevel', 'Confidence', 'Evidence', 'RecommendedActions', 'DisabledActions') },
        @{ File = 'NativeGui\Program.cs'; Contains = @('L("类型：", "Type: ")', 'L("机制风险：", "Mechanism risk: ")', 'L("推荐：", "Recommended: ")', 'L("证据：", "Evidence: ")') }
    ) -NextAction 'When adding an app kind, extend the native recommendation and disabled-action policy first.'

    Invoke-GoalCheck -Area 'P2 self-test' -Requirement 'Native self-test covers shortcuts, direct EXE, Squirrel, Chrome/Edge PWA, Flutter assets, protected launchers, invalid images, rollback, regression and installer lifecycle.' -Files @(
        @{ File = 'NativeSelfTest\Program.cs'; Contains = @('Shortcut and ICO', 'Application detection', 'Chrome and Edge PWA', 'EXE and runtime assets', 'Installer lifecycle', 'Regression replay', 'Release manifest contract', 'PowerShell-free native launch', 'ReportHasPassedRecord', 'ReportHasTopLevelBoolean', 'RegressionCases', 'standard-lnk-cache-stale', 'RuntimeBackend', 'CoreRuntime', 'PowerShellBackendAllowed', 'PowerShellRequired', 'PowerShellChildProcessGuardPassed', 'ShellHostChildProcessGuardPassed') },
        @{ File = 'NativeCore\NativeExeIconService.cs'; Contains = @('Squirrel Demo', 'Squirrel root icon synchronized', 'Update.exe-bearing', 'Selected folder is not a valid native EXE backup', 'data', 'flutter_assets', 'msix-uwp') },
        @{ File = 'NativeCore\NativeShortcutService.cs'; Contains = @('伪装图标 fake.ico', '损坏图片 corrupt.png', '日本語', '较长路径') },
        @{ File = 'NativeCore\NativePwaService.cs'; Contains = @('Edge PWA', 'preserve the Edge browser host', 'Backup type', 'PWA app id', '*.exe', 'Selected folder is not a valid PWA backup') },
        @{ File = 'RegressionCases\README.md'; Contains = @('standard-lnk-cache-stale', 'standard-exe-no-group-icon', 'flutter-runtime-file-in-use', 'squirrel-update-cache', 'chrome-pwa-cache', 'edge-pwa-path-missing', 'msix-uwp-diagnostics-only', 'unsupported-invalid-image', 'system-launcher-access-cache') }
    ) -NextAction 'Every production bug fix must add or extend a native self-test fixture.'

    Invoke-GoalCheck -Area 'P3 self-iteration' -Requirement 'Native diagnostics can create privacy-safe issue packages, classify failures, suggest actions and replay regression fixtures.' -Files @(
        @{ File = 'NativeCore\NativeDiagnosticsService.cs'; Contains = @('failure-summary.json', 'manifest.json', 'diagnostics.txt', 'PowerShell process required: no', 'legacy script diagnostics only') },
        @{ File = 'NativeCore\NativeIssueWorkflowService.cs'; Contains = @('FailureIds', 'NextActions', 'BuildRegressionCaseJson', 'ReplayRegressionCases', 'containsRawPath', 'RequiresBackupForPolicy', 'diagnostics-only') },
        @{ File = 'NativeGui\Program.cs'; Contains = @('AnalyzeFailureForDialog', 'NativeIssueWorkflowService.Analyze', 'L("失败分类: ", "Failure IDs: ")') },
        @{ File = 'NativeSelfTest\Program.cs'; Contains = @('Failure analysis and regression fixture', '-RegressionCases') },
        @{ File = 'KNOWN_LIMITATIONS.md'; Contains = @('问题包', '回归') }
    ) -NextAction 'Convert every repeated real failure into a privacy-safe native regression case.'

    Invoke-GoalCheck -Area 'P4 rollback-backup' -Requirement 'Native backups are typed, listable, cleanable and restorable, with current state preserved before rollback.' -Files @(
        @{ File = 'NativeCore\NativeBackupMaintenanceService.cs'; Contains = @('BackupType', 'AppKind', 'RiskLevel', 'Cleanup', 'FilterFoldersBySummary', 'Runtime asset sync', 'backup-info.txt') },
        @{ File = 'NativeCore\NativeExeIconService.cs'; Contains = @('before-rollback', 'Restore', 'backup-info.txt', 'Backup type', 'Squirrel root icon backup', 'squirrel-root-icon', 'Update.exe') },
        @{ File = 'NativeCore\NativeShortcutService.cs'; Contains = @('before-rollback', 'MigrateLegacySystemLauncherBackups', 'shortcut-only', 'Backup type', '*.exe', 'Selected folder is not a valid shortcut-only backup') },
        @{ File = 'NativeGui\Program.cs'; Contains = @('回滚选中', '预览清理', '清理旧备份') }
    ) -NextAction 'Keep backup-info.txt backward-compatible and reject invalid metadata before restoring.'

    Invoke-GoalCheck -Area 'P5 icon-mechanisms' -Requirement 'Native Core covers standard EXE, shortcut, Flutter/runtime assets, Squirrel and Chrome/Edge PWA while MSIX/UWP stays diagnostics-only.' -Files @(
        @{ File = 'NativeCore\NativeExeIconService.cs'; Contains = @('Group icon resource', 'flutter_assets', 'Squirrel root icon') },
        @{ File = 'NativeCore\NativePwaService.cs'; Contains = @('chrome-pwa', 'edge-pwa', '.md5', 'host-exe', 'PWA web app dir') },
        @{ File = 'NativeCore\NativeAppDetectionService.cs'; Contains = @('squirrel', 'flutter', 'generic-assets', 'chrome-pwa', 'edge-pwa') },
        @{ File = 'KNOWN_LIMITATIONS.md'; Contains = @('Squirrel / Electron', 'Chrome / Edge PWA', 'MSIX / UWP / Microsoft Store', 'AppUserModelID', 'WindowsApps', 'shell:AppsFolder') }
    ) -NextAction 'Do not broaden asset scans beyond whitelisted icon names without a failing fixture and exact rollback test.'

    Invoke-GoalCheck -Area 'P6 UI-UX' -Requirement 'Native GUI has bilingual controls, simplified logs, Sakura styling, embedded soft font and simulated DPI layout checks.' -Files @(
        @{ File = 'NativeGui\Program.cs'; Contains = @('SoftCardPanel', 'SoftButton', 'MaoKenTangYuan', 'PrivateFontCollection', '复制完整日志', 'AssertLayoutHealth', 'OnDpiChanged', 'FitWindowToWorkingArea', '1.25F', '1.5F', '2F') },
        @{ File = 'NativeInstaller\Program.cs'; Contains = @('AutoScaleMode.Dpi', 'TableLayoutPanel', 'AssertDpiLayout', 'OnDpiChanged') },
        @{ File = 'NativeCore\NativeDpiService.cs'; Contains = @('PerMonitorV2', 'AssertConfigurationFile', 'ScaleLogical') },
        @{ File = 'NativeUi.HighDpi.config'; Contains = @('DpiAwareness', 'PerMonitorV2', 'EnableWindowsFormsHighDpiAutoResizing') },
        @{ File = 'NativeInstaller\AppIconChanger.Installer.manifest'; Contains = @('PerMonitorV2', 'true/pm') },
        @{ File = 'PROJECT_GOALS_zh-CN.md'; Contains = @('100% DPI', '200% DPI', '保持樱花粉') }
    ) -NextAction 'Collect real screenshots at 100/125/150/200 DPI before public release.'

    Invoke-GoalCheck -Area 'P7 packaging-distribution' -Requirement 'Native MSBuild creates EXE, installer and source packages with product resources and rejects PowerShell/runtime leakage.' -Files @(
        @{ File = 'AppIconChanger.Native.proj'; Contains = @('ReleasePackageZip', 'ReleaseInstallerZip', 'ReleaseSourceZip', 'verify-release', 'manifest', 'BuildInstanceId', 'BuildIntermediateRoot', 'BaseIntermediateOutputPath', 'IntermediateOutputPath', 'CleanNativeIntermediates', 'NativeBuildCacheRoot', 'NativeReleaseStagingRoot') },
        @{ File = 'Clean-NativeBuild.cmd'; Contains = @('CleanNativeIntermediates', 'AppIconChanger.Native.proj') },
        @{ File = 'AppIconChanger.Native.proj'; Contains = @('verify-release', 'manifest', 'verify-manifest', '$(ReleaseManifest)') },
        @{ File = 'NativeBuildTools\Program.cs'; Contains = @('verify-release', 'verify-manifest', 'ValidateReleaseManifestContract', 'Resources/ProductIcon.ico', 'MaoKenTangYuan.ttf', 'OFL-MaoKenTangYuan.txt', 'RegressionCases/README.md', 'RegressionCases/standard-lnk-cache-stale/case.json', 'RuntimeBackend', 'CoreRuntime', 'PowerShellBackendAllowed', 'PowerShellRequired', 'RuntimeBoundary', 'ForbiddenBackendHosts', 'ShellHostChildProcessesAllowed', 'AllowedProductionChildProcessPurposes', 'AllowedProductionChildProcessExecutables', 'AllowedProductionChildProcessLedger', 'production-child-process-ledger', 'VerifyProcessLaunchLedger', 'ContainsProcessLaunchToken', 'NativeRuntimeBoundaryVerified', 'ReleaseZipBoundaryVerified', 'ProductionPackageBoundaryVerified', 'ReadyToPublish', 'MissingEvidence', 'NativeProductionForbiddenExtensions', '.psm1', '.psd1', '.cmd', '.bat', '.vbs', 'forbidden PowerShell backend marker', 'VerifyForbiddenShellHostScannerSelfTest', 'ContainsForbiddenShellHostExecution', 'shellHostAliases') },
        @{ File = 'Build-InstallerPackage.ps1'; Contains = @('Assert-NativeProductionPackageRoot', '.psm1', '.psd1', '.cmd', '.bat', '.vbs', '.pdb', '.dll', 'bin', 'obj', 'Refusing to build an installer') },
        @{ File = 'NativeInstaller\Program.cs'; Contains = @('/quiet', '/uninstall', 'Uninstall-AppIconChanger.exe', 'InstallManifestFile', '/cleanupinstall', 'AppIconChanger-UninstallCleanup', '/testuiinstallbridge', 'InstallFromUi', 'ApplyStagedInstall', 'InstallFileTransaction', 'NormalizeInstalledFileAttributes', 'transaction-rollback-failed', '/testfailafter') },
        @{ File = 'NativeSelfTest\Program.cs'; Contains = @('/testuiinstallbridge', 'Installer lifecycle', 'Legacy-Obsolete-Entry.exe', 'preserve-user-backup.txt') },
        @{ File = 'KNOWN_LIMITATIONS.md'; Contains = @('SmartScreen', '冻结包') }
    ) -NextAction 'Never overwrite frozen packages or an installed copy without explicit release approval.'

    Invoke-GoalCheck -Area 'P8 compatibility' -Requirement 'Native runtime tracks Windows 10/11, UAC, protected folders, Unicode/space/long paths and real-device field evidence without requiring PowerShell.' -Files @(
        @{ File = 'NativeSelfTest\Program.cs'; Contains = @('Windows 11', 'Windows 10', 'RuntimeBackend', 'CoreRuntime', 'PowerShellBackendAllowed', 'PowerShellRequired', 'PowerShellChildProcessGuardPassed', 'ShellHostChildProcessGuardPassed', 'GetMinimalNonPowerShellPath', 'PSModulePath', 'FindForbiddenShellHostDescendant', 'IsForbiddenShellHostName', '-SourcePackage', 'Source package rebuild', '-ReleaseManifest', 'Release manifest contract', '-FieldEvidencePath', '-RequireFieldEvidence', '-MergeFieldEvidence', '-ValidateFieldEvidence', '-AttachFieldEvidence', '-EvidenceSection', '-EvidenceId', '-EvidenceArtifact', 'FieldEvidenceMissingDetails') },
        @{ File = 'NativeGui\Program.cs'; Contains = @('InvokeAttachFieldEvidence', 'InvokeMergeFieldEvidence', 'InvokeValidateFieldEvidence', '附加证据', '合并证据', '校验证据') },
        @{ File = 'NativeCore\NativeShortcutService.cs'; Contains = @('日本語', 'space path segment', '较长路径') },
        @{ File = 'NativeCore\NativeFieldEvidenceService.cs'; Contains = @('deviceMatrix', 'applicationMatrix', 'privilegeMatrix', 'securityPromptMatrix', 'requiredOsFamilies', 'requiredApplicationCategories', 'requiredDpiScales', 'requiredPrivilegeModes', 'requiredSecurityPrompts', 'missingEvidence', 'FieldEvidenceMissingDetails', 'Missing Evidence IDs', 'SmartScreen / Defender', 'uac-cancel', 'Merge', 'AttachEvidence', 'TryValidateReleaseEvidence', 'releaseReady', 'evidenceQualityPolicy', 'HasStrongEvidenceReference', 'IsPlaceholderEvidence') },
        @{ File = 'VALIDATION_zh-CN.md'; Contains = @('Windows 10', 'Windows 11', '中文路径', '日文路径', 'RuntimeBackend=native-csharp', 'CoreRuntime=NativeCore', 'PowerShellBackendAllowed=false', 'PowerShellRequired=false', 'AllowedProductionChildProcessLedger', 'PowerShellChildProcessGuardPassed=true', 'ShellHostChildProcessGuardPassed=true') }
    ) -ManualEvidence -ManualReason 'One local machine cannot prove Windows 10/11, six real app categories, four real DPI scales, privilege modes and security-prompt behavior.' -NextAction 'Collect completed native field-evidence JSON from at least three environments.'

    Invoke-GoalCheck -Area 'P9 release-acceptance' -Requirement 'Native self-test and build tooling expose release readiness, missing evidence and reproducible next actions.' -Files @(
        @{ File = 'NativeSelfTest\Program.cs'; Contains = @('ReleaseReady', 'ReadyToPublish', 'MissingEvidence', 'FieldEvidenceMissingDetails', 'NextActions', 'InstallerValidated', 'SourcePackageValidated', 'ReleaseManifestValidated', 'RegressionCasesValidated', 'FieldEvidenceReady', '-SourcePackage', '-ReleaseManifest', '-MergeFieldEvidence', '-ValidateFieldEvidence') },
        @{ File = 'NativeBuildTools\Program.cs'; Contains = @('verify-release', 'verify-manifest', 'manifest', 'ReleaseReady', 'ReadyToPublish', 'MissingEvidence', 'FieldEvidenceRequirements', 'RequiredOsFamilies', 'RequiredApplicationCategories', 'RequiredDpiScales', 'RequiredPrivilegeModes', 'RequiredSecurityPrompts', 'StrongEvidenceReferenceRequired', 'field-evidence-security-smartscreen-defender-uac-cancel', 'AllowedProductionChildProcessLedger', 'forbidden entry', 'forbidden PowerShell backend marker', 'forbidden shell host') },
        @{ File = 'README_zh-CN.md'; Contains = @('当前发布状态', 'ReleaseReady', 'ReadyToPublish', 'MissingEvidence', 'FieldEvidenceMissingDetails', '*-sha256=', 'placeholder', '-AttachFieldEvidence', 'os|privilege|app|dpi|security') },
        @{ File = 'docs\RELEASING.md'; Contains = @('ReleaseReady=true', 'ReadyToPublish=true', 'MissingEvidence', 'SmartScreen/Defender', 'UAC cancellation', 'SHA256') },
        @{ File = 'VALIDATION_zh-CN.md'; Contains = @('ReleaseReady', 'ReadyToPublish', 'MissingEvidence', 'FieldEvidenceMissingDetails', '*-sha256=', 'synthetic', '-AttachFieldEvidence', 'os|privilege|app|dpi|security') }
    ) -ManualEvidence -ManualReason 'Publication remains blocked until external field evidence passes the native release gate.' -NextAction 'Merge and validate field reports, then run AppIconChanger-SelfTest.exe with -InstallerPath, -SourcePackage, -ReleaseManifest, -RegressionCases, -FieldEvidencePath and -RequireFieldEvidence.'

    $failed = @($script:Records.ToArray() | Where-Object { $_.Status -eq 'failed' })
    $status = if ($failed.Count -eq 0) { 'passed' } else { 'failed' }
    Save-GoalCoverageReport -Status $status

    if ($failed.Count -gt 0) {
        Write-Host "[ERROR] Goal coverage audit failed: $($failed.Count) failed checks." -ForegroundColor Red
        exit 1
    }

    Write-Host '[PASS] Goal coverage audit passed. Manual evidence may still be required for release.' -ForegroundColor Green
    exit 0
}
catch {
    $message = $_.Exception.Message
    Add-GoalRecord -Status 'failed' -Area 'audit-runtime' -Requirement 'Goal coverage audit must complete without runtime errors.' -Evidence $message -NextAction 'Fix the audit script or missing project files.'
    Save-GoalCoverageReport -Status 'failed'
    Write-Host "[ERROR] $message" -ForegroundColor Red
    exit 1
}
