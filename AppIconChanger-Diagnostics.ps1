param(
    [string]$ApplicationPath,
    [string]$ImagePath,
    [string]$LogPath,
    [string]$OutputPath,
    [ValidateSet('Off', 'Shallow', 'Medium', 'Deep')]
    [string]$ExperimentalAssetScanDepth = 'Off',
    [switch]$ExperimentalStoreApps
)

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

function Test-IsAdmin {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-FileSignatureKind {
    param([string]$Path)
    if ([string]::IsNullOrWhiteSpace($Path) -or -not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        return '<missing>'
    }

    [byte[]]$bytes = [System.IO.File]::ReadAllBytes($Path)
    if ($bytes.Length -ge 4 -and $bytes[0] -eq 0 -and $bytes[1] -eq 0 -and $bytes[2] -eq 1 -and $bytes[3] -eq 0) { return 'ICO' }
    if ($bytes.Length -ge 8 -and $bytes[0] -eq 0x89 -and $bytes[1] -eq 0x50 -and $bytes[2] -eq 0x4E -and $bytes[3] -eq 0x47) { return 'PNG' }
    if ($bytes.Length -ge 2 -and $bytes[0] -eq 0xFF -and $bytes[1] -eq 0xD8) { return 'JPEG' }
    if ($bytes.Length -ge 2 -and $bytes[0] -eq 0x4D -and $bytes[1] -eq 0x5A) { return 'EXE' }
    return 'Other'
}

function Get-IconPathFromLocation {
    param([string]$IconLocation)

    if ([string]::IsNullOrWhiteSpace($IconLocation)) {
        return $null
    }

    $value = $IconLocation.Trim()
    $commaIndex = $value.LastIndexOf(',')
    if ($commaIndex -gt 0) {
        $suffix = $value.Substring($commaIndex + 1).Trim()
        $unused = 0
        if ([int]::TryParse($suffix, [ref]$unused)) {
            $value = $value.Substring(0, $commaIndex)
        }
    }

    $value = [Environment]::ExpandEnvironmentVariables($value.Trim().Trim('"'))
    if ([string]::IsNullOrWhiteSpace($value)) {
        return $null
    }

    return $value
}

function Get-ChromeAppIdFromArguments {
    param([string]$Arguments)

    if ([string]::IsNullOrWhiteSpace($Arguments)) {
        return $null
    }

    if ($Arguments -match '(?:^|\s)--app-id=(?:"([^"]+)"|([^\s"]+))') {
        if ($matches[1]) { return $matches[1] }
        return $matches[2]
    }
    if ($Arguments -match '(?:^|\s)--app-id\s+(?:"([^"]+)"|([^\s"]+))') {
        if ($matches[1]) { return $matches[1] }
        return $matches[2]
    }

    return $null
}

function Get-SquirrelProcessStartFromArguments {
    param([string]$Arguments)

    if ([string]::IsNullOrWhiteSpace($Arguments)) {
        return $null
    }

    if ($Arguments -match '(?:^|\s)--processStart=(?:"([^"]+)"|([^\s"]+))') {
        if ($matches[1]) { return $matches[1] }
        return $matches[2]
    }
    if ($Arguments -match '(?:^|\s)--processStart\s+(?:"([^"]+)"|([^\s"]+))') {
        if ($matches[1]) { return $matches[1] }
        return $matches[2]
    }

    return $null
}

function Get-LatestSquirrelExeForDiagnostics {
    param(
        [string]$RootDirectory,
        [string]$ProcessExeName,
        [string]$WorkingDirectory
    )

    foreach ($folder in @(Get-ChildItem -LiteralPath $RootDirectory -Directory -Filter 'app-*' -ErrorAction SilentlyContinue | Sort-Object Name -Descending)) {
        $candidate = Join-Path $folder.FullName $ProcessExeName
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            return (Get-Item -LiteralPath $candidate).FullName
        }
    }

    if (-not [string]::IsNullOrWhiteSpace($WorkingDirectory)) {
        $expandedWorkingDirectory = [Environment]::ExpandEnvironmentVariables($WorkingDirectory)
        $workingExe = Join-Path $expandedWorkingDirectory $ProcessExeName
        if (Test-Path -LiteralPath $workingExe -PathType Leaf) {
            return (Get-Item -LiteralPath $workingExe).FullName
        }
    }

    return $null
}

function Resolve-StoreAppForDiagnostics {
    param([string]$AppId)

    if ([string]::IsNullOrWhiteSpace($AppId) -or $AppId -notmatch '!') {
        return $null
    }

    $packageName = ($AppId -split '!')[0]
    $packages = @(Get-AppxPackage -ErrorAction SilentlyContinue | Where-Object {
        $_.PackageFamilyName -ieq $packageName -or
        $_.PackageFullName -ieq $packageName -or
        $_.Name -ieq $packageName
    })
    if ($packages.Count -eq 0) {
        return $null
    }

    $package = $packages | Sort-Object Version -Descending | Select-Object -First 1
    if ([string]::IsNullOrWhiteSpace($package.InstallLocation) -or
        -not (Test-Path -LiteralPath $package.InstallLocation -PathType Container)) {
        return $null
    }

    return [pscustomobject]@{
        AppId = $AppId
        PackageFullName = $package.PackageFullName
        InstallLocation = (Get-Item -LiteralPath $package.InstallLocation).FullName
        ManifestPath = Join-Path $package.InstallLocation 'AppxManifest.xml'
    }
}

function Resolve-AppPathForDiagnostics {
    param([string]$Path)

    $clean = Normalize-UserPath $Path
    if ($ExperimentalStoreApps -and -not [string]::IsNullOrWhiteSpace($clean) -and -not (Test-Path -LiteralPath $clean -PathType Leaf)) {
        $storeInfo = Resolve-StoreAppForDiagnostics -AppId $clean
        if ($storeInfo) {
            return [pscustomobject]@{
                InputPath = $clean
                ResolvedExe = $storeInfo.ManifestPath
                Reason = "MSIX/UWP package app id ($($storeInfo.AppId))"
                ShortcutTarget = '<none>'
                AppKind = 'msix-store'
                BackupRoot = Join-Path $storeInfo.InstallLocation 'AppIconChanger_Backups'
                PwaAppId = '<none>'
                PwaIconSource = '<none>'
                PwaMd5File = '<none>'
                SquirrelLauncher = '<none>'
                SquirrelIconSource = '<none>'
                StorePackageFullName = $storeInfo.PackageFullName
                StoreInstallLocation = $storeInfo.InstallLocation
                StoreManifest = $storeInfo.ManifestPath
            }
        }
    }

    if ([string]::IsNullOrWhiteSpace($clean) -or -not (Test-Path -LiteralPath $clean -PathType Leaf)) {
        return [pscustomobject]@{
            InputPath = $clean
            ResolvedExe = '<not resolved>'
            Reason = 'input missing'
            ShortcutTarget = '<none>'
            AppKind = 'unknown'
            BackupRoot = '<none>'
            PwaAppId = '<none>'
            PwaIconSource = '<none>'
            PwaMd5File = '<none>'
            SquirrelLauncher = '<none>'
            SquirrelIconSource = '<none>'
            StorePackageFullName = '<none>'
            StoreInstallLocation = '<none>'
            StoreManifest = '<none>'
        }
    }

    $item = Get-Item -LiteralPath $clean
    $extension = $item.Extension.ToLowerInvariant()
    $shortcutTarget = '<none>'
    $shortcutArguments = ''
    $shortcutIconLocation = ''
    if ($extension -eq '.lnk') {
        $shell = New-Object -ComObject WScript.Shell
        $shortcut = $shell.CreateShortcut($item.FullName)
        $shortcutTarget = [Environment]::ExpandEnvironmentVariables($shortcut.TargetPath)
        $shortcutArguments = $shortcut.Arguments
        $shortcutIconLocation = $shortcut.IconLocation
        if (-not (Test-Path -LiteralPath $shortcutTarget -PathType Leaf)) {
            return [pscustomobject]@{
                InputPath = $item.FullName
                ResolvedExe = '<not resolved>'
                Reason = 'shortcut target missing'
                ShortcutTarget = $shortcutTarget
                AppKind = 'unknown'
                BackupRoot = '<none>'
                PwaAppId = '<none>'
                PwaIconSource = '<none>'
                PwaMd5File = '<none>'
            }
        }

        $targetName = [System.IO.Path]::GetFileName($shortcutTarget)
        $chromeAppId = Get-ChromeAppIdFromArguments -Arguments $shortcutArguments
        $iconPath = Get-IconPathFromLocation -IconLocation $shortcutIconLocation
        if (($targetName -ieq 'chrome_proxy.exe' -or $targetName -ieq 'msedge_proxy.exe') -and
            -not [string]::IsNullOrWhiteSpace($chromeAppId) -and
            -not [string]::IsNullOrWhiteSpace($iconPath) -and
            (Test-Path -LiteralPath $iconPath -PathType Leaf)) {
            $webAppDir = Split-Path -Parent $iconPath
            if ((Split-Path -Leaf $webAppDir) -ieq "_crx_$chromeAppId") {
                return [pscustomobject]@{
                    InputPath = $item.FullName
                    ResolvedExe = (Get-Item -LiteralPath $shortcutTarget).FullName
                    Reason = "Chrome/PWA shortcut (--app-id=$chromeAppId)"
                    ShortcutTarget = $shortcutTarget
                    AppKind = 'chrome-pwa'
                    BackupRoot = Join-Path $webAppDir 'AppIconChanger_Backups'
                    PwaAppId = $chromeAppId
                    PwaIconSource = (Get-Item -LiteralPath $iconPath).FullName
                    PwaMd5File = "$iconPath.md5"
                    SquirrelLauncher = '<none>'
                    SquirrelIconSource = '<none>'
                    StorePackageFullName = '<none>'
                    StoreInstallLocation = '<none>'
                    StoreManifest = '<none>'
                }
            }
        }

        $processStartExe = Get-SquirrelProcessStartFromArguments -Arguments $shortcutArguments
        if ($targetName -ieq 'Update.exe' -and
            -not [string]::IsNullOrWhiteSpace($processStartExe) -and
            [System.IO.Path]::GetExtension($processStartExe).ToLowerInvariant() -eq '.exe') {
            $squirrelRoot = Split-Path -Parent $shortcutTarget
            $squirrelExe = Get-LatestSquirrelExeForDiagnostics -RootDirectory $squirrelRoot -ProcessExeName $processStartExe -WorkingDirectory $shortcut.WorkingDirectory
            if (-not [string]::IsNullOrWhiteSpace($squirrelExe)) {
                if ([string]::IsNullOrWhiteSpace($iconPath) -or -not (Test-Path -LiteralPath $iconPath -PathType Leaf)) {
                    $fallbackIconPath = Join-Path $squirrelRoot 'app.ico'
                    if (Test-Path -LiteralPath $fallbackIconPath -PathType Leaf) {
                        $iconPath = $fallbackIconPath
                    }
                }

                return [pscustomobject]@{
                    InputPath = $item.FullName
                    ResolvedExe = $squirrelExe
                    Reason = "Squirrel/Update.exe shortcut (--processStart $processStartExe)"
                    ShortcutTarget = $shortcutTarget
                    AppKind = 'squirrel'
                    BackupRoot = Join-Path $squirrelRoot 'AppIconChanger_Backups'
                    PwaAppId = '<none>'
                    PwaIconSource = '<none>'
                    PwaMd5File = '<none>'
                    SquirrelLauncher = $shortcutTarget
                    SquirrelIconSource = if (-not [string]::IsNullOrWhiteSpace($iconPath) -and (Test-Path -LiteralPath $iconPath -PathType Leaf)) { (Get-Item -LiteralPath $iconPath).FullName } else { '<none>' }
                    StorePackageFullName = '<none>'
                    StoreInstallLocation = '<none>'
                    StoreManifest = '<none>'
                }
            }
        }

        $item = Get-Item -LiteralPath $shortcutTarget
        $extension = $item.Extension.ToLowerInvariant()
    }

    if ($extension -ne '.exe') {
        return [pscustomobject]@{
            InputPath = $clean
            ResolvedExe = '<not resolved>'
            Reason = 'not an exe or shortcut'
            ShortcutTarget = $shortcutTarget
            AppKind = 'unknown'
            BackupRoot = '<none>'
            PwaAppId = '<none>'
            PwaIconSource = '<none>'
            PwaMd5File = '<none>'
            SquirrelLauncher = '<none>'
            SquirrelIconSource = '<none>'
            StorePackageFullName = '<none>'
            StoreInstallLocation = '<none>'
            StoreManifest = '<none>'
        }
    }

    $directory = Split-Path -Parent $item.FullName
    $baseName = [System.IO.Path]::GetFileNameWithoutExtension($item.FullName)
    $appSubfolderExe = Join-Path $directory "app\$baseName.exe"
    if (Test-Path -LiteralPath $appSubfolderExe -PathType Leaf) {
        return [pscustomobject]@{
            InputPath = $clean
            ResolvedExe = (Get-Item -LiteralPath $appSubfolderExe).FullName
            Reason = 'same-name EXE inside app subfolder'
            ShortcutTarget = $shortcutTarget
            AppKind = 'standard'
            BackupRoot = Join-Path (Split-Path -Parent $appSubfolderExe) 'AppIconChanger_Backups'
            PwaAppId = '<none>'
            PwaIconSource = '<none>'
            PwaMd5File = '<none>'
            SquirrelLauncher = '<none>'
            SquirrelIconSource = '<none>'
            StorePackageFullName = '<none>'
            StoreInstallLocation = '<none>'
            StoreManifest = '<none>'
        }
    }

    return [pscustomobject]@{
        InputPath = $clean
        ResolvedExe = $item.FullName
        Reason = 'selected or shortcut target EXE'
        ShortcutTarget = $shortcutTarget
        AppKind = 'standard'
        BackupRoot = Join-Path (Split-Path -Parent $item.FullName) 'AppIconChanger_Backups'
        PwaAppId = '<none>'
        PwaIconSource = '<none>'
        PwaMd5File = '<none>'
        SquirrelLauncher = '<none>'
        SquirrelIconSource = '<none>'
        StorePackageFullName = '<none>'
        StoreInstallLocation = '<none>'
        StoreManifest = '<none>'
    }
}

function Add-DiagnosticAsset {
    param(
        [System.Collections.IList]$Results,
        [hashtable]$Seen,
        [System.IO.FileInfo]$File,
        [string]$Kind
    )

    $key = $File.FullName.ToLowerInvariant()
    if ($Seen.ContainsKey($key)) {
        return
    }
    $Seen[$key] = $true
    $Results.Add([pscustomobject]@{
        Name = $File.Name
        Path = $File.FullName
        Signature = Get-FileSignatureKind -Path $File.FullName
        Length = $File.Length
        Kind = $Kind
    }) | Out-Null
}

function Test-DiagnosticExperimentalAssetName {
    param(
        [string]$FileName,
        [ValidateSet('Shallow', 'Medium', 'Deep')]
        [string]$Depth
    )

    $extension = [System.IO.Path]::GetExtension($FileName).ToLowerInvariant()
    if ($extension -notin @('.ico', '.png')) {
        return $false
    }
    if ($Depth -eq 'Deep') {
        return $true
    }

    $name = [System.IO.Path]::GetFileNameWithoutExtension($FileName)
    return ($name -match '^(app|icon|logo|tray|window|taskbar|shortcut|smalllogo|square.*logo|storelogo)([-_\. ].*)?$')
}

function Get-StoreVisualAssetSummary {
    param([pscustomobject]$ResolvedApp)

    if ($ResolvedApp.AppKind -ne 'msix-store' -or
        [string]::IsNullOrWhiteSpace($ResolvedApp.StoreManifest) -or
        -not (Test-Path -LiteralPath $ResolvedApp.StoreManifest -PathType Leaf)) {
        return @()
    }

    [xml]$manifest = Get-Content -LiteralPath $ResolvedApp.StoreManifest -Raw
    $results = New-Object System.Collections.ArrayList
    $seen = @{}
    $attributeNames = @('Logo','SmallLogo','Square44x44Logo','Square71x71Logo','Square150x150Logo','Square310x310Logo','Wide310x150Logo','StoreLogo')
    foreach ($node in @($manifest.SelectNodes('//*[@Logo or @SmallLogo or @Square44x44Logo or @Square71x71Logo or @Square150x150Logo or @Square310x310Logo or @Wide310x150Logo or @StoreLogo]'))) {
        foreach ($attributeName in $attributeNames) {
            $attribute = $node.Attributes[$attributeName]
            if (-not $attribute -or [string]::IsNullOrWhiteSpace($attribute.Value)) { continue }
            $relative = $attribute.Value -replace '/', '\'
            $candidate = Join-Path $ResolvedApp.StoreInstallLocation $relative
            $candidateDirectory = Split-Path -Parent $candidate
            $candidateLeaf = [System.IO.Path]::GetFileNameWithoutExtension($candidate)
            $matches = @()
            if (Test-Path -LiteralPath $candidate -PathType Leaf) { $matches += Get-Item -LiteralPath $candidate }
            if ($candidateDirectory -and (Test-Path -LiteralPath $candidateDirectory -PathType Container)) {
                $matches += @(Get-ChildItem -LiteralPath $candidateDirectory -File -ErrorAction SilentlyContinue | Where-Object {
                    $_.Extension.ToLowerInvariant() -in @('.png', '.ico') -and
                    ($_.BaseName -ieq $candidateLeaf -or $_.BaseName -like "$candidateLeaf.*" -or $_.BaseName -like "$candidateLeaf-*")
                })
            }
            foreach ($file in @($matches | Sort-Object FullName -Unique)) {
                Add-DiagnosticAsset -Results $results -Seen $seen -File $file -Kind "msix-$attributeName"
            }
        }
    }

    return @($results)
}

function Get-RuntimeAssetSummary {
    param([pscustomobject]$ResolvedApp)

    $ExePath = $ResolvedApp.ResolvedExe

    if ($ResolvedApp.AppKind -eq 'msix-store') {
        return @(Get-StoreVisualAssetSummary -ResolvedApp $ResolvedApp)
    }

    if ([string]::IsNullOrWhiteSpace($ExePath) -or $ExePath -eq '<not resolved>' -or -not (Test-Path -LiteralPath $ExePath -PathType Leaf)) {
        return @()
    }

    $exeDirectory = Split-Path -Parent $ExePath
    $parentDirectory = Split-Path -Parent $exeDirectory
    $results = New-Object System.Collections.ArrayList
    $seen = @{}
    $candidates = @(
        (Join-Path $exeDirectory 'data\flutter_assets\assets\images'),
        (Join-Path $parentDirectory 'data\flutter_assets\assets\images')
    )

    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate -PathType Container) {
            foreach ($file in @(Get-ChildItem -LiteralPath $candidate -File | Where-Object {
                $_.Name -match '^icon.*\.(ico|png)$'
            } | Sort-Object Name)) {
                Add-DiagnosticAsset -Results $results -Seen $seen -File $file -Kind 'flutter'
            }
        }
    }

    foreach ($file in @(Get-ChildItem -LiteralPath $exeDirectory -File -Filter '*.ico' -ErrorAction SilentlyContinue | Sort-Object Name)) {
        Add-DiagnosticAsset -Results $results -Seen $seen -File $file -Kind 'root-ico'
    }

    if ($ExperimentalAssetScanDepth -ne 'Off') {
        $candidateRoots = @('', 'resources', 'assets', 'public', 'images', 'img', 'static', 'app', 'resources\app', 'resources\assets') | ForEach-Object {
            if ([string]::IsNullOrWhiteSpace($_)) { $exeDirectory } else { Join-Path $exeDirectory $_ }
        } | Where-Object { Test-Path -LiteralPath $_ -PathType Container } | Select-Object -Unique

        foreach ($root in $candidateRoots) {
            $files = if ($ExperimentalAssetScanDepth -eq 'Deep') {
                @(Get-ChildItem -LiteralPath $root -File -Recurse -ErrorAction SilentlyContinue | Where-Object { $_.Extension.ToLowerInvariant() -in @('.ico', '.png') })
            }
            elseif ($ExperimentalAssetScanDepth -eq 'Medium') {
                $top = @(Get-ChildItem -LiteralPath $root -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension.ToLowerInvariant() -in @('.ico', '.png') })
                $child = @(Get-ChildItem -LiteralPath $root -Directory -ErrorAction SilentlyContinue | ForEach-Object {
                    Get-ChildItem -LiteralPath $_.FullName -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension.ToLowerInvariant() -in @('.ico', '.png') }
                })
                @($top + $child)
            }
            else {
                @(Get-ChildItem -LiteralPath $root -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension.ToLowerInvariant() -in @('.ico', '.png') })
            }

            foreach ($file in @($files | Sort-Object FullName)) {
                if (Test-DiagnosticExperimentalAssetName -FileName $file.Name -Depth $ExperimentalAssetScanDepth) {
                    Add-DiagnosticAsset -Results $results -Seen $seen -File $file -Kind "experimental-$($ExperimentalAssetScanDepth.ToLowerInvariant())"
                }
            }
        }
    }

    return @($results)
}

function Get-BackupSummary {
    param([pscustomobject]$ResolvedApp)

    $ExePath = $ResolvedApp.ResolvedExe
    if ([string]::IsNullOrWhiteSpace($ExePath) -or $ExePath -eq '<not resolved>' -or -not (Test-Path -LiteralPath $ExePath -PathType Leaf)) {
        return @()
    }

    $backupRoot = if ($ResolvedApp.BackupRoot -and $ResolvedApp.BackupRoot -ne '<none>') { $ResolvedApp.BackupRoot } else { Join-Path (Split-Path -Parent $ExePath) 'AppIconChanger_Backups' }
    $exeFileName = [System.IO.Path]::GetFileName($ExePath)
    if (-not (Test-Path -LiteralPath $backupRoot -PathType Container)) {
        return @()
    }

    if ($ResolvedApp.AppKind -eq 'chrome-pwa') {
        return @(Get-ChildItem -LiteralPath $backupRoot -Directory | Sort-Object Name -Descending | ForEach-Object {
            $infoPath = Join-Path $_.FullName 'backup-info.txt'
            if (Test-Path -LiteralPath $infoPath -PathType Leaf) {
                [pscustomobject]@{
                    Name = $_.Name
                    Folder = $_.FullName
                    HasBackupExe = $false
                    HasBackupInfo = $true
                    HasRuntimeAssets = $true
                }
            }
        })
    }

    return @(Get-ChildItem -LiteralPath $backupRoot -Directory | Sort-Object Name -Descending | ForEach-Object {
        $backupExe = Join-Path $_.FullName $exeFileName
        if (Test-Path -LiteralPath $backupExe -PathType Leaf) {
            [pscustomobject]@{
                Name = $_.Name
                Folder = $_.FullName
                HasBackupExe = $true
                HasBackupInfo = (Test-Path -LiteralPath (Join-Path $_.FullName 'backup-info.txt') -PathType Leaf)
                HasRuntimeAssets = (Test-Path -LiteralPath (Join-Path $_.FullName 'runtime-assets-info.txt') -PathType Leaf)
            }
        }
    })
}

if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $desktop = [Environment]::GetFolderPath('Desktop')
    if ([string]::IsNullOrWhiteSpace($desktop)) { $desktop = $ScriptRoot }
    $OutputPath = Join-Path $desktop ("AppIconChanger-Diagnostics-{0}.txt" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))
}

$ApplicationPath = Normalize-UserPath $ApplicationPath
$ImagePath = Normalize-UserPath $ImagePath
$resolved = Resolve-AppPathForDiagnostics -Path $ApplicationPath
$runtimeAssets = @(Get-RuntimeAssetSummary -ResolvedApp $resolved)
$backups = @(Get-BackupSummary -ResolvedApp $resolved)
$logText = if ($LogPath -and (Test-Path -LiteralPath $LogPath -PathType Leaf)) { Get-Content -LiteralPath $LogPath -Raw } else { '<none>' }
$unifiedDetection = '<not available>'
$patchScript = Join-Path $ScriptRoot 'Patch-Exe-Icon.ps1'
if (-not [string]::IsNullOrWhiteSpace($ApplicationPath) -and (Test-Path -LiteralPath $patchScript -PathType Leaf)) {
    $detectArgs = New-Object System.Collections.Generic.List[string]
    $detectArgs.Add('-NoProfile')
    $detectArgs.Add('-ExecutionPolicy')
    $detectArgs.Add('Bypass')
    $detectArgs.Add('-File')
    $detectArgs.Add($patchScript)
    $detectArgs.Add($ApplicationPath)
    $detectArgs.Add('-NoDialogs')
    $detectArgs.Add('-DetectOnly')
    $detectArgs.Add('-ExperimentalAssetScanDepth')
    $detectArgs.Add($ExperimentalAssetScanDepth)
    if ($ExperimentalStoreApps) {
        $detectArgs.Add('-ExperimentalStoreApps')
    }

    try {
        $unifiedDetection = (& powershell.exe @($detectArgs.ToArray()) 2>&1 | Out-String).Trim()
    }
    catch {
        $unifiedDetection = "Detection failed: $($_.Exception.Message)"
    }
}

$lines = New-Object System.Collections.Generic.List[string]
$lines.Add('AppIconChanger Diagnostics')
$lines.Add('==========================')
$lines.Add("Created: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')")
$lines.Add("Windows: $([Environment]::OSVersion.VersionString)")
$lines.Add("PowerShell: $($PSVersionTable.PSVersion)")
$lines.Add("PowerShell path: $((Get-Process -Id $PID).Path)")
$lines.Add("Is admin: $(Test-IsAdmin)")
$lines.Add("Tool root: $ScriptRoot")
$lines.Add("Tool version: $ToolVersion")
$lines.Add("Experimental asset scan depth: $ExperimentalAssetScanDepth")
$lines.Add("Experimental Store/MSIX enabled: $ExperimentalStoreApps")
$lines.Add('')
$lines.Add('Input')
$lines.Add('-----')
$lines.Add("Application path: $ApplicationPath")
$lines.Add("Image path: $ImagePath")
$lines.Add("Image signature: $(Get-FileSignatureKind -Path $ImagePath)")
$lines.Add('')
$lines.Add('Resolved App')
$lines.Add('------------')
$lines.Add("Shortcut target: $($resolved.ShortcutTarget)")
$lines.Add("Resolved EXE: $($resolved.ResolvedExe)")
$lines.Add("Reason: $($resolved.Reason)")
$lines.Add("App type: $($resolved.AppKind)")
$lines.Add("Backup root: $($resolved.BackupRoot)")
if ($resolved.AppKind -eq 'chrome-pwa') {
    $lines.Add("Chrome/PWA app id: $($resolved.PwaAppId)")
    $lines.Add("Chrome/PWA icon source: $($resolved.PwaIconSource)")
    $lines.Add("Chrome/PWA md5 file: $($resolved.PwaMd5File)")
}
if ($resolved.AppKind -eq 'squirrel') {
    $lines.Add("Squirrel launcher EXE: $($resolved.SquirrelLauncher)")
    $lines.Add("Squirrel icon source: $($resolved.SquirrelIconSource)")
}
if ($resolved.AppKind -eq 'msix-store') {
    $lines.Add("Store package full name: $($resolved.StorePackageFullName)")
    $lines.Add("Store install location: $($resolved.StoreInstallLocation)")
    $lines.Add("Store manifest: $($resolved.StoreManifest)")
}
$lines.Add("EXE signature: $(Get-FileSignatureKind -Path $resolved.ResolvedExe)")
$risk = switch ($resolved.AppKind) {
    'msix-store' { 'extreme experimental' }
    { $_ -eq 'chrome-pwa' -or $_ -eq 'squirrel' } { 'medium; app updates may overwrite icons' }
    default {
        if ($ExperimentalAssetScanDepth -eq 'Deep') { 'high; deep asset scan' }
        elseif ($ExperimentalAssetScanDepth -eq 'Medium') { 'medium; experimental asset scan' }
        else { 'normal' }
    }
}
$lines.Add("Risk level: $risk")
$lines.Add('')
$lines.Add('Unified Detection')
$lines.Add('-----------------')
if ([string]::IsNullOrWhiteSpace($unifiedDetection)) {
    $lines.Add('<none>')
}
else {
    $lines.AddRange([string[]]($unifiedDetection -split "`r?`n"))
}
$lines.Add('')
$lines.Add('Runtime Assets')
$lines.Add('--------------')
if ($runtimeAssets.Count -eq 0) {
    $lines.Add('<none>')
}
else {
    foreach ($asset in $runtimeAssets) {
        $lines.Add("$($asset.Name) | kind=$($asset.Kind) | $($asset.Signature) | $($asset.Length) | $($asset.Path)")
    }
}
$lines.Add('')
$lines.Add('Backups')
$lines.Add('-------')
if ($backups.Count -eq 0) {
    $lines.Add('<none>')
}
else {
    foreach ($backup in $backups) {
        $lines.Add("$($backup.Name) | runtime=$($backup.HasRuntimeAssets) | info=$($backup.HasBackupInfo) | $($backup.Folder)")
    }
}
$lines.Add('')
$lines.Add('GUI Log')
$lines.Add('-------')
$lines.Add($logText.TrimEnd())

$parent = Split-Path -Parent $OutputPath
if ($parent) { New-Item -ItemType Directory -Force -Path $parent | Out-Null }
$lines | Set-Content -LiteralPath $OutputPath -Encoding UTF8
Write-Host $OutputPath
