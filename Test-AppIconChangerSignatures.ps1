[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$PackageRoot,

    [string]$InstallerPath,

    [string]$ReportPath,

    [switch]$RequireInstaller,

    [switch]$RequireSignTool
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

function Get-Sha256 {
    param([Parameter(Mandatory = $true)][string]$Path)

    $stream = [System.IO.File]::OpenRead($Path)
    try {
        $sha = [System.Security.Cryptography.SHA256]::Create()
        try {
            return ([BitConverter]::ToString($sha.ComputeHash($stream))).Replace('-', '')
        }
        finally {
            $sha.Dispose()
        }
    }
    finally {
        $stream.Dispose()
    }
}

function Resolve-SignTool {
    if (-not [string]::IsNullOrWhiteSpace($env:APPICONCHANGER_SIGNTOOL_PATH) -and
        (Test-Path -LiteralPath $env:APPICONCHANGER_SIGNTOOL_PATH -PathType Leaf)) {
        return (Resolve-Path -LiteralPath $env:APPICONCHANGER_SIGNTOOL_PATH).Path
    }

    $command = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($null -ne $command) {
        return $command.Source
    }

    $kitsRoot = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    if (Test-Path -LiteralPath $kitsRoot -PathType Container) {
        $candidate = Get-ChildItem -LiteralPath $kitsRoot -Filter signtool.exe -File -Recurse -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '[\\/]x64[\\/]signtool\.exe$' } |
            Sort-Object FullName -Descending |
            Select-Object -First 1
        if ($null -ne $candidate) {
            return $candidate.FullName
        }
    }

    return $null
}

function Write-JsonReport {
    param(
        [Parameter(Mandatory = $true)][object]$Value,
        [Parameter(Mandatory = $true)][string]$Path
    )

    $fullPath = [System.IO.Path]::GetFullPath($Path)
    $directory = Split-Path -Parent $fullPath
    if (-not [string]::IsNullOrWhiteSpace($directory)) {
        [System.IO.Directory]::CreateDirectory($directory) | Out-Null
    }
    $json = $Value | ConvertTo-Json -Depth 6
    [System.IO.File]::WriteAllText($fullPath, $json, (New-Object System.Text.UTF8Encoding($false)))
}

$resolvedPackageRoot = [System.IO.Path]::GetFullPath($PackageRoot)
$resolvedInstallerPath = if ([string]::IsNullOrWhiteSpace($InstallerPath)) { $null } else { [System.IO.Path]::GetFullPath($InstallerPath) }
$signToolPath = Resolve-SignTool
$records = New-Object System.Collections.Generic.List[object]
$status = 'failed'
$failure = $null
$signerThumbprint = $null
$signerSubject = $null

try {
    if (-not (Test-Path -LiteralPath $resolvedPackageRoot -PathType Container)) {
        throw "Package root was not found: $resolvedPackageRoot"
    }
    if ($RequireInstaller -and [string]::IsNullOrWhiteSpace($resolvedInstallerPath)) {
        throw 'InstallerPath is required when RequireInstaller is selected.'
    }
    if (-not [string]::IsNullOrWhiteSpace($resolvedInstallerPath) -and
        -not (Test-Path -LiteralPath $resolvedInstallerPath -PathType Leaf)) {
        throw "Installer was not found: $resolvedInstallerPath"
    }
    if ($RequireSignTool -and [string]::IsNullOrWhiteSpace($signToolPath)) {
        throw 'SignTool.exe was not found. Install Windows SDK Signing Tools or set APPICONCHANGER_SIGNTOOL_PATH.'
    }

    $targets = @(
        [pscustomobject]@{ Name = 'AppIconChanger.exe'; Path = Join-Path $resolvedPackageRoot 'AppIconChanger.exe' },
        [pscustomobject]@{ Name = 'AppIconChanger-SelfTest.exe'; Path = Join-Path $resolvedPackageRoot 'AppIconChanger-SelfTest.exe' },
        [pscustomobject]@{ Name = 'AppIconChanger-Updater.exe'; Path = Join-Path $resolvedPackageRoot 'AppIconChanger-Updater.exe' }
    )
    if (-not [string]::IsNullOrWhiteSpace($resolvedInstallerPath)) {
        $targets += [pscustomobject]@{ Name = 'AppIconChangerSetup.exe'; Path = $resolvedInstallerPath }
    }

    foreach ($target in $targets) {
        if (-not (Test-Path -LiteralPath $target.Path -PathType Leaf)) {
            throw "Required signed file was not found: $($target.Path)"
        }

        $signature = Get-AuthenticodeSignature -LiteralPath $target.Path
        if ($signature.Status -ne [System.Management.Automation.SignatureStatus]::Valid -or
            $null -eq $signature.SignerCertificate) {
            throw "Authenticode signature is not valid for $($target.Name): $($signature.Status) $($signature.StatusMessage)"
        }

        $thumbprint = [string]$signature.SignerCertificate.Thumbprint
        $subject = [string]$signature.SignerCertificate.Subject
        if ([string]::IsNullOrWhiteSpace($signerThumbprint)) {
            $signerThumbprint = $thumbprint
            $signerSubject = $subject
        }
        elseif (-not [string]::Equals($signerThumbprint, $thumbprint, [StringComparison]::OrdinalIgnoreCase)) {
            throw "Publisher certificate mismatch for $($target.Name). Expected $signerThumbprint, found $thumbprint."
        }

        $signToolValidated = $false
        if (-not [string]::IsNullOrWhiteSpace($signToolPath)) {
            $signToolOutput = & $signToolPath verify /pa /all /v $target.Path 2>&1
            if ($LASTEXITCODE -ne 0) {
                throw "SignTool verification failed for $($target.Name): $($signToolOutput -join [Environment]::NewLine)"
            }
            $signToolValidated = $true
        }

        $records.Add([pscustomobject]@{
            Name = $target.Name
            Bytes = (Get-Item -LiteralPath $target.Path).Length
            Sha256 = Get-Sha256 -Path $target.Path
            SignatureStatus = [string]$signature.Status
            SignerSubject = $subject
            SignerThumbprint = $thumbprint
            SignToolValidated = $signToolValidated
        }) | Out-Null
    }

    $status = 'passed'
    Write-Host "[PASS] Valid Authenticode signatures from one publisher: $signerSubject" -ForegroundColor Green
}
catch {
    $failure = $_.Exception.Message
    Write-Host "[ERROR] $failure" -ForegroundColor Red
}
finally {
    if (-not [string]::IsNullOrWhiteSpace($ReportPath)) {
        $report = [ordered]@{
            SchemaVersion = 'appiconchanger.signature-verification.v1'
            Status = $status
            GeneratedAtUtc = [DateTime]::UtcNow.ToString('o')
            RequiredPublisherConsistency = $true
            SignToolRequired = [bool]$RequireSignTool
            SignToolPath = if ([string]::IsNullOrWhiteSpace($signToolPath)) { $null } else { $signToolPath }
            SignerSubject = $signerSubject
            SignerThumbprint = $signerThumbprint
            Files = @($records.ToArray())
            Failure = $failure
        }
        Write-JsonReport -Value $report -Path $ReportPath
    }
}

if ($status -ne 'passed') {
    exit 1
}
exit 0
