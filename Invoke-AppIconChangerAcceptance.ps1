param(
    [switch]$SkipGuiSelfTest,
    [switch]$SkipPowerShell7,
    [switch]$SkipInstallerSelfTest,
    [switch]$SkipProtectedPackage,
    [switch]$SkipFrozenPackageCheck,
    [switch]$RequireFieldEvidence,
    [string]$FieldEvidencePath,
    [string]$ReportPath
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$ScriptRoot = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$BuildsRoot = Join-Path $ScriptRoot 'Builds'
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$runRoot = Join-Path $BuildsRoot "Acceptance-$stamp"
if ([string]::IsNullOrWhiteSpace($ReportPath)) {
    $ReportPath = Join-Path $runRoot 'acceptance-report.json'
}

$script:Records = New-Object System.Collections.Generic.List[object]
$script:Artifacts = New-Object System.Collections.Generic.List[object]
$script:AcceptanceStart = Get-Date

function Add-AcceptanceRecord {
    param(
        [string]$Status,
        [string]$Step,
        [string]$Message,
        [object]$Detail = $null
    )

    $script:Records.Add([pscustomobject]@{
        Time = (Get-Date).ToString('o')
        Status = $Status
        Step = $Step
        Message = $Message
        Detail = $Detail
    }) | Out-Null
}

function Add-AcceptanceArtifact {
    param(
        [string]$Name,
        [string]$Path,
        [string]$Kind
    )

    if ([string]::IsNullOrWhiteSpace($Path)) {
        return
    }

    $exists = Test-Path -LiteralPath $Path
    $item = if ($exists) { Get-Item -LiteralPath $Path } else { $null }
    $script:Artifacts.Add([pscustomobject]@{
        Name = $Name
        Kind = $Kind
        Path = $Path
        Exists = $exists
        Length = if ($item -and -not $item.PSIsContainer) { $item.Length } else { $null }
        LastWriteTime = if ($item) { $item.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss') } else { $null }
    }) | Out-Null
}

function Quote-Arg {
    param([string]$Value)
    if ($null -eq $Value) {
        return '""'
    }
    return '"' + ($Value -replace '"', '\"') + '"'
}

function Invoke-AcceptanceProcess {
    param(
        [string]$Step,
        [string]$FilePath,
        [string[]]$Arguments = @(),
        [string]$WorkingDirectory = $ScriptRoot,
        [int[]]$AllowedExitCodes = @(0)
    )

    Write-Host "[TEST] $Step" -ForegroundColor Cyan
    $safeName = ($Step -replace '[^A-Za-z0-9_.-]+', '-').Trim('-')
    if ([string]::IsNullOrWhiteSpace($safeName)) {
        $safeName = 'step'
    }
    $stdoutPath = Join-Path $runRoot "$safeName.stdout.log"
    $stderrPath = Join-Path $runRoot "$safeName.stderr.log"

    $startInfo = New-Object System.Diagnostics.ProcessStartInfo
    $startInfo.FileName = $FilePath
    $startInfo.WorkingDirectory = $WorkingDirectory
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.CreateNoWindow = $true
    $startInfo.Arguments = (($Arguments | ForEach-Object { Quote-Arg $_ }) -join ' ')

    $process = New-Object System.Diagnostics.Process
    $process.StartInfo = $startInfo
    [void]$process.Start()
    $stdout = $process.StandardOutput.ReadToEnd()
    $stderr = $process.StandardError.ReadToEnd()
    $process.WaitForExit()

    $stdout | Set-Content -LiteralPath $stdoutPath -Encoding UTF8
    $stderr | Set-Content -LiteralPath $stderrPath -Encoding UTF8

    $detail = [pscustomobject]@{
        FilePath = $FilePath
        Arguments = @($Arguments)
        WorkingDirectory = $WorkingDirectory
        ExitCode = $process.ExitCode
        StdoutLog = $stdoutPath
        StderrLog = $stderrPath
    }

    if ($AllowedExitCodes -notcontains $process.ExitCode) {
        Add-AcceptanceRecord -Status 'failed' -Step $Step -Message "Exit code $($process.ExitCode)" -Detail $detail
        if (-not [string]::IsNullOrWhiteSpace($stdout)) {
            Write-Host $stdout.TrimEnd()
        }
        if (-not [string]::IsNullOrWhiteSpace($stderr)) {
            Write-Host $stderr.TrimEnd() -ForegroundColor Red
        }
        throw "Acceptance step failed: $Step (exit code $($process.ExitCode))"
    }

    Add-AcceptanceRecord -Status 'passed' -Step $Step -Message 'Process completed.' -Detail $detail
    Write-Host "[PASS] $Step" -ForegroundColor Green
    return [pscustomobject]@{
        ExitCode = $process.ExitCode
        Stdout = $stdout
        Stderr = $stderr
        StdoutLog = $stdoutPath
        StderrLog = $stderrPath
    }
}

function Invoke-PowerShellScript {
    param(
        [string]$Step,
        [string]$ScriptPath,
        [string[]]$Arguments = @(),
        [string]$WorkingDirectory = $ScriptRoot
    )

    $powerShellPath = (Get-Process -Id $PID).Path
    $allArguments = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $ScriptPath) + @($Arguments)
    Invoke-AcceptanceProcess -Step $Step -FilePath $powerShellPath -Arguments $allArguments -WorkingDirectory $WorkingDirectory
}

function Assert-Acceptance {
    param(
        [bool]$Condition,
        [string]$Step,
        [string]$Message,
        [object]$Detail = $null
    )

    if (-not $Condition) {
        Add-AcceptanceRecord -Status 'failed' -Step $Step -Message $Message -Detail $Detail
        throw $Message
    }

    Add-AcceptanceRecord -Status 'passed' -Step $Step -Message $Message -Detail $Detail
    Write-Host "[PASS] $Step - $Message" -ForegroundColor Green
}

function Get-LatestBuildDirectory {
    param([string]$Filter)
    $directory = Get-ChildItem -LiteralPath $BuildsRoot -Directory -Filter $Filter | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $directory) {
        throw "No build directory matched: $Filter"
    }
    return $directory
}

function Read-SelfTestReport {
    param(
        [string]$Path,
        [string]$Step
    )

    Assert-Acceptance -Condition (Test-Path -LiteralPath $Path -PathType Leaf) -Step $Step -Message "Report exists: $Path"
    $report = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
    Assert-Acceptance -Condition ($report.Status -eq 'passed' -and $report.Counts.Failed -eq 0) -Step $Step -Message "Self-test passed: passed=$($report.Counts.Passed), skipped=$($report.Counts.Skipped), failed=$($report.Counts.Failed)" -Detail $report.Counts
    return $report
}

function Save-AcceptanceReport {
    param(
        [string]$Status,
        [string]$FailureMessage = ''
    )

    $finished = Get-Date
    $records = @($script:Records.ToArray())
    $report = [pscustomobject]@{
        Status = $Status
        StartedAt = $script:AcceptanceStart.ToString('o')
        FinishedAt = $finished.ToString('o')
        DurationSeconds = [math]::Round(($finished - $script:AcceptanceStart).TotalSeconds, 3)
        FailureMessage = $FailureMessage
        ScriptRoot = $ScriptRoot
        RunRoot = $runRoot
        Environment = [pscustomobject]@{
            OSVersion = [System.Environment]::OSVersion.VersionString
            PowerShellVersion = $PSVersionTable.PSVersion.ToString()
            PSEdition = if ($PSVersionTable.ContainsKey('PSEdition')) { $PSVersionTable.PSEdition } else { 'Desktop' }
            ProcessPath = (Get-Process -Id $PID).Path
            Is64BitOperatingSystem = [System.Environment]::Is64BitOperatingSystem
            Is64BitProcess = [System.Environment]::Is64BitProcess
        }
        Counts = [pscustomobject]@{
            Passed = @($records | Where-Object { $_.Status -eq 'passed' }).Count
            Skipped = @($records | Where-Object { $_.Status -eq 'skipped' }).Count
            Failed = @($records | Where-Object { $_.Status -eq 'failed' }).Count
            Total = $records.Count
        }
        Artifacts = @($script:Artifacts.ToArray())
        Records = $records
    }

    $parent = Split-Path -Parent $ReportPath
    if (-not [string]::IsNullOrWhiteSpace($parent)) {
        New-Item -ItemType Directory -Force -Path $parent | Out-Null
    }
    $report | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $ReportPath -Encoding UTF8
    Write-Host "[INFO] Acceptance report: $ReportPath"
}

New-Item -ItemType Directory -Force -Path $runRoot | Out-Null

try {
    Write-Host 'AppIconChanger Full Acceptance Gate' -ForegroundColor Cyan
    Write-Host '====================================' -ForegroundColor Cyan
    Write-Host "[INFO] Source: $ScriptRoot"
    Write-Host "[INFO] Run root: $runRoot"

    $desktop = [Environment]::GetFolderPath('Desktop')
    $frozenPackages = if ([string]::IsNullOrWhiteSpace($desktop)) {
        @()
    }
    else {
        @(
            [pscustomobject]@{ Path = (Join-Path $desktop 'AppIconChanger.zip'); Length = 24910; LastWrite = '2026-06-09 11:15:09' },
            [pscustomobject]@{ Path = (Join-Path $desktop 'AppIconChanger-Exe-20260611-145018.zip'); Length = 263904; LastWrite = '2026-06-11 14:50:19' }
        )
    }
    foreach ($package in $frozenPackages) {
        if (Test-Path -LiteralPath $package.Path -PathType Leaf) {
            $item = Get-Item -LiteralPath $package.Path
            Assert-Acceptance -Condition ($item.Length -eq $package.Length -and $item.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss') -eq $package.LastWrite) -Step 'Frozen package check' -Message "Frozen package unchanged: $($package.Path)" -Detail ([pscustomobject]@{ Length = $item.Length; LastWriteTime = $item.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss') })
        }
        else {
            Add-AcceptanceRecord -Status 'skipped' -Step 'Frozen package check' -Message "Frozen package not found: $($package.Path)"
            Write-Host "[SKIP] Frozen package not found: $($package.Path)" -ForegroundColor Yellow
        }
    }

    $docsReport = Join-Path $runRoot 'docs-consistency.json'
    $null = Invoke-PowerShellScript -Step 'Documentation consistency check' -ScriptPath (Join-Path $ScriptRoot 'Test-AppIconChangerDocs.ps1') -Arguments @('-ReportPath', $docsReport)
    Assert-Acceptance -Condition (Test-Path -LiteralPath $docsReport -PathType Leaf) -Step 'Documentation consistency report' -Message "Report exists: $docsReport"
    $docsResult = Get-Content -LiteralPath $docsReport -Raw | ConvertFrom-Json
    Assert-Acceptance -Condition ($docsResult.Status -eq 'passed' -and $docsResult.Counts.Failed -eq 0) -Step 'Documentation consistency report' -Message "Documentation check passed: passed=$($docsResult.Counts.Passed), failed=$($docsResult.Counts.Failed)" -Detail $docsResult.Counts
    Add-AcceptanceArtifact -Name 'Documentation consistency report' -Kind 'json' -Path $docsReport

    $goalCoverageReport = Join-Path $runRoot 'goal-coverage.json'
    $goalCoverageMarkdown = Join-Path $runRoot 'goal-coverage.md'
    $null = Invoke-PowerShellScript -Step 'Goal coverage audit' -ScriptPath (Join-Path $ScriptRoot 'Test-AppIconChangerGoalCoverage.ps1') -Arguments @('-ReportPath', $goalCoverageReport, '-MarkdownPath', $goalCoverageMarkdown)
    Assert-Acceptance -Condition (Test-Path -LiteralPath $goalCoverageReport -PathType Leaf) -Step 'Goal coverage audit report' -Message "Report exists: $goalCoverageReport"
    $goalCoverage = Get-Content -LiteralPath $goalCoverageReport -Raw -Encoding UTF8 | ConvertFrom-Json
    Assert-Acceptance -Condition ($goalCoverage.Status -eq 'passed' -and $goalCoverage.MachineCoveragePassed -eq $true) -Step 'Goal coverage audit report' -Message "Goal coverage machine audit passed: manualRequired=$($goalCoverage.ManualEvidenceRequired)" -Detail $goalCoverage.Counts
    Assert-Acceptance -Condition ($goalCoverage.ManualEvidenceRequired -eq $true -and $goalCoverage.ReleaseCoverageComplete -eq $false) -Step 'Goal coverage audit report' -Message 'Goal coverage correctly keeps release blocked until field evidence is complete.'
    Add-AcceptanceArtifact -Name 'Goal coverage report' -Kind 'json' -Path $goalCoverageReport
    Add-AcceptanceArtifact -Name 'Goal coverage Markdown' -Kind 'markdown' -Path $goalCoverageMarkdown

    $sourceReport = Join-Path $runRoot 'source-selftest.json'
    $sourceArgs = @('-ReportPath', $sourceReport)
    if ($SkipGuiSelfTest) { $sourceArgs += '-SkipGuiSelfTest' }
    if ($SkipPowerShell7) { $sourceArgs += '-SkipPowerShell7' }
    if ($SkipFrozenPackageCheck) { $sourceArgs += '-SkipFrozenPackageCheck' }
    $null = Invoke-PowerShellScript -Step 'Source self-test' -ScriptPath (Join-Path $ScriptRoot 'AppIconChanger-SelfTest.ps1') -Arguments $sourceArgs
    $null = Read-SelfTestReport -Path $sourceReport -Step 'Source self-test report'
    Add-AcceptanceArtifact -Name 'Source self-test report' -Kind 'json' -Path $sourceReport

    $null = Invoke-PowerShellScript -Step 'Build EXE package' -ScriptPath (Join-Path $ScriptRoot 'Build-ExePackage.ps1')
    $exeDir = Get-LatestBuildDirectory -Filter 'AppIconChanger-Exe-*'
    $exeZip = Join-Path $BuildsRoot ($exeDir.Name + '.zip')
    Add-AcceptanceArtifact -Name 'EXE package directory' -Kind 'directory' -Path $exeDir.FullName
    Add-AcceptanceArtifact -Name 'EXE package zip' -Kind 'zip' -Path $exeZip

    $ps1Count = @(Get-ChildItem -LiteralPath $exeDir.FullName -Recurse -Filter '*.ps1' -File).Count
    Assert-Acceptance -Condition ($ps1Count -eq 0) -Step 'EXE package content' -Message 'EXE package contains no .ps1 source files.' -Detail ([pscustomobject]@{ Ps1Count = $ps1Count; PackageRoot = $exeDir.FullName })
    foreach ($requiredExe in @('AppIconChanger.exe', 'AppIconChanger-SelfTest.exe', 'Change-App-Icon.exe', 'Patch-Exe-Icon.exe', 'AppIconChanger-Diagnostics.exe', 'AppIconChanger-IssuePackage.exe', 'Resolve-AppIconChangerFailure.exe', 'New-AppIconChangerRegressionCase.exe', 'Test-AppIconChangerRegressionCases.exe', 'New-AppIconChangerFieldTestReport.exe', 'Test-AppIconChangerFieldEvidence.exe', 'Merge-AppIconChangerFieldReports.exe', 'Test-AppIconChangerReleaseReadiness.exe', 'Test-AppIconChangerGoalCoverage.exe', 'AppIconChanger-Updater.exe')) {
        Assert-Acceptance -Condition (Test-Path -LiteralPath (Join-Path $exeDir.FullName $requiredExe) -PathType Leaf) -Step 'EXE package content' -Message "Packaged EXE exists: $requiredExe"
    }

    $null = Invoke-AcceptanceProcess -Step 'Native GUI EXE self-test' -FilePath (Join-Path $exeDir.FullName 'AppIconChanger.exe') -Arguments @('-SelfTest') -WorkingDirectory $exeDir.FullName

    $packageReport = Join-Path $runRoot 'exe-package-selftest.json'
    $packageArgs = @('-ReportPath', $packageReport)
    if ($SkipGuiSelfTest) { $packageArgs += '-SkipGuiSelfTest' }
    if ($SkipPowerShell7) { $packageArgs += '-SkipPowerShell7' }
    if ($SkipFrozenPackageCheck) { $packageArgs += '-SkipFrozenPackageCheck' }
    $null = Invoke-AcceptanceProcess -Step 'EXE package self-test' -FilePath (Join-Path $exeDir.FullName 'AppIconChanger-SelfTest.exe') -Arguments $packageArgs -WorkingDirectory $exeDir.FullName
    $null = Read-SelfTestReport -Path $packageReport -Step 'EXE package self-test report'
    Add-AcceptanceArtifact -Name 'EXE package self-test report' -Kind 'json' -Path $packageReport

    $packageGoalCoverageReport = Join-Path $runRoot 'exe-package-goal-coverage.json'
    $packageGoalCoverageMarkdown = Join-Path $runRoot 'exe-package-goal-coverage.md'
    $null = Invoke-AcceptanceProcess -Step 'EXE package goal coverage audit' -FilePath (Join-Path $exeDir.FullName 'Test-AppIconChangerGoalCoverage.exe') -Arguments @('-ReportPath', $packageGoalCoverageReport, '-MarkdownPath', $packageGoalCoverageMarkdown) -WorkingDirectory $exeDir.FullName
    Assert-Acceptance -Condition (Test-Path -LiteralPath $packageGoalCoverageReport -PathType Leaf) -Step 'EXE package goal coverage report' -Message "Report exists: $packageGoalCoverageReport"
    $packageGoalCoverage = Get-Content -LiteralPath $packageGoalCoverageReport -Raw -Encoding UTF8 | ConvertFrom-Json
    Assert-Acceptance -Condition ($packageGoalCoverage.Status -eq 'passed' -and $packageGoalCoverage.MachineCoveragePassed -eq $true) -Step 'EXE package goal coverage report' -Message 'Packaged goal coverage audit passed.' -Detail $packageGoalCoverage.Counts
    Add-AcceptanceArtifact -Name 'EXE package goal coverage report' -Kind 'json' -Path $packageGoalCoverageReport
    Add-AcceptanceArtifact -Name 'EXE package goal coverage Markdown' -Kind 'markdown' -Path $packageGoalCoverageMarkdown

    $resolverJson = Join-Path $runRoot 'failure-resolver.json'
    $null = Invoke-AcceptanceProcess -Step 'Failure resolver smoke test' -FilePath (Join-Path $exeDir.FullName 'Resolve-AppIconChangerFailure.exe') -Arguments @('-Text', '[ERROR] Access to the path C:\WINDOWS\system32\wsl.exe is denied. This EXE does not contain a standard Windows group icon resource. taskbar still shows the old icon. The process cannot access the file because it is being used by another process. Image path was not found: C:\Missing\AppIconChanger\lost.png', '-AsJson', '-OutputPath', $resolverJson) -WorkingDirectory $exeDir.FullName
    $resolver = Get-Content -LiteralPath $resolverJson -Raw | ConvertFrom-Json
    $resolverIds = @($resolver.Findings | ForEach-Object { $_.Id })
    foreach ($expectedId in @('permission-denied', 'system-launcher-shortcut-only', 'no-standard-group-icon', 'icon-cache-or-pin', 'file-in-use', 'path-missing')) {
        Assert-Acceptance -Condition ($resolverIds -contains $expectedId) -Step 'Failure resolver smoke test' -Message "Failure resolver classified: $expectedId"
    }
    Add-AcceptanceArtifact -Name 'Failure resolver report' -Kind 'json' -Path $resolverJson

    $null = Invoke-PowerShellScript -Step 'Build installer package' -ScriptPath (Join-Path $ScriptRoot 'Build-InstallerPackage.ps1') -Arguments @('-PackageRoot', $exeDir.FullName)
    $installerDir = Get-LatestBuildDirectory -Filter 'AppIconChanger-Installer-*'
    $setupPath = Join-Path $installerDir.FullName 'AppIconChangerSetup.exe'
    $installerZip = Join-Path $BuildsRoot ($installerDir.Name + '.zip')
    Assert-Acceptance -Condition (Test-Path -LiteralPath $setupPath -PathType Leaf) -Step 'Installer package content' -Message "Setup exists: $setupPath"
    Add-AcceptanceArtifact -Name 'Installer package directory' -Kind 'directory' -Path $installerDir.FullName
    Add-AcceptanceArtifact -Name 'Installer setup' -Kind 'exe' -Path $setupPath
    Add-AcceptanceArtifact -Name 'Installer package zip' -Kind 'zip' -Path $installerZip

    $fieldReportRoot = Join-Path $runRoot 'field-test-report'
    $null = Invoke-PowerShellScript -Step 'Generate field test report template' -ScriptPath (Join-Path $ScriptRoot 'New-AppIconChangerFieldTestReport.ps1') -Arguments @('-PackageRoot', $exeDir.FullName, '-PackageZip', $exeZip, '-InstallerPath', $setupPath, '-OutputRoot', $fieldReportRoot, '-TesterName', 'acceptance-gate', '-DeviceLabel', $env:COMPUTERNAME)
    $fieldJson = Get-ChildItem -LiteralPath $fieldReportRoot -Filter 'AppIconChanger-FieldTest-*.json' -File | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    $fieldMarkdown = Get-ChildItem -LiteralPath $fieldReportRoot -Filter 'AppIconChanger-FieldTest-*.md' -File | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    Assert-Acceptance -Condition ($null -ne $fieldJson -and (Test-Path -LiteralPath $fieldJson.FullName -PathType Leaf)) -Step 'Field test report template' -Message 'Field test JSON report was generated.'
    Assert-Acceptance -Condition ($null -ne $fieldMarkdown -and (Test-Path -LiteralPath $fieldMarkdown.FullName -PathType Leaf)) -Step 'Field test report template' -Message 'Field test Markdown report was generated.'
    $fieldReport = Get-Content -LiteralPath $fieldJson.FullName -Raw | ConvertFrom-Json
    Assert-Acceptance -Condition (@($fieldReport.DeviceMatrix).Count -eq 3) -Step 'Field test report template' -Message 'Device matrix contains 3 rows.'
    Assert-Acceptance -Condition (@($fieldReport.AppMatrix).Count -eq 6) -Step 'Field test report template' -Message 'Real app matrix contains 6 rows.'
    Assert-Acceptance -Condition (@($fieldReport.DpiMatrix).Count -eq 4) -Step 'Field test report template' -Message 'DPI matrix contains 4 rows.'
    Assert-Acceptance -Condition ($fieldReport.Package.PackagePs1Count -eq 0) -Step 'Field test report template' -Message 'Field report sees no .ps1 files in EXE package.'
    Add-AcceptanceArtifact -Name 'Field test Markdown report' -Kind 'markdown' -Path $fieldMarkdown.FullName
    Add-AcceptanceArtifact -Name 'Field test JSON report' -Kind 'json' -Path $fieldJson.FullName

    $packagedFieldReportRoot = Join-Path $runRoot 'field-test-report-from-exe'
    $null = Invoke-AcceptanceProcess -Step 'EXE package field test report template' -FilePath (Join-Path $exeDir.FullName 'New-AppIconChangerFieldTestReport.exe') -Arguments @('-PackageRoot', $exeDir.FullName, '-PackageZip', $exeZip, '-InstallerPath', $setupPath, '-OutputRoot', $packagedFieldReportRoot, '-TesterName', 'acceptance-gate', '-DeviceLabel', $env:COMPUTERNAME) -WorkingDirectory $exeDir.FullName
    $packagedFieldJson = Get-ChildItem -LiteralPath $packagedFieldReportRoot -Filter 'AppIconChanger-FieldTest-*.json' -File | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    $packagedFieldMarkdown = Get-ChildItem -LiteralPath $packagedFieldReportRoot -Filter 'AppIconChanger-FieldTest-*.md' -File | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    Assert-Acceptance -Condition ($null -ne $packagedFieldJson -and (Test-Path -LiteralPath $packagedFieldJson.FullName -PathType Leaf)) -Step 'EXE package field test report template' -Message 'Packaged field test JSON report was generated.'
    Assert-Acceptance -Condition ($null -ne $packagedFieldMarkdown -and (Test-Path -LiteralPath $packagedFieldMarkdown.FullName -PathType Leaf)) -Step 'EXE package field test report template' -Message 'Packaged field test Markdown report was generated.'
    $packagedFieldReport = Get-Content -LiteralPath $packagedFieldJson.FullName -Raw -Encoding UTF8 | ConvertFrom-Json
    Assert-Acceptance -Condition (@($packagedFieldReport.DeviceMatrix).Count -eq 3) -Step 'EXE package field test report template' -Message 'Packaged device matrix contains 3 rows.'
    Assert-Acceptance -Condition (@($packagedFieldReport.AppMatrix).Count -eq 6) -Step 'EXE package field test report template' -Message 'Packaged real app matrix contains 6 rows.'
    Assert-Acceptance -Condition (@($packagedFieldReport.DpiMatrix).Count -eq 4) -Step 'EXE package field test report template' -Message 'Packaged DPI matrix contains 4 rows.'
    Assert-Acceptance -Condition ($packagedFieldReport.Package.PackagePs1Count -eq 0) -Step 'EXE package field test report template' -Message 'Packaged field report sees no .ps1 files in EXE package.'
    Add-AcceptanceArtifact -Name 'EXE package field test Markdown report' -Kind 'markdown' -Path $packagedFieldMarkdown.FullName
    Add-AcceptanceArtifact -Name 'EXE package field test JSON report' -Kind 'json' -Path $packagedFieldJson.FullName

    $mergedFieldReport = Join-Path $runRoot 'merged-field-evidence.json'
    $mergedFieldMarkdown = Join-Path $runRoot 'merged-field-evidence.md'
    $null = Invoke-AcceptanceProcess -Step 'Merge field reports smoke test' -FilePath (Join-Path $exeDir.FullName 'Merge-AppIconChangerFieldReports.exe') -Arguments @('-FieldReportPath', $fieldJson.FullName, '-ReportPath', $mergedFieldReport, '-MarkdownPath', $mergedFieldMarkdown) -WorkingDirectory $exeDir.FullName
    Assert-Acceptance -Condition (Test-Path -LiteralPath $mergedFieldReport -PathType Leaf) -Step 'Merge field reports smoke test' -Message 'Merged field evidence JSON was generated.'
    Assert-Acceptance -Condition (Test-Path -LiteralPath $mergedFieldMarkdown -PathType Leaf) -Step 'Merge field reports smoke test' -Message 'Merged field evidence Markdown was generated.'
    $mergedField = Get-Content -LiteralPath $mergedFieldReport -Raw -Encoding UTF8 | ConvertFrom-Json
    Assert-Acceptance -Condition ($mergedField.PSObject.Properties.Name -contains 'MissingEvidence') -Step 'Merge field reports smoke test' -Message 'Merged field evidence JSON includes MissingEvidence.'
    Assert-Acceptance -Condition ([int]$mergedField.MissingEvidence.Devices.Remaining -ge 1) -Step 'Merge field reports smoke test' -Message 'Merged field evidence reports missing device count.'
    Assert-Acceptance -Condition ([int]$mergedField.MissingEvidence.Apps.Remaining -ge 1) -Step 'Merge field reports smoke test' -Message 'Merged field evidence reports missing real app count.'
    Assert-Acceptance -Condition (@($mergedField.MissingEvidence.Dpi.MissingScales).Count -ge 1) -Step 'Merge field reports smoke test' -Message 'Merged field evidence reports missing DPI scales.'
    Add-AcceptanceArtifact -Name 'Merged field evidence JSON' -Kind 'json' -Path $mergedFieldReport
    Add-AcceptanceArtifact -Name 'Merged field evidence Markdown' -Kind 'markdown' -Path $mergedFieldMarkdown

    $fieldEvidenceMissingReport = Join-Path $runRoot 'field-evidence-missing-report.json'
    $null = Invoke-AcceptanceProcess -Step 'Field evidence missing-structure smoke test' -FilePath (Join-Path $exeDir.FullName 'Test-AppIconChangerFieldEvidence.exe') -Arguments @('-FieldReportPath', $mergedFieldReport, '-ReportPath', $fieldEvidenceMissingReport) -WorkingDirectory $exeDir.FullName -AllowedExitCodes @(1)
    Assert-Acceptance -Condition (Test-Path -LiteralPath $fieldEvidenceMissingReport -PathType Leaf) -Step 'Field evidence missing-structure smoke test' -Message 'Field evidence failure report was generated.'
    $fieldEvidenceMissing = Get-Content -LiteralPath $fieldEvidenceMissingReport -Raw -Encoding UTF8 | ConvertFrom-Json
    Assert-Acceptance -Condition ($fieldEvidenceMissing.Status -eq 'failed') -Step 'Field evidence missing-structure smoke test' -Message 'Incomplete field evidence fails as expected.'
    Assert-Acceptance -Condition ($fieldEvidenceMissing.PSObject.Properties.Name -contains 'MissingEvidence') -Step 'Field evidence missing-structure smoke test' -Message 'Field evidence failure report includes MissingEvidence.'
    Assert-Acceptance -Condition ([int]$fieldEvidenceMissing.MissingEvidence.Devices.Remaining -ge 1) -Step 'Field evidence missing-structure smoke test' -Message 'Field evidence report exposes missing device count.'
    Assert-Acceptance -Condition ([int]$fieldEvidenceMissing.MissingEvidence.Apps.Remaining -ge 1) -Step 'Field evidence missing-structure smoke test' -Message 'Field evidence report exposes missing real app count.'
    Assert-Acceptance -Condition (@($fieldEvidenceMissing.MissingEvidence.Dpi.MissingScales).Count -ge 1) -Step 'Field evidence missing-structure smoke test' -Message 'Field evidence report exposes missing DPI scales.'
    Add-AcceptanceArtifact -Name 'Field evidence missing report' -Kind 'json' -Path $fieldEvidenceMissingReport

    if (-not [string]::IsNullOrWhiteSpace($FieldEvidencePath)) {
        $fieldEvidenceReport = Join-Path $runRoot 'field-evidence-report.json'
        $null = Invoke-AcceptanceProcess -Step 'Field evidence gate' -FilePath (Join-Path $exeDir.FullName 'Test-AppIconChangerFieldEvidence.exe') -Arguments @('-FieldReportPath', $FieldEvidencePath, '-ReportPath', $fieldEvidenceReport) -WorkingDirectory $exeDir.FullName
        Add-AcceptanceArtifact -Name 'Field evidence gate report' -Kind 'json' -Path $fieldEvidenceReport
    }
    elseif ($RequireFieldEvidence) {
        Assert-Acceptance -Condition $false -Step 'Field evidence gate' -Message 'RequireFieldEvidence was set but no -FieldEvidencePath was provided.'
    }
    else {
        Add-AcceptanceRecord -Status 'skipped' -Step 'Field evidence gate' -Message 'No completed manual field report was provided. Use -RequireFieldEvidence -FieldEvidencePath <json> for release approval.'
        Write-Host '[SKIP] Field evidence gate skipped; no completed manual field report was provided.' -ForegroundColor Yellow
    }

    if ($SkipInstallerSelfTest) {
        Add-AcceptanceRecord -Status 'skipped' -Step 'Installer self-test' -Message 'Skipped by -SkipInstallerSelfTest.'
        Write-Host '[SKIP] Installer self-test skipped.' -ForegroundColor Yellow
    }
    else {
        $installerReport = Join-Path $runRoot 'installer-selftest.json'
        $installerArgs = @('-InstallerPath', $setupPath, '-ReportPath', $installerReport)
        if ($SkipGuiSelfTest) { $installerArgs += '-SkipGuiSelfTest' }
        if ($SkipPowerShell7) { $installerArgs += '-SkipPowerShell7' }
        if ($SkipFrozenPackageCheck) { $installerArgs += '-SkipFrozenPackageCheck' }
        $null = Invoke-AcceptanceProcess -Step 'Installer self-test' -FilePath (Join-Path $exeDir.FullName 'AppIconChanger-SelfTest.exe') -Arguments $installerArgs -WorkingDirectory $exeDir.FullName
        $null = Read-SelfTestReport -Path $installerReport -Step 'Installer self-test report'
        Add-AcceptanceArtifact -Name 'Installer self-test report' -Kind 'json' -Path $installerReport
    }

    if ($SkipProtectedPackage) {
        Add-AcceptanceRecord -Status 'skipped' -Step 'Protected package' -Message 'Skipped by -SkipProtectedPackage.'
        Write-Host '[SKIP] Protected package skipped.' -ForegroundColor Yellow
    }
    else {
        $null = Invoke-PowerShellScript -Step 'Build protected package' -ScriptPath (Join-Path $ScriptRoot 'Build-ProtectedPackage.ps1')
        $protectedDir = Get-LatestBuildDirectory -Filter 'AppIconChanger-Protected-*'
        $protectedZip = Join-Path $BuildsRoot ($protectedDir.Name + '.zip')
        Add-AcceptanceArtifact -Name 'Protected package directory' -Kind 'directory' -Path $protectedDir.FullName
        Add-AcceptanceArtifact -Name 'Protected package zip' -Kind 'zip' -Path $protectedZip

        $protectedReport = Join-Path $runRoot 'protected-selftest.json'
        $protectedArgs = @('-ReportPath', $protectedReport)
        if ($SkipGuiSelfTest) { $protectedArgs += '-SkipGuiSelfTest' }
        if ($SkipPowerShell7) { $protectedArgs += '-SkipPowerShell7' }
        if ($SkipFrozenPackageCheck) { $protectedArgs += '-SkipFrozenPackageCheck' }
        $null = Invoke-PowerShellScript -Step 'Protected package self-test' -ScriptPath (Join-Path $protectedDir.FullName 'AppIconChanger-SelfTest.ps1') -Arguments $protectedArgs -WorkingDirectory $protectedDir.FullName
        $null = Read-SelfTestReport -Path $protectedReport -Step 'Protected package self-test report'
        Add-AcceptanceArtifact -Name 'Protected package self-test report' -Kind 'json' -Path $protectedReport
    }

    Save-AcceptanceReport -Status 'passed'

    $releaseReadinessReport = Join-Path $runRoot 'release-readiness.json'
    $releaseReadinessMarkdown = Join-Path $runRoot 'release-readiness.md'
    $null = Invoke-AcceptanceProcess -Step 'Release readiness smoke test' -FilePath (Join-Path $exeDir.FullName 'Test-AppIconChangerReleaseReadiness.exe') -Arguments @('-AcceptanceReportPath', $ReportPath, '-FieldEvidenceReportPath', $mergedFieldReport, '-ReportPath', $releaseReadinessReport, '-MarkdownPath', $releaseReadinessMarkdown, '-AllowNotReady') -WorkingDirectory $exeDir.FullName
    Assert-Acceptance -Condition (Test-Path -LiteralPath $releaseReadinessReport -PathType Leaf) -Step 'Release readiness smoke test' -Message 'Release readiness JSON was generated.'
    Assert-Acceptance -Condition (Test-Path -LiteralPath $releaseReadinessMarkdown -PathType Leaf) -Step 'Release readiness smoke test' -Message 'Release readiness Markdown was generated.'
    $releaseReadiness = Get-Content -LiteralPath $releaseReadinessReport -Raw -Encoding UTF8 | ConvertFrom-Json
    foreach ($requiredReadinessField in @('Status', 'ReleaseReady', 'ReadyToPublish', 'GeneratedAt', 'AcceptancePassed', 'FieldEvidencePassed', 'FrozenPackagesUnchanged', 'FailedChecks', 'PassedChecks', 'NextAction', 'NextActions', 'MissingEvidence', 'Summary', 'Checks')) {
        Assert-Acceptance -Condition ($releaseReadiness.PSObject.Properties.Name -contains $requiredReadinessField) -Step 'Release readiness smoke test' -Message "Release readiness JSON includes: $requiredReadinessField"
    }
    Assert-Acceptance -Condition ($releaseReadiness.AcceptancePassed -eq $true) -Step 'Release readiness smoke test' -Message 'Release readiness saw acceptance as passed.'
    Assert-Acceptance -Condition ($releaseReadiness.FrozenPackagesUnchanged -eq $true) -Step 'Release readiness smoke test' -Message 'Release readiness saw frozen packages as unchanged.'
    Assert-Acceptance -Condition ($releaseReadiness.ReleaseReady -eq ($releaseReadiness.Status -eq 'release-ready')) -Step 'Release readiness smoke test' -Message 'ReleaseReady matches Status.'
    Assert-Acceptance -Condition ($releaseReadiness.ReadyToPublish -eq $releaseReadiness.ReleaseReady) -Step 'Release readiness smoke test' -Message 'ReadyToPublish matches ReleaseReady.'
    if ([string]::IsNullOrWhiteSpace($FieldEvidencePath)) {
        Assert-Acceptance -Condition ($releaseReadiness.Status -eq 'not-ready' -and $releaseReadiness.ReleaseReady -eq $false) -Step 'Release readiness smoke test' -Message 'Release readiness stays not-ready without manual field evidence.'
        Assert-Acceptance -Condition (@($releaseReadiness.NextActions).Count -ge 1) -Step 'Release readiness smoke test' -Message 'Release readiness exposes next actions when not ready.'
        Assert-Acceptance -Condition ([int]$releaseReadiness.MissingEvidence.Devices.Remaining -ge 1) -Step 'Release readiness smoke test' -Message 'Release readiness reports missing device evidence.'
        Assert-Acceptance -Condition ([int]$releaseReadiness.MissingEvidence.Apps.Remaining -ge 1) -Step 'Release readiness smoke test' -Message 'Release readiness reports missing real app evidence.'
        Assert-Acceptance -Condition (@($releaseReadiness.MissingEvidence.Dpi.MissingScales).Count -ge 1) -Step 'Release readiness smoke test' -Message 'Release readiness reports missing DPI evidence.'
    }
    Add-AcceptanceArtifact -Name 'Release readiness report' -Kind 'json' -Path $releaseReadinessReport
    Add-AcceptanceArtifact -Name 'Release readiness Markdown' -Kind 'markdown' -Path $releaseReadinessMarkdown

    Save-AcceptanceReport -Status 'passed'
    Write-Host ''
    Write-Host '[PASS] AppIconChanger acceptance gate passed.' -ForegroundColor Green
    Write-Host "Report: $ReportPath"
    exit 0
}
catch {
    $failureMessage = $_.Exception.Message
    Write-Host "[ERROR] $failureMessage" -ForegroundColor Red
    Save-AcceptanceReport -Status 'failed' -FailureMessage $failureMessage
    exit 1
}
