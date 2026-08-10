param(
    [string]$CaseRoot,
    [string]$ReportPath
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$ToolVersion = '0.3.0-beta-validation'
$ScriptRoot = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$BuildsRoot = Join-Path $ScriptRoot 'Builds'

if ([string]::IsNullOrWhiteSpace($CaseRoot)) {
    $CaseRoot = Join-Path $ScriptRoot 'RegressionCases'
}
if ([string]::IsNullOrWhiteSpace($ReportPath)) {
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $ReportPath = Join-Path $BuildsRoot "RegressionCases-$stamp.json"
}

$script:StartedAt = Get-Date
$script:Records = New-Object System.Collections.Generic.List[object]
$script:ActualOutputRoot = $null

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

function Add-RegressionRecord {
    param(
        [string]$Status,
        [string]$CaseName,
        [string]$Message,
        [object]$Detail = $null
    )

    $script:Records.Add([pscustomobject]@{
        Time = (Get-Date).ToString('o')
        Status = $Status
        CaseName = $CaseName
        Message = $Message
        Detail = $Detail
    }) | Out-Null
}

function Get-ObjectPropertyValue {
    param(
        [object]$Object,
        [string]$Name,
        [object]$DefaultValue = $null
    )

    if ($null -eq $Object) { return $DefaultValue }
    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property) { return $DefaultValue }
    if ($null -eq $property.Value) { return $DefaultValue }
    return $property.Value
}

function Read-TextFileOrEmpty {
    param([string]$Path)

    if ([string]::IsNullOrWhiteSpace($Path) -or -not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        return ''
    }
    return Get-Content -LiteralPath $Path -Raw -Encoding UTF8
}

function Get-RegressionCaseDirectories {
    param([string]$Root)

    $resolved = Normalize-UserPath $Root
    if ([string]::IsNullOrWhiteSpace($resolved)) {
        return @()
    }
    if (-not (Test-Path -LiteralPath $resolved)) {
        return @()
    }

    $item = Get-Item -LiteralPath $resolved
    if (-not $item.PSIsContainer) {
        return @()
    }

    if (Test-Path -LiteralPath (Join-Path $item.FullName 'case.json') -PathType Leaf) {
        return @($item)
    }

    return @(Get-ChildItem -LiteralPath $item.FullName -Directory -ErrorAction SilentlyContinue |
        Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'case.json') -PathType Leaf } |
        Sort-Object Name)
}

function Invoke-FailureResolverForCase {
    param(
        [string]$Text,
        [string]$CaseDirectory
    )

    $resolverScript = Join-Path $ScriptRoot 'Resolve-AppIconChangerFailure.ps1'
    if (-not (Test-Path -LiteralPath $resolverScript -PathType Leaf)) {
        throw "Resolve-AppIconChangerFailure.ps1 was not found: $resolverScript"
    }

    if ([string]::IsNullOrWhiteSpace($script:ActualOutputRoot)) {
        $script:ActualOutputRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("AppIconChanger-RegressionActuals-" + [Guid]::NewGuid().ToString('N'))
    }
    New-Item -ItemType Directory -Force -Path $script:ActualOutputRoot | Out-Null

    $safeCaseName = (Split-Path -Leaf $CaseDirectory) -replace '[^A-Za-z0-9_.-]+', '-'
    if ([string]::IsNullOrWhiteSpace($safeCaseName)) { $safeCaseName = 'case' }
    $outputPath = Join-Path $script:ActualOutputRoot "$safeCaseName.failure-classification.actual.json"
    $result = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $resolverScript -Text $Text -AsJson -OutputPath $outputPath 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) {
        throw "Failure resolver failed with exit code $LASTEXITCODE`r`n$result"
    }
    if (-not (Test-Path -LiteralPath $outputPath -PathType Leaf)) {
        throw "Failure resolver did not create output: $outputPath"
    }

    return Get-Content -LiteralPath $outputPath -Raw -Encoding UTF8 | ConvertFrom-Json
}

function Test-RedactedText {
    param([string]$Text)

    $userProfile = [Environment]::GetFolderPath('UserProfile')
    if (-not [string]::IsNullOrWhiteSpace($userProfile) -and $Text.IndexOf($userProfile, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
        return $false
    }

    $userName = [Environment]::UserName
    if (-not [string]::IsNullOrWhiteSpace($userName)) {
        $rawUserPathPattern = "(?i)C:\\Users\\$([regex]::Escape($userName))(\\|/)"
        if ([regex]::IsMatch($Text, $rawUserPathPattern)) {
            return $false
        }
    }

    return $true
}

function Get-RegressionExpectedPolicy {
    param([string]$AppKind)

    $value = if ($null -eq $AppKind) { '' } else { $AppKind.ToLowerInvariant() }
    if ($value -eq 'protected-system-exe' -or $value -eq 'system-launcher' -or $value -eq 'wsl-ollama') {
        return 'shortcut-only'
    }
    if ($value -eq 'msix-uwp' -or $value -eq 'broken-lnk') { return 'diagnostics-only' }
    if ($value -eq 'chrome-pwa' -or $value -eq 'edge-pwa') { return 'pwa-source-and-shortcuts' }
    if ($value -eq 'unsupported' -or $value.Length -eq 0) { return 'diagnose-and-recommend' }
    return 'transactional-backup-and-restore'
}

function Test-RegressionRequiresBackup {
    param([string]$Policy)

    $value = if ($null -eq $Policy) { '' } else { $Policy.ToLowerInvariant() }
    return ($value -ne 'diagnose-and-recommend' -and $value -ne 'diagnostics-only')
}

function Add-UniqueAction {
    param(
        [System.Collections.Generic.List[string]]$Actions,
        [string]$Value
    )

    if (-not $Actions.Contains($Value)) {
        $Actions.Add($Value) | Out-Null
    }
}

function Get-RegressionExpectedActions {
    param([object[]]$FailureIds)

    $actions = New-Object System.Collections.Generic.List[string]
    foreach ($idValue in @($FailureIds)) {
        $id = [string]$idValue
        if ($id -eq 'protected-host') {
            Add-UniqueAction -Actions $actions -Value '只修改快捷方式；不要修改 Windows、WSL 或浏览器共享宿主。 / Use shortcut-only; do not patch Windows, WSL, or shared browser hosts.'
        }
        elseif ($id -eq 'permission-required') {
            Add-UniqueAction -Actions $actions -Value '关闭目标应用并重试；仅在提示时同意一次原生 UAC。 / Close the target and approve one native UAC prompt when requested.'
        }
        elseif ($id -eq 'file-in-use') {
            Add-UniqueAction -Actions $actions -Value '完全退出目标应用和托盘进程后重试。 / Exit the target app and tray process before retrying.'
        }
        elseif ($id -eq 'no-standard-icon-resource') {
            Add-UniqueAction -Actions $actions -Value '改用快捷方式图标或已识别的运行时图标资产。 / Use shortcut-only or a detected runtime icon asset.'
        }
        elseif ($id -eq 'invalid-image') {
            Add-UniqueAction -Actions $actions -Value '重新选择真实 PNG、JPG 或 ICO，不要只改扩展名。 / Select a real PNG, JPG, or ICO; do not rename the extension.'
        }
        elseif ($id -eq 'path-missing') {
            Add-UniqueAction -Actions $actions -Value '重新浏览或拖入仍然存在的目标路径。 / Browse or drag an existing target path again.'
        }
        elseif ($id -eq 'shortcut-target-missing') {
            Add-UniqueAction -Actions $actions -Value '修复或重新创建快捷方式目标；工具只报告唯一迁移候选，不会自动改写目标。 / Repair or recreate the shortcut target; the tool reports a unique relocated candidate but never rewrites the target automatically.'
        }
        elseif ($id -eq 'icon-cache-stale') {
            Add-UniqueAction -Actions $actions -Value '刷新缓存后取消固定并重新固定任务栏图标，必要时重新登录。 / Refresh the cache, unpin and re-pin, then sign in again if needed.'
        }
        else {
            Add-UniqueAction -Actions $actions -Value '先运行预检查，再导出新的问题包并保留原始错误文本。 / Run Plan first, then export a new issue package with the original error text.'
        }
    }
    return @($actions.ToArray())
}

function Test-StringArrayEqual {
    param(
        [object[]]$Expected,
        [object[]]$Actual
    )

    $left = @($Expected | ForEach-Object { [string]$_ })
    $right = @($Actual | ForEach-Object { [string]$_ })
    if ($left.Count -ne $right.Count) { return $false }
    for ($index = 0; $index -lt $left.Count; $index++) {
        if ($left[$index] -ne $right[$index]) { return $false }
    }
    return $true
}

function Invoke-MetadataRegressionCase {
    param(
        [object]$Case,
        [string]$CasePath,
        [string]$CaseName
    )

    if ([bool](Get-ObjectPropertyValue -Object $Case -Name 'containsRawPath' -DefaultValue $true) -or
        [bool](Get-ObjectPropertyValue -Object $Case -Name 'containsUserFileContent' -DefaultValue $true)) {
        throw 'Regression case declares unsafe private content.'
    }
    if ($Case.PSObject.Properties['targetPath'] -or $Case.PSObject.Properties['imagePath']) {
        throw 'Regression case contains raw target or image path fields.'
    }

    $appKind = [string](Get-ObjectPropertyValue -Object $Case -Name 'appKind')
    $riskLevel = [string](Get-ObjectPropertyValue -Object $Case -Name 'riskLevel')
    if ([string]::IsNullOrWhiteSpace($appKind) -or [string]::IsNullOrWhiteSpace($riskLevel)) {
        throw 'Regression case classification is incomplete.'
    }

    $expectedPolicy = Get-RegressionExpectedPolicy -AppKind $appKind
    $actualPolicy = [string](Get-ObjectPropertyValue -Object $Case -Name 'expectedPolicy')
    if ($actualPolicy -ne $expectedPolicy) {
        throw "Expected policy no longer matches current classification policy. Expected $expectedPolicy, got $actualPolicy."
    }

    $requiresBackup = [bool](Get-ObjectPropertyValue -Object $Case -Name 'requiresBackup' -DefaultValue $false)
    $expectedBackup = Test-RegressionRequiresBackup -Policy $expectedPolicy
    if ($requiresBackup -ne $expectedBackup) {
        throw "Backup expectation no longer matches current policy. Expected $expectedBackup, got $requiresBackup."
    }

    $mechanismRule = [string](Get-ObjectPropertyValue -Object $Case -Name 'expectedMechanismRule')
    $mechanismStrategy = [string](Get-ObjectPropertyValue -Object $Case -Name 'expectedMechanismStableStrategy')
    if ([string]::IsNullOrWhiteSpace($mechanismRule) -or [string]::IsNullOrWhiteSpace($mechanismStrategy)) {
        throw 'Regression case is missing mechanism expectations.'
    }

    $failureIds = @((Get-ObjectPropertyValue -Object $Case -Name 'failureIds' -DefaultValue @()))
    if ($failureIds.Count -eq 0) {
        throw 'Regression case has no failure IDs.'
    }

    $expectedActions = @((Get-ObjectPropertyValue -Object $Case -Name 'expectedNextActions' -DefaultValue @()))
    $actualActions = @(Get-RegressionExpectedActions -FailureIds $failureIds)
    if (-not (Test-StringArrayEqual -Expected $expectedActions -Actual $actualActions)) {
        throw 'Expected recommendations no longer match the current failure classifier.'
    }

    Add-RegressionRecord -Status 'passed' -CaseName $CaseName -Message 'Metadata-only regression case passed.' -Detail ([pscustomobject]@{
        CasePath = $CasePath
        AppKind = $appKind
        RiskLevel = $riskLevel
        ExpectedPolicy = $expectedPolicy
        ExpectedFailureIds = @($failureIds)
    })
}

function Invoke-RegressionCase {
    param([System.IO.DirectoryInfo]$CaseDirectory)

    $caseName = $CaseDirectory.Name
    $casePath = Join-Path $CaseDirectory.FullName 'case.json'
    $case = Get-Content -LiteralPath $casePath -Raw -Encoding UTF8 | ConvertFrom-Json

    if ($case.Schema -ne 'appiconchanger.regression-case.v1') {
        throw "Unsupported regression case schema: $($case.Schema)"
    }

    $issueText = Read-TextFileOrEmpty -Path (Join-Path $CaseDirectory.FullName 'issue-report.redacted.txt')
    $diagnosticsText = Read-TextFileOrEmpty -Path (Join-Path $CaseDirectory.FullName 'diagnostics.redacted.txt')
    $guiLogText = Read-TextFileOrEmpty -Path (Join-Path $CaseDirectory.FullName 'gui-log.redacted.txt')
    $combinedText = @($issueText, $diagnosticsText, $guiLogText) -join "`r`n"

    if ([string]::IsNullOrWhiteSpace($combinedText)) {
        Invoke-MetadataRegressionCase -Case $case -CasePath $casePath -CaseName $caseName
        return
    }

    $assertions = Get-ObjectPropertyValue -Object $case -Name 'Assertions'
    $mustNotContainUserProfile = [bool](Get-ObjectPropertyValue -Object $assertions -Name 'MustNotContainRawUserProfile' -DefaultValue $true)
    if ($mustNotContainUserProfile -and -not (Test-RedactedText -Text $combinedText)) {
        throw 'Regression case contains an unredacted user profile path.'
    }

    foreach ($needle in @((Get-ObjectPropertyValue -Object $assertions -Name 'DetectionMustContain' -DefaultValue @()))) {
        if (-not [string]::IsNullOrWhiteSpace([string]$needle) -and $combinedText.IndexOf([string]$needle, [StringComparison]::OrdinalIgnoreCase) -lt 0) {
            throw "Regression case text is missing detection assertion: $needle"
        }
    }

    $resolver = Invoke-FailureResolverForCase -Text $combinedText -CaseDirectory $CaseDirectory.FullName
    $actualIds = @($resolver.Findings | ForEach-Object { [string]$_.Id } | Where-Object { $_ })
    $expectedIds = @((Get-ObjectPropertyValue -Object $assertions -Name 'FailureIdsMustContain' -DefaultValue @()))
    if ($expectedIds.Count -eq 0) {
        $expectedIds = @((Get-ObjectPropertyValue -Object $case -Name 'FailureIds' -DefaultValue @()))
    }

    foreach ($expectedId in $expectedIds) {
        if (-not [string]::IsNullOrWhiteSpace([string]$expectedId) -and $actualIds -notcontains [string]$expectedId) {
            throw "Failure resolver missed regression finding '$expectedId'. Actual: $($actualIds -join ', ')"
        }
    }

    Add-RegressionRecord -Status 'passed' -CaseName $caseName -Message 'Regression case passed.' -Detail ([pscustomobject]@{
        CasePath = $casePath
        ExpectedFailureIds = @($expectedIds)
        ActualFailureIds = @($actualIds)
    })
}

function Save-RegressionReport {
    param(
        [string]$Status,
        [string]$FailureMessage = ''
    )

    $finishedAt = Get-Date
    $records = @($script:Records.ToArray())
    $report = [pscustomobject]@{
        Status = $Status
        ToolVersion = $ToolVersion
        StartedAt = $script:StartedAt.ToString('o')
        FinishedAt = $finishedAt.ToString('o')
        DurationSeconds = [math]::Round(($finishedAt - $script:StartedAt).TotalSeconds, 3)
        CaseRoot = $CaseRoot
        ActualOutputRoot = $script:ActualOutputRoot
        FailureMessage = $FailureMessage
        Counts = [pscustomobject]@{
            Passed = @($records | Where-Object { $_.Status -eq 'passed' }).Count
            Skipped = @($records | Where-Object { $_.Status -eq 'skipped' }).Count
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
    Write-Host "[INFO] Regression case report: $ReportPath"
}

try {
    $CaseRoot = Normalize-UserPath $CaseRoot
    $ReportPath = Normalize-UserPath $ReportPath
    $reportParent = Split-Path -Parent $ReportPath
    if ([string]::IsNullOrWhiteSpace($reportParent)) {
        $reportParent = (Get-Location).Path
    }
    $script:ActualOutputRoot = Join-Path $reportParent ("RegressionCaseActuals-" + (Get-Date -Format 'yyyyMMdd-HHmmss'))

    Write-Host 'AppIconChanger Regression Case Runner' -ForegroundColor Cyan
    Write-Host '=====================================' -ForegroundColor Cyan
    Write-Host "[INFO] Case root: $CaseRoot"

    $caseDirectories = @(Get-RegressionCaseDirectories -Root $CaseRoot)
    if ($caseDirectories.Count -eq 0) {
        Add-RegressionRecord -Status 'skipped' -CaseName '<none>' -Message "No regression cases were found: $CaseRoot"
        Save-RegressionReport -Status 'skipped'
        Write-Host '[SKIP] No regression cases were found.' -ForegroundColor Yellow
        exit 0
    }

    foreach ($caseDirectory in $caseDirectories) {
        try {
            Write-Host "[TEST] $($caseDirectory.Name)" -ForegroundColor Cyan
            Invoke-RegressionCase -CaseDirectory $caseDirectory
            Write-Host "[PASS] $($caseDirectory.Name)" -ForegroundColor Green
        }
        catch {
            Add-RegressionRecord -Status 'failed' -CaseName $caseDirectory.Name -Message $_.Exception.Message -Detail ([pscustomobject]@{
                CaseDirectory = $caseDirectory.FullName
            })
            throw
        }
    }

    Save-RegressionReport -Status 'passed'
    Write-Host '[PASS] Regression cases passed.' -ForegroundColor Green
    exit 0
}
catch {
    $message = $_.Exception.Message
    Write-Host "[ERROR] $message" -ForegroundColor Red
    Save-RegressionReport -Status 'failed' -FailureMessage $message
    exit 1
}
