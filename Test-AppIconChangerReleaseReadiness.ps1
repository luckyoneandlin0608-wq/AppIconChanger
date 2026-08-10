param(
    [string]$AcceptanceReportPath,
    [string]$FieldEvidenceReportPath,
    [string]$ReportPath,
    [string]$MarkdownPath,
    [switch]$AllowNotReady
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$ScriptRoot = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$BuildsRoot = Join-Path $ScriptRoot 'Builds'
$ToolVersion = '0.3.0-beta-validation'
$script:Checks = New-Object System.Collections.Generic.List[object]

function Add-ReadinessCheck {
    param(
        [string]$Area,
        [string]$Status,
        [string]$Requirement,
        [string]$Evidence,
        [string]$NextAction = ''
    )

    $script:Checks.Add([pscustomobject]@{
        Area = $Area
        Status = $Status
        Requirement = $Requirement
        Evidence = $Evidence
        NextAction = $NextAction
    }) | Out-Null
}

function Resolve-LatestAcceptanceReport {
    $candidate = Get-ChildItem -LiteralPath $BuildsRoot -Directory -Filter 'Acceptance-*' -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending |
        ForEach-Object { Join-Path $_.FullName 'acceptance-report.json' } |
        Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } |
        Select-Object -First 1
    if ($candidate) {
        return $candidate
    }
    return ''
}

function Resolve-LatestFieldEvidenceReport {
    $patterns = @(
        'AppIconChanger-MergedFieldEvidence-*.json',
        'merged-field-evidence.json',
        'AppIconChanger-FieldTest-*.json'
    )

    $candidates = @()
    foreach ($pattern in $patterns) {
        if (Test-Path -LiteralPath $BuildsRoot -PathType Container) {
            $candidates += @(Get-ChildItem -LiteralPath $BuildsRoot -Recurse -File -Filter $pattern -ErrorAction SilentlyContinue)
        }
    }

    $latest = $candidates | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($latest) {
        return $latest.FullName
    }
    return ''
}

function Test-HasEvidenceText {
    param([object]$Value)

    if ($null -eq $Value) {
        return $false
    }
    $text = ([string]$Value).Trim()
    if ([string]::IsNullOrWhiteSpace($text)) {
        return $false
    }
    foreach ($pending in @('待', 'pending', 'todo', 'tbd', 'n/a', '无', '<missing>')) {
        if ($text.Equals($pending, [StringComparison]::OrdinalIgnoreCase)) {
            return $false
        }
    }
    return $true
}

function Test-EvidenceReference {
    param([object]$Value)

    if (-not (Test-HasEvidenceText $Value)) {
        return $false
    }

    $text = ([string]$Value).Trim()
    if ([regex]::IsMatch($text, '(?i)\bhttps?://\S+')) {
        return $true
    }

    $expanded = [Environment]::ExpandEnvironmentVariables($text.Trim('"', "'", ' '))
    if (Test-Path -LiteralPath $expanded -ErrorAction SilentlyContinue) {
        return $true
    }

    $candidates = New-Object System.Collections.Generic.List[string]
    foreach ($pattern in @('(?i)[A-Z]:\\[^|;,\r\n]+', '\\\\[^|;,\r\n]+', '["'']([^"'']+)["'']')) {
        foreach ($match in [regex]::Matches($text, $pattern)) {
            $candidate = if ($match.Groups.Count -gt 1 -and $match.Groups[1].Success) { $match.Groups[1].Value } else { $match.Value }
            $candidate = [Environment]::ExpandEnvironmentVariables($candidate.Trim('"', "'", ' ', '.', ')', ']'))
            if (-not [string]::IsNullOrWhiteSpace($candidate) -and -not $candidates.Contains($candidate)) {
                $candidates.Add($candidate) | Out-Null
            }
        }
    }

    foreach ($candidate in @($candidates.ToArray())) {
        if (Test-Path -LiteralPath $candidate -ErrorAction SilentlyContinue) {
            return $true
        }
    }

    return $false
}

function Test-PassText {
    param([object]$Value)

    if ($null -eq $Value) {
        return $false
    }
    $text = ([string]$Value).Trim()
    if ([string]::IsNullOrWhiteSpace($text)) {
        return $false
    }
    foreach ($bad in @('失败', 'fail', 'error', '待', 'pending', 'skip', '跳过', '未测')) {
        if ($text.IndexOf($bad, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
            return $false
        }
    }
    foreach ($good in @('通过', 'pass', 'passed', 'ok', 'success', '成功', 'yes', '正常')) {
        if ($text.IndexOf($good, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
            return $true
        }
    }
    return $false
}

function Add-MarkdownTable {
    param(
        [System.Collections.Generic.List[string]]$Lines,
        [string[]]$Headers,
        [object[]]$Rows
    )

    $Lines.Add('| ' + ($Headers -join ' | ') + ' |')
    $Lines.Add('| ' + (($Headers | ForEach-Object { '---' }) -join ' | ') + ' |')
    foreach ($row in @($Rows)) {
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

function Get-ArtifactPath {
    param(
        [object]$Acceptance,
        [string]$Name
    )

    $artifact = @($Acceptance.Artifacts | Where-Object { $_.Name -eq $Name } | Select-Object -First 1)
    if ($artifact.Count -gt 0) {
        return [string]$artifact[0].Path
    }
    return ''
}

function Test-ArtifactExists {
    param(
        [object]$Acceptance,
        [string]$Name
    )

    $path = Get-ArtifactPath -Acceptance $Acceptance -Name $Name
    return (-not [string]::IsNullOrWhiteSpace($path)) -and (Test-Path -LiteralPath $path)
}

function Get-FrozenPackageStatus {
    $desktop = [Environment]::GetFolderPath('Desktop')
    $expected = if ([string]::IsNullOrWhiteSpace($desktop)) {
        @()
    }
    else {
        @(
            [pscustomobject]@{ Path = (Join-Path $desktop 'AppIconChanger.zip'); Length = 24910; LastWrite = '2026-06-09 11:15:09' },
            [pscustomobject]@{ Path = (Join-Path $desktop 'AppIconChanger-Exe-20260611-145018.zip'); Length = 263904; LastWrite = '2026-06-11 14:50:19' }
        )
    }

    $rows = New-Object System.Collections.Generic.List[object]
    foreach ($item in $expected) {
        $exists = Test-Path -LiteralPath $item.Path -PathType Leaf
        $actual = if ($exists) { Get-Item -LiteralPath $item.Path } else { $null }
        $unchanged = $exists -and $actual.Length -eq $item.Length -and $actual.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss') -eq $item.LastWrite
        $rows.Add([pscustomobject]@{
            Path = $item.Path
            Exists = $exists
            ExpectedLength = $item.Length
            ActualLength = if ($actual) { $actual.Length } else { $null }
            ExpectedLastWrite = $item.LastWrite
            ActualLastWrite = if ($actual) { $actual.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss') } else { '' }
            Unchanged = $unchanged
        }) | Out-Null
    }
    return @($rows.ToArray())
}

$startedAt = Get-Date
if ([string]::IsNullOrWhiteSpace($AcceptanceReportPath)) {
    $AcceptanceReportPath = Resolve-LatestAcceptanceReport
}
if ([string]::IsNullOrWhiteSpace($FieldEvidenceReportPath)) {
    $FieldEvidenceReportPath = Resolve-LatestFieldEvidenceReport
}
if ([string]::IsNullOrWhiteSpace($ReportPath)) {
    $ReportPath = Join-Path $BuildsRoot ("ReleaseReadiness-{0}.json" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))
}
if ([string]::IsNullOrWhiteSpace($MarkdownPath)) {
    $MarkdownPath = [System.IO.Path]::ChangeExtension($ReportPath, '.md')
}

$acceptance = $null
$field = $null
$fieldEvidencePassed = $false
$acceptancePassed = $false
$minimumDevices = 3
$minimumApps = 6
$requiredDpi = @('100%', '125%', '150%', '200%')
$fieldEvidenceReportFound = $false
$deviceCount = 0
$passedDeviceCount = 0
$appCount = 0
$passedAppCount = 0
$dpiRowCount = 0
$passedDpiCount = 0
$missingDpiScales = @($requiredDpi)
$dpiComplete = $false

Write-Host 'AppIconChanger Release Readiness Gate' -ForegroundColor Cyan
Write-Host '=====================================' -ForegroundColor Cyan

if ([string]::IsNullOrWhiteSpace($AcceptanceReportPath) -or -not (Test-Path -LiteralPath $AcceptanceReportPath -PathType Leaf)) {
    Add-ReadinessCheck -Area 'P2/P7/P9' -Status 'fail' -Requirement '完整 acceptance 报告必须存在。' -Evidence 'No acceptance-report.json found.' -NextAction 'Run Invoke-AppIconChangerAcceptance.cmd.'
}
else {
    $AcceptanceReportPath = [System.IO.Path]::GetFullPath($AcceptanceReportPath)
    $acceptance = Get-Content -LiteralPath $AcceptanceReportPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $acceptancePassed = $acceptance.Status -eq 'passed' -and [int]$acceptance.Counts.Failed -eq 0
    Add-ReadinessCheck -Area 'P2/P7' -Status $(if ($acceptancePassed) { 'pass' } else { 'fail' }) -Requirement '全量 self-test、构建、安装器和受保护包门禁必须通过。' -Evidence "Acceptance: $AcceptanceReportPath; status=$($acceptance.Status); failed=$($acceptance.Counts.Failed); skipped=$($acceptance.Counts.Skipped)" -NextAction $(if ($acceptancePassed) { '' } else { 'Fix failed acceptance records first.' })

    foreach ($artifactName in @(
        'Documentation consistency report',
        'Goal coverage report',
        'Source self-test report',
        'EXE package zip',
        'EXE package self-test report',
        'EXE package goal coverage report',
        'EXE package field test JSON report',
        'Failure resolver report',
        'Installer setup',
        'Installer package zip',
        'Installer self-test report',
        'Protected package zip',
        'Protected package self-test report',
        'Merged field evidence JSON'
    )) {
        $exists = Test-ArtifactExists -Acceptance $acceptance -Name $artifactName
        Add-ReadinessCheck -Area 'P2/P3/P7' -Status $(if ($exists) { 'pass' } else { 'fail' }) -Requirement "Acceptance artifact exists: $artifactName" -Evidence $(if ($exists) { Get-ArtifactPath -Acceptance $acceptance -Name $artifactName } else { 'Missing artifact.' }) -NextAction $(if ($exists) { '' } else { 'Re-run acceptance after fixing build output.' })
    }

    $goalCoveragePath = Get-ArtifactPath -Acceptance $acceptance -Name 'Goal coverage report'
    if ([string]::IsNullOrWhiteSpace($goalCoveragePath) -or -not (Test-Path -LiteralPath $goalCoveragePath -PathType Leaf)) {
        Add-ReadinessCheck -Area 'P0-P9' -Status 'fail' -Requirement '目标覆盖审计报告必须存在。' -Evidence 'Missing Goal coverage report artifact.' -NextAction 'Run Invoke-AppIconChangerAcceptance.cmd again.'
    }
    else {
        $goalCoverage = Get-Content -LiteralPath $goalCoveragePath -Raw -Encoding UTF8 | ConvertFrom-Json
        Add-ReadinessCheck -Area 'P0-P9' -Status $(if ($goalCoverage.Status -eq 'passed' -and $goalCoverage.MachineCoveragePassed -eq $true) { 'pass' } else { 'fail' }) -Requirement 'P0-P9 目标必须有机器可验证的证据锚点。' -Evidence "Goal coverage: $goalCoveragePath; status=$($goalCoverage.Status); failed=$($goalCoverage.Counts.Failed); manual=$($goalCoverage.Counts.ManualRequired)" -NextAction $(if ($goalCoverage.Status -eq 'passed' -and $goalCoverage.MachineCoveragePassed -eq $true) { '' } else { 'Fix failed goal coverage records.' })
        Add-ReadinessCheck -Area 'P8/P9' -Status $(if ($goalCoverage.ManualEvidenceRequired -eq $true -and $goalCoverage.ReleaseCoverageComplete -eq $false) { 'pass' } else { 'fail' }) -Requirement '目标覆盖审计不得把跨设备、真实应用和 DPI 现场证据误判为已完成。' -Evidence "ManualEvidenceRequired=$($goalCoverage.ManualEvidenceRequired); ReleaseCoverageComplete=$($goalCoverage.ReleaseCoverageComplete)" -NextAction $(if ($goalCoverage.ManualEvidenceRequired -eq $true -and $goalCoverage.ReleaseCoverageComplete -eq $false) { '' } else { 'Keep release blocked until field evidence passes.' })
    }
}

$frozenRows = Get-FrozenPackageStatus
$frozenOk = @($frozenRows | Where-Object { $_.Unchanged -ne $true }).Count -eq 0
Add-ReadinessCheck -Area 'P7/P9' -Status $(if ($frozenOk) { 'pass' } else { 'fail' }) -Requirement '冻结包不自动覆盖，发布前必须人工确认。' -Evidence (($frozenRows | ForEach-Object { "$($_.Path) unchanged=$($_.Unchanged)" }) -join '; ') -NextAction $(if ($frozenOk) { '' } else { 'Restore or explicitly approve frozen package changes.' })

if ([string]::IsNullOrWhiteSpace($FieldEvidenceReportPath) -or -not (Test-Path -LiteralPath $FieldEvidenceReportPath -PathType Leaf)) {
    Add-ReadinessCheck -Area 'P6/P8/P9' -Status 'fail' -Requirement '必须提供跨设备、真实应用和 DPI 现场证据报告。' -Evidence 'No field evidence report found.' -NextAction 'Run New-AppIconChangerFieldTestReport.cmd on test devices, then Merge-AppIconChangerFieldReports.cmd.'
}
else {
    $FieldEvidenceReportPath = [System.IO.Path]::GetFullPath($FieldEvidenceReportPath)
    $fieldEvidenceReportFound = $true
    $field = Get-Content -LiteralPath $FieldEvidenceReportPath -Raw -Encoding UTF8 | ConvertFrom-Json

    $devices = @($field.DeviceMatrix)
    $deviceCount = $devices.Count
    $passedDevices = @($devices | Where-Object {
        (Test-PassText $_.Result) -and
        (Test-PassText $_.SelfTest) -and
        (Test-PassText $_.InstallerSelfTest) -and
        (Test-HasEvidenceText $_.ComputerName) -and
        (Test-HasEvidenceText $_.Windows) -and
        (Test-HasEvidenceText $_.PowerShell7) -and
        (Test-HasEvidenceText $_.Permission) -and
        (Test-HasEvidenceText $_.SmartScreen) -and
        (Test-EvidenceReference $_.Evidence)
    })
    $passedDeviceCount = $passedDevices.Count
    $apps = @($field.AppMatrix)
    $appCount = $apps.Count
    $passedApps = @($apps | Where-Object {
        (Test-PassText $_.Result) -and
        (Test-HasEvidenceText $_.Example) -and
        (Test-HasEvidenceText $_.ExpectedDetection) -and
        (Test-HasEvidenceText $_.RequiredChecks) -and
        (Test-HasEvidenceText $_.PassCriteria) -and
        (Test-EvidenceReference $_.Evidence)
    })
    $passedAppCount = $passedApps.Count
    $dpiRows = @($field.DpiMatrix)
    $dpiRowCount = $dpiRows.Count
    $passedDpi = @($dpiRows | Where-Object {
        (Test-PassText $_.Result) -and
        (Test-EvidenceReference $_.Evidence)
    })
    $passedDpiCount = $passedDpi.Count
    $dpiComplete = $true
    $missingDpiScalesList = New-Object System.Collections.Generic.List[string]
    foreach ($scale in $requiredDpi) {
        $scaleRows = @($dpiRows | Where-Object { ([string]$_.Scale).IndexOf($scale, [StringComparison]::OrdinalIgnoreCase) -ge 0 })
        $scalePassed = @($scaleRows | Where-Object { (Test-PassText $_.Result) -and (Test-EvidenceReference $_.Evidence) })
        if ($scaleRows.Count -eq 0 -or $scalePassed.Count -eq 0) {
            $dpiComplete = $false
            $missingDpiScalesList.Add($scale) | Out-Null
        }
    }
    $missingDpiScales = @($missingDpiScalesList.ToArray())

    $fieldEvidencePassed = $passedDeviceCount -ge $minimumDevices -and $passedAppCount -ge $minimumApps -and $dpiComplete
    Add-ReadinessCheck -Area 'P8/P9' -Status $(if ($passedDeviceCount -ge $minimumDevices) { 'pass' } else { 'fail' }) -Requirement '至少 3 台电脑实测，包含 self-test、安装器、SmartScreen 和证据路径。' -Evidence "Field report: $FieldEvidenceReportPath; passed devices=$passedDeviceCount/$deviceCount" -NextAction $(if ($passedDeviceCount -ge $minimumDevices) { '' } else { 'Complete three device rows with evidence.' })
    Add-ReadinessCheck -Area 'P5/P9' -Status $(if ($passedAppCount -ge $minimumApps) { 'pass' } else { 'fail' }) -Requirement '至少 6 类真实应用实测。' -Evidence "Passed apps=$passedAppCount/$appCount" -NextAction $(if ($passedAppCount -ge $minimumApps) { '' } else { 'Fill normal, Flutter, Squirrel/Electron, PWA, WSL and Program Files rows.' })
    Add-ReadinessCheck -Area 'P6/P9' -Status $(if ($dpiComplete) { 'pass' } else { 'fail' }) -Requirement '100/125/150/200% DPI 截图验收无截断。' -Evidence "Passed DPI rows=$passedDpiCount/$dpiRowCount; missing=$($missingDpiScales -join ', ')" -NextAction $(if ($dpiComplete) { '' } else { 'Capture and record all four DPI scales.' })
}

Add-ReadinessCheck -Area 'P0/P1/P3/P4/P5' -Status $(if ($acceptancePassed) { 'pass' } else { 'fail' }) -Requirement '统一识别、失败分类、问题包、回滚、备份清理和图标机制样例必须由 self-test 覆盖。' -Evidence $(if ($acceptancePassed) { 'Covered by acceptance self-tests and failure resolver smoke test.' } else { 'Acceptance did not pass.' }) -NextAction $(if ($acceptancePassed) { '' } else { 'Fix self-test or acceptance failures.' })

$checks = @($script:Checks.ToArray())
$failedChecks = @($checks | Where-Object { $_.Status -eq 'fail' })
$status = if ($failedChecks.Count -eq 0) { 'release-ready' } else { 'not-ready' }
$finishedAt = Get-Date
$nextActions = @(
    $failedChecks |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_.NextAction) } |
        ForEach-Object {
            [pscustomobject]@{
                Area = $_.Area
                Requirement = $_.Requirement
                NextAction = $_.NextAction
            }
        }
)
$missingEvidence = [pscustomobject]@{
    FieldEvidenceReportFound = $fieldEvidenceReportFound
    Devices = [pscustomobject]@{
        Required = $minimumDevices
        AvailableRows = $deviceCount
        Passed = $passedDeviceCount
        Remaining = [Math]::Max(0, $minimumDevices - $passedDeviceCount)
    }
    Apps = [pscustomobject]@{
        Required = $minimumApps
        AvailableRows = $appCount
        Passed = $passedAppCount
        Remaining = [Math]::Max(0, $minimumApps - $passedAppCount)
    }
    Dpi = [pscustomobject]@{
        RequiredScales = @($requiredDpi)
        AvailableRows = $dpiRowCount
        PassedRows = $passedDpiCount
        MissingScales = @($missingDpiScales)
        Complete = $dpiComplete
    }
}

$report = [pscustomobject]@{
    Tool = 'AppIconChanger release readiness gate'
    ToolVersion = $ToolVersion
    Status = $status
    ReleaseReady = ($status -eq 'release-ready')
    ReadyToPublish = ($status -eq 'release-ready')
    GeneratedAt = $finishedAt.ToString('o')
    StartedAt = $startedAt.ToString('o')
    FinishedAt = $finishedAt.ToString('o')
    DurationSeconds = [math]::Round(($finishedAt - $startedAt).TotalSeconds, 3)
    AcceptanceReportPath = $AcceptanceReportPath
    FieldEvidenceReportPath = $FieldEvidenceReportPath
    AcceptancePassed = $acceptancePassed
    FieldEvidencePassed = $fieldEvidencePassed
    FrozenPackagesUnchanged = $frozenOk
    FailedChecks = $failedChecks.Count
    PassedChecks = @($checks | Where-Object { $_.Status -eq 'pass' }).Count
    NextAction = if ($nextActions.Count -eq 0) { '' } else { (($nextActions | ForEach-Object { "$($_.Area): $($_.NextAction)" }) -join ' ') }
    NextActions = $nextActions
    MissingEvidence = $missingEvidence
    Summary = [pscustomobject]@{
        AcceptancePassed = $acceptancePassed
        FieldEvidencePassed = $fieldEvidencePassed
        FrozenPackagesUnchanged = $frozenOk
        FailedChecks = $failedChecks.Count
        MissingEvidence = $missingEvidence
    }
    Checks = $checks
    FrozenPackages = $frozenRows
}

$parent = Split-Path -Parent $ReportPath
if (-not [string]::IsNullOrWhiteSpace($parent)) {
    New-Item -ItemType Directory -Force -Path $parent | Out-Null
}
$report | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $ReportPath -Encoding UTF8

$lines = New-Object System.Collections.Generic.List[string]
$lines.Add('# AppIconChanger 发布就绪总审计')
$lines.Add('')
$lines.Add("- 状态：$status")
$lines.Add('- Acceptance：`' + $AcceptanceReportPath + '`')
$lines.Add('- Field evidence：`' + $FieldEvidenceReportPath + '`')
$lines.Add("- 失败检查数：$($failedChecks.Count)")
$lines.Add('')
$lines.Add('## 证据缺口')
$lines.Add('')
$missingRows = @(
    [pscustomobject]@{
        Type = 'Devices'
        Required = $missingEvidence.Devices.Required
        Passed = $missingEvidence.Devices.Passed
        Remaining = $missingEvidence.Devices.Remaining
        Detail = "available rows=$($missingEvidence.Devices.AvailableRows)"
    },
    [pscustomobject]@{
        Type = 'Apps'
        Required = $missingEvidence.Apps.Required
        Passed = $missingEvidence.Apps.Passed
        Remaining = $missingEvidence.Apps.Remaining
        Detail = "available rows=$($missingEvidence.Apps.AvailableRows)"
    },
    [pscustomobject]@{
        Type = 'DPI'
        Required = ($missingEvidence.Dpi.RequiredScales -join ', ')
        Passed = $missingEvidence.Dpi.PassedRows
        Remaining = @($missingEvidence.Dpi.MissingScales).Count
        Detail = if (@($missingEvidence.Dpi.MissingScales).Count -eq 0) { 'complete' } else { 'missing=' + (@($missingEvidence.Dpi.MissingScales) -join ', ') }
    }
)
Add-MarkdownTable -Lines $lines -Headers @('Type', 'Required', 'Passed', 'Remaining', 'Detail') -Rows $missingRows
$lines.Add('## 检查项')
$lines.Add('')
Add-MarkdownTable -Lines $lines -Headers @('Area', 'Status', 'Requirement', 'Evidence', 'NextAction') -Rows $checks
$lines.Add('## 下一步')
$lines.Add('')
if ($failedChecks.Count -eq 0) {
    $lines.Add('- 当前证据满足发布就绪门禁。')
}
else {
    foreach ($check in $failedChecks) {
        if (-not [string]::IsNullOrWhiteSpace($check.NextAction)) {
            $lines.Add("- $($check.Area)：$($check.NextAction)")
        }
    }
}
Set-Content -LiteralPath $MarkdownPath -Value $lines -Encoding UTF8

Write-Host "[INFO] Release readiness report: $ReportPath"
Write-Host "[INFO] Release readiness markdown: $MarkdownPath"
if ($status -eq 'release-ready') {
    Write-Host '[PASS] Release readiness gate passed.' -ForegroundColor Green
    exit 0
}

Write-Host '[FAIL] Release readiness gate is not ready.' -ForegroundColor Red
if ($AllowNotReady) {
    exit 0
}
exit 1
