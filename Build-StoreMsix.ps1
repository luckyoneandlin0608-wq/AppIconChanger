[CmdletBinding()]
param(
    [ValidatePattern('^\d+\.\d+\.\d+\.\d+$')]
    [string]$PackageVersion = '0.3.4.0',

    [ValidatePattern('^[A-Za-z0-9.-]+$')]
    [string]$IdentityName = 'AppIconChanger.Dev',

    [string]$Publisher = 'CN=AppIconChanger Store Test',

    [string]$PublisherDisplayName = 'AppIconChanger',

    [ValidateSet('x64')]
    [string]$Architecture = 'x64',

    [string]$OutputRoot,

    [switch]$TrustTestCertificate,

    [switch]$SkipSigning
)

if ($PSVersionTable.PSEdition -eq 'Core' -and $env:APPICONCHANGER_STORE_BUILD_HOST -ne 'WindowsPowerShell') {
    $windowsPowerShell = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
    if (-not [System.IO.File]::Exists($windowsPowerShell)) {
        throw "Windows PowerShell 5.1 is required to invoke the Windows SDK MakeAppx tools on this machine: $windowsPowerShell"
    }
    $forward = @('-NoLogo', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $MyInvocation.MyCommand.Path,
        '-PackageVersion', $PackageVersion, '-IdentityName', $IdentityName, '-Publisher', $Publisher,
        '-PublisherDisplayName', $PublisherDisplayName, '-Architecture', $Architecture)
    if (-not [string]::IsNullOrWhiteSpace($OutputRoot)) { $forward += @('-OutputRoot', $OutputRoot) }
    if ($TrustTestCertificate) { $forward += '-TrustTestCertificate' }
    if ($SkipSigning) { $forward += '-SkipSigning' }
    $env:APPICONCHANGER_STORE_BUILD_HOST = 'WindowsPowerShell'
    try {
        & $windowsPowerShell @forward
        $hostExitCode = $LASTEXITCODE
        if ($hostExitCode -ne 0) {
            throw "Windows PowerShell Store build host failed with exit code $hostExitCode."
        }
        return
    }
    finally {
        Remove-Item Env:\APPICONCHANGER_STORE_BUILD_HOST -ErrorAction SilentlyContinue
    }
}

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

$projectRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
    $OutputRoot = Join-Path $projectRoot ('Builds\StoreMsix\' + $stamp)
}
$OutputRoot = [System.IO.Path]::GetFullPath($OutputRoot)
$workRoot = Join-Path $projectRoot ('obj\StoreMsix\' + $stamp + '-' + [Guid]::NewGuid().ToString('N'))
$buildOutput = Join-Path $workRoot 'build'
$intermediate = Join-Path $workRoot 'intermediate'
$packageRoot = Join-Path $workRoot 'package'
$assetRoot = Join-Path $packageRoot 'Assets'
$toolVersion = '10.0.26100.8249'
$toolRoot = Join-Path $projectRoot ('obj\StoreTools\Microsoft.Windows.SDK.BuildTools.' + $toolVersion)
$toolContent = Join-Path $toolRoot 'content'
$toolSourceRoot = Join-Path $toolContent 'bin\10.0.26100.0\x64'
$toolExecutionRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('AppIconChanger-StoreTools\' + $toolVersion + '\x64')
$makeAppx = Join-Path $toolExecutionRoot 'makeappx.exe'
$signTool = Join-Path $toolExecutionRoot 'signtool.exe'
$msbuild = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe'
$manifestTemplate = Join-Path $projectRoot 'StorePackage\AppxManifest.template.xml'
$productIcon = Join-Path $projectRoot 'Resources\ProductIcon.ico'
$productIconSource = Join-Path $projectRoot 'Resources\ProductIconSource.png'
$unsignedPublisherOid = 'OID.2.25.311729368913984317654407730594956997722=1'

if ($SkipSigning -and $Publisher -notmatch [regex]::Escape($unsignedPublisherOid)) {
    $Publisher = $Publisher.Trim().TrimEnd(',') + ', ' + $unsignedPublisherOid
}

function Assert-File([string]$Path, [string]$Description) {
    if (-not [System.IO.File]::Exists($Path)) {
        throw "$Description was not found: $Path"
    }
}

function Get-Sha256([string]$Path) {
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
}

function Ensure-WindowsSdkBuildTools {
    $sourceMakeAppx = Join-Path $toolSourceRoot 'makeappx.exe'
    $sourceSignTool = Join-Path $toolSourceRoot 'signtool.exe'
    if (-not [System.IO.File]::Exists($sourceMakeAppx) -or -not [System.IO.File]::Exists($sourceSignTool)) {
        New-Item -ItemType Directory -Force -Path $toolRoot | Out-Null
        $packagePath = Join-Path $toolRoot 'Microsoft.Windows.SDK.BuildTools.nupkg'
        $url = 'https://api.nuget.org/v3-flatcontainer/microsoft.windows.sdk.buildtools/' + $toolVersion + '/microsoft.windows.sdk.buildtools.' + $toolVersion + '.nupkg'
        Write-Host "[INFO] Downloading official Microsoft.Windows.SDK.BuildTools $toolVersion"
        Invoke-WebRequest -Uri $url -OutFile $packagePath
        if ([System.IO.Directory]::Exists($toolContent)) {
            Remove-Item -LiteralPath $toolContent -Recurse -Force
        }
        Expand-Archive -LiteralPath $packagePath -DestinationPath $toolContent -Force
    }
    Assert-File $sourceMakeAppx 'Downloaded MakeAppx'
    Assert-File $sourceSignTool 'Downloaded SignTool'
    New-Item -ItemType Directory -Force -Path $toolExecutionRoot | Out-Null
    Copy-Item -Path (Join-Path $toolSourceRoot '*') -Destination $toolExecutionRoot -Recurse -Force
    Assert-File $makeAppx 'MakeAppx'
    Assert-File $signTool 'SignTool'
}

function New-LogoPng([string]$Destination, [int]$Width, [int]$Height, [int]$IconSize) {
    $bitmap = New-Object System.Drawing.Bitmap($Width, $Height, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    try {
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        try {
            $graphics.Clear([System.Drawing.Color]::Transparent)
            $graphics.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
            $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
            $sourceImage = [System.Drawing.Image]::FromFile($productIconSource)
            try {
                $x = [int](($Width - $IconSize) / 2)
                $y = [int](($Height - $IconSize) / 2)
                $graphics.DrawImage($sourceImage, $x, $y, $IconSize, $IconSize)
            }
            finally {
                $sourceImage.Dispose()
            }
        }
        finally {
            $graphics.Dispose()
        }
        $bitmap.Save($Destination, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        $bitmap.Dispose()
    }
}

function Set-ManifestIdentity([string]$TemplatePath, [string]$Destination) {
    [xml]$manifest = Get-Content -LiteralPath $TemplatePath -Raw -Encoding UTF8
    $namespace = New-Object System.Xml.XmlNamespaceManager($manifest.NameTable)
    $namespace.AddNamespace('f', 'http://schemas.microsoft.com/appx/manifest/foundation/windows10')
    $identity = $manifest.SelectSingleNode('/f:Package/f:Identity', $namespace)
    if ($null -eq $identity) { throw 'The Store manifest template has no Identity element.' }
    $identity.SetAttribute('Name', $IdentityName)
    $identity.SetAttribute('Publisher', $Publisher)
    $identity.SetAttribute('Version', $PackageVersion)
    $identity.SetAttribute('ProcessorArchitecture', $Architecture)
    $publisherNode = $manifest.SelectSingleNode('/f:Package/f:Properties/f:PublisherDisplayName', $namespace)
    if ($null -ne $publisherNode) { $publisherNode.InnerText = $PublisherDisplayName }
    $settings = New-Object System.Xml.XmlWriterSettings
    $settings.Encoding = New-Object System.Text.UTF8Encoding($false)
    $settings.Indent = $true
    $settings.NewLineChars = "`r`n"
    $writer = [System.Xml.XmlWriter]::Create($Destination, $settings)
    try { $manifest.Save($writer) } finally { $writer.Dispose() }
}

function Get-OrCreateTestCertificate {
    $existing = Get-ChildItem Cert:\CurrentUser\My | Where-Object {
        $_.Subject -eq $Publisher -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date).AddDays(30)
    } | Sort-Object NotAfter -Descending | Select-Object -First 1
    if ($null -ne $existing) { return $existing }
    Write-Host '[INFO] Creating a CurrentUser test code-signing certificate for MSIX sideload validation.'
    return New-SelfSignedCertificate -Type Custom -Subject $Publisher -FriendlyName 'AppIconChanger MSIX local test' `
        -CertStoreLocation 'Cert:\CurrentUser\My' -KeyAlgorithm RSA -KeyLength 2048 -HashAlgorithm SHA256 `
        -KeyUsage DigitalSignature -KeyExportPolicy Exportable -NotAfter (Get-Date).AddYears(2) `
        -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3')
}

function Assert-PackageBoundary([string]$Root) {
    $forbidden = Get-ChildItem -LiteralPath $Root -Recurse -File | Where-Object {
        $_.Extension -in @('.ps1', '.cmd', '.bat', '.vbs', '.pdb') -or
        $_.Name -match 'SelfTest|Updater|Setup|Uninstall'
    }
    if ($forbidden) {
        throw 'Store package boundary contains forbidden files: ' + (($forbidden | ForEach-Object FullName) -join '; ')
    }
    $required = @(
        (Join-Path $Root 'AppIconChanger.exe'),
        (Join-Path $Root 'AppIconChanger.exe.config'),
        (Join-Path $Root 'AppxManifest.xml'),
        (Join-Path $Root 'Resources\ProductIcon.ico'),
        (Join-Path $Root 'Resources\Fonts\MaoKenTangYuan.ttf'),
        (Join-Path $Root 'Resources\Fonts\OFL-MaoKenTangYuan.txt')
    )
    foreach ($path in $required) { Assert-File $path 'Required Store payload file' }
}

function Invoke-StoreModeSelfTest([string]$Executable, [string]$ReportPath) {
    Assert-File $Executable 'Store GUI self-test executable'
    $previousDistribution = $env:APPICONCHANGER_DISTRIBUTION
    Remove-Item -LiteralPath $ReportPath -Force -ErrorAction SilentlyContinue
    try {
        $env:APPICONCHANGER_DISTRIBUTION = 'store'
        Write-Host '[INFO] Running Native GUI/Core self-test with the Store safety boundary forced on.'
        $arguments = '-SelfTest --language=en-US --result "' + $ReportPath + '"'
        $process = Start-Process -FilePath $Executable -ArgumentList $arguments -Wait -PassThru
        if ($process.ExitCode -ne 0) {
            $detail = if ([System.IO.File]::Exists($ReportPath)) { [System.IO.File]::ReadAllText($ReportPath) } else { '<no diagnostic result>' }
            throw "Store-mode GUI/Core self-test failed with exit code $($process.ExitCode).`r`n$detail"
        }
        Assert-File $ReportPath 'Store GUI self-test report'
        $detail = [System.IO.File]::ReadAllText($ReportPath)
        if ($detail.IndexOf('Native GUI and Core Store safety self-test passed.', [StringComparison]::Ordinal) -lt 0) {
            throw "Store-mode GUI/Core self-test did not record the expected safety-mode success result.`r`n$detail"
        }
    }
    finally {
        $env:APPICONCHANGER_DISTRIBUTION = $previousDistribution
    }
}

function Invoke-NativeTool([string]$FilePath, [string[]]$Arguments, [string]$Description) {
    Assert-File $FilePath $Description
    & $FilePath @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$Description failed with exit code $LASTEXITCODE."
    }
}

Add-Type -AssemblyName System.Drawing
Assert-File $msbuild '.NET Framework MSBuild'
Assert-File $manifestTemplate 'Store manifest template'
Assert-File $productIcon 'Product icon'
Assert-File $productIconSource 'Transparent product icon source'
Ensure-WindowsSdkBuildTools

New-Item -ItemType Directory -Force -Path $OutputRoot, $buildOutput, $intermediate, $packageRoot, $assetRoot | Out-Null

$guiProject = Join-Path $projectRoot 'NativeGui\AppIconChanger.Gui.csproj'
Write-Host '[INFO] Building the native GUI only. Installer, updater and self-test binaries are excluded.'
& $msbuild $guiProject '/t:Rebuild' '/p:Configuration=Release' "/p:OutputPath=$buildOutput\" "/p:BaseIntermediateOutputPath=$intermediate\" "/p:IntermediateOutputPath=$intermediate\Release\" '/v:minimal' '/nologo'
if ($LASTEXITCODE -ne 0) { throw "Native GUI build failed with exit code $LASTEXITCODE." }
$storeSelfTestPath = Join-Path $OutputRoot 'store-selftest.txt'
Invoke-StoreModeSelfTest (Join-Path $buildOutput 'AppIconChanger.exe') $storeSelfTestPath

Copy-Item -LiteralPath (Join-Path $buildOutput 'AppIconChanger.exe') -Destination $packageRoot
Copy-Item -LiteralPath (Join-Path $buildOutput 'AppIconChanger.exe.config') -Destination $packageRoot
Copy-Item -LiteralPath (Join-Path $projectRoot 'Resources') -Destination $packageRoot -Recurse
Remove-Item -LiteralPath (Join-Path $packageRoot 'Resources\ProductIconSource.png') -Force -ErrorAction SilentlyContinue
Set-ManifestIdentity $manifestTemplate (Join-Path $packageRoot 'AppxManifest.xml')

New-LogoPng (Join-Path $assetRoot 'StoreLogo.png') 50 50 44
New-LogoPng (Join-Path $assetRoot 'Square44x44Logo.png') 44 44 40
New-LogoPng (Join-Path $assetRoot 'Square71x71Logo.png') 71 71 64
New-LogoPng (Join-Path $assetRoot 'Square150x150Logo.png') 150 150 128
New-LogoPng (Join-Path $assetRoot 'Wide310x150Logo.png') 310 150 128
New-LogoPng (Join-Path $assetRoot 'Square310x310Logo.png') 310 310 256
Assert-PackageBoundary $packageRoot

$safeIdentity = $IdentityName -replace '[^A-Za-z0-9.-]', '-'
$msixPath = Join-Path $OutputRoot ("AppIconChanger-Store-$safeIdentity-$PackageVersion-$Architecture.msix")
if ([System.IO.File]::Exists($msixPath)) { Remove-Item -LiteralPath $msixPath -Force }
Invoke-NativeTool $makeAppx @('pack', '/d', $packageRoot, '/p', $msixPath, '/o') 'MakeAppx pack'

$certificatePath = $null
$certificateThumbprint = $null
$embeddedSignatureStatus = 'NotSigned'
$embeddedSignerMatched = $false
$signatureTrustValidated = $false
$testCertificateInTrustedPeople = $false
if (-not $SkipSigning) {
    $certificate = Get-OrCreateTestCertificate
    $certificateThumbprint = $certificate.Thumbprint
    $certificatePath = Join-Path $OutputRoot 'AppIconChanger-Store-TestCertificate.cer'
    Export-Certificate -Cert $certificate -FilePath $certificatePath -Force | Out-Null
    if ($TrustTestCertificate) {
        $trusted = Get-ChildItem Cert:\CurrentUser\TrustedPeople | Where-Object Thumbprint -eq $certificate.Thumbprint | Select-Object -First 1
        if ($null -eq $trusted) {
            Import-Certificate -FilePath $certificatePath -CertStoreLocation 'Cert:\CurrentUser\TrustedPeople' | Out-Null
        }
    }
    Invoke-NativeTool $signTool @('sign', '/fd', 'SHA256', '/sha1', $certificate.Thumbprint, '/s', 'My', $msixPath) 'SignTool'
    $embeddedSignature = Get-AuthenticodeSignature -LiteralPath $msixPath
    $embeddedSignatureStatus = [string]$embeddedSignature.Status
    $embeddedSignerMatched = $null -ne $embeddedSignature.SignerCertificate -and
        $embeddedSignature.SignerCertificate.Thumbprint -eq $certificate.Thumbprint
    $signatureTrustValidated = $embeddedSignature.Status -eq 'Valid'
    $testCertificateInTrustedPeople = $null -ne (Get-ChildItem Cert:\CurrentUser\TrustedPeople |
        Where-Object Thumbprint -eq $certificate.Thumbprint |
        Select-Object -First 1)
    if (-not $embeddedSignerMatched -or
        $embeddedSignature.Status -in @('NotSigned', 'HashMismatch', 'NotSupported')) {
        throw "The MSIX embedded signature could not be verified against the generated test certificate. Status: $($embeddedSignature.Status)"
    }
}

$unpackRoot = Join-Path $workRoot 'verify-unpacked'
Invoke-NativeTool $makeAppx @('unpack', '/p', $msixPath, '/d', $unpackRoot, '/o') 'MakeAppx verification unpack'
Assert-PackageBoundary $unpackRoot

$partnerIdentityConfigured = -not [bool]$SkipSigning -and
    $IdentityName -ne 'AppIconChanger.Dev' -and
    $Publisher -ne 'CN=AppIconChanger Store Test' -and
    $Publisher -notmatch [regex]::Escape($unsignedPublisherOid)
$storeSubmissionBlockers = @()
if (-not $partnerIdentityConfigured) {
    $storeSubmissionBlockers += 'Reserve the app name in Partner Center and rebuild with its exact Package/Identity/Name and Publisher values.'
}
$storeSubmissionBlockers += 'Install and launch the packaged build with a trusted signing chain or a Partner Center-signed package, then record packaged activation evidence.'
$storeSubmissionBlockers += 'Provide an accurate Partner Center justification for the restricted runFullTrust capability and pass Microsoft certification.'
$readiness = [ordered]@{
    schema = 'appiconchanger.store-package.v3'
    generatedAt = (Get-Date).ToString('o')
    packageVersion = $PackageVersion
    identityName = $IdentityName
    publisher = $Publisher
    publisherDisplayName = $PublisherDisplayName
    architecture = $Architecture
    distributionMode = 'store-msix-safe'
    storeSafetyBoundaryValidated = $true
    storeSelfTestPassed = $true
    storeSelfTestReport = [System.IO.Path]::GetFileName($storeSelfTestPath)
    featurePolicy = [ordered]@{
        userShortcutIcon = $true
        browserPwaIconSource = $true
        shortcutAndPwaRollback = $true
        diagnostics = $true
        executableResourceMutation = $false
        executableRollback = $false
        runtimeAssetMutation = $false
        genericAssetScanning = $false
        protectedLocationWrites = $false
        elevation = $false
        selfMutation = $false
        otherMsixUwpMutation = $false
    }
    trustLevel = 'mediumIL'
    fullTrustCapabilityDeclared = $true
    fullTrustCapabilityJustification = 'Required to run the existing native WinForms desktop process. The Store safety boundary blocks elevation, executable mutation, runtime-asset mutation, protected locations, self-mutation, and other MSIX/UWP writes.'
    fullTrustCapabilityApprovedByMicrosoft = $false
    partnerIdentityConfigured = $partnerIdentityConfigured
    locallySigned = -not [bool]$SkipSigning
    embeddedSignaturePresent = -not [bool]$SkipSigning
    embeddedSignerMatched = $embeddedSignerMatched
    embeddedSignatureStatus = $embeddedSignatureStatus
    signatureTrustValidated = $signatureTrustValidated
    testCertificateTrustRequested = [bool]$TrustTestCertificate
    testCertificateInCurrentUserTrustedPeople = $testCertificateInTrustedPeople
    certificateThumbprint = $certificateThumbprint
    package = $msixPath
    packageBytes = (Get-Item -LiteralPath $msixPath).Length
    packageSha256 = Get-Sha256 $msixPath
    packageBoundaryValidated = $true
    includesInstaller = $false
    includesUpdater = $false
    includesSelfTest = $false
    includesScripts = $false
    packageBuildReady = $true
    submissionCandidateBuilt = $partnerIdentityConfigured
    packagedActivationValidated = $false
    partnerCenterCertificationCompleted = $false
    storeSubmissionReady = $false
    publicReleaseReady = $false
    storeSubmissionBlockers = $storeSubmissionBlockers
    publicReleaseBlockers = @(
        'Partner Center product identity and listing are not complete.',
        'The restricted runFullTrust capability has not been approved by Microsoft.',
        'Microsoft Store certification and Microsoft-signed distribution package are not complete.'
    )
}
$readinessPath = Join-Path $OutputRoot 'store-readiness.json'
$readiness | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $readinessPath -Encoding UTF8

$shaPath = Join-Path $OutputRoot 'SHA256SUMS.txt'
@(
    ((Get-Sha256 $msixPath) + '  ' + [System.IO.Path]::GetFileName($msixPath))
    if ($certificatePath) { (Get-Sha256 $certificatePath) + '  ' + [System.IO.Path]::GetFileName($certificatePath) }
) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Set-Content -LiteralPath $shaPath -Encoding ASCII

$notesPath = Join-Path $OutputRoot 'STORE_DEVELOPMENT_PACKAGE_NOTICE.txt'
@"
AppIconChanger Microsoft Store development package
==================================================

This is a local development MSIX, not a Microsoft Store submission package.
It uses the development identity '$IdentityName' and has not passed Partner Center certification.

Allowed by the Store safety boundary:
- User-directory .lnk shortcut icons
- Dedicated Chrome/Edge PWA icon source, MD5 and shortcut synchronization
- Shortcut/PWA backup, rollback and diagnostics

Blocked by the Store safety boundary:
- All EXE resource mutation and EXE rollback
- Runtime or generic asset mutation
- Protected-directory writes and UAC
- Self-mutation and writes to other MSIX/UWP packages

正式提交前必须使用 Partner Center 的精确产品身份重新构建，并通过 runFullTrust 能力审核和 Microsoft 认证。
开发测试证书不能作为公开发布证书，也不应向其他用户分发。

Package SHA256: $(Get-Sha256 $msixPath)
Readiness report: store-readiness.json
Store self-test report: store-selftest.txt
"@ | Set-Content -LiteralPath $notesPath -Encoding UTF8

Write-Host "[OK] Store MSIX: $msixPath"
Write-Host "[OK] SHA256: $(Get-Sha256 $msixPath)"
Write-Host "[INFO] Partner Center identity configured: $partnerIdentityConfigured"
Write-Output $msixPath
