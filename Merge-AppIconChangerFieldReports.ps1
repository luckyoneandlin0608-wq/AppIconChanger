param(
    [string[]]$FieldReportPath = @(),
    [string]$InputRoot,
    [string]$OutputRoot,
    [string]$ReportPath,
    [string]$MarkdownPath
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$ScriptRoot = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$BuildsRoot = Join-Path $ScriptRoot 'Builds'
$ToolVersion = '0.3.0-beta-validation'
$RequiredDevices = 3
$RequiredApps = 6
$RequiredDpiScales = @('100%', '125%', '150%', '200%')
$EvidenceReferencePolicy = 'Evidence must be an existing local path or http/https URL.'

if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
    $OutputRoot = Join-Path $BuildsRoot 'FieldEvidence'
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

function Get-TextValue {
    param(
        [object]$Object,
        [string]$PropertyName
    )

    if ($null -eq $Object) {
        return ''
    }

    $property = $Object.PSObject.Properties[$PropertyName]
    if ($null -eq $property -or $null -eq $property.Value) {
        return ''
    }

    return [string]$property.Value
}

function Resolve-InputReports {
    $paths = New-Object System.Collections.Generic.List[string]

    foreach ($item in @($FieldReportPath)) {
        if ([string]::IsNullOrWhiteSpace($item)) {
            continue
        }

        $matches = @(Get-ChildItem -Path $item -File -ErrorAction SilentlyContinue)
        if ($matches.Count -eq 0 -and (Test-Path -LiteralPath $item -PathType Leaf)) {
            $matches = @(Get-Item -LiteralPath $item)
        }
        elseif ($matches.Count -eq 0 -and (Test-Path -LiteralPath $item -PathType Container)) {
            $matches = @(Get-ChildItem -LiteralPath $item -Recurse -File -Filter 'AppIconChanger-FieldTest-*.json' -ErrorAction SilentlyContinue)
        }

        foreach ($match in $matches) {
            $paths.Add($match.FullName) | Out-Null
        }
    }

    if ($paths.Count -eq 0) {
        $root = $InputRoot
        if ([string]::IsNullOrWhiteSpace($root)) {
            $root = Join-Path $BuildsRoot 'FieldTests'
        }

        if (Test-Path -LiteralPath $root -PathType Container) {
            foreach ($match in @(Get-ChildItem -LiteralPath $root -Recurse -File -Filter 'AppIconChanger-FieldTest-*.json' -ErrorAction SilentlyContinue)) {
                $paths.Add($match.FullName) | Out-Null
            }
        }
    }

    return @($paths.ToArray() | Sort-Object -Unique)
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

function Get-DeviceScore {
    param([object]$Row)

    $score = 0
    if (Test-PassText (Get-TextValue $Row 'Result')) { $score += 30 }
    if (Test-PassText (Get-TextValue $Row 'SelfTest')) { $score += 20 }
    if (Test-PassText (Get-TextValue $Row 'InstallerSelfTest')) { $score += 20 }
    foreach ($name in @('ComputerName', 'Windows', 'PowerShell7', 'Permission', 'SmartScreen')) {
        if (Test-HasEvidenceText (Get-TextValue $Row $name)) { $score += 5 }
    }
    if (Test-EvidenceReference (Get-TextValue $Row 'Evidence')) { $score += 5 }
    return $score
}

function Get-AppScore {
    param([object]$Row)

    $score = 0
    if (Test-PassText (Get-TextValue $Row 'Result')) { $score += 50 }
    foreach ($name in @('Example', 'ExpectedDetection', 'RequiredChecks', 'PassCriteria')) {
        if (Test-HasEvidenceText (Get-TextValue $Row $name)) { $score += 10 }
    }
    if (Test-EvidenceReference (Get-TextValue $Row 'Evidence')) { $score += 10 }
    return $score
}

function Get-DpiScore {
    param([object]$Row)

    $score = 0
    if (Test-PassText (Get-TextValue $Row 'Result')) { $score += 60 }
    foreach ($name in @('RequiredChecks', 'PassCriteria')) {
        if (Test-HasEvidenceText (Get-TextValue $Row $name)) { $score += 10 }
    }
    if (Test-EvidenceReference (Get-TextValue $Row 'Evidence')) { $score += 10 }
    return $score
}

function Select-BestRowsByKey {
    param(
        [object[]]$Rows,
        [string]$Kind
    )

    $bestByKey = @{}
    foreach ($row in @($Rows)) {
        $key = ''
        $score = 0

        if ($Kind -eq 'device') {
            $key = Get-TextValue $row 'ComputerName'
            if ([string]::IsNullOrWhiteSpace($key)) {
                $key = Get-TextValue $row 'Device'
            }
            $score = Get-DeviceScore -Row $row
        }
        elseif ($Kind -eq 'app') {
            $key = Get-TextValue $row 'Type'
            $score = Get-AppScore -Row $row
        }
        elseif ($Kind -eq 'dpi') {
            $key = Get-TextValue $row 'Scale'
            $score = Get-DpiScore -Row $row
        }

        if ([string]::IsNullOrWhiteSpace($key)) {
            $key = [Guid]::NewGuid().ToString('N')
        }

        if (-not $bestByKey.ContainsKey($key) -or $score -gt $bestByKey[$key].Score) {
            $bestByKey[$key] = [pscustomobject]@{
                Key = $key
                Score = $score
                Row = $row
            }
        }
    }

    return @($bestByKey.Values | Sort-Object @{ Expression = 'Score'; Descending = $true }, Key | ForEach-Object { $_.Row })
}

function New-DeviceRow {
    param([object]$Row)

    return [pscustomobject]@{
        Device = Get-TextValue $Row 'Device'
        ComputerName = Get-TextValue $Row 'ComputerName'
        Windows = Get-TextValue $Row 'Windows'
        PowerShell7 = Get-TextValue $Row 'PowerShell7'
        Permission = Get-TextValue $Row 'Permission'
        SmartScreen = Get-TextValue $Row 'SmartScreen'
        SelfTest = Get-TextValue $Row 'SelfTest'
        InstallerSelfTest = Get-TextValue $Row 'InstallerSelfTest'
        Result = Get-TextValue $Row 'Result'
        Evidence = Get-TextValue $Row 'Evidence'
        SourceReport = Get-TextValue $Row 'SourceReport'
    }
}

function New-AppRow {
    param([object]$Row)

    return [pscustomobject]@{
        Type = Get-TextValue $Row 'Type'
        Example = Get-TextValue $Row 'Example'
        ExpectedDetection = Get-TextValue $Row 'ExpectedDetection'
        RequiredChecks = Get-TextValue $Row 'RequiredChecks'
        PassCriteria = Get-TextValue $Row 'PassCriteria'
        Result = Get-TextValue $Row 'Result'
        Evidence = Get-TextValue $Row 'Evidence'
        SourceReport = Get-TextValue $Row 'SourceReport'
    }
}

function New-DpiRow {
    param([object]$Row)

    return [pscustomobject]@{
        Scale = Get-TextValue $Row 'Scale'
        RequiredChecks = Get-TextValue $Row 'RequiredChecks'
        PassCriteria = Get-TextValue $Row 'PassCriteria'
        Result = Get-TextValue $Row 'Result'
        Evidence = Get-TextValue $Row 'Evidence'
        SourceReport = Get-TextValue $Row 'SourceReport'
    }
}

$inputReports = @(Resolve-InputReports)
if ($inputReports.Count -eq 0) {
    throw 'No AppIconChanger field test JSON reports were found.'
}

$sourceReports = New-Object System.Collections.Generic.List[object]
$deviceRows = New-Object System.Collections.Generic.List[object]
$appRows = New-Object System.Collections.Generic.List[object]
$dpiRows = New-Object System.Collections.Generic.List[object]
$packageCandidates = New-Object System.Collections.Generic.List[object]

foreach ($path in $inputReports) {
    $fullPath = [System.IO.Path]::GetFullPath($path)
    $field = Get-Content -LiteralPath $fullPath -Raw -Encoding UTF8 | ConvertFrom-Json

    $sourceReports.Add([pscustomobject]@{
        Path = $fullPath
        GeneratedAt = Get-TextValue $field 'GeneratedAt'
        TesterName = Get-TextValue $field 'TesterName'
        DeviceLabel = Get-TextValue $field 'DeviceLabel'
        DeviceRows = @($field.DeviceMatrix).Count
        AppRows = @($field.AppMatrix).Count
        DpiRows = @($field.DpiMatrix).Count
    }) | Out-Null

    if ($null -ne $field.Package) {
        $packageCandidates.Add($field.Package) | Out-Null
    }

    foreach ($row in @($field.DeviceMatrix)) {
        $copy = New-DeviceRow -Row $row
        if ([string]::IsNullOrWhiteSpace($copy.SourceReport)) {
            $copy.SourceReport = $fullPath
        }
        if (
            (Test-HasEvidenceText $copy.ComputerName) -or
            (Test-HasEvidenceText $copy.Evidence) -or
            (Test-HasEvidenceText $copy.Result)
        ) {
            $deviceRows.Add($copy) | Out-Null
        }
    }

    foreach ($row in @($field.AppMatrix)) {
        $copy = New-AppRow -Row $row
        if ([string]::IsNullOrWhiteSpace($copy.SourceReport)) {
            $copy.SourceReport = $fullPath
        }
        $appRows.Add($copy) | Out-Null
    }

    foreach ($row in @($field.DpiMatrix)) {
        $copy = New-DpiRow -Row $row
        if ([string]::IsNullOrWhiteSpace($copy.SourceReport)) {
            $copy.SourceReport = $fullPath
        }
        $dpiRows.Add($copy) | Out-Null
    }
}

$mergedDevices = @(Select-BestRowsByKey -Rows @($deviceRows.ToArray()) -Kind 'device')
$mergedApps = @(Select-BestRowsByKey -Rows @($appRows.ToArray()) -Kind 'app')
$mergedDpi = @(Select-BestRowsByKey -Rows @($dpiRows.ToArray()) -Kind 'dpi')

$package = $null
foreach ($candidate in @($packageCandidates.ToArray())) {
    if ($candidate.PackageRoot.Exists -eq $true -and $candidate.PackageZip.Exists -eq $true -and $candidate.Installer.Exists -eq $true) {
        $package = $candidate
        break
    }
}
if ($null -eq $package -and $packageCandidates.Count -gt 0) {
    $package = $packageCandidates[0]
}

$passedDevices = @($mergedDevices | Where-Object {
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
$passedApps = @($mergedApps | Where-Object {
    (Test-PassText $_.Result) -and
    (Test-HasEvidenceText $_.Example) -and
    (Test-HasEvidenceText $_.ExpectedDetection) -and
    (Test-HasEvidenceText $_.RequiredChecks) -and
    (Test-HasEvidenceText $_.PassCriteria) -and
    (Test-EvidenceReference $_.Evidence)
})
$passedDpi = @($mergedDpi | Where-Object {
    (Test-PassText $_.Result) -and (Test-EvidenceReference $_.Evidence)
})

$missingDpiScales = New-Object System.Collections.Generic.List[string]
foreach ($scale in $RequiredDpiScales) {
    $scaleRows = @($mergedDpi | Where-Object { (Get-TextValue $_ 'Scale').IndexOf($scale, [StringComparison]::OrdinalIgnoreCase) -ge 0 })
    $scalePassed = @($scaleRows | Where-Object { (Test-PassText (Get-TextValue $_ 'Result')) -and (Test-EvidenceReference (Get-TextValue $_ 'Evidence')) })
    if (@($scaleRows).Count -eq 0 -or @($scalePassed).Count -eq 0) {
        $missingDpiScales.Add($scale) | Out-Null
    }
}

$missingEvidence = [pscustomobject]@{
    FieldReportFound = ($inputReports.Count -gt 0)
    Devices = [pscustomobject]@{
        Required = $RequiredDevices
        AvailableRows = $mergedDevices.Count
        Passed = $passedDevices.Count
        Remaining = [Math]::Max(0, $RequiredDevices - $passedDevices.Count)
    }
    Apps = [pscustomobject]@{
        Required = $RequiredApps
        AvailableRows = $mergedApps.Count
        Passed = $passedApps.Count
        Remaining = [Math]::Max(0, $RequiredApps - $passedApps.Count)
    }
    Dpi = [pscustomobject]@{
        RequiredScales = @($RequiredDpiScales)
        AvailableRows = $mergedDpi.Count
        PassedRows = $passedDpi.Count
        MissingScales = @($missingDpiScales.ToArray())
        Complete = (@($missingDpiScales.ToArray()).Count -eq 0)
    }
}

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
New-Item -ItemType Directory -Force -Path $OutputRoot | Out-Null
if ([string]::IsNullOrWhiteSpace($ReportPath)) {
    $ReportPath = Join-Path $OutputRoot "AppIconChanger-MergedFieldEvidence-$stamp.json"
}
if ([string]::IsNullOrWhiteSpace($MarkdownPath)) {
    $MarkdownPath = [System.IO.Path]::ChangeExtension($ReportPath, '.md')
}

$merged = [pscustomobject]@{
    Tool = 'AppIconChanger merged field evidence report'
    ToolVersion = $ToolVersion
    GeneratedAt = (Get-Date).ToString('o')
    SourceReports = @($sourceReports.ToArray())
    EvidenceSummary = [pscustomobject]@{
        SourceReportCount = $inputReports.Count
        DeviceRows = $mergedDevices.Count
        PassedDevices = $passedDevices.Count
        AppRows = $mergedApps.Count
        PassedApps = $passedApps.Count
        DpiRows = $mergedDpi.Count
        PassedDpiRows = $passedDpi.Count
    }
    FieldEvidencePassed = (
        ($passedDevices.Count -ge $RequiredDevices) -and
        ($passedApps.Count -ge $RequiredApps) -and
        (@($missingDpiScales.ToArray()).Count -eq 0)
    )
    MissingEvidence = $missingEvidence
    Package = $package
    DeviceMatrix = $mergedDevices
    AppMatrix = $mergedApps
    DpiMatrix = $mergedDpi
}

$lines = New-Object System.Collections.Generic.List[string]
$lines.Add('# AppIconChanger 合并现场验收报告')
$lines.Add('')
$lines.Add("- 生成时间：$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')")
$lines.Add("- 来源报告数：$($inputReports.Count)")
$lines.Add("- 通过设备数：$($passedDevices.Count) / $($mergedDevices.Count)")
$lines.Add("- 通过应用数：$($passedApps.Count) / $($mergedApps.Count)")
$lines.Add("- 通过 DPI 行数：$($passedDpi.Count) / $($mergedDpi.Count)")
$lines.Add('')
$lines.Add('## 证据缺口')
$lines.Add('')
$missingRows = @(
    [pscustomobject]@{
        '类型' = '设备 / Devices'
        '要求' = $RequiredDevices
        '已通过' = $passedDevices.Count
        '仍缺' = $missingEvidence.Devices.Remaining
        '详情' = if ($missingEvidence.Devices.Remaining -eq 0) { '已满足' } else { "还需要 $($missingEvidence.Devices.Remaining) 台设备的完整现场证据" }
    },
    [pscustomobject]@{
        '类型' = '真实应用 / Real apps'
        '要求' = $RequiredApps
        '已通过' = $passedApps.Count
        '仍缺' = $missingEvidence.Apps.Remaining
        '详情' = if ($missingEvidence.Apps.Remaining -eq 0) { '已满足' } else { "还需要 $($missingEvidence.Apps.Remaining) 类真实应用的完整现场证据" }
    },
    [pscustomobject]@{
        '类型' = 'DPI 截图 / DPI screenshots'
        '要求' = ($RequiredDpiScales -join ', ')
        '已通过' = $passedDpi.Count
        '仍缺' = @($missingEvidence.Dpi.MissingScales).Count
        '详情' = if (@($missingEvidence.Dpi.MissingScales).Count -eq 0) { '已满足' } else { '缺少：' + (@($missingEvidence.Dpi.MissingScales) -join ', ') }
    }
)
Add-MarkdownTable -Lines $lines -Headers @('类型', '要求', '已通过', '仍缺', '详情') -Rows $missingRows
$lines.Add('## 来源报告')
$lines.Add('')
Add-MarkdownTable -Lines $lines -Headers @('Path', 'GeneratedAt', 'TesterName', 'DeviceLabel', 'DeviceRows', 'AppRows', 'DpiRows') -Rows @($sourceReports.ToArray())
$lines.Add('## 三台设备验收矩阵')
$lines.Add('')
Add-MarkdownTable -Lines $lines -Headers @('Device', 'ComputerName', 'Windows', 'PowerShell7', 'Permission', 'SmartScreen', 'SelfTest', 'InstallerSelfTest', 'Result', 'Evidence', 'SourceReport') -Rows $mergedDevices
$lines.Add('## 六类真实应用测试矩阵')
$lines.Add('')
Add-MarkdownTable -Lines $lines -Headers @('Type', 'Example', 'ExpectedDetection', 'RequiredChecks', 'PassCriteria', 'Result', 'Evidence', 'SourceReport') -Rows $mergedApps
$lines.Add('## DPI / 布局截图验收矩阵')
$lines.Add('')
Add-MarkdownTable -Lines $lines -Headers @('Scale', 'RequiredChecks', 'PassCriteria', 'Result', 'Evidence', 'SourceReport') -Rows $mergedDpi
$lines.Add('## 发布证据门禁')
$lines.Add('')
$lines.Add('```cmd')
$lines.Add('Test-AppIconChangerFieldEvidence.cmd -FieldReportPath "' + $ReportPath + '"')
$lines.Add('Invoke-AppIconChangerAcceptance.cmd -RequireFieldEvidence -FieldEvidencePath "' + $ReportPath + '"')
$lines.Add('```')

$merged | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $ReportPath -Encoding UTF8
Set-Content -LiteralPath $MarkdownPath -Value $lines -Encoding UTF8

Write-Host "[OK] Merged field evidence Markdown: $MarkdownPath"
Write-Host "[OK] Merged field evidence JSON: $ReportPath"
Write-Host "[INFO] Passed devices: $($passedDevices.Count); apps: $($passedApps.Count); DPI rows: $($passedDpi.Count)"
