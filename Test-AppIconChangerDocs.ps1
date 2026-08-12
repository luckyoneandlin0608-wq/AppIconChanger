param(
    [string]$ReportPath
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$ScriptRoot = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$BuildsRoot = Join-Path $ScriptRoot 'Builds'
if ([string]::IsNullOrWhiteSpace($ReportPath)) {
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $ReportPath = Join-Path $BuildsRoot "DocsConsistency-$stamp.json"
}

$script:Records = New-Object System.Collections.Generic.List[object]
$script:StartedAt = Get-Date

function Add-DocRecord {
    param(
        [string]$Status,
        [string]$Check,
        [string]$Message,
        [object]$Detail = $null
    )

    $script:Records.Add([pscustomobject]@{
        Time = (Get-Date).ToString('o')
        Status = $Status
        Check = $Check
        Message = $Message
        Detail = $Detail
    }) | Out-Null
}

function Assert-DocCondition {
    param(
        [bool]$Condition,
        [string]$Check,
        [string]$Message,
        [object]$Detail = $null
    )

    if (-not $Condition) {
        Add-DocRecord -Status 'failed' -Check $Check -Message $Message -Detail $Detail
        throw $Message
    }

    Add-DocRecord -Status 'passed' -Check $Check -Message $Message -Detail $Detail
    Write-Host "[PASS] $Check - $Message" -ForegroundColor Green
}

function Read-DocText {
    param([string]$RelativePath)

    $path = Join-Path $ScriptRoot $RelativePath
    Assert-DocCondition -Condition (Test-Path -LiteralPath $path -PathType Leaf) -Check 'Required document exists' -Message $RelativePath
    return Get-Content -LiteralPath $path -Raw -Encoding UTF8
}

function Assert-DocContains {
    param(
        [string]$DocumentName,
        [string]$Text,
        [string]$Needle
    )

    Assert-DocCondition -Condition ($Text.IndexOf($Needle, [StringComparison]::OrdinalIgnoreCase) -ge 0) -Check "Document keyword: $DocumentName" -Message "Contains: $Needle"
}

function Get-ScriptToolVersion {
    param([string]$RelativePath)

    $path = Join-Path $ScriptRoot $RelativePath
    $text = Get-Content -LiteralPath $path -Raw -Encoding UTF8
    $match = [regex]::Match($text, "\`$ToolVersion\s*=\s*'([^']+)'")
    if (-not $match.Success) {
        throw "Cannot find ToolVersion in $RelativePath"
    }
    return $match.Groups[1].Value
}

function Get-NativeToolVersion {
    $path = Join-Path $ScriptRoot 'NativeCore\NativeDiagnosticsService.cs'
    $text = Get-Content -LiteralPath $path -Raw -Encoding UTF8
    $match = [regex]::Match($text, 'Tool version:\s*([^"\r\n]+)')
    if (-not $match.Success) {
        throw 'Cannot find the native Tool version in NativeDiagnosticsService.cs'
    }
    return $match.Groups[1].Value.Trim()
}

function Save-DocReport {
    param(
        [string]$Status,
        [string]$FailureMessage = ''
    )

    $finishedAt = Get-Date
    $records = @($script:Records.ToArray())
    $report = [pscustomobject]@{
        Status = $Status
        StartedAt = $script:StartedAt.ToString('o')
        FinishedAt = $finishedAt.ToString('o')
        DurationSeconds = [math]::Round(($finishedAt - $script:StartedAt).TotalSeconds, 3)
        FailureMessage = $FailureMessage
        ScriptRoot = $ScriptRoot
        Counts = [pscustomobject]@{
            Passed = @($records | Where-Object { $_.Status -eq 'passed' }).Count
            Failed = @($records | Where-Object { $_.Status -eq 'failed' }).Count
            Total = $records.Count
        }
        Records = $records
    }

    $parent = Split-Path -Parent $ReportPath
    if (-not [string]::IsNullOrWhiteSpace($parent)) {
        New-Item -ItemType Directory -Force -Path $parent | Out-Null
    }
    $report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $ReportPath -Encoding UTF8
    Write-Host "[INFO] Documentation consistency report: $ReportPath"
}

try {
    Write-Host 'AppIconChanger Documentation Consistency Check' -ForegroundColor Cyan
    Write-Host '=============================================' -ForegroundColor Cyan

    $requiredFiles = @(
        'README.md',
        'README_zh-CN.md',
        'CONTRIBUTING.md',
        'SECURITY.md',
        'SUPPORT.md',
        'CODE_OF_CONDUCT.md',
        'docs\ARCHITECTURE.md',
        'docs\BUILDING.md',
        'docs\MAINTAINER_REFERENCE.md',
        'docs\RELEASING.md',
        'VALIDATION_zh-CN.md',
        'KNOWN_LIMITATIONS.md',
        'PROJECT_GOALS_zh-CN.md',
        'AppIconChanger-SelfTest.ps1',
        'AppIconChanger-SelfTest.cmd',
        'AppIconChanger-GUI.ps1',
        'AppIconChanger-GUI.cmd',
        'AppIconChanger-GUI.vbs',
        'Change-App-Icon.ps1',
        'Change-App-Icon.cmd',
        'Patch-Exe-Icon.ps1',
        'Patch-Exe-Icon.cmd',
        'AppIconChanger-Diagnostics.ps1',
        'AppIconChanger-IssuePackage.ps1',
        'Resolve-AppIconChangerFailure.ps1',
        'New-AppIconChangerRegressionCase.ps1',
        'Test-AppIconChangerRegressionCases.ps1',
        'Test-AppIconChangerRegressionCases.cmd',
        'Test-AppIconChangerFieldEvidence.ps1',
        'Test-AppIconChangerFieldEvidence.cmd',
        'Merge-AppIconChangerFieldReports.ps1',
        'Merge-AppIconChangerFieldReports.cmd',
        'Test-AppIconChangerReleaseReadiness.ps1',
        'Test-AppIconChangerReleaseReadiness.cmd',
        'Test-AppIconChangerGoalCoverage.ps1',
        'Test-AppIconChangerGoalCoverage.cmd',
        'AppIconChanger-Updater.ps1',
        'Build-ExePackage.ps1',
        'Build-ExePackage.cmd',
        'Build-InstallerPackage.ps1',
        'Build-InstallerPackage.cmd',
        'Build-ProtectedPackage.ps1',
        'Build-ProtectedPackage.cmd',
        'Build-StoreMsix.ps1',
        'Build-StoreMsix.cmd',
        'Build-Release-Signed.cmd',
        'Test-AppIconChangerSignatures.ps1',
        '.github\workflows\artifact-signing.yml',
        'StorePackage\AppxManifest.template.xml',
        'STORE_SUBMISSION_zh-CN.md',
        'SIGNING_zh-CN.md',
        'ARTIFACT_SIGNING_zh-CN.md',
        'Test-AppIconChangerDocs.ps1',
        'Invoke-AppIconChangerAcceptance.ps1',
        'Invoke-AppIconChangerAcceptance.cmd',
        'Export-InnerTestReport.ps1',
        'Export-InnerTestReport.cmd',
        'New-AppIconChangerFieldTestReport.ps1',
        'New-AppIconChangerFieldTestReport.cmd',
        'Resources\ProductIcon.ico',
        'Resources\Fonts\MaoKenTangYuan.ttf',
        'Resources\Fonts\OFL-MaoKenTangYuan.txt'
    )

    foreach ($file in $requiredFiles) {
        $path = Join-Path $ScriptRoot $file
        Assert-DocCondition -Condition (Test-Path -LiteralPath $path -PathType Leaf) -Check 'Required file exists' -Message $file
    }

    $versionedScripts = @(
        'AppIconChanger-Diagnostics.ps1',
        'AppIconChanger-GUI.ps1',
        'AppIconChanger-IssuePackage.ps1',
        'AppIconChanger-SelfTest.ps1',
        'AppIconChanger-Updater.ps1',
        'Build-ExePackage.ps1',
        'Build-InstallerPackage.ps1',
        'Build-ProtectedPackage.ps1',
        'New-AppIconChangerRegressionCase.ps1',
        'Test-AppIconChangerRegressionCases.ps1',
        'Test-AppIconChangerFieldEvidence.ps1',
        'Merge-AppIconChangerFieldReports.ps1',
        'Test-AppIconChangerReleaseReadiness.ps1',
        'Test-AppIconChangerGoalCoverage.ps1',
        'Resolve-AppIconChangerFailure.ps1'
    )

    $versions = New-Object System.Collections.Generic.List[object]
    foreach ($script in $versionedScripts) {
        $versions.Add([pscustomobject]@{ Script = $script; Version = Get-ScriptToolVersion -RelativePath $script }) | Out-Null
    }
    $uniqueVersions = @($versions | Select-Object -ExpandProperty Version -Unique)
    Assert-DocCondition -Condition ($uniqueVersions.Count -eq 1) -Check 'Legacy script ToolVersion consistency' -Message "All compatibility scripts use $($uniqueVersions -join ', ')" -Detail $versions
    $nativeToolVersion = Get-NativeToolVersion
    Assert-DocCondition -Condition (-not [string]::IsNullOrWhiteSpace($nativeToolVersion)) -Check 'Native ToolVersion source' -Message "Native Core uses $nativeToolVersion"
    $toolVersion = $nativeToolVersion

    $readme = Read-DocText -RelativePath 'README_zh-CN.md'
    $validation = Read-DocText -RelativePath 'VALIDATION_zh-CN.md'
    $limitations = Read-DocText -RelativePath 'KNOWN_LIMITATIONS.md'
    $goals = Read-DocText -RelativePath 'PROJECT_GOALS_zh-CN.md'
    $building = Read-DocText -RelativePath 'docs\BUILDING.md'
    $maintainerReference = Read-DocText -RelativePath 'docs\MAINTAINER_REFERENCE.md'
    $releasing = Read-DocText -RelativePath 'docs\RELEASING.md'
    $engineeringDocs = @($readme, $validation, $building, $maintainerReference, $releasing) -join "`n"

    foreach ($needle in @(
        $toolVersion,
        'AppIconChanger-SelfTest.cmd',
        'Invoke-AppIconChangerAcceptance.cmd',
        'Build-ProtectedPackage.cmd',
        'Build-ExePackage.cmd',
        'Build-InstallerPackage.cmd',
        'Build-StoreMsix.ps1',
        'STORE_SUBMISSION_zh-CN.md',
        'ARTIFACT_SIGNING_zh-CN.md',
        'Artifact-signed release candidate',
        'Test-AppIconChangerSignatures.ps1',
        '文档一致性',
        'New-AppIconChangerFieldTestReport.cmd',
        'Test-AppIconChangerFieldEvidence.cmd',
        'Test-AppIconChangerFieldEvidence',
        'Evidence',
        'http/https',
        'Merge-AppIconChangerFieldReports.cmd',
        'Test-AppIconChangerReleaseReadiness.cmd',
        'Test-AppIconChangerGoalCoverage.cmd',
        '发布就绪 JSON',
        'ReleaseReady',
        'ReadyToPublish',
        'NextActions',
        'MissingEvidence',
        '目标覆盖审计',
        'EXE 包入口生成现场测试报告模板',
        'MechanismRule',
        'MechanismRollback',
        'RunOptions',
        'ReproCommand',
        'ReproCommands',
        'failure-summary.json',
        'IssueSummaryUsed',
        'IssueSummarySchema',
        'PrimaryFinding',
        'PrimaryFindingId',
        'NextActions',
        'AppIconChanger-IssuePackage.exe',
        'Resolve-AppIconChangerFailure.exe',
        'New-AppIconChangerRegressionCase.exe',
        'Test-AppIconChangerRegressionCases.exe',
        'New-AppIconChangerFieldTestReport.exe',
        'Test-AppIconChangerFieldEvidence.exe',
        'Merge-AppIconChangerFieldReports.exe',
        'Test-AppIconChangerReleaseReadiness.exe',
        'Test-AppIconChangerGoalCoverage.exe',
        'AppIconChanger-Updater.exe',
        '复制完整日志',
        '失败弹窗',
        '建议下一步',
        '实验覆盖',
        'MSIX / UWP',
        'KNOWN_LIMITATIONS.md',
        'VALIDATION_zh-CN.md'
    )) {
        Assert-DocContains -DocumentName 'README/validation/build/release documentation' -Text $engineeringDocs -Needle $needle
    }

    foreach ($needle in @(
        $toolVersion,
        'Test-AppIconChangerDocs.ps1',
        'New-AppIconChangerFieldTestReport.cmd',
        'Test-AppIconChangerFieldEvidence.cmd',
        'Test-AppIconChangerFieldEvidence',
        'EvidencePolicy',
        'http/https',
        'Merge-AppIconChangerFieldReports.cmd',
        'Test-AppIconChangerReleaseReadiness.cmd',
        'Test-AppIconChangerGoalCoverage.cmd',
        '统一识别层',
        'WSL / system launcher',
        'Chrome PWA-like',
        'GUI `复制完整日志`',
        'GUI 失败弹窗',
        '建议下一步',
        '安装器自测',
        'Field evidence gate',
        '合并',
        '发布就绪',
        '发布就绪 JSON',
        '目标覆盖审计',
        'MechanismRule',
        'MechanismRollback',
        'RunOptions',
        'ReproCommand',
        'ReproCommands',
        'failure-summary.json',
        'IssueSummaryUsed',
        'IssueSummarySchema',
        'PrimaryFinding',
        'PrimaryFindingId',
        'NextActions',
        'New-AppIconChangerFieldTestReport.exe',
        'ReleaseReady',
        'ReadyToPublish',
        'NextActions',
        'MissingEvidence',
        '冻结分享包',
        '日文路径',
        '空格路径',
        '较长路径',
        'Build-InstallerPackage.cmd',
        'AppIconChanger-Updater.exe',
        '手动验收',
        'UWP / MSIX'
    )) {
        Assert-DocContains -DocumentName 'VALIDATION_zh-CN.md' -Text $validation -Needle $needle
    }

    $artifactSigning = Read-DocText -RelativePath 'ARTIFACT_SIGNING_zh-CN.md'
    foreach ($needle in @(
        'Public Trust',
        'Artifact Signing Certificate Profile Signer',
        'repo:luckyoneandlin0608-wq/AppIconChanger:environment:artifact-signing',
        'AZURE_CLIENT_ID',
        'ARTIFACT_SIGNING_ENDPOINT',
        'RFC 3161',
        'Test-AppIconChangerSignatures.ps1',
        '不会自动创建 GitHub Release'
    )) {
        Assert-DocContains -DocumentName 'ARTIFACT_SIGNING_zh-CN.md' -Text $artifactSigning -Needle $needle
    }

    foreach ($needle in @(
        '支持边界矩阵',
        '任务栏固定项',
        'AppUserModelID',
        '系统启动器',
        '浏览器宿主',
        'wsl.exe',
        'cmd.exe',
        'powershell.exe',
        'Squirrel / Electron',
        'Chrome / Edge PWA',
        'MSIX / UWP / Microsoft Store',
        'WindowsApps',
        '没有标准 group icon resource',
        '应用内业务图片',
        '导出问题包',
        'New-AppIconChangerRegressionCase.ps1',
        'Test-AppIconChangerRegressionCases.ps1',
        '发布和分发边界',
        'SmartScreen',
        '冻结包'
    )) {
        Assert-DocContains -DocumentName 'KNOWN_LIMITATIONS.md' -Text $limitations -Needle $needle
    }

    foreach ($needle in @(
        '## 0. 总目标',
        '## 2. 图标机制覆盖目标',
        '## 5. 回滚目标',
        '## 6. 诊断目标',
        '## 7. 自测体系目标',
        '## 8. 自迭代目标',
        '## 9. UI / UX 目标',
        '## 10. 构建与发布目标',
        '## 13. 跨设备验收目标',
        '## 14. 真实应用覆盖目标',
        '## 15. 质量门禁目标',
        '目标覆盖审计',
        'P0'
    )) {
        Assert-DocContains -DocumentName 'PROJECT_GOALS_zh-CN.md' -Text $goals -Needle $needle
    }

    Save-DocReport -Status 'passed'
    Write-Host '[PASS] Documentation consistency check passed.' -ForegroundColor Green
    exit 0
}
catch {
    $message = $_.Exception.Message
    Write-Host "[ERROR] $message" -ForegroundColor Red
    Save-DocReport -Status 'failed' -FailureMessage $message
    exit 1
}
