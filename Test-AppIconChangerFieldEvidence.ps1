param(
    [string]$FieldReportPath,
    [string]$ReportPath,
    [int]$MinimumDevices = 3,
    [int]$MinimumApps = 6
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$ScriptRoot = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$BuildsRoot = Join-Path $ScriptRoot 'Builds'
$ToolVersion = '0.3.0-beta-validation'
$script:Records = New-Object System.Collections.Generic.List[object]
$script:StartedAt = Get-Date
$script:RequiredDpiScales = @('100%', '125%', '150%', '200%')
$script:FieldReportFound = $false
$script:DeviceRows = 0
$script:PassedDevices = 0
$script:AppRows = 0
$script:PassedApps = 0
$script:DpiRows = 0
$script:PassedDpiRows = 0
$script:MissingDpiScales = @($script:RequiredDpiScales)
$script:EvidenceReferencePolicy = 'Evidence must be an existing local path or http/https URL.'

if ([string]::IsNullOrWhiteSpace($ReportPath)) {
    $ReportPath = Join-Path $BuildsRoot ("FieldEvidence-{0}.json" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))
}

function Add-FieldRecord {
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

function Assert-FieldCondition {
    param(
        [bool]$Condition,
        [string]$Check,
        [string]$Message,
        [object]$Detail = $null
    )

    if (-not $Condition) {
        Add-FieldRecord -Status 'failed' -Check $Check -Message $Message -Detail $Detail
        Write-Host "[FAIL] $Check - $Message" -ForegroundColor Red
        return $false
    }

    Add-FieldRecord -Status 'passed' -Check $Check -Message $Message -Detail $Detail
    Write-Host "[PASS] $Check - $Message" -ForegroundColor Green
    return $true
}

function Resolve-LatestFieldReport {
    $candidates = @()
    foreach ($root in @((Join-Path $BuildsRoot 'FieldTests'), $BuildsRoot)) {
        if (Test-Path -LiteralPath $root -PathType Container) {
            $candidates += @(Get-ChildItem -LiteralPath $root -Recurse -Filter 'AppIconChanger-FieldTest-*.json' -File -ErrorAction SilentlyContinue)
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

function Get-FieldTextValue {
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

function Get-FieldObjectValue {
    param(
        [object]$Object,
        [string]$PropertyName,
        [object]$DefaultValue = $null
    )

    if ($null -eq $Object) {
        return $DefaultValue
    }

    $property = $Object.PSObject.Properties[$PropertyName]
    if ($null -eq $property -or $null -eq $property.Value) {
        return $DefaultValue
    }

    return $property.Value
}

function Save-FieldEvidenceReport {
    param(
        [string]$Status,
        [string]$FailureMessage = ''
    )

    $finishedAt = Get-Date
    $records = @($script:Records.ToArray())
    $missingEvidence = [pscustomobject]@{
        FieldReportFound = $script:FieldReportFound
        Devices = [pscustomobject]@{
            Required = $MinimumDevices
            AvailableRows = $script:DeviceRows
            Passed = $script:PassedDevices
            Remaining = [Math]::Max(0, $MinimumDevices - $script:PassedDevices)
        }
        Apps = [pscustomobject]@{
            Required = $MinimumApps
            AvailableRows = $script:AppRows
            Passed = $script:PassedApps
            Remaining = [Math]::Max(0, $MinimumApps - $script:PassedApps)
        }
        Dpi = [pscustomobject]@{
            RequiredScales = @($script:RequiredDpiScales)
            AvailableRows = $script:DpiRows
            PassedRows = $script:PassedDpiRows
            MissingScales = @($script:MissingDpiScales)
            Complete = (@($script:MissingDpiScales).Count -eq 0)
        }
    }
    $report = [pscustomobject]@{
        Tool = 'AppIconChanger field evidence gate'
        ToolVersion = $ToolVersion
        Status = $Status
        StartedAt = $script:StartedAt.ToString('o')
        FinishedAt = $finishedAt.ToString('o')
        DurationSeconds = [math]::Round(($finishedAt - $script:StartedAt).TotalSeconds, 3)
        FailureMessage = $FailureMessage
        FieldReportPath = $FieldReportPath
        FieldEvidencePassed = ($Status -eq 'passed')
        MissingEvidence = $missingEvidence
        Counts = [pscustomobject]@{
            Passed = @($records | Where-Object { $_.Status -eq 'passed' }).Count
            Failed = @($records | Where-Object { $_.Status -eq 'failed' }).Count
            Total = @($records).Count
        }
        Summary = [pscustomobject]@{
            DevicesPassed = $script:PassedDevices
            AppsPassed = $script:PassedApps
            DpiRowsPassed = $script:PassedDpiRows
            MissingEvidence = $missingEvidence
        }
        Records = $records
    }

    $parent = Split-Path -Parent $ReportPath
    if (-not [string]::IsNullOrWhiteSpace($parent)) {
        New-Item -ItemType Directory -Force -Path $parent | Out-Null
    }
    $report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $ReportPath -Encoding UTF8
    Write-Host "[INFO] Field evidence report: $ReportPath"
}

try {
    Write-Host 'AppIconChanger Field Evidence Gate' -ForegroundColor Cyan
    Write-Host '==================================' -ForegroundColor Cyan

    if ([string]::IsNullOrWhiteSpace($FieldReportPath)) {
        $FieldReportPath = Resolve-LatestFieldReport
    }

    if ([string]::IsNullOrWhiteSpace($FieldReportPath)) {
        [void](Assert-FieldCondition -Condition $false -Check 'Field report exists' -Message 'No field test JSON report was found.')
        throw 'No completed field test JSON report was found.'
    }

    $FieldReportPath = [System.IO.Path]::GetFullPath($FieldReportPath)
    [void](Assert-FieldCondition -Condition (Test-Path -LiteralPath $FieldReportPath -PathType Leaf) -Check 'Field report exists' -Message $FieldReportPath)
    $script:FieldReportFound = $true
    $field = Get-Content -LiteralPath $FieldReportPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $package = Get-FieldObjectValue -Object $field -PropertyName 'Package'
    $deviceMatrixRaw = Get-FieldObjectValue -Object $field -PropertyName 'DeviceMatrix' -DefaultValue @()
    $appMatrixRaw = Get-FieldObjectValue -Object $field -PropertyName 'AppMatrix' -DefaultValue @()
    $dpiMatrixRaw = Get-FieldObjectValue -Object $field -PropertyName 'DpiMatrix' -DefaultValue @()

    [void](Assert-FieldCondition -Condition ($null -ne $package) -Check 'Report shape' -Message 'Package section exists.')
    [void](Assert-FieldCondition -Condition ($null -ne $deviceMatrixRaw) -Check 'Report shape' -Message 'DeviceMatrix section exists.')
    [void](Assert-FieldCondition -Condition ($null -ne $appMatrixRaw) -Check 'Report shape' -Message 'AppMatrix section exists.')
    [void](Assert-FieldCondition -Condition ($null -ne $dpiMatrixRaw) -Check 'Report shape' -Message 'DpiMatrix section exists.')
    Add-FieldRecord -Status 'info' -Check 'Report shape diagnostics' -Message 'Raw matrix values loaded.' -Detail ([pscustomobject]@{
        DeviceMatrixType = if ($null -ne $deviceMatrixRaw) { $deviceMatrixRaw.GetType().FullName } else { '<null>' }
        DeviceMatrixCount = @($deviceMatrixRaw).Count
        AppMatrixType = if ($null -ne $appMatrixRaw) { $appMatrixRaw.GetType().FullName } else { '<null>' }
        AppMatrixCount = @($appMatrixRaw).Count
        DpiMatrixType = if ($null -ne $dpiMatrixRaw) { $dpiMatrixRaw.GetType().FullName } else { '<null>' }
        DpiMatrixCount = @($dpiMatrixRaw).Count
    })

    if ($null -ne $package) {
        $packageRoot = Get-FieldObjectValue -Object $package -PropertyName 'PackageRoot'
        $packageZip = Get-FieldObjectValue -Object $package -PropertyName 'PackageZip'
        $installer = Get-FieldObjectValue -Object $package -PropertyName 'Installer'
        $packagePs1Count = Get-FieldObjectValue -Object $package -PropertyName 'PackagePs1Count' -DefaultValue -1
        [void](Assert-FieldCondition -Condition ((Get-FieldObjectValue -Object $packageRoot -PropertyName 'Exists' -DefaultValue $false) -eq $true) -Check 'Package evidence' -Message 'Package root exists.')
        [void](Assert-FieldCondition -Condition ((Get-FieldObjectValue -Object $packageZip -PropertyName 'Exists' -DefaultValue $false) -eq $true) -Check 'Package evidence' -Message 'Package zip exists.')
        [void](Assert-FieldCondition -Condition ((Get-FieldObjectValue -Object $installer -PropertyName 'Exists' -DefaultValue $false) -eq $true) -Check 'Package evidence' -Message 'Installer exists.')
        [void](Assert-FieldCondition -Condition ([int]$packagePs1Count -eq 0) -Check 'Package evidence' -Message 'EXE package contains no .ps1 source files.')

        $requiredFiles = @(Get-FieldObjectValue -Object $package -PropertyName 'RequiredFiles' -DefaultValue @())
        $missingRequired = @($requiredFiles | Where-Object { (Get-FieldObjectValue -Object $_ -PropertyName 'Exists' -DefaultValue $false) -ne $true })
        [void](Assert-FieldCondition -Condition (@($missingRequired).Count -eq 0) -Check 'Package evidence' -Message 'All required package files exist.' -Detail $missingRequired)
    }

    $deviceMatrixRows = @($deviceMatrixRaw)
    $script:DeviceRows = @($deviceMatrixRows).Count
    $passedDevicesList = New-Object System.Collections.Generic.List[object]
    foreach ($row in $deviceMatrixRows) {
        $hasDeviceResult = Test-PassText -Value (Get-FieldTextValue -Object $row -PropertyName 'Result')
        $hasDeviceSelfTest = Test-PassText -Value (Get-FieldTextValue -Object $row -PropertyName 'SelfTest')
        $hasDeviceInstaller = Test-PassText -Value (Get-FieldTextValue -Object $row -PropertyName 'InstallerSelfTest')
        $hasDeviceName = Test-HasEvidenceText -Value (Get-FieldTextValue -Object $row -PropertyName 'ComputerName')
        $hasDeviceWindows = Test-HasEvidenceText -Value (Get-FieldTextValue -Object $row -PropertyName 'Windows')
        $hasDevicePowerShell = Test-HasEvidenceText -Value (Get-FieldTextValue -Object $row -PropertyName 'PowerShell7')
        $hasDevicePermission = Test-HasEvidenceText -Value (Get-FieldTextValue -Object $row -PropertyName 'Permission')
        $hasDeviceSmartScreen = Test-HasEvidenceText -Value (Get-FieldTextValue -Object $row -PropertyName 'SmartScreen')
        $hasDeviceEvidence = Test-EvidenceReference -Value (Get-FieldTextValue -Object $row -PropertyName 'Evidence')
        $devicePassed = $hasDeviceResult -and $hasDeviceSelfTest -and $hasDeviceInstaller -and $hasDeviceName -and $hasDeviceWindows -and $hasDevicePowerShell -and $hasDevicePermission -and $hasDeviceSmartScreen -and $hasDeviceEvidence
        if ($devicePassed) {
            $passedDevicesList.Add($row) | Out-Null
        }
    }
    $passedDeviceRows = @($passedDevicesList.ToArray())
    $script:PassedDevices = @($passedDeviceRows).Count
    Add-FieldRecord -Status 'info' -Check 'Device matrix diagnostics' -Message 'Device rows evaluated.' -Detail ([pscustomobject]@{
        Rows = @($deviceMatrixRows).Count
        PassedRows = @($passedDeviceRows).Count
        FirstComputerName = if (@($deviceMatrixRows).Count -gt 0) { Get-FieldTextValue -Object $deviceMatrixRows[0] -PropertyName 'ComputerName' } else { '' }
        FirstResult = if (@($deviceMatrixRows).Count -gt 0) { Get-FieldTextValue -Object $deviceMatrixRows[0] -PropertyName 'Result' } else { '' }
        FirstEvidence = if (@($deviceMatrixRows).Count -gt 0) { Get-FieldTextValue -Object $deviceMatrixRows[0] -PropertyName 'Evidence' } else { '' }
        FirstEvidenceVerified = if (@($deviceMatrixRows).Count -gt 0) { Test-EvidenceReference -Value (Get-FieldTextValue -Object $deviceMatrixRows[0] -PropertyName 'Evidence') } else { $false }
    })
    [void](Assert-FieldCondition -Condition (@($deviceMatrixRows).Count -ge $MinimumDevices) -Check 'Device matrix' -Message "At least $MinimumDevices device rows exist.")
    [void](Assert-FieldCondition -Condition (@($passedDeviceRows).Count -ge $MinimumDevices) -Check 'Device matrix' -Message "At least $MinimumDevices devices have pass result, self-test evidence, installer evidence, SmartScreen note and evidence path.")

    $appMatrixRows = @($appMatrixRaw)
    $script:AppRows = @($appMatrixRows).Count
    $passedAppsList = New-Object System.Collections.Generic.List[object]
    foreach ($row in $appMatrixRows) {
        $hasAppResult = Test-PassText -Value (Get-FieldTextValue -Object $row -PropertyName 'Result')
        $hasAppExample = Test-HasEvidenceText -Value (Get-FieldTextValue -Object $row -PropertyName 'Example')
        $hasAppDetection = Test-HasEvidenceText -Value (Get-FieldTextValue -Object $row -PropertyName 'ExpectedDetection')
        $hasAppChecks = Test-HasEvidenceText -Value (Get-FieldTextValue -Object $row -PropertyName 'RequiredChecks')
        $hasAppCriteria = Test-HasEvidenceText -Value (Get-FieldTextValue -Object $row -PropertyName 'PassCriteria')
        $hasAppEvidence = Test-EvidenceReference -Value (Get-FieldTextValue -Object $row -PropertyName 'Evidence')
        $appPassed = $hasAppResult -and $hasAppExample -and $hasAppDetection -and $hasAppChecks -and $hasAppCriteria -and $hasAppEvidence
        if ($appPassed) {
            $passedAppsList.Add($row) | Out-Null
        }
    }
    $passedAppRows = @($passedAppsList.ToArray())
    $script:PassedApps = @($passedAppRows).Count
    Add-FieldRecord -Status 'info' -Check 'Real app matrix diagnostics' -Message 'Real app rows evaluated.' -Detail ([pscustomobject]@{
        Rows = @($appMatrixRows).Count
        PassedRows = @($passedAppRows).Count
        FirstType = if (@($appMatrixRows).Count -gt 0) { Get-FieldTextValue -Object $appMatrixRows[0] -PropertyName 'Type' } else { '' }
        FirstResult = if (@($appMatrixRows).Count -gt 0) { Get-FieldTextValue -Object $appMatrixRows[0] -PropertyName 'Result' } else { '' }
        FirstEvidence = if (@($appMatrixRows).Count -gt 0) { Get-FieldTextValue -Object $appMatrixRows[0] -PropertyName 'Evidence' } else { '' }
        FirstEvidenceVerified = if (@($appMatrixRows).Count -gt 0) { Test-EvidenceReference -Value (Get-FieldTextValue -Object $appMatrixRows[0] -PropertyName 'Evidence') } else { $false }
    })
    [void](Assert-FieldCondition -Condition (@($appMatrixRows).Count -ge $MinimumApps) -Check 'Real app matrix' -Message "At least $MinimumApps real app rows exist.")
    [void](Assert-FieldCondition -Condition (@($passedAppRows).Count -ge $MinimumApps) -Check 'Real app matrix' -Message "At least $MinimumApps real app rows have pass result and evidence.")

    $dpiMatrixRows = @($dpiMatrixRaw)
    $script:DpiRows = @($dpiMatrixRows).Count
    $passedDpiRowsList = New-Object System.Collections.Generic.List[object]
    foreach ($row in $dpiMatrixRows) {
        $hasDpiResult = Test-PassText -Value (Get-FieldTextValue -Object $row -PropertyName 'Result')
        $hasDpiEvidence = Test-EvidenceReference -Value (Get-FieldTextValue -Object $row -PropertyName 'Evidence')
        if ($hasDpiResult -and $hasDpiEvidence) {
            $passedDpiRowsList.Add($row) | Out-Null
        }
    }
    $script:PassedDpiRows = @($passedDpiRowsList.ToArray()).Count
    Add-FieldRecord -Status 'info' -Check 'DPI matrix diagnostics' -Message 'DPI rows evaluated.' -Detail ([pscustomobject]@{
        Rows = @($dpiMatrixRows).Count
        PassedRows = @($passedDpiRowsList.ToArray()).Count
        FirstScale = if (@($dpiMatrixRows).Count -gt 0) { Get-FieldTextValue -Object $dpiMatrixRows[0] -PropertyName 'Scale' } else { '' }
        FirstResult = if (@($dpiMatrixRows).Count -gt 0) { Get-FieldTextValue -Object $dpiMatrixRows[0] -PropertyName 'Result' } else { '' }
        FirstEvidence = if (@($dpiMatrixRows).Count -gt 0) { Get-FieldTextValue -Object $dpiMatrixRows[0] -PropertyName 'Evidence' } else { '' }
        FirstEvidenceVerified = if (@($dpiMatrixRows).Count -gt 0) { Test-EvidenceReference -Value (Get-FieldTextValue -Object $dpiMatrixRows[0] -PropertyName 'Evidence') } else { $false }
    })
    $missingDpiScales = New-Object System.Collections.Generic.List[string]
    foreach ($scale in $script:RequiredDpiScales) {
        $rowsList = New-Object System.Collections.Generic.List[object]
        $passedList = New-Object System.Collections.Generic.List[object]
        foreach ($row in $dpiMatrixRows) {
            if ((Get-FieldTextValue -Object $row -PropertyName 'Scale').IndexOf($scale, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
                $rowsList.Add($row) | Out-Null
                $hasScaleResult = Test-PassText -Value (Get-FieldTextValue -Object $row -PropertyName 'Result')
                $hasScaleEvidence = Test-EvidenceReference -Value (Get-FieldTextValue -Object $row -PropertyName 'Evidence')
                if ($hasScaleResult -and $hasScaleEvidence) {
                    $passedList.Add($row) | Out-Null
                }
            }
        }
        $rows = @($rowsList.ToArray())
        $passed = @($passedList.ToArray())
        [void](Assert-FieldCondition -Condition (@($rows).Count -gt 0) -Check 'DPI matrix' -Message "DPI row exists: $scale")
        [void](Assert-FieldCondition -Condition (@($passed).Count -gt 0) -Check 'DPI matrix' -Message "DPI row passed with screenshot evidence: $scale")
        if (@($rows).Count -eq 0 -or @($passed).Count -eq 0) {
            $missingDpiScales.Add($scale) | Out-Null
        }
    }
    $script:MissingDpiScales = @($missingDpiScales.ToArray())

    $failed = @($script:Records.ToArray() | Where-Object { $_.Status -eq 'failed' })
    if (@($failed).Count -gt 0) {
        throw "Field evidence gate failed: $(@($failed).Count) failed checks."
    }

    Save-FieldEvidenceReport -Status 'passed'
    Write-Host '[PASS] Field evidence gate passed.' -ForegroundColor Green
    exit 0
}
catch {
    $message = $_.Exception.Message
    Save-FieldEvidenceReport -Status 'failed' -FailureMessage $message
    Write-Host "[ERROR] $message" -ForegroundColor Red
    exit 1
}
