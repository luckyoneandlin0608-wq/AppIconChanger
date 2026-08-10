param(
    [string]$IssuePackagePath,
    [string]$DiagnosticsPath,
    [string]$OutputRoot,
    [string]$CaseName,
    [switch]$Force
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$ToolVersion = '0.3.0-beta-validation'
$ScriptRoot = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }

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

function ConvertTo-SafeName {
    param([string]$Value)

    if ([string]::IsNullOrWhiteSpace($Value)) {
        return "case-{0}" -f (Get-Date -Format 'yyyyMMdd-HHmmss')
    }

    $safe = $Value.Trim() -replace '[\\/:*?"<>|]+', '-'
    $safe = $safe -replace '\s+', '-'
    $safe = $safe.Trim('-', '.', ' ')
    if ([string]::IsNullOrWhiteSpace($safe)) {
        return "case-{0}" -f (Get-Date -Format 'yyyyMMdd-HHmmss')
    }
    if ($safe.Length -gt 80) {
        $safe = $safe.Substring(0, 80).Trim('-', '.', ' ')
    }
    return $safe
}

function Get-Sha256Text {
    param([string]$Text)

    if ($null -eq $Text) { $Text = '' }
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $bytes = [System.Text.Encoding]::UTF8.GetBytes($Text)
        return ([BitConverter]::ToString($sha.ComputeHash($bytes)) -replace '-', '').ToLowerInvariant()
    }
    finally {
        $sha.Dispose()
    }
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

function Get-TextLineValue {
    param(
        [string]$Text,
        [string]$Key
    )

    if ([string]::IsNullOrWhiteSpace($Text)) {
        return $null
    }

    $escaped = [regex]::Escape($Key)
    $match = [regex]::Match($Text, "(?im)^\s*$escaped\s*:\s*(.+?)\s*$")
    if ($match.Success) {
        return $match.Groups[1].Value.Trim()
    }
    return $null
}

function Split-ActionList {
    param([string]$Value)

    if ([string]::IsNullOrWhiteSpace($Value) -or $Value -eq '<none>') {
        return @()
    }

    return @($Value -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
}

function ConvertTo-StringArray {
    param([object]$Value)

    if ($null -eq $Value) {
        return @()
    }

    if ($Value -is [string]) {
        return @(Split-ActionList -Value $Value)
    }

    $result = New-Object System.Collections.Generic.List[string]
    foreach ($item in @($Value)) {
        if ($null -eq $item) {
            continue
        }
        $text = [string]$item
        if ([string]::IsNullOrWhiteSpace($text) -or $text -eq '<none>' -or $text -eq '<empty>') {
            continue
        }
        if (-not $result.Contains($text)) {
            $result.Add($text) | Out-Null
        }
    }

    return @($result)
}

function Get-ObjectTextValue {
    param(
        [object]$Object,
        [string]$Name
    )

    $value = Get-ObjectPropertyValue -Object $Object -Name $Name -DefaultValue $null
    if ($null -eq $value) {
        return $null
    }

    $text = [string]$value
    if ([string]::IsNullOrWhiteSpace($text) -or $text -eq '<none>' -or $text -eq '<empty>') {
        return $null
    }

    return $text.Trim()
}

function Get-FindingIdsFromText {
    param([string]$Text)

    if ([string]::IsNullOrWhiteSpace($Text)) {
        return @()
    }

    $ids = New-Object System.Collections.Generic.List[string]
    foreach ($match in [regex]::Matches($Text, '(?m)^\[(?:low|medium|high|critical)\]\s+([a-z0-9-]+)\s*$')) {
        $id = $match.Groups[1].Value
        if (-not $ids.Contains($id)) {
            $ids.Add($id)
        }
    }
    return @($ids)
}

function Protect-PathText {
    param([string]$Text)

    if ($null -eq $Text) { return '' }
    $result = $Text

    $replacements = New-Object System.Collections.Generic.List[object]
    $replacements.Add([pscustomobject]@{ Value = [Environment]::GetFolderPath('UserProfile'); Token = '%USERPROFILE%' })
    $replacements.Add([pscustomobject]@{ Value = [Environment]::GetFolderPath('Desktop'); Token = '%DESKTOP%' })
    $replacements.Add([pscustomobject]@{ Value = [Environment]::GetFolderPath('LocalApplicationData'); Token = '%LOCALAPPDATA%' })
    $replacements.Add([pscustomobject]@{ Value = [System.IO.Path]::GetTempPath().TrimEnd('\'); Token = '%TEMP%' })
    $replacements.Add([pscustomobject]@{ Value = $ScriptRoot; Token = '%APPICONCHANGER_ROOT%' })

    foreach ($replacement in @($replacements | Sort-Object { $_.Value.Length } -Descending)) {
        if ([string]::IsNullOrWhiteSpace($replacement.Value)) {
            continue
        }
        $result = $result.Replace($replacement.Value, $replacement.Token)
    }

    $userName = [Environment]::UserName
    if (-not [string]::IsNullOrWhiteSpace($userName)) {
        $result = [regex]::Replace($result, "(?i)C:\\Users\\$([regex]::Escape($userName))", '%USERPROFILE%')
    }

    return $result
}

function Resolve-IssuePackageRoot {
    param([string]$Path)

    $clean = Normalize-UserPath $Path
    if ([string]::IsNullOrWhiteSpace($clean)) {
        return $null
    }

    if (-not (Test-Path -LiteralPath $clean)) {
        throw "Issue package path does not exist: $clean"
    }

    $item = Get-Item -LiteralPath $clean
    if ($item.PSIsContainer) {
        return [pscustomobject]@{
            Root = $item.FullName
            TempRoot = $null
            SourceKind = 'folder'
            SourcePath = $item.FullName
        }
    }

    if ($item.Extension -ieq '.zip') {
        $tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("AppIconChanger-IssueCase-" + [Guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Force -Path $tempRoot | Out-Null
        Expand-Archive -LiteralPath $item.FullName -DestinationPath $tempRoot -Force
        return [pscustomobject]@{
            Root = $tempRoot
            TempRoot = $tempRoot
            SourceKind = 'zip'
            SourcePath = $item.FullName
        }
    }

    throw "Unsupported issue package file type: $($item.FullName)"
}

function Read-TextFileOrEmpty {
    param([string]$Path)

    if ([string]::IsNullOrWhiteSpace($Path) -or -not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        return ''
    }
    return Get-Content -LiteralPath $Path -Raw
}

function Read-JsonFileOrNull {
    param([string]$Path)

    if ([string]::IsNullOrWhiteSpace($Path) -or -not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        return $null
    }

    try {
        return Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
    }
    catch {
        return $null
    }
}

function Write-RegressionCase {
    param(
        [string]$SourceKind,
        [string]$SourcePath,
        [string]$IssueRoot,
        [string]$DiagnosticsFile,
        [string]$OutputRootPath,
        [string]$RequestedCaseName,
        [switch]$Force
    )

    $issueReportPath = Join-Path $IssueRoot 'issue-report.txt'
    $diagnosticsPathLocal = if ($DiagnosticsFile) { $DiagnosticsFile } else { Join-Path $IssueRoot 'diagnostics.txt' }
    $manifestPath = Join-Path $IssueRoot 'manifest.json'
    $failureSummaryPath = Join-Path $IssueRoot 'failure-summary.json'
    $guiLogPath = Join-Path $IssueRoot 'gui-log.txt'

    $issueReport = Read-TextFileOrEmpty -Path $issueReportPath
    $diagnosticsText = Read-TextFileOrEmpty -Path $diagnosticsPathLocal
    $guiLogText = Read-TextFileOrEmpty -Path $guiLogPath
    $failureSummary = Read-JsonFileOrNull -Path $failureSummaryPath
    $issueSummarySchema = Get-ObjectTextValue -Object $failureSummary -Name 'Schema'
    if (-not $issueSummarySchema) { $issueSummarySchema = '<none>' }
    $issueSummaryUsed = $issueSummarySchema -eq 'appiconchanger.issue-summary.v1'
    $manifest = $null
    if (Test-Path -LiteralPath $manifestPath -PathType Leaf) {
        try {
            $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
        }
        catch {
            $manifest = $null
        }
    }

    $combinedText = @($issueReport, $diagnosticsText, $guiLogText) -join "`r`n"
    $appKind = Get-ObjectTextValue -Object $failureSummary -Name 'AppKind'
    if (-not $appKind) { $appKind = Get-TextLineValue -Text $combinedText -Key 'AppKind' }
    if (-not $appKind) { $appKind = Get-TextLineValue -Text $combinedText -Key 'App type' }
    if (-not $appKind) { $appKind = '<unknown>' }
    $riskLevel = Get-ObjectTextValue -Object $failureSummary -Name 'RiskLevel'
    if (-not $riskLevel) { $riskLevel = Get-TextLineValue -Text $combinedText -Key 'RiskLevel' }
    if (-not $riskLevel) { $riskLevel = Get-TextLineValue -Text $combinedText -Key 'Risk level' }
    if (-not $riskLevel) { $riskLevel = '<unknown>' }
    $recommendedActions = @(ConvertTo-StringArray (Get-ObjectPropertyValue -Object $failureSummary -Name 'RecommendedActions' -DefaultValue $null))
    if ($recommendedActions.Count -eq 0) { $recommendedActions = @(Split-ActionList (Get-TextLineValue -Text $combinedText -Key 'RecommendedActions')) }
    $disabledActions = @(ConvertTo-StringArray (Get-ObjectPropertyValue -Object $failureSummary -Name 'DisabledActions' -DefaultValue $null))
    if ($disabledActions.Count -eq 0) { $disabledActions = @(Split-ActionList (Get-TextLineValue -Text $combinedText -Key 'DisabledActions')) }
    $mechanismRule = Get-ObjectTextValue -Object $failureSummary -Name 'MechanismRule'
    if (-not $mechanismRule) { $mechanismRule = Get-TextLineValue -Text $combinedText -Key 'MechanismRule' }
    if (-not $mechanismRule) { $mechanismRule = Get-TextLineValue -Text $combinedText -Key 'Mechanism rule' }
    if (-not $mechanismRule) { $mechanismRule = '<unknown>' }
    $mechanismStableStrategy = Split-ActionList (Get-TextLineValue -Text $combinedText -Key 'MechanismStableStrategy')
    $mechanismDisabledReason = Get-TextLineValue -Text $combinedText -Key 'MechanismDisabledReason'
    if (-not $mechanismDisabledReason) { $mechanismDisabledReason = Get-TextLineValue -Text $combinedText -Key 'Mechanism disabled reason' }
    if (-not $mechanismDisabledReason) { $mechanismDisabledReason = '<unknown>' }
    $mechanismRollback = Get-TextLineValue -Text $combinedText -Key 'MechanismRollback'
    if (-not $mechanismRollback) { $mechanismRollback = Get-TextLineValue -Text $combinedText -Key 'Mechanism rollback' }
    if (-not $mechanismRollback) { $mechanismRollback = '<unknown>' }
    $mechanismUpdateRisk = Get-TextLineValue -Text $combinedText -Key 'MechanismUpdateRisk'
    if (-not $mechanismUpdateRisk) { $mechanismUpdateRisk = Get-TextLineValue -Text $combinedText -Key 'Mechanism update risk' }
    if (-not $mechanismUpdateRisk) { $mechanismUpdateRisk = '<unknown>' }

    $findingIds = @(ConvertTo-StringArray (Get-ObjectPropertyValue -Object $failureSummary -Name 'FailureIds' -DefaultValue $null))
    if ($findingIds.Count -eq 0) {
        $findingIds = @(Get-FindingIdsFromText -Text $issueReport)
    }
    if ($findingIds.Count -eq 0 -and $manifest) {
        $manifestFindings = @(Get-ObjectPropertyValue -Object $manifest -Name 'Findings' -DefaultValue @())
        foreach ($finding in $manifestFindings) {
            $id = [string](Get-ObjectPropertyValue -Object $finding -Name 'Id' -DefaultValue '')
            if (-not [string]::IsNullOrWhiteSpace($id) -and $findingIds -notcontains $id) {
                $findingIds += $id
            }
        }
    }
    $primaryFinding = Get-ObjectPropertyValue -Object $failureSummary -Name 'PrimaryFinding'
    $primaryFindingId = Get-ObjectTextValue -Object $primaryFinding -Name 'Id'
    $primaryFindingSeverity = Get-ObjectTextValue -Object $primaryFinding -Name 'Severity'
    if (-not $primaryFindingId -and $findingIds.Count -gt 0) {
        $primaryFindingId = [string]$findingIds[0]
    }
    if (-not $primaryFindingId) { $primaryFindingId = '<none>' }
    if (-not $primaryFindingSeverity) { $primaryFindingSeverity = '<none>' }
    $nextActions = @(ConvertTo-StringArray (Get-ObjectPropertyValue -Object $failureSummary -Name 'NextActions' -DefaultValue $null))
    $highestSeverity = Get-ObjectTextValue -Object $failureSummary -Name 'HighestSeverity'
    if (-not $highestSeverity) { $highestSeverity = '<none>' }

    $application = Get-ObjectPropertyValue -Object $manifest -Name 'Application'
    $image = Get-ObjectPropertyValue -Object $manifest -Name 'Image'
    $applicationSignature = [string](Get-ObjectPropertyValue -Object $application -Name 'Signature' -DefaultValue (Get-TextLineValue -Text $combinedText -Key 'Application signature'))
    $imageSignature = [string](Get-ObjectPropertyValue -Object $image -Name 'Signature' -DefaultValue (Get-TextLineValue -Text $combinedText -Key 'Image signature'))

    $defaultName = "{0}-{1}" -f (Get-Date -Format 'yyyyMMdd-HHmmss'), $appKind
    $caseNameSafe = ConvertTo-SafeName $(if ([string]::IsNullOrWhiteSpace($RequestedCaseName)) { $defaultName } else { $RequestedCaseName })
    $caseRoot = Join-Path $OutputRootPath $caseNameSafe
    if ((Test-Path -LiteralPath $caseRoot) -and -not $Force) {
        throw "Regression case already exists: $caseRoot. Use -Force to overwrite."
    }
    if (Test-Path -LiteralPath $caseRoot) {
        Remove-Item -LiteralPath $caseRoot -Recurse -Force
    }
    New-Item -ItemType Directory -Force -Path $caseRoot | Out-Null

    $redactedIssueReport = Protect-PathText $issueReport
    $redactedDiagnostics = Protect-PathText $diagnosticsText
    $redactedGuiLog = Protect-PathText $guiLogText

    $redactedIssueReport | Set-Content -LiteralPath (Join-Path $caseRoot 'issue-report.redacted.txt') -Encoding UTF8
    $redactedDiagnostics | Set-Content -LiteralPath (Join-Path $caseRoot 'diagnostics.redacted.txt') -Encoding UTF8
    if (-not [string]::IsNullOrWhiteSpace($redactedGuiLog)) {
        $redactedGuiLog | Set-Content -LiteralPath (Join-Path $caseRoot 'gui-log.redacted.txt') -Encoding UTF8
    }

    $detectionMustContain = @()
    if ($appKind -and $appKind -ne '<unknown>') {
        $detectionMustContain += "AppKind: $appKind"
    }
    if ($mechanismRule -and $mechanismRule -ne '<unknown>') {
        $detectionMustContain += "MechanismRule: $mechanismRule"
    }

    $caseFiles = @(
        'case.json',
        'issue-report.redacted.txt',
        'diagnostics.redacted.txt'
    )
    if (-not [string]::IsNullOrWhiteSpace($redactedGuiLog)) {
        $caseFiles += 'gui-log.redacted.txt'
    }
    $caseFiles += 'README.txt'

    $case = [pscustomobject]@{
        Schema = 'appiconchanger.regression-case.v1'
        Created = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss')
        GeneratorVersion = $ToolVersion
        SourceKind = $SourceKind
        SourcePathHash = Get-Sha256Text -Text $SourcePath
        SourcePathRedacted = Protect-PathText $SourcePath
        IssueSummaryUsed = [bool]$issueSummaryUsed
        IssueSummarySchema = $issueSummarySchema
        AppKind = $appKind
        RiskLevel = $riskLevel
        RecommendedActions = @($recommendedActions)
        DisabledActions = @($disabledActions)
        MechanismRule = $mechanismRule
        MechanismStableStrategy = @($mechanismStableStrategy)
        MechanismDisabledReason = $mechanismDisabledReason
        MechanismRollback = $mechanismRollback
        MechanismUpdateRisk = $mechanismUpdateRisk
        FailureIds = @($findingIds)
        HighestSeverity = $highestSeverity
        PrimaryFindingId = $primaryFindingId
        PrimaryFindingSeverity = $primaryFindingSeverity
        NextActions = @($nextActions)
        ApplicationSignature = $applicationSignature
        ImageSignature = $imageSignature
        Assertions = [pscustomobject]@{
            DetectionMustContain = @($detectionMustContain)
            FailureIdsMustContain = @($findingIds)
            MustNotContainRawUserProfile = $true
        }
        Files = @($caseFiles)
    }

    $case | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $caseRoot 'case.json') -Encoding UTF8

    @(
        'AppIconChanger Regression Case / 回归测试用例',
        '===========================================',
        '',
        "Case: $caseNameSafe",
        "AppKind: $appKind",
        "RiskLevel: $riskLevel",
        "IssueSummaryUsed: $issueSummaryUsed",
        "FailureIds: $(@($findingIds) -join ', ')",
        "PrimaryFindingId: $primaryFindingId",
        '',
        'This fixture is generated from an issue package or diagnostics file.',
        'It stores redacted text and expected assertions only.',
        'It does not include the user image, target EXE, shortcut file, or app private data.'
    ) | Set-Content -LiteralPath (Join-Path $caseRoot 'README.txt') -Encoding UTF8

    return $caseRoot
}

$IssuePackagePath = Normalize-UserPath $IssuePackagePath
$DiagnosticsPath = Normalize-UserPath $DiagnosticsPath
$OutputRoot = Normalize-UserPath $OutputRoot
$CaseName = Normalize-UserPath $CaseName

if ([string]::IsNullOrWhiteSpace($IssuePackagePath) -and [string]::IsNullOrWhiteSpace($DiagnosticsPath)) {
    throw 'Provide -IssuePackagePath or -DiagnosticsPath.'
}

if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
    $OutputRoot = Join-Path $ScriptRoot 'RegressionCases'
}
New-Item -ItemType Directory -Force -Path $OutputRoot | Out-Null

$issuePackage = $null
try {
    if (-not [string]::IsNullOrWhiteSpace($IssuePackagePath)) {
        $issuePackage = Resolve-IssuePackageRoot -Path $IssuePackagePath
        $caseRoot = Write-RegressionCase -SourceKind $issuePackage.SourceKind -SourcePath $issuePackage.SourcePath -IssueRoot $issuePackage.Root -DiagnosticsFile $null -OutputRootPath $OutputRoot -RequestedCaseName $CaseName -Force:$Force
    }
    else {
        if (-not (Test-Path -LiteralPath $DiagnosticsPath -PathType Leaf)) {
            throw "Diagnostics file does not exist: $DiagnosticsPath"
        }
        $tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("AppIconChanger-DiagnosticsCase-" + [Guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Force -Path $tempRoot | Out-Null
        Copy-Item -LiteralPath $DiagnosticsPath -Destination (Join-Path $tempRoot 'diagnostics.txt') -Force
        $issuePackage = [pscustomobject]@{
            Root = $tempRoot
            TempRoot = $tempRoot
            SourceKind = 'diagnostics'
            SourcePath = $DiagnosticsPath
        }
        $caseRoot = Write-RegressionCase -SourceKind 'diagnostics' -SourcePath $DiagnosticsPath -IssueRoot $tempRoot -DiagnosticsFile (Join-Path $tempRoot 'diagnostics.txt') -OutputRootPath $OutputRoot -RequestedCaseName $CaseName -Force:$Force
    }

    Write-Host $caseRoot
}
finally {
    if ($issuePackage -and $issuePackage.TempRoot -and (Test-Path -LiteralPath $issuePackage.TempRoot)) {
        Remove-Item -LiteralPath $issuePackage.TempRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
