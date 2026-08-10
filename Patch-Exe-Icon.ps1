param(
    [Parameter(Position = 0)]
    [string]$ExePath,

    [Parameter(Position = 1)]
    [string]$ImagePath,

    [string]$OutputIconPath,

    [switch]$NoDialogs,

    [switch]$Force,

    [switch]$RestoreLatest,

    [string]$RestoreBackupPath,

    [switch]$PatchRuntimeAssets,

    [ValidateSet('Off', 'Shallow', 'Medium', 'Deep')]
    [string]$ExperimentalAssetScanDepth = 'Off',

    [switch]$ExperimentalStoreApps,

    [switch]$NoRefresh,

    [switch]$PlanOnly,

    [switch]$ListBackups,

    [ValidateSet('all', 'exe', 'shortcut-only', 'pwa', 'squirrel', 'msix', 'runtime')]
    [string]$BackupType = 'all',

    [switch]$PreviewCleanup,

    [switch]$CleanupBackups,

    [int]$KeepBackups = 10,

    [switch]$DetectOnly
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$ScriptRoot = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$IconStoreOverride = $env:APPICONCHANGER_ICON_STORE
if ([string]::IsNullOrWhiteSpace($IconStoreOverride)) {
    $LocalAppData = [Environment]::GetFolderPath('LocalApplicationData')
    if ([string]::IsNullOrWhiteSpace($LocalAppData)) {
        $LocalAppData = $ScriptRoot
    }
    $IconStore = Join-Path $LocalAppData 'AppIconChanger\Icons'
}
else {
    $IconStore = [System.IO.Path]::GetFullPath($IconStoreOverride)
    $LocalAppData = Split-Path -Parent $IconStore
}
New-Item -ItemType Directory -Force -Path $IconStore | Out-Null

function Write-Info {
    param([string]$Message)
    Write-Host "[INFO] $Message" -ForegroundColor Cyan
}

function Write-Ok {
    param([string]$Message)
    Write-Host "[OK] $Message" -ForegroundColor Green
}

function Write-Bad {
    param([string]$Message)
    Write-Host "[ERROR] $Message" -ForegroundColor Red
}

function Select-ExistingFile {
    param(
        [string]$Title,
        [string]$Filter,
        [string]$InitialDirectory
    )

    Add-Type -AssemblyName System.Windows.Forms | Out-Null

    $dialog = New-Object System.Windows.Forms.OpenFileDialog
    $dialog.Title = $Title
    $dialog.Filter = $Filter
    $dialog.CheckFileExists = $true
    $dialog.Multiselect = $false
    if ($InitialDirectory -and (Test-Path -LiteralPath $InitialDirectory)) {
        $dialog.InitialDirectory = $InitialDirectory
    }

    $result = $dialog.ShowDialog()
    if ($result -ne [System.Windows.Forms.DialogResult]::OK) {
        throw 'No file selected.'
    }

    return $dialog.FileName
}

function Resolve-FilePath {
    param(
        [string]$Path,
        [string]$Label
    )

    if ($null -ne $Path) {
        $Path = $Path.Trim()
        if (($Path.StartsWith('"') -and $Path.EndsWith('"')) -or ($Path.StartsWith("'") -and $Path.EndsWith("'"))) {
            $Path = $Path.Substring(1, $Path.Length - 2).Trim()
        }
    }

    if ([string]::IsNullOrWhiteSpace($Path)) {
        throw "$Label path is empty."
    }

    $item = Get-Item -LiteralPath $Path -ErrorAction Stop
    if ($item.PSIsContainer) {
        throw "$Label must be a file, not a folder: $Path"
    }

    return $item.FullName
}

function Add-ExecutableCandidate {
    param(
        [System.Collections.ArrayList]$Candidates,
        [string]$Path,
        [int]$Score,
        [string]$Reason
    )

    if ([string]::IsNullOrWhiteSpace($Path)) {
        return
    }

    $expanded = [Environment]::ExpandEnvironmentVariables($Path)
    if (-not (Test-Path -LiteralPath $expanded -PathType Leaf)) {
        return
    }

    $item = Get-Item -LiteralPath $expanded -ErrorAction SilentlyContinue
    if (-not $item -or $item.Extension.ToLowerInvariant() -ne '.exe') {
        return
    }

    $fullPath = $item.FullName
    $existing = $Candidates | Where-Object { $_.Path -ieq $fullPath } | Select-Object -First 1
    if ($existing) {
        if ($Score -gt $existing.Score) {
            $existing.Score = $Score
        }
        if ($existing.Reason -notlike "*$Reason*") {
            $existing.Reason = "$($existing.Reason); $Reason"
        }
        return
    }

    [void]$Candidates.Add([pscustomobject]@{
        Path = $fullPath
        Score = $Score
        Reason = $Reason
    })
}

function Add-RelatedProcessCandidates {
    param(
        [System.Collections.ArrayList]$Candidates,
        [string]$RootDirectory,
        [string]$ExpectedBaseName
    )

    if ([string]::IsNullOrWhiteSpace($RootDirectory) -or -not (Test-Path -LiteralPath $RootDirectory -PathType Container)) {
        return
    }

    $root = (Get-Item -LiteralPath $RootDirectory).FullName.TrimEnd('\')
    $expected = if ($ExpectedBaseName) { $ExpectedBaseName.ToLowerInvariant() } else { '' }

    Get-Process -ErrorAction SilentlyContinue | ForEach-Object {
        $path = $null
        try {
            $path = $_.Path
        }
        catch {
            $path = $null
        }

        if ([string]::IsNullOrWhiteSpace($path)) {
            return
        }

        $full = $null
        try {
            $full = (Get-Item -LiteralPath $path -ErrorAction Stop).FullName
        }
        catch {
            return
        }

        if (-not $full.StartsWith($root, [System.StringComparison]::OrdinalIgnoreCase)) {
            return
        }

        $base = [System.IO.Path]::GetFileNameWithoutExtension($full).ToLowerInvariant()
        $parentName = Split-Path -Leaf (Split-Path -Parent $full)
        $score = 40
        $reasonParts = New-Object System.Collections.Generic.List[string]
        $reasonParts.Add('running process under app folder')

        if ($expected -and $base -eq $expected) {
            $score += 55
            $reasonParts.Add('process name matches shortcut target')
        }
        elseif ($expected -and $base -like "*$expected*") {
            $score += 25
            $reasonParts.Add('process name contains shortcut target name')
        }

        if ($parentName -ieq 'app') {
            $score += 20
            $reasonParts.Add('inside app subfolder')
        }

        if (-not [string]::IsNullOrWhiteSpace($_.MainWindowTitle)) {
            $score += 10
            $reasonParts.Add('has visible window')
        }

        if ($base -match '(crashpad|unins|uninstall|update|helper|service|core)$') {
            $score -= 60
            $reasonParts.Add('looks like helper process')
        }

        Add-ExecutableCandidate -Candidates $Candidates -Path $full -Score $score -Reason ($reasonParts -join ', ')
    }
}

function Get-IconPathFromLocation {
    param([string]$IconLocation)

    if ([string]::IsNullOrWhiteSpace($IconLocation)) {
        return $null
    }

    $clean = $IconLocation.Trim()
    if ($clean -match '^(.*),-?\d+$') {
        $clean = $matches[1]
    }

    return [Environment]::ExpandEnvironmentVariables($clean.Trim().Trim('"'))
}

function Get-ShortcutChromePwaInfo {
    param([string]$ShortcutPath)

    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($ShortcutPath)
    $targetPath = [Environment]::ExpandEnvironmentVariables($shortcut.TargetPath)
    if ([string]::IsNullOrWhiteSpace($targetPath)) {
        return $null
    }

    $targetName = [System.IO.Path]::GetFileName($targetPath)
    if ($targetName -notin @('chrome_proxy.exe', 'msedge_proxy.exe')) {
        return $null
    }

    $appId = $null
    if ($shortcut.Arguments -match '(?:^|\s)--app-id=([^\s"]+)') {
        $appId = $matches[1]
    }
    elseif ($shortcut.Arguments -match '(?:^|\s)--app-id\s+"?([^"\s]+)"?') {
        $appId = $matches[1]
    }

    if ([string]::IsNullOrWhiteSpace($appId)) {
        return $null
    }

    $iconPath = Get-IconPathFromLocation -IconLocation $shortcut.IconLocation
    if ([string]::IsNullOrWhiteSpace($iconPath) -or -not (Test-Path -LiteralPath $iconPath -PathType Leaf)) {
        return $null
    }

    $webAppDir = Split-Path -Parent $iconPath
    if ((Split-Path -Leaf $webAppDir) -ine "_crx_$appId") {
        return $null
    }

    return [pscustomobject]@{
        AppId = $appId
        WebAppDir = $webAppDir
        IconPath = (Get-Item -LiteralPath $iconPath).FullName
        Md5Path = "$iconPath.md5"
        InternalShortcutPath = Join-Path $webAppDir ([System.IO.Path]::GetFileName($ShortcutPath))
        TargetPath = $targetPath
        Arguments = $shortcut.Arguments
    }
}

function Get-SquirrelProcessStartExeName {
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

function Get-LatestSquirrelAppExe {
    param(
        [string]$RootDirectory,
        [string]$ProcessExeName,
        [string]$WorkingDirectory
    )

    $appFolders = @(Get-ChildItem -LiteralPath $RootDirectory -Directory -Filter 'app-*' -ErrorAction SilentlyContinue | Sort-Object Name -Descending)
    foreach ($folder in $appFolders) {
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

function Get-ShortcutSquirrelInfo {
    param([string]$ShortcutPath)

    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($ShortcutPath)
    $targetPath = [Environment]::ExpandEnvironmentVariables($shortcut.TargetPath)
    if ([string]::IsNullOrWhiteSpace($targetPath)) {
        return $null
    }

    $targetName = [System.IO.Path]::GetFileName($targetPath)
    if ($targetName -ine 'Update.exe') {
        return $null
    }

    $processExeName = Get-SquirrelProcessStartExeName -Arguments $shortcut.Arguments
    if ([string]::IsNullOrWhiteSpace($processExeName) -or
        [System.IO.Path]::GetExtension($processExeName).ToLowerInvariant() -ne '.exe') {
        return $null
    }

    $rootDirectory = Split-Path -Parent $targetPath
    $processExePath = Get-LatestSquirrelAppExe -RootDirectory $rootDirectory -ProcessExeName $processExeName -WorkingDirectory $shortcut.WorkingDirectory
    if ([string]::IsNullOrWhiteSpace($processExePath)) {
        return $null
    }

    $iconPath = Get-IconPathFromLocation -IconLocation $shortcut.IconLocation
    if ([string]::IsNullOrWhiteSpace($iconPath) -or -not (Test-Path -LiteralPath $iconPath -PathType Leaf)) {
        $fallbackIconPath = Join-Path $rootDirectory 'app.ico'
        if (Test-Path -LiteralPath $fallbackIconPath -PathType Leaf) {
            $iconPath = $fallbackIconPath
        }
    }

    return [pscustomobject]@{
        RootDirectory = (Get-Item -LiteralPath $rootDirectory).FullName
        UpdateExePath = (Get-Item -LiteralPath $targetPath).FullName
        ProcessExeName = $processExeName
        ProcessExePath = $processExePath
        WorkingDirectory = $shortcut.WorkingDirectory
        IconPath = if (-not [string]::IsNullOrWhiteSpace($iconPath) -and (Test-Path -LiteralPath $iconPath -PathType Leaf)) { (Get-Item -LiteralPath $iconPath).FullName } else { $null }
        Arguments = $shortcut.Arguments
    }
}

function Resolve-StoreAppInfo {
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
        PackageName = $package.Name
        PackageFamilyName = $package.PackageFamilyName
        PackageFullName = $package.PackageFullName
        InstallLocation = (Get-Item -LiteralPath $package.InstallLocation).FullName
        ManifestPath = Join-Path $package.InstallLocation 'AppxManifest.xml'
    }
}

function Get-StoreVisualAssetTargets {
    param([pscustomobject]$StoreInfo)

    if (-not $StoreInfo -or -not (Test-Path -LiteralPath $StoreInfo.ManifestPath -PathType Leaf)) {
        return @()
    }

    [xml]$manifest = Get-Content -LiteralPath $StoreInfo.ManifestPath -Raw
    $installLocation = $StoreInfo.InstallLocation
    $targets = New-Object System.Collections.ArrayList
    $seen = @{}

    $attributeNames = @(
        'Logo',
        'SmallLogo',
        'Square44x44Logo',
        'Square71x71Logo',
        'Square150x150Logo',
        'Square310x310Logo',
        'Wide310x150Logo',
        'StoreLogo'
    )

    foreach ($node in @($manifest.SelectNodes('//*[@Logo or @SmallLogo or @Square44x44Logo or @Square71x71Logo or @Square150x150Logo or @Square310x310Logo or @Wide310x150Logo or @StoreLogo]'))) {
        foreach ($attributeName in $attributeNames) {
            $attribute = $node.Attributes[$attributeName]
            if (-not $attribute -or [string]::IsNullOrWhiteSpace($attribute.Value)) {
                continue
            }

            $relative = $attribute.Value -replace '/', '\'
            $candidate = Join-Path $installLocation $relative
            $candidateDirectory = Split-Path -Parent $candidate
            $candidateLeaf = [System.IO.Path]::GetFileNameWithoutExtension($candidate)
            $candidateExtension = [System.IO.Path]::GetExtension($candidate).ToLowerInvariant()

            $matchingFiles = @()
            if (Test-Path -LiteralPath $candidate -PathType Leaf) {
                $matchingFiles += Get-Item -LiteralPath $candidate
            }
            if ($candidateDirectory -and (Test-Path -LiteralPath $candidateDirectory -PathType Container)) {
                $matchingFiles += @(Get-ChildItem -LiteralPath $candidateDirectory -File -ErrorAction SilentlyContinue | Where-Object {
                    $_.Extension.ToLowerInvariant() -in @('.png', '.ico') -and
                    ($_.BaseName -ieq $candidateLeaf -or $_.BaseName -like "$candidateLeaf.*" -or $_.BaseName -like "$candidateLeaf-*")
                })
            }

            foreach ($file in @($matchingFiles | Sort-Object FullName -Unique)) {
                $key = $file.FullName.ToLowerInvariant()
                if ($seen.ContainsKey($key)) {
                    continue
                }
                $seen[$key] = $true
                [void]$targets.Add([pscustomobject]@{
                    FullName = $file.FullName
                    Name = $file.Name
                    Extension = $file.Extension.ToLowerInvariant()
                    Root = $installLocation
                    RelativePath = Get-RelativePathForBackup -BasePath $installLocation -Path $file.FullName
                    Kind = "msix-$attributeName"
                })
            }
        }
    }

    return @($targets)
}

function Patch-StoreVisualAssets {
    param(
        [pscustomobject]$ResolvedApp,
        [string]$IconPath,
        [string]$BackupFolder
    )

    $storeInfo = $ResolvedApp.StoreAppInfo
    $targets = @(Get-StoreVisualAssetTargets -StoreInfo $storeInfo)
    if ($targets.Count -eq 0) {
        throw 'No MSIX/UWP visual asset icon files were found from AppxManifest.xml.'
    }

    $assetBackupFolder = Join-Path $BackupFolder 'store-assets'
    New-Item -ItemType Directory -Force -Path $assetBackupFolder | Out-Null
    $temporaryFolder = Join-Path ([System.IO.Path]::GetTempPath()) ("AppIconChanger-StoreAssets-" + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force -Path $temporaryFolder | Out-Null

    try {
        foreach ($target in $targets) {
            $backupPath = Join-Path $assetBackupFolder $target.RelativePath
            $backupParent = Split-Path -Parent $backupPath
            if ($backupParent) {
                New-Item -ItemType Directory -Force -Path $backupParent | Out-Null
            }
            Copy-Item -LiteralPath $target.FullName -Destination $backupPath -Force
        }

        $patchedNames = New-Object System.Collections.Generic.List[string]
        foreach ($target in $targets) {
            if ($target.Extension -eq '.ico') {
                Copy-FileRobust -SourcePath $IconPath -DestinationPath $target.FullName
            }
            elseif ($target.Extension -eq '.png') {
                $dimensions = Get-ImageDimensions -Path $target.FullName
                $temporaryPng = Join-Path $temporaryFolder $target.Name
                Save-PngFromIcon -IconPath $IconPath -DestinationPath $temporaryPng -Width $dimensions.Width -Height $dimensions.Height
                Copy-FileRobust -SourcePath $temporaryPng -DestinationPath $target.FullName
            }
            $patchedNames.Add($target.RelativePath)
        }

        @(
            'AppIconChanger MSIX/UWP visual asset backup'
            "Asset root: $($storeInfo.InstallLocation)"
            "Package full name: $($storeInfo.PackageFullName)"
            "App id: $($storeInfo.AppId)"
            "Icon file: $IconPath"
            "Files: $($patchedNames -join ', ')"
            @($targets | ForEach-Object { "Target: $($_.RelativePath) => $($_.FullName)" })
        ) | Set-Content -LiteralPath (Join-Path $BackupFolder 'store-assets-info.txt') -Encoding UTF8

        Write-Ok "MSIX/UWP visual assets patched: $($patchedNames -join ', ')"
        return [pscustomobject]@{
            AssetDirectory = $storeInfo.InstallLocation
            BackupFolder = $assetBackupFolder
            Files = @($patchedNames)
        }
    }
    finally {
        if (Test-Path -LiteralPath $temporaryFolder -PathType Container) {
            Remove-Item -LiteralPath $temporaryFolder -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

function Test-ResolvedAppKind {
    param(
        [pscustomobject]$ResolvedApp,
        [string]$Kind
    )

    return ($ResolvedApp -and $ResolvedApp.PSObject.Properties['AppKind'] -and $ResolvedApp.AppKind -eq $Kind)
}

function Test-PathUnderDirectory {
    param(
        [string]$Path,
        [string]$Directory
    )

    if ([string]::IsNullOrWhiteSpace($Path) -or [string]::IsNullOrWhiteSpace($Directory)) {
        return $false
    }

    try {
        $fullPath = [System.IO.Path]::GetFullPath($Path)
        $fullDirectory = [System.IO.Path]::GetFullPath($Directory).TrimEnd('\') + '\'
        return $fullPath.StartsWith($fullDirectory, [System.StringComparison]::OrdinalIgnoreCase)
    }
    catch {
        return $false
    }
}

function Test-WindowsSystemHostExecutable {
    param([string]$Path)

    if ([string]::IsNullOrWhiteSpace($Path)) {
        return $false
    }

    $fileName = [System.IO.Path]::GetFileName($Path)
    $hostNames = @(
        'wsl.exe',
        'cmd.exe',
        'powershell.exe',
        'pwsh.exe',
        'conhost.exe',
        'rundll32.exe',
        'regsvr32.exe',
        'mshta.exe',
        'wscript.exe',
        'cscript.exe',
        'explorer.exe'
    )
    if ($fileName -notin $hostNames) {
        return $false
    }

    $windowsRoot = $env:windir
    if ([string]::IsNullOrWhiteSpace($windowsRoot)) {
        $windowsRoot = [Environment]::GetFolderPath('Windows')
    }

    return (Test-PathUnderDirectory -Path $Path -Directory $windowsRoot)
}

function Get-ResolvedBackupRoot {
    param([pscustomobject]$ResolvedApp)

    if ($ResolvedApp -and $ResolvedApp.PSObject.Properties['BackupRoot'] -and
        -not [string]::IsNullOrWhiteSpace($ResolvedApp.BackupRoot)) {
        return $ResolvedApp.BackupRoot
    }

    return (Join-Path (Split-Path -Parent $ResolvedApp.ExePath) 'AppIconChanger_Backups')
}

function Get-ShortcutEvidence {
    param([string]$Path)

    if ([string]::IsNullOrWhiteSpace($Path) -or
        [System.IO.Path]::GetExtension($Path).ToLowerInvariant() -ne '.lnk' -or
        -not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        return $null
    }

    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($Path)
    return [pscustomobject]@{
        TargetPath = [Environment]::ExpandEnvironmentVariables($shortcut.TargetPath)
        Arguments = $shortcut.Arguments
        WorkingDirectory = $shortcut.WorkingDirectory
        IconLocation = $shortcut.IconLocation
    }
}

function Get-ResolvedExecutionKind {
    param([pscustomobject]$ResolvedApp)

    if ($ResolvedApp -and $ResolvedApp.PSObject.Properties['AppKind'] -and
        -not [string]::IsNullOrWhiteSpace($ResolvedApp.AppKind)) {
        return $ResolvedApp.AppKind
    }

    if ($ResolvedApp -and [System.IO.Path]::GetExtension($ResolvedApp.InputPath).ToLowerInvariant() -eq '.lnk') {
        return 'standard-lnk'
    }

    return 'standard-exe'
}

function Get-AppMechanismCatalogEntry {
    param([string]$AppKind)

    switch ($AppKind) {
        'standard-lnk' {
            return [pscustomobject]@{
                Schema = 'appiconchanger.mechanism-catalog.v1'
                RuleId = 'standard-lnk'
                Label = '普通快捷方式 / Standard shortcut'
                Recognition = '.lnk points to an ordinary executable.'
                StableStrategy = @('shortcut-icon', 'refresh-cache')
                DisabledReason = '<none>'
                RollbackStrategy = 'Restore the shortcut IconLocation from backup-info.txt.'
                UpdateRisk = 'low'
            }
        }
        'standard-exe' {
            return [pscustomobject]@{
                Schema = 'appiconchanger.mechanism-catalog.v1'
                RuleId = 'standard-exe'
                Label = '标准 EXE / Standard EXE'
                Recognition = 'The user selected an ordinary executable.'
                StableStrategy = @('exe-resource', 'refresh-cache')
                DisabledReason = '<none>'
                RollbackStrategy = 'Restore the backed-up EXE file and then refresh icon cache.'
                UpdateRisk = 'medium; app updates can overwrite the patched EXE.'
            }
        }
        'flutter' {
            return [pscustomobject]@{
                Schema = 'appiconchanger.mechanism-catalog.v1'
                RuleId = 'flutter'
                Label = 'Flutter 应用 / Flutter app'
                Recognition = 'Runtime icon assets were found under data\flutter_assets\assets\images.'
                StableStrategy = @('shortcut-icon', 'exe-resource', 'runtime-assets', 'refresh-cache')
                DisabledReason = '<none>'
                RollbackStrategy = 'Restore EXE, shortcut IconLocation, and backed-up Flutter icon assets.'
                UpdateRisk = 'medium; app updates can recreate flutter_assets.'
            }
        }
        'generic-assets' {
            return [pscustomobject]@{
                Schema = 'appiconchanger.mechanism-catalog.v1'
                RuleId = 'generic-assets'
                Label = '通用图标资产 / Generic icon assets'
                Recognition = 'Icon-like files such as app.ico, icon.ico, logo*.png, tray*.ico, or window*.png were found near the EXE.'
                StableStrategy = @('shortcut-icon', 'exe-resource', 'runtime-assets', 'refresh-cache')
                DisabledReason = 'Only whitelist icon-like assets are eligible; normal business images must not be modified.'
                RollbackStrategy = 'Restore EXE, shortcut IconLocation, and each backed-up runtime asset listed in backup-info.txt.'
                UpdateRisk = 'medium; app updates can overwrite local assets.'
            }
        }
        'squirrel' {
            return [pscustomobject]@{
                Schema = 'appiconchanger.mechanism-catalog.v1'
                RuleId = 'squirrel'
                Label = 'Squirrel / Update.exe 应用'
                Recognition = '.lnk points to Update.exe with --processStart and the real app EXE lives in an app-* version folder.'
                StableStrategy = @('exe-resource', 'shortcut-icon-source', 'runtime-assets', 'refresh-cache')
                DisabledReason = 'The launcher Update.exe is not the visual target and should not be patched as the app EXE.'
                RollbackStrategy = 'Restore the real app-* EXE, root app.ico/icon source, shortcut IconLocation, and backed-up runtime assets.'
                UpdateRisk = 'high; Squirrel updates can create a new app-* folder and replace icons.'
            }
        }
        { $_ -eq 'chrome-pwa' -or $_ -eq 'edge-pwa' } {
            return [pscustomobject]@{
                Schema = 'appiconchanger.mechanism-catalog.v1'
                RuleId = $AppKind
                Label = 'Chrome / Edge PWA'
                Recognition = 'Shortcut uses a browser proxy with an app id / _crx_ Web Applications icon source.'
                StableStrategy = @('pwa-icon-source', 'shortcut-icon', 'refresh-cache')
                DisabledReason = 'Browser host EXE is shared and must not be patched.'
                RollbackStrategy = 'Restore the Web Applications source icon, .ico.md5, internal shortcut, and desktop shortcut IconLocation.'
                UpdateRisk = 'high; browser or PWA manifest refresh can regenerate icons.'
            }
        }
        { $_ -eq 'system-launcher' -or $_ -eq 'wsl-ollama' } {
            return [pscustomobject]@{
                Schema = 'appiconchanger.mechanism-catalog.v1'
                RuleId = $AppKind
                Label = '系统启动器快捷方式 / System launcher shortcut'
                Recognition = 'Shortcut launches through a shared system host such as wsl.exe, cmd.exe, powershell.exe, explorer.exe, or Ollama through WSL.'
                StableStrategy = @('shortcut-icon', 'refresh-cache')
                DisabledReason = 'Shared system EXE, runtime assets, and C:\Windows writes are disabled.'
                RollbackStrategy = 'Shortcut-only rollback restores IconLocation; system EXE backups are ignored or migrated safely.'
                UpdateRisk = 'low for shortcut icon; taskbar may still follow the host process/AppUserModelID.'
            }
        }
        'protected-system-exe' {
            return [pscustomobject]@{
                Schema = 'appiconchanger.mechanism-catalog.v1'
                RuleId = 'protected-system-exe'
                Label = '受保护系统 EXE / Protected system EXE'
                Recognition = 'The selected EXE is under Windows/system host locations.'
                StableStrategy = @('diagnose-only')
                DisabledReason = 'System EXE writes are blocked to avoid modifying shared Windows components.'
                RollbackStrategy = 'No EXE rollback is attempted; use the original shortcut if available.'
                UpdateRisk = 'not supported'
            }
        }
        'msix-store' {
            return [pscustomobject]@{
                Schema = 'appiconchanger.mechanism-catalog.v1'
                RuleId = 'msix-store'
                Label = 'MSIX / UWP / Store 应用'
                Recognition = 'Package identity or AppxManifest.xml visual assets were resolved.'
                StableStrategy = @('diagnose-only', 'msix-visual-assets-experimental')
                DisabledReason = 'Normal EXE patching is disabled; package integrity, permissions, and updates can reject changes.'
                RollbackStrategy = 'Restore backed-up VisualAssets files only when an experimental store backup exists.'
                UpdateRisk = 'extreme; package repair or Store updates can undo changes.'
            }
        }
        default {
            return [pscustomobject]@{
                Schema = 'appiconchanger.mechanism-catalog.v1'
                RuleId = 'unknown'
                Label = '未知机制 / Unknown mechanism'
                Recognition = 'No specific mechanism rule matched.'
                StableStrategy = @('shortcut-icon', 'refresh-cache')
                DisabledReason = 'Enhanced changes are not recommended until a fixture proves the mechanism.'
                RollbackStrategy = 'Prefer shortcut-only backup and avoid broad EXE/runtime modifications.'
                UpdateRisk = 'unknown'
            }
        }
    }
}

function Get-AppDetectionProfile {
    param(
        [pscustomobject]$ResolvedApp,
        [ValidateSet('Off', 'Shallow', 'Medium', 'Deep')]
        [string]$ExperimentalDepth = 'Off'
    )

    $executionKind = Get-ResolvedExecutionKind -ResolvedApp $ResolvedApp
    $displayKind = $executionKind
    $confidence = 'high'
    $riskLevel = 'normal'
    $recommended = New-Object System.Collections.Generic.List[string]
    $disabled = New-Object System.Collections.Generic.List[string]
    $evidence = New-Object System.Collections.Generic.List[string]

    $shortcut = Get-ShortcutEvidence -Path $ResolvedApp.InputPath
    $assetTargets = @()
    if ($executionKind -eq 'msix-store') {
        $assetTargets = @(Get-StoreVisualAssetTargets -StoreInfo $ResolvedApp.StoreAppInfo)
    }
    elseif ($executionKind -notin @('chrome-pwa', 'system-launcher', 'protected-system-exe')) {
        $assetTargets = @(Get-RuntimeAssetIconTargetsForExe -ExePath $ResolvedApp.ExePath -ExperimentalDepth $ExperimentalDepth)
    }

    if ($null -eq $assetTargets) {
        $assetTargets = @()
    }
    else {
        $assetTargets = @($assetTargets)
    }

    if ($shortcut) {
        $evidence.Add("Shortcut target: $($shortcut.TargetPath)")
        $evidence.Add("Shortcut arguments: $(if ([string]::IsNullOrWhiteSpace($shortcut.Arguments)) { '<none>' } else { $shortcut.Arguments })")
        $evidence.Add("Shortcut working directory: $(if ([string]::IsNullOrWhiteSpace($shortcut.WorkingDirectory)) { '<none>' } else { $shortcut.WorkingDirectory })")
        $evidence.Add("Shortcut IconLocation: $(if ([string]::IsNullOrWhiteSpace($shortcut.IconLocation)) { '<none>' } else { $shortcut.IconLocation })")
    }
    $evidence.Add("Resolved path: $($ResolvedApp.ExePath)")
    $evidence.Add("Detection reason: $($ResolvedApp.Reason)")

    if ($executionKind -eq 'system-launcher' -and $shortcut -and
        [System.IO.Path]::GetFileName($shortcut.TargetPath) -ieq 'wsl.exe' -and
        $shortcut.Arguments -match '(?i)\bollama\s+launch\b') {
        $displayKind = 'wsl-ollama'
    }
    elseif ($executionKind -eq 'chrome-pwa' -and $shortcut -and
        [System.IO.Path]::GetFileName($shortcut.TargetPath) -ieq 'msedge_proxy.exe') {
        $displayKind = 'edge-pwa'
    }
    elseif ($executionKind -in @('standard-lnk', 'standard-exe')) {
        $assetKinds = @($assetTargets | ForEach-Object { $_.Kind } | Select-Object -Unique)
        $assetIconLikeCount = @($assetKinds | Where-Object { $_ -eq 'root-ico' -or $_ -like 'experimental-*' }).Length
        if ($assetKinds -contains 'flutter') {
            $displayKind = 'flutter'
            $confidence = 'medium'
        }
        elseif ($assetIconLikeCount -gt 0) {
            $displayKind = 'generic-assets'
            $confidence = 'medium'
        }
    }

    switch ($displayKind) {
        'standard-lnk' {
            $riskLevel = 'safe'
            $recommended.Add('shortcut-icon')
            $recommended.Add('refresh-cache')
        }
        'standard-exe' {
            $riskLevel = 'normal'
            $recommended.Add('exe-resource')
            $recommended.Add('refresh-cache')
        }
        'flutter' {
            $riskLevel = 'normal'
            if ($shortcut) { $recommended.Add('shortcut-icon') }
            $recommended.Add('exe-resource')
            $recommended.Add('runtime-assets')
            $recommended.Add('refresh-cache')
        }
        'generic-assets' {
            $riskLevel = if ($ExperimentalDepth -in @('Medium', 'Deep')) { 'experimental' } else { 'normal' }
            if ($shortcut) { $recommended.Add('shortcut-icon') }
            $recommended.Add('exe-resource')
            if ($assetTargets.Count -gt 0) { $recommended.Add('runtime-assets') }
            $recommended.Add('refresh-cache')
        }
        'squirrel' {
            $riskLevel = 'normal'
            $recommended.Add('exe-resource')
            $recommended.Add('shortcut-icon-source')
            if ($assetTargets.Count -gt 0) { $recommended.Add('runtime-assets') }
            $recommended.Add('refresh-cache')
        }
        { $_ -eq 'chrome-pwa' -or $_ -eq 'edge-pwa' } {
            $riskLevel = 'normal'
            $recommended.Add('pwa-icon-source')
            $recommended.Add('shortcut-icon')
            $recommended.Add('refresh-cache')
            $disabled.Add('host-exe-resource')
        }
        { $_ -eq 'system-launcher' -or $_ -eq 'wsl-ollama' } {
            $riskLevel = 'safe'
            $recommended.Add('shortcut-icon')
            $recommended.Add('refresh-cache')
            $disabled.Add('exe-resource')
            $disabled.Add('runtime-assets')
            $disabled.Add('system-exe-write')
        }
        'protected-system-exe' {
            $riskLevel = 'blocked'
            $disabled.Add('exe-resource')
            $disabled.Add('runtime-assets')
            $disabled.Add('system-exe-write')
        }
        'msix-store' {
            $riskLevel = 'experimental'
            $recommended.Add('msix-visual-assets')
            $recommended.Add('refresh-cache')
            $disabled.Add('normal-exe-resource')
        }
        default {
            $confidence = 'low'
            $riskLevel = 'normal'
            $recommended.Add('shortcut-icon')
            $recommended.Add('refresh-cache')
        }
    }

    if ($ExperimentalDepth -eq 'Medium' -and $riskLevel -eq 'normal') {
        $riskLevel = 'experimental'
    }
    elseif ($ExperimentalDepth -eq 'Deep') {
        $riskLevel = 'experimental'
    }

    $mechanism = Get-AppMechanismCatalogEntry -AppKind $displayKind

    return [pscustomobject]@{
        AppKind = $displayKind
        ExecutionKind = $executionKind
        MechanismCatalogVersion = $mechanism.Schema
        MechanismRule = $mechanism
        Confidence = $confidence
        RiskLevel = $riskLevel
        RecommendedActions = @($recommended | Select-Object -Unique)
        DisabledActions = @($disabled | Select-Object -Unique)
        Evidence = @($evidence)
        AssetTargets = @($assetTargets)
    }
}

function Join-DetectionList {
    param([object[]]$Values)

    if ($null -eq $Values -or @($Values).Length -eq 0) {
        return '<none>'
    }

    return (@($Values) -join ', ')
}

function Show-AppDetection {
    param([pscustomobject]$ResolvedApp)

    $profile = Get-AppDetectionProfile -ResolvedApp $ResolvedApp -ExperimentalDepth $ExperimentalAssetScanDepth

    Write-Host ''
    Write-Host 'AppIconChanger Detection'
    Write-Host '========================'
    Write-Host "Input: $($ResolvedApp.InputPath)"
    Write-Host "Resolved EXE: $($ResolvedApp.ExePath)"
    Write-Host "Detection reason: $($ResolvedApp.Reason)"
    Write-Host "AppKind: $($profile.AppKind)"
    Write-Host "ExecutionKind: $($profile.ExecutionKind)"
    Write-Host "MechanismCatalogVersion: $($profile.MechanismCatalogVersion)"
    Write-Host "MechanismRule: $($profile.MechanismRule.RuleId)"
    Write-Host "MechanismLabel: $($profile.MechanismRule.Label)"
    Write-Host "MechanismRecognition: $($profile.MechanismRule.Recognition)"
    Write-Host "MechanismStableStrategy: $(Join-DetectionList -Values $profile.MechanismRule.StableStrategy)"
    Write-Host "MechanismDisabledReason: $($profile.MechanismRule.DisabledReason)"
    Write-Host "MechanismRollback: $($profile.MechanismRule.RollbackStrategy)"
    Write-Host "MechanismUpdateRisk: $($profile.MechanismRule.UpdateRisk)"
    Write-Host "Confidence: $($profile.Confidence)"
    Write-Host "RiskLevel: $($profile.RiskLevel)"
    Write-Host "RecommendedActions: $(Join-DetectionList -Values $profile.RecommendedActions)"
    Write-Host "DisabledActions: $(Join-DetectionList -Values $profile.DisabledActions)"
    Write-Host "Backup root: $(Get-ResolvedBackupRoot -ResolvedApp $ResolvedApp)"
    Write-Host "Asset targets: $(if (@($profile.AssetTargets).Length -gt 0) { (($profile.AssetTargets | ForEach-Object { $_.FullName }) -join '; ') } else { '<none>' })"
    Write-Host ''
    Write-Host 'Evidence:'
    foreach ($line in @($profile.Evidence)) {
        Write-Host "- $line"
    }
}

function Resolve-AppExecutable {
    param([string]$InputPath)

    $rawInputPath = $InputPath
    if ($null -ne $rawInputPath) {
        $rawInputPath = $rawInputPath.Trim()
        if (($rawInputPath.StartsWith('"') -and $rawInputPath.EndsWith('"')) -or ($rawInputPath.StartsWith("'") -and $rawInputPath.EndsWith("'"))) {
            $rawInputPath = $rawInputPath.Substring(1, $rawInputPath.Length - 2).Trim()
        }
    }

    if ($ExperimentalStoreApps -and -not [string]::IsNullOrWhiteSpace($rawInputPath) -and -not (Test-Path -LiteralPath $rawInputPath -PathType Leaf)) {
        $storeInfo = Resolve-StoreAppInfo -AppId $rawInputPath
        if ($storeInfo) {
            return [pscustomobject]@{
                InputPath = $rawInputPath
                ExePath = $storeInfo.ManifestPath
                Reason = "MSIX/UWP package app id ($($storeInfo.AppId))"
                Candidates = @([pscustomobject]@{
                    Path = $storeInfo.ManifestPath
                    Score = 0
                    Reason = 'MSIX/UWP visual assets; EXE patch skipped'
                })
                AppKind = 'msix-store'
                StoreAppInfo = $storeInfo
                BackupRoot = Join-Path $storeInfo.InstallLocation 'AppIconChanger_Backups'
            }
        }
    }

    $inputFullPath = Resolve-FilePath -Path $InputPath -Label 'Application'
    $extension = [System.IO.Path]::GetExtension($inputFullPath).ToLowerInvariant()
    $candidates = New-Object System.Collections.ArrayList

    if ($extension -eq '.lnk') {
        $shell = New-Object -ComObject WScript.Shell
        $shortcut = $shell.CreateShortcut($inputFullPath)
        $targetPath = [Environment]::ExpandEnvironmentVariables($shortcut.TargetPath)
        if ([string]::IsNullOrWhiteSpace($targetPath)) {
            throw "Shortcut has no target: $inputFullPath"
        }

        $targetPath = Resolve-FilePath -Path $targetPath -Label 'Shortcut target'
        if ([System.IO.Path]::GetExtension($targetPath).ToLowerInvariant() -ne '.exe') {
            throw "Shortcut target is not an EXE: $targetPath"
        }

        $chromePwaInfo = Get-ShortcutChromePwaInfo -ShortcutPath $inputFullPath
        if ($chromePwaInfo) {
            return [pscustomobject]@{
                InputPath = $inputFullPath
                ExePath = $targetPath
                Reason = "Chrome/PWA shortcut (--app-id=$($chromePwaInfo.AppId))"
                Candidates = @([pscustomobject]@{
                    Path = $targetPath
                    Score = 0
                    Reason = 'Chrome/PWA host executable; EXE patch skipped'
                })
                AppKind = 'chrome-pwa'
                ChromePwaInfo = $chromePwaInfo
                BackupRoot = Join-Path $chromePwaInfo.WebAppDir 'AppIconChanger_Backups'
            }
        }

        $squirrelInfo = Get-ShortcutSquirrelInfo -ShortcutPath $inputFullPath
        if ($squirrelInfo) {
            return [pscustomobject]@{
                InputPath = $inputFullPath
                ExePath = $squirrelInfo.ProcessExePath
                Reason = "Squirrel/Update.exe shortcut (--processStart $($squirrelInfo.ProcessExeName))"
                Candidates = @([pscustomobject]@{
                    Path = $squirrelInfo.ProcessExePath
                    Score = 120
                    Reason = 'processStart target inside latest app-* folder'
                })
                AppKind = 'squirrel'
                SquirrelInfo = $squirrelInfo
                BackupRoot = Join-Path $squirrelInfo.RootDirectory 'AppIconChanger_Backups'
            }
        }

        if (Test-WindowsSystemHostExecutable -Path $targetPath) {
            $backupRootName = [System.IO.Path]::GetFileNameWithoutExtension($inputFullPath)
            if ([string]::IsNullOrWhiteSpace($backupRootName)) {
                $backupRootName = [System.IO.Path]::GetFileNameWithoutExtension($targetPath)
            }

            return [pscustomobject]@{
                InputPath = $inputFullPath
                ExePath = $targetPath
                Reason = "Windows system launcher shortcut ($([System.IO.Path]::GetFileName($targetPath)))"
                Candidates = @([pscustomobject]@{
                    Path = $targetPath
                    Score = 0
                    Reason = 'Windows system host executable; EXE patch skipped'
                })
                AppKind = 'system-launcher'
                BackupRoot = Join-Path $LocalAppData "AppIconChanger\Backups\SystemLaunchers\$backupRootName"
            }
        }

        $targetDirectory = Split-Path -Parent $targetPath
        $targetBaseName = [System.IO.Path]::GetFileNameWithoutExtension($targetPath)
        Add-ExecutableCandidate -Candidates $candidates -Path $targetPath -Score 70 -Reason 'shortcut target'
        Add-ExecutableCandidate -Candidates $candidates -Path (Join-Path $targetDirectory "app\$targetBaseName.exe") -Score 110 -Reason 'same-name EXE inside app subfolder'
        Add-RelatedProcessCandidates -Candidates $candidates -RootDirectory $targetDirectory -ExpectedBaseName $targetBaseName
    }
    elseif ($extension -eq '.exe') {
        $targetDirectory = Split-Path -Parent $inputFullPath
        $targetBaseName = [System.IO.Path]::GetFileNameWithoutExtension($inputFullPath)
        if (Test-WindowsSystemHostExecutable -Path $inputFullPath) {
            return [pscustomobject]@{
                InputPath = $inputFullPath
                ExePath = $inputFullPath
                Reason = "Windows system executable selected ($([System.IO.Path]::GetFileName($inputFullPath)))"
                Candidates = @([pscustomobject]@{
                    Path = $inputFullPath
                    Score = 0
                    Reason = 'Windows system executable; EXE patch skipped'
                })
                AppKind = 'protected-system-exe'
                BackupRoot = Join-Path $LocalAppData "AppIconChanger\Backups\ProtectedSystemExe\$targetBaseName"
            }
        }

        Add-ExecutableCandidate -Candidates $candidates -Path $inputFullPath -Score 85 -Reason 'selected EXE'
        Add-ExecutableCandidate -Candidates $candidates -Path (Join-Path $targetDirectory "app\$targetBaseName.exe") -Score 110 -Reason 'same-name EXE inside app subfolder'
        Add-RelatedProcessCandidates -Candidates $candidates -RootDirectory $targetDirectory -ExpectedBaseName $targetBaseName
    }
    else {
        throw "Select an EXE or shortcut (.lnk): $inputFullPath"
    }

    if ($candidates.Count -eq 0) {
        throw "Could not resolve a program EXE from: $inputFullPath"
    }

    $selected = $candidates | Sort-Object @{ Expression = 'Score'; Descending = $true }, Path | Select-Object -First 1
    return [pscustomobject]@{
        InputPath = $inputFullPath
        ExePath = $selected.Path
        Reason = $selected.Reason
        Candidates = @($candidates | Sort-Object @{ Expression = 'Score'; Descending = $true }, Path)
    }
}

function Get-SafeFileNamePart {
    param([string]$Value)
    $invalid = [Regex]::Escape(([System.IO.Path]::GetInvalidFileNameChars() -join ''))
    return ($Value -replace "[$invalid]", '_')
}

function Test-RealIco {
    param([string]$Path)
    if ((Get-Item -LiteralPath $Path).Length -lt 6) {
        return $false
    }

    $stream = [System.IO.File]::OpenRead($Path)
    try {
        $buffer = New-Object byte[] 4
        [void]$stream.Read($buffer, 0, 4)
        return ($buffer[0] -eq 0 -and $buffer[1] -eq 0 -and $buffer[2] -eq 1 -and $buffer[3] -eq 0)
    }
    finally {
        $stream.Dispose()
    }
}

function Get-PngBytesFromImage {
    param(
        [System.Drawing.Image]$Source,
        [int]$Size
    )

    $bitmap = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $memory = New-Object System.IO.MemoryStream

    try {
        $graphics.Clear([System.Drawing.Color]::Transparent)
        $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $graphics.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality

        $scale = [Math]::Min($Size / $Source.Width, $Size / $Source.Height)
        $width = [int][Math]::Round($Source.Width * $scale)
        $height = [int][Math]::Round($Source.Height * $scale)
        $x = [int][Math]::Floor(($Size - $width) / 2)
        $y = [int][Math]::Floor(($Size - $height) / 2)

        $graphics.DrawImage($Source, $x, $y, $width, $height)
        $bitmap.Save($memory, [System.Drawing.Imaging.ImageFormat]::Png)
        [byte[]]$bytes = $memory.ToArray()
        return ,$bytes
    }
    finally {
        $memory.Dispose()
        $graphics.Dispose()
        $bitmap.Dispose()
    }
}

function Convert-ImageToIco {
    param(
        [string]$SourcePath,
        [string]$DestinationPath
    )

    Add-Type -AssemblyName System.Drawing | Out-Null

    $sourceImage = $null
    try {
        $sourceImage = [System.Drawing.Image]::FromFile($SourcePath)
    }
    catch {
        throw "Could not read the image. Use PNG, JPG, BMP, GIF, or a real ICO file. Source: $SourcePath"
    }

    try {
        $sizes = @(256, 128, 64, 48, 32, 16)
        $frames = foreach ($size in $sizes) {
            [byte[]]$bytes = Get-PngBytesFromImage -Source $sourceImage -Size $size
            [pscustomobject]@{
                Size = $size
                Bytes = $bytes
            }
        }

        $fileStream = [System.IO.File]::Create($DestinationPath)
        $writer = New-Object System.IO.BinaryWriter($fileStream)

        try {
            $writer.Write([UInt16]0)
            $writer.Write([UInt16]1)
            $writer.Write([UInt16]$frames.Count)

            $offset = 6 + (16 * $frames.Count)
            foreach ($frame in $frames) {
                $sizeByte = if ($frame.Size -eq 256) { [byte]0 } else { [byte]$frame.Size }
                $writer.Write([byte]$sizeByte)
                $writer.Write([byte]$sizeByte)
                $writer.Write([byte]0)
                $writer.Write([byte]0)
                $writer.Write([UInt16]1)
                $writer.Write([UInt16]32)
                $writer.Write([UInt32]$frame.Bytes.Length)
                $writer.Write([UInt32]$offset)
                $offset += $frame.Bytes.Length
            }

            foreach ($frame in $frames) {
                $writer.Write([byte[]]$frame.Bytes)
            }
        }
        finally {
            $writer.Dispose()
            $fileStream.Dispose()
        }
    }
    finally {
        if ($sourceImage) {
            $sourceImage.Dispose()
        }
    }

    if (-not (Test-RealIco -Path $DestinationPath)) {
        throw "ICO creation failed: $DestinationPath"
    }

    $testIcon = New-Object System.Drawing.Icon($DestinationPath)
    $testIcon.Dispose()
}

function Read-IcoFrames {
    param([string]$Path)

    [byte[]]$bytes = [System.IO.File]::ReadAllBytes($Path)
    if ($bytes.Length -lt 22) {
        throw "ICO file is too small: $Path"
    }

    $reserved = [BitConverter]::ToUInt16($bytes, 0)
    $type = [BitConverter]::ToUInt16($bytes, 2)
    $count = [BitConverter]::ToUInt16($bytes, 4)
    if ($reserved -ne 0 -or $type -ne 1 -or $count -lt 1) {
        throw "Not a valid Windows ICO file: $Path"
    }

    $frames = New-Object System.Collections.Generic.List[object]
    for ($i = 0; $i -lt $count; $i++) {
        $entryOffset = 6 + ($i * 16)
        if ($entryOffset + 16 -gt $bytes.Length) {
            throw "Invalid ICO directory entry: $Path"
        }

        $imageSize = [BitConverter]::ToUInt32($bytes, $entryOffset + 8)
        $imageOffset = [BitConverter]::ToUInt32($bytes, $entryOffset + 12)
        if ($imageOffset + $imageSize -gt $bytes.Length) {
            throw "Invalid ICO image data offset: $Path"
        }

        [byte[]]$imageData = New-Object byte[] $imageSize
        [Array]::Copy($bytes, [int]$imageOffset, $imageData, 0, [int]$imageSize)

        $frames.Add([pscustomobject]@{
            WidthByte = $bytes[$entryOffset]
            HeightByte = $bytes[$entryOffset + 1]
            ColorCount = $bytes[$entryOffset + 2]
            Reserved = $bytes[$entryOffset + 3]
            Planes = [BitConverter]::ToUInt16($bytes, $entryOffset + 4)
            BitCount = [BitConverter]::ToUInt16($bytes, $entryOffset + 6)
            BytesInRes = [UInt32]$imageSize
            ImageData = $imageData
        }) | Out-Null
    }

    return $frames.ToArray()
}

function New-GroupIconResourceBytes {
    param(
        [object[]]$Frames,
        [int[]]$IconIds
    )

    if ($Frames.Count -ne $IconIds.Count) {
        throw 'Frame count and resource id count do not match.'
    }

    $memory = New-Object System.IO.MemoryStream
    $writer = New-Object System.IO.BinaryWriter($memory)
    try {
        $writer.Write([UInt16]0)
        $writer.Write([UInt16]1)
        $writer.Write([UInt16]$Frames.Count)

        for ($i = 0; $i -lt $Frames.Count; $i++) {
            $frame = $Frames[$i]
            $writer.Write([byte]$frame.WidthByte)
            $writer.Write([byte]$frame.HeightByte)
            $writer.Write([byte]$frame.ColorCount)
            $writer.Write([byte]$frame.Reserved)
            $writer.Write([UInt16]$frame.Planes)
            $writer.Write([UInt16]$frame.BitCount)
            $writer.Write([UInt32]$frame.BytesInRes)
            $writer.Write([UInt16]$IconIds[$i])
        }

        [byte[]]$result = $memory.ToArray()
        return ,$result
    }
    finally {
        $writer.Dispose()
        $memory.Dispose()
    }
}

function Add-NativeResourceTools {
    if ('AppIconChanger.PeResources' -as [type]) {
        return
    }

    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace AppIconChanger {
    public static class PeResources {
        public delegate bool EnumResNameProc(IntPtr hModule, IntPtr lpszType, IntPtr lpszName, IntPtr lParam);
        public delegate bool EnumResLangProc(IntPtr hModule, IntPtr lpszType, IntPtr lpszName, ushort wIDLanguage, IntPtr lParam);

        [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)]
        public static extern IntPtr LoadLibraryEx(string lpFileName, IntPtr hFile, uint dwFlags);

        [DllImport("kernel32.dll", SetLastError=true)]
        public static extern bool FreeLibrary(IntPtr hModule);

        [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)]
        public static extern bool EnumResourceNames(IntPtr hModule, IntPtr lpszType, EnumResNameProc lpEnumFunc, IntPtr lParam);

        [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)]
        public static extern bool EnumResourceLanguages(IntPtr hModule, IntPtr lpszType, IntPtr lpszName, EnumResLangProc lpEnumFunc, IntPtr lParam);

        [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)]
        public static extern IntPtr BeginUpdateResource(string pFileName, bool bDeleteExistingResources);

        [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)]
        public static extern bool UpdateResource(IntPtr hUpdate, IntPtr lpType, IntPtr lpName, ushort wLanguage, byte[] lpData, int cbData);

        [DllImport("kernel32.dll", SetLastError=true)]
        public static extern bool EndUpdateResource(IntPtr hUpdate, bool fDiscard);

        public const uint LOAD_LIBRARY_AS_DATAFILE = 0x00000002;
        public static readonly IntPtr RT_ICON = (IntPtr)3;
        public static readonly IntPtr RT_GROUP_ICON = (IntPtr)14;

        public static string ResourceNameToString(IntPtr ptr) {
            long value = ptr.ToInt64();
            if ((value >> 16) == 0) return "#" + (value & 0xffff).ToString();
            return Marshal.PtrToStringUni(ptr);
        }

        public static IntPtr MakeIntResource(int id) {
            return (IntPtr)(id & 0xffff);
        }

        public static int[] GetNumericResourceIds(string path, int type) {
            IntPtr module = LoadLibraryEx(path, IntPtr.Zero, LOAD_LIBRARY_AS_DATAFILE);
            if (module == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());

            var result = new List<int>();
            try {
                EnumResNameProc callback = (h, t, name, param) => {
                    long value = name.ToInt64();
                    if ((value >> 16) == 0) result.Add((int)(value & 0xffff));
                    return true;
                };

                if (!EnumResourceNames(module, MakeIntResource(type), callback, IntPtr.Zero)) {
                    int error = Marshal.GetLastWin32Error();
                    if (error != 1813) throw new Win32Exception(error);
                }
            }
            finally {
                FreeLibrary(module);
            }

            result.Sort();
            return result.ToArray();
        }

        public static ushort[] GetResourceLanguages(string path, int type, int nameId) {
            IntPtr module = LoadLibraryEx(path, IntPtr.Zero, LOAD_LIBRARY_AS_DATAFILE);
            if (module == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());

            var result = new List<ushort>();
            try {
                EnumResLangProc callback = (h, t, name, lang, param) => {
                    result.Add(lang);
                    return true;
                };

                if (!EnumResourceLanguages(module, MakeIntResource(type), MakeIntResource(nameId), callback, IntPtr.Zero)) {
                    int error = Marshal.GetLastWin32Error();
                    if (error != 1815 && error != 1814 && error != 1813) throw new Win32Exception(error);
                }
            }
            finally {
                FreeLibrary(module);
            }

            if (result.Count == 0) result.Add(0);
            result.Sort();
            return result.ToArray();
        }

        public static void ReplaceIconResources(string path, int groupId, ushort[] languages, int[] iconIds, byte[][] iconData, byte[] groupData) {
            if (iconIds.Length != iconData.Length) throw new ArgumentException("Icon id count and icon data count do not match.");

            IntPtr update = BeginUpdateResource(path, false);
            if (update == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());

            bool discard = true;
            try {
                foreach (ushort lang in languages) {
                    for (int i = 0; i < iconIds.Length; i++) {
                        if (!UpdateResource(update, RT_ICON, MakeIntResource(iconIds[i]), lang, iconData[i], iconData[i].Length)) {
                            throw new Win32Exception(Marshal.GetLastWin32Error());
                        }
                    }

                    if (!UpdateResource(update, RT_GROUP_ICON, MakeIntResource(groupId), lang, groupData, groupData.Length)) {
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                    }
                }

                discard = false;
            }
            finally {
                if (!EndUpdateResource(update, discard)) {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
            }
        }
    }
}
'@ | Out-Null
}

function Refresh-ShellIconCache {
    $ie4uinit = Join-Path $env:windir 'System32\ie4uinit.exe'
    if (Test-Path -LiteralPath $ie4uinit) {
        & $ie4uinit -show | Out-Null
    }

    $typeName = 'AppIconChanger.ShellNotify'
    if (-not ($typeName -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
namespace AppIconChanger {
    public static class ShellNotify {
        [DllImport("shell32.dll")]
        public static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);
    }
}
'@ | Out-Null
    }

    [AppIconChanger.ShellNotify]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)
}

function Read-YesNo {
    param(
        [string]$Prompt,
        [bool]$DefaultYes = $false
    )

    $suffix = if ($DefaultYes) { '[Y/n]' } else { '[y/N]' }
    $answer = Read-Host "$Prompt $suffix"
    if ([string]::IsNullOrWhiteSpace($answer)) {
        return $DefaultYes
    }

    return ($answer -match '^(y|yes)$')
}

function Get-ShortcutIconLocation {
    param([string]$ShortcutPath)

    if ([System.IO.Path]::GetExtension($ShortcutPath).ToLowerInvariant() -ne '.lnk') {
        throw "Shortcut inspection needs a .lnk file: $ShortcutPath"
    }

    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($ShortcutPath)
    return $shortcut.IconLocation
}

function Set-ShortcutIconLocation {
    param(
        [string]$ShortcutPath,
        [string]$IconLocation
    )

    if ([System.IO.Path]::GetExtension($ShortcutPath).ToLowerInvariant() -ne '.lnk') {
        throw "Shortcut restore needs a .lnk file: $ShortcutPath"
    }

    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($ShortcutPath)
    $shortcut.IconLocation = $IconLocation
    $shortcut.Save()
}

function Set-ShortcutIcon {
    param(
        [string]$ShortcutPath,
        [string]$IconPath
    )

    if ([System.IO.Path]::GetExtension($ShortcutPath).ToLowerInvariant() -ne '.lnk') {
        throw "Shortcut sync needs a .lnk file: $ShortcutPath"
    }

    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($ShortcutPath)
    $before = $shortcut.IconLocation
    $shortcut.IconLocation = "$IconPath,0"
    $shortcut.Save()

    return $before
}

function Read-BackupInfo {
    param([string]$BackupFolder)

    $result = @{}
    $infoPath = Join-Path $BackupFolder 'backup-info.txt'
    if (-not (Test-Path -LiteralPath $infoPath -PathType Leaf)) {
        return $result
    }

    foreach ($line in Get-Content -LiteralPath $infoPath) {
        if ($line -match '^([^:]+):\s*(.*)$') {
            $result[$matches[1].Trim()] = $matches[2]
        }
    }

    return $result
}

function Get-BackupInfoValue {
    param(
        [hashtable]$Info,
        [string[]]$Names
    )

    foreach ($name in $Names) {
        if ($Info.ContainsKey($name) -and -not [string]::IsNullOrWhiteSpace([string]$Info[$name])) {
            return [string]$Info[$name]
        }
    }

    return ''
}

function Test-SamePathText {
    param(
        [string]$Left,
        [string]$Right
    )

    if ([string]::IsNullOrWhiteSpace($Left) -or [string]::IsNullOrWhiteSpace($Right)) {
        return $false
    }

    try {
        $leftFull = [System.IO.Path]::GetFullPath([Environment]::ExpandEnvironmentVariables($Left.Trim().Trim('"')))
        $rightFull = [System.IO.Path]::GetFullPath([Environment]::ExpandEnvironmentVariables($Right.Trim().Trim('"')))
        return [string]::Equals($leftFull, $rightFull, [System.StringComparison]::OrdinalIgnoreCase)
    }
    catch {
        return [string]::Equals($Left.Trim(), $Right.Trim(), [System.StringComparison]::OrdinalIgnoreCase)
    }
}

function Get-SystemLauncherLegacyBackupRoot {
    param([pscustomobject]$ResolvedApp)

    if (-not (Test-ResolvedAppKind -ResolvedApp $ResolvedApp -Kind 'system-launcher')) {
        return ''
    }

    $exeParent = Split-Path -Parent $ResolvedApp.ExePath
    if ([string]::IsNullOrWhiteSpace($exeParent)) {
        return ''
    }

    return (Join-Path $exeParent 'AppIconChanger_Backups')
}

function Test-LegacyShortcutOnlyBackupInfo {
    param(
        [hashtable]$Info,
        [pscustomobject]$ResolvedApp
    )

    $shortcutTarget = Get-BackupInfoValue -Info $Info -Names @('Shortcut sync target', 'Input app')
    $previousIcon = Get-BackupInfoValue -Info $Info -Names @('Previous shortcut IconLocation')
    $resolvedExe = Get-BackupInfoValue -Info $Info -Names @('Resolved EXE')

    if ([string]::IsNullOrWhiteSpace($shortcutTarget) -or
        [string]::IsNullOrWhiteSpace($previousIcon) -or
        [System.IO.Path]::GetExtension($shortcutTarget).ToLowerInvariant() -ne '.lnk') {
        return $false
    }

    if ([System.IO.Path]::GetExtension($ResolvedApp.InputPath).ToLowerInvariant() -eq '.lnk' -and
        -not (Test-SamePathText -Left $shortcutTarget -Right $ResolvedApp.InputPath)) {
        return $false
    }

    if (-not [string]::IsNullOrWhiteSpace($resolvedExe) -and
        -not (Test-SamePathText -Left $resolvedExe -Right $ResolvedApp.ExePath)) {
        return $false
    }

    return $true
}

function Copy-LegacyShortcutOnlyBackup {
    param(
        [string]$LegacyFolder,
        [hashtable]$Info,
        [pscustomobject]$ResolvedApp
    )

    $backupRoot = Get-ResolvedBackupRoot -ResolvedApp $ResolvedApp
    New-Item -ItemType Directory -Force -Path $backupRoot | Out-Null

    $destinationName = 'legacy-' + (Split-Path -Leaf $LegacyFolder)
    $destinationFolder = Join-Path $backupRoot $destinationName
    if (Test-Path -LiteralPath (Join-Path $destinationFolder 'backup-info.txt') -PathType Leaf) {
        return $destinationFolder
    }

    New-Item -ItemType Directory -Force -Path $destinationFolder | Out-Null

    $created = Get-BackupInfoValue -Info $Info -Names @('Created')
    if ([string]::IsNullOrWhiteSpace($created)) {
        $created = Split-Path -Leaf $LegacyFolder
    }

    $inputApp = Get-BackupInfoValue -Info $Info -Names @('Input app')
    $shortcutTarget = Get-BackupInfoValue -Info $Info -Names @('Shortcut sync target', 'Input app')
    $previousIcon = Get-BackupInfoValue -Info $Info -Names @('Previous shortcut IconLocation')
    $sourceImage = Get-BackupInfoValue -Info $Info -Names @('Source image')
    $iconFile = Get-BackupInfoValue -Info $Info -Names @('Icon file')
    $detectionReason = Get-BackupInfoValue -Info $Info -Names @('Detection reason')
    $legacyBackupFile = Get-BackupInfoValue -Info $Info -Names @('Backup file')

    @(
        'AppIconChanger migrated shortcut-only backup'
        "Created: $created"
        "Input app: $(if ([string]::IsNullOrWhiteSpace($inputApp)) { $ResolvedApp.InputPath } else { $inputApp })"
        "Resolved EXE: $($ResolvedApp.ExePath)"
        'App kind: system-launcher'
        'Detection confidence: migrated'
        'Risk level: safe'
        'Recommended actions: shortcut-icon, refresh-cache'
        'Disabled actions: exe-resource, runtime-assets, system-exe-write'
        'Mechanism catalog version: appiconchanger.mechanism-catalog.v1'
        'Mechanism rule: system-launcher'
        'Mechanism label: 系统启动器快捷方式 / System launcher shortcut'
        'Mechanism rollback: Shortcut-only rollback restores IconLocation; system EXE backups are ignored or migrated safely.'
        'Backup file: <shortcut-only>'
        'Shortcut backup file: <legacy-not-copied>'
        "Source image: $(if ([string]::IsNullOrWhiteSpace($sourceImage)) { '<unknown>' } else { $sourceImage })"
        "Icon file: $(if ([string]::IsNullOrWhiteSpace($iconFile)) { '<unknown>' } else { $iconFile })"
        "Detection reason: $(if ([string]::IsNullOrWhiteSpace($detectionReason)) { 'migrated legacy system EXE backup' } else { $detectionReason })"
        "Shortcut sync target: $shortcutTarget"
        "Previous shortcut IconLocation: $previousIcon"
        'Runtime asset sync: disabled'
        'EXE patch skipped: migrated legacy Windows system host backup'
        "Migrated from legacy folder: $LegacyFolder"
        "Legacy backup file: $(if ([string]::IsNullOrWhiteSpace($legacyBackupFile)) { '<unknown>' } else { $legacyBackupFile })"
        'Migration note: EXE files from the legacy backup were intentionally not copied or restored.'
    ) | Set-Content -LiteralPath (Join-Path $destinationFolder 'backup-info.txt') -Encoding UTF8

    return $destinationFolder
}

function Ensure-SystemLauncherLegacyBackupsMigrated {
    param([pscustomobject]$ResolvedApp)

    if (-not (Test-ResolvedAppKind -ResolvedApp $ResolvedApp -Kind 'system-launcher')) {
        return @()
    }

    $legacyRoot = Get-SystemLauncherLegacyBackupRoot -ResolvedApp $ResolvedApp
    $backupRoot = Get-ResolvedBackupRoot -ResolvedApp $ResolvedApp
    if ([string]::IsNullOrWhiteSpace($legacyRoot) -or
        (Test-SamePathText -Left $legacyRoot -Right $backupRoot) -or
        -not (Test-Path -LiteralPath $legacyRoot -PathType Container)) {
        return @()
    }

    $migrated = New-Object System.Collections.Generic.List[string]
    foreach ($folder in @(Get-ChildItem -LiteralPath $legacyRoot -Directory -ErrorAction SilentlyContinue | Sort-Object Name)) {
        $info = Read-BackupInfo -BackupFolder $folder.FullName
        if ($info.Count -eq 0 -or -not (Test-LegacyShortcutOnlyBackupInfo -Info $info -ResolvedApp $ResolvedApp)) {
            continue
        }

        $destination = Copy-LegacyShortcutOnlyBackup -LegacyFolder $folder.FullName -Info $info -ResolvedApp $ResolvedApp
        if (-not [string]::IsNullOrWhiteSpace($destination)) {
            $migrated.Add($destination) | Out-Null
        }
    }

    return @($migrated.ToArray())
}

function Copy-FileRobust {
    param(
        [string]$SourcePath,
        [string]$DestinationPath
    )

    try {
        Copy-Item -LiteralPath $SourcePath -Destination $DestinationPath -Force -ErrorAction Stop
        return
    }
    catch {
        $copyError = $_.Exception.Message
    }

    $command = 'copy /Y "' + ($SourcePath -replace '"', '""') + '" "' + ($DestinationPath -replace '"', '""') + '" >nul'
    & $env:ComSpec /d /c $command
    if ($LASTEXITCODE -ne 0) {
        throw "Could not copy file to $DestinationPath. PowerShell copy failed with: $copyError"
    }
}

function Set-BinaryMd5ForFile {
    param(
        [string]$Path,
        [string]$Md5Path
    )

    $md5 = [System.Security.Cryptography.MD5]::Create()
    try {
        [byte[]]$bytes = [System.IO.File]::ReadAllBytes($Path)
        [byte[]]$hash = $md5.ComputeHash($bytes)
        [System.IO.File]::WriteAllBytes($Md5Path, $hash)
    }
    finally {
        $md5.Dispose()
    }
}

function Get-ImageDimensions {
    param([string]$Path)

    Add-Type -AssemblyName System.Drawing | Out-Null

    try {
        $extension = [System.IO.Path]::GetExtension($Path).ToLowerInvariant()
        if ($extension -eq '.png') {
            [byte[]]$header = [System.IO.File]::ReadAllBytes($Path)
            if ($header.Length -lt 8 -or
                $header[0] -ne 0x89 -or
                $header[1] -ne 0x50 -or
                $header[2] -ne 0x4E -or
                $header[3] -ne 0x47) {
                return [pscustomobject]@{
                    Width = 256
                    Height = 256
                }
            }
        }

        if ($extension -eq '.ico') {
            $icon = New-Object System.Drawing.Icon($Path)
            try {
                return [pscustomobject]@{
                    Width = $icon.Width
                    Height = $icon.Height
                }
            }
            finally {
                $icon.Dispose()
            }
        }

        $image = [System.Drawing.Image]::FromFile($Path)
        try {
            return [pscustomobject]@{
                Width = $image.Width
                Height = $image.Height
            }
        }
        finally {
            $image.Dispose()
        }
    }
    catch {
        return [pscustomobject]@{
            Width = 256
            Height = 256
        }
    }
}

function Save-PngFromIcon {
    param(
        [string]$IconPath,
        [string]$DestinationPath,
        [int]$Width,
        [int]$Height
    )

    Add-Type -AssemblyName System.Drawing | Out-Null

    $sourceBitmap = $null
    $icon = $null
    $sourceStream = $null
    $sourceImage = $null

    try {
        [byte[]]$iconBytes = [System.IO.File]::ReadAllBytes($IconPath)
        if ($iconBytes.Length -ge 6 -and
            $iconBytes[0] -eq 0 -and $iconBytes[1] -eq 0 -and
            $iconBytes[2] -eq 1 -and $iconBytes[3] -eq 0) {
            $count = [BitConverter]::ToUInt16($iconBytes, 4)
            $bestEntry = $null
            for ($i = 0; $i -lt $count; $i++) {
                $entryOffset = 6 + ($i * 16)
                if (($entryOffset + 15) -ge $iconBytes.Length) {
                    continue
                }

                $frameWidth = [int]$iconBytes[$entryOffset]
                if ($frameWidth -eq 0) { $frameWidth = 256 }
                $frameHeight = [int]$iconBytes[$entryOffset + 1]
                if ($frameHeight -eq 0) { $frameHeight = 256 }
                $bytesInResource = [BitConverter]::ToUInt32($iconBytes, $entryOffset + 8)
                $imageOffset = [BitConverter]::ToUInt32($iconBytes, $entryOffset + 12)
                if ($imageOffset + $bytesInResource -gt $iconBytes.Length -or $bytesInResource -lt 8) {
                    continue
                }

                $isPngFrame = (
                    $iconBytes[$imageOffset] -eq 0x89 -and
                    $iconBytes[$imageOffset + 1] -eq 0x50 -and
                    $iconBytes[$imageOffset + 2] -eq 0x4E -and
                    $iconBytes[$imageOffset + 3] -eq 0x47
                )
                if (-not $isPngFrame) {
                    continue
                }

                $score = [Math]::Abs($frameWidth - $Width) + [Math]::Abs($frameHeight - $Height)
                if ($null -eq $bestEntry -or $score -lt $bestEntry.Score) {
                    $bestEntry = [pscustomobject]@{
                        Offset = [int]$imageOffset
                        Length = [int]$bytesInResource
                        Score = $score
                    }
                }
            }

            if ($bestEntry) {
                $pngBytes = New-Object byte[] $bestEntry.Length
                [Array]::Copy($iconBytes, $bestEntry.Offset, $pngBytes, 0, $bestEntry.Length)
                $sourceStream = New-Object System.IO.MemoryStream(,$pngBytes)
                $sourceImage = [System.Drawing.Image]::FromStream($sourceStream)
                $sourceBitmap = New-Object System.Drawing.Bitmap($sourceImage)
            }
        }
    }
    catch {
        $sourceBitmap = $null
    }

    if (-not $sourceBitmap) {
        $icon = New-Object System.Drawing.Icon($IconPath, [System.Drawing.Size]::new(256, 256))
        $sourceBitmap = New-Object System.Drawing.Bitmap($icon.ToBitmap())
    }

    $targetBitmap = New-Object System.Drawing.Bitmap($Width, $Height, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($targetBitmap)

    try {
        $graphics.Clear([System.Drawing.Color]::Transparent)
        $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $graphics.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality

        $scale = [Math]::Min($Width / $sourceBitmap.Width, $Height / $sourceBitmap.Height)
        $drawWidth = [int][Math]::Round($sourceBitmap.Width * $scale)
        $drawHeight = [int][Math]::Round($sourceBitmap.Height * $scale)
        $x = [int][Math]::Floor(($Width - $drawWidth) / 2)
        $y = [int][Math]::Floor(($Height - $drawHeight) / 2)

        $graphics.DrawImage($sourceBitmap, $x, $y, $drawWidth, $drawHeight)
        $targetBitmap.Save($DestinationPath, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        $graphics.Dispose()
        $targetBitmap.Dispose()
        $sourceBitmap.Dispose()
        if ($sourceImage) { $sourceImage.Dispose() }
        if ($sourceStream) { $sourceStream.Dispose() }
        if ($icon) { $icon.Dispose() }
    }
}

function Resolve-RuntimeAssetIconDirectory {
    param([string]$ExePath)

    $exeDirectory = Split-Path -Parent $ExePath
    $parentDirectory = Split-Path -Parent $exeDirectory
    $candidates = @(
        (Join-Path $exeDirectory 'data\flutter_assets\assets\images'),
        (Join-Path $parentDirectory 'data\flutter_assets\assets\images')
    )

    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate -PathType Container) {
            return (Get-Item -LiteralPath $candidate).FullName
        }
    }

    return $null
}

function Get-RuntimeAssetIconTargets {
    param([string]$AssetDirectory)

    if ([string]::IsNullOrWhiteSpace($AssetDirectory) -or -not (Test-Path -LiteralPath $AssetDirectory -PathType Container)) {
        return @()
    }

    $targets = @(Get-ChildItem -LiteralPath $AssetDirectory -File | Where-Object {
        $_.Name -match '^icon.*\.(ico|png)$'
    } | Sort-Object Name)

    return @($targets)
}

function Get-RelativePathForBackup {
    param(
        [string]$BasePath,
        [string]$Path
    )

    $baseFull = (Get-Item -LiteralPath $BasePath -ErrorAction Stop).FullName.TrimEnd('\') + '\'
    $pathFull = (Get-Item -LiteralPath $Path -ErrorAction Stop).FullName
    if ($pathFull.StartsWith($baseFull, [System.StringComparison]::OrdinalIgnoreCase)) {
        return $pathFull.Substring($baseFull.Length)
    }

    return [System.IO.Path]::GetFileName($pathFull)
}

function Add-RuntimeAssetTarget {
    param(
        [System.Collections.IList]$Targets,
        [hashtable]$Seen,
        [System.IO.FileInfo]$File,
        [string]$Root,
        [string]$Kind
    )

    $fullPath = $File.FullName
    $key = $fullPath.ToLowerInvariant()
    if ($Seen.ContainsKey($key)) {
        return
    }

    $Seen[$key] = $true
    [void]$Targets.Add([pscustomobject]@{
        FullName = $fullPath
        Name = $File.Name
        Extension = $File.Extension.ToLowerInvariant()
        Root = (Get-Item -LiteralPath $Root).FullName
        RelativePath = Get-RelativePathForBackup -BasePath $Root -Path $fullPath
        Kind = $Kind
    })
}

function Get-RuntimeAssetIconTargetsForExe {
    param(
        [string]$ExePath,
        [ValidateSet('Off', 'Shallow', 'Medium', 'Deep')]
        [string]$ExperimentalDepth = 'Off'
    )

    $exeDirectory = Split-Path -Parent $ExePath
    $parentDirectory = Split-Path -Parent $exeDirectory
    $targets = New-Object System.Collections.ArrayList
    $seen = @{}

    $flutterDirectories = @(
        (Join-Path $exeDirectory 'data\flutter_assets\assets\images'),
        (Join-Path $parentDirectory 'data\flutter_assets\assets\images')
    )

    foreach ($assetDirectory in $flutterDirectories) {
        if (-not (Test-Path -LiteralPath $assetDirectory -PathType Container)) {
            continue
        }

        foreach ($file in @(Get-RuntimeAssetIconTargets -AssetDirectory $assetDirectory)) {
            Add-RuntimeAssetTarget -Targets $targets -Seen $seen -File $file -Root $exeDirectory -Kind 'flutter'
        }
    }

    foreach ($file in @(Get-ChildItem -LiteralPath $exeDirectory -File -Filter '*.ico' -ErrorAction SilentlyContinue | Sort-Object Name)) {
        Add-RuntimeAssetTarget -Targets $targets -Seen $seen -File $file -Root $exeDirectory -Kind 'root-ico'
    }

    if ($ExperimentalDepth -ne 'Off') {
        Add-ExperimentalRuntimeAssetTargets -Targets $targets -Seen $seen -ExeDirectory $exeDirectory -Depth $ExperimentalDepth
    }

    return @($targets)
}

function Test-ExperimentalIconAssetName {
    param(
        [string]$FileName,
        [ValidateSet('Shallow', 'Medium', 'Deep')]
        [string]$Depth
    )

    $nameWithoutExtension = [System.IO.Path]::GetFileNameWithoutExtension($FileName)
    $extension = [System.IO.Path]::GetExtension($FileName).ToLowerInvariant()
    if ($extension -notin @('.ico', '.png')) {
        return $false
    }

    if ($Depth -eq 'Deep') {
        return $true
    }

    return ($nameWithoutExtension -match '^(app|icon|logo|tray|window|taskbar|shortcut|smalllogo|square.*logo|storelogo)([-_\. ].*)?$')
}

function Add-ExperimentalRuntimeAssetTargets {
    param(
        [System.Collections.IList]$Targets,
        [hashtable]$Seen,
        [string]$ExeDirectory,
        [ValidateSet('Shallow', 'Medium', 'Deep')]
        [string]$Depth
    )

    $candidateRoots = New-Object System.Collections.Generic.List[string]
    foreach ($relative in @('', 'resources', 'assets', 'public', 'images', 'img', 'static', 'app', 'resources\app', 'resources\assets')) {
        $candidate = if ([string]::IsNullOrWhiteSpace($relative)) { $ExeDirectory } else { Join-Path $ExeDirectory $relative }
        if (Test-Path -LiteralPath $candidate -PathType Container) {
            $candidateRoots.Add((Get-Item -LiteralPath $candidate).FullName)
        }
    }

    foreach ($root in @($candidateRoots | Select-Object -Unique)) {
        $files = if ($Depth -eq 'Deep') {
            @(Get-ChildItem -LiteralPath $root -File -Recurse -ErrorAction SilentlyContinue | Where-Object { $_.Extension.ToLowerInvariant() -in @('.ico', '.png') })
        }
        elseif ($Depth -eq 'Medium') {
            $topFiles = @(Get-ChildItem -LiteralPath $root -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension.ToLowerInvariant() -in @('.ico', '.png') })
            $childFiles = @(Get-ChildItem -LiteralPath $root -Directory -ErrorAction SilentlyContinue | ForEach-Object {
                Get-ChildItem -LiteralPath $_.FullName -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension.ToLowerInvariant() -in @('.ico', '.png') }
            })
            @($topFiles + $childFiles)
        }
        else {
            @(Get-ChildItem -LiteralPath $root -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension.ToLowerInvariant() -in @('.ico', '.png') })
        }

        foreach ($file in @($files | Sort-Object FullName)) {
            if (-not (Test-ExperimentalIconAssetName -FileName $file.Name -Depth $Depth)) {
                continue
            }

            Add-RuntimeAssetTarget -Targets $Targets -Seen $Seen -File $file -Root $ExeDirectory -Kind "experimental-$($Depth.ToLowerInvariant())"
        }
    }
}

function Patch-RuntimeAssetIcons {
    param(
        [string]$ExePath,
        [string]$IconPath,
        [string]$BackupFolder,
        [ValidateSet('Off', 'Shallow', 'Medium', 'Deep')]
        [string]$ExperimentalDepth = 'Off'
    )

    $exeDirectory = Split-Path -Parent $ExePath
    $targets = @(Get-RuntimeAssetIconTargetsForExe -ExePath $ExePath -ExperimentalDepth $ExperimentalDepth)
    if ($targets.Count -eq 0) {
        Write-Info 'No supported runtime asset icon files were found.'
        return $null
    }

    $assetBackupFolder = Join-Path $BackupFolder 'runtime-assets'
    New-Item -ItemType Directory -Force -Path $assetBackupFolder | Out-Null

    $temporaryFolder = Join-Path ([System.IO.Path]::GetTempPath()) ("AppIconChanger-RuntimeAssets-" + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force -Path $temporaryFolder | Out-Null

    try {
        foreach ($target in $targets) {
            $backupPath = Join-Path $assetBackupFolder $target.RelativePath
            $backupParent = Split-Path -Parent $backupPath
            if ($backupParent) {
                New-Item -ItemType Directory -Force -Path $backupParent | Out-Null
            }
            Copy-Item -LiteralPath $target.FullName -Destination $backupPath -Force
        }

        $patchedNames = New-Object System.Collections.Generic.List[string]
        foreach ($target in $targets) {
            $extension = $target.Extension.ToLowerInvariant()
            if ($extension -eq '.ico') {
                Copy-FileRobust -SourcePath $IconPath -DestinationPath $target.FullName
                $patchedNames.Add($target.Name)
            }
            elseif ($extension -eq '.png') {
                $dimensions = Get-ImageDimensions -Path $target.FullName
                $temporaryPng = Join-Path $temporaryFolder $target.Name
                Save-PngFromIcon -IconPath $IconPath -DestinationPath $temporaryPng -Width $dimensions.Width -Height $dimensions.Height
                Copy-FileRobust -SourcePath $temporaryPng -DestinationPath $target.FullName
                $patchedNames.Add($target.Name)
            }
        }

        $targetLines = @($targets | ForEach-Object { "Target: $($_.RelativePath) => $($_.FullName)" })
        @(
            'AppIconChanger runtime asset backup'
            "Asset root: $exeDirectory"
            "Icon file: $IconPath"
            "Experimental asset scan depth: $ExperimentalDepth"
            "Files: $($patchedNames -join ', ')"
            $targetLines
        ) | Set-Content -LiteralPath (Join-Path $BackupFolder 'runtime-assets-info.txt') -Encoding UTF8

        Write-Ok "Runtime tray/task asset icons patched: $($patchedNames -join ', ')"
        return [pscustomobject]@{
            AssetDirectory = $exeDirectory
            BackupFolder = $assetBackupFolder
            Files = @($patchedNames)
        }
    }
    finally {
        Remove-Item -LiteralPath $temporaryFolder -Recurse -Force -ErrorAction SilentlyContinue
    }
}

function Restore-RuntimeAssetBackup {
    param([string]$BackupFolder)

    $assetInfoPath = Join-Path $BackupFolder 'runtime-assets-info.txt'
    $assetBackupFolder = Join-Path $BackupFolder 'runtime-assets'
    if (-not (Test-Path -LiteralPath $assetInfoPath -PathType Leaf) -or -not (Test-Path -LiteralPath $assetBackupFolder -PathType Container)) {
        return
    }

    $assetInfo = @{}
    foreach ($line in Get-Content -LiteralPath $assetInfoPath) {
        if ($line -match '^([^:]+):\s*(.*)$') {
            $assetInfo[$matches[1].Trim()] = $matches[2]
        }
    }

    if ($assetInfo.ContainsKey('Asset root')) {
        $assetRoot = $assetInfo['Asset root']
        if ([string]::IsNullOrWhiteSpace($assetRoot)) {
            return
        }

        foreach ($backupFile in Get-ChildItem -LiteralPath $assetBackupFolder -File -Recurse) {
            $relativePath = $backupFile.FullName.Substring($assetBackupFolder.Length).TrimStart('\')
            $restorePath = Join-Path $assetRoot $relativePath
            $restoreParent = Split-Path -Parent $restorePath
            if ($restoreParent) {
                New-Item -ItemType Directory -Force -Path $restoreParent | Out-Null
            }
            Copy-FileRobust -SourcePath $backupFile.FullName -DestinationPath $restorePath
        }

        Write-Ok 'Runtime tray/task asset icons restored from backup.'
        Write-Info "Restored runtime asset root: $assetRoot"
        return
    }

    $assetDirectory = $assetInfo['Asset directory']
    if ([string]::IsNullOrWhiteSpace($assetDirectory)) {
        return
    }

    foreach ($backupFile in Get-ChildItem -LiteralPath $assetBackupFolder -File) {
        $restorePath = Join-Path $assetDirectory $backupFile.Name
        Copy-FileRobust -SourcePath $backupFile.FullName -DestinationPath $restorePath
    }

    Write-Ok 'Runtime tray/task asset icons restored from backup.'
    Write-Info "Restored runtime asset directory: $assetDirectory"
}

function Restore-StoreAssetBackup {
    param([string]$BackupFolder)

    $assetInfoPath = Join-Path $BackupFolder 'store-assets-info.txt'
    $assetBackupFolder = Join-Path $BackupFolder 'store-assets'
    if (-not (Test-Path -LiteralPath $assetInfoPath -PathType Leaf) -or
        -not (Test-Path -LiteralPath $assetBackupFolder -PathType Container)) {
        return
    }

    $assetInfo = @{}
    foreach ($line in Get-Content -LiteralPath $assetInfoPath) {
        if ($line -match '^([^:]+):\s*(.*)$') {
            $assetInfo[$matches[1].Trim()] = $matches[2]
        }
    }
    if (-not $assetInfo.ContainsKey('Asset root')) {
        return
    }

    $assetRoot = $assetInfo['Asset root']
    if ([string]::IsNullOrWhiteSpace($assetRoot)) {
        return
    }

    foreach ($backupFile in Get-ChildItem -LiteralPath $assetBackupFolder -File -Recurse) {
        $relativePath = $backupFile.FullName.Substring($assetBackupFolder.Length).TrimStart('\')
        $restorePath = Join-Path $assetRoot $relativePath
        $restoreParent = Split-Path -Parent $restorePath
        if ($restoreParent) {
            New-Item -ItemType Directory -Force -Path $restoreParent | Out-Null
        }
        Copy-FileRobust -SourcePath $backupFile.FullName -DestinationPath $restorePath
    }

    Write-Ok 'MSIX/UWP visual assets restored from backup.'
    Write-Info "Restored MSIX/UWP asset root: $assetRoot"
}

function Invoke-StoreAppRollback {
    param(
        [pscustomobject]$ResolvedApp,
        [string]$BackupFolder,
        [string]$SelectionDescription
    )

    if (-not (Test-ResolvedAppKind -ResolvedApp $ResolvedApp -Kind 'msix-store')) {
        throw 'MSIX/UWP rollback was called for a non-store target.'
    }

    if (-not (Test-Path -LiteralPath $BackupFolder -PathType Container)) {
        throw "Selected MSIX/UWP backup folder does not exist: $BackupFolder"
    }

    Write-Info "Input app: $($ResolvedApp.InputPath)"
    Write-Info "Package full name: $($ResolvedApp.StoreAppInfo.PackageFullName)"
    Write-Info "Detection reason: $($ResolvedApp.Reason)"
    Write-Info "Selected backup: $SelectionDescription"
    Write-Info "Backup folder: $BackupFolder"

    if (-not $Force -and -not $NoDialogs) {
        Write-Host ''
        Write-Host 'This will restore selected MSIX/UWP visual asset files from backup.' -ForegroundColor Yellow
        if (-not (Read-YesNo -Prompt 'Continue rollback?' -DefaultYes $false)) {
            throw 'Cancelled by user.'
        }
    }

    Restore-StoreAssetBackup -BackupFolder $BackupFolder

    if (-not $NoRefresh) {
        Refresh-ShellIconCache
    }

    Write-Host ''
    Write-Ok 'MSIX/UWP rollback done.'
    Write-Host "Used backup: $BackupFolder"
}

function Invoke-ChromePwaRollback {
    param(
        [pscustomobject]$ResolvedApp,
        [string]$BackupFolder,
        [string]$SelectionDescription
    )

    if (-not (Test-ResolvedAppKind -ResolvedApp $ResolvedApp -Kind 'chrome-pwa')) {
        throw 'Chrome/PWA rollback was called for a non-PWA target.'
    }

    if (-not (Test-Path -LiteralPath $BackupFolder -PathType Container)) {
        throw "Selected Chrome/PWA backup folder does not exist: $BackupFolder"
    }

    $pwaInfo = $ResolvedApp.ChromePwaInfo
    $backupInfo = Read-BackupInfo -BackupFolder $BackupFolder
    $iconLeaf = [System.IO.Path]::GetFileName($pwaInfo.IconPath)
    $md5Leaf = [System.IO.Path]::GetFileName($pwaInfo.Md5Path)
    $shortcutPath = $ResolvedApp.InputPath
    if ($backupInfo.ContainsKey('Shortcut') -and -not [string]::IsNullOrWhiteSpace($backupInfo['Shortcut'])) {
        $shortcutPath = $backupInfo['Shortcut']
    }

    $backupIconPath = Join-Path $BackupFolder $iconLeaf
    $backupMd5Path = Join-Path $BackupFolder $md5Leaf
    $backupShortcutPath = Join-Path $BackupFolder ([System.IO.Path]::GetFileName($shortcutPath))
    $backupInternalShortcutPath = Join-Path $BackupFolder 'internal-shortcut.lnk'

    if (-not (Test-Path -LiteralPath $backupIconPath -PathType Leaf)) {
        throw "The selected Chrome/PWA backup folder does not contain the source icon: $backupIconPath"
    }

    Write-Info "Input app: $($ResolvedApp.InputPath)"
    Write-Info "Resolved EXE: $($ResolvedApp.ExePath)"
    Write-Info "Detection reason: $($ResolvedApp.Reason)"
    Write-Info "Selected backup: $SelectionDescription"
    Write-Info "Backup folder: $BackupFolder"
    Write-Info "Chrome/PWA app id: $($pwaInfo.AppId)"
    Write-Info "Chrome/PWA icon source: $($pwaInfo.IconPath)"

    if (-not $Force -and -not $NoDialogs) {
        Write-Host ''
        Write-Host 'This will restore the selected Chrome/PWA icon-source backup.' -ForegroundColor Yellow
        if (-not (Read-YesNo -Prompt 'Continue rollback?' -DefaultYes $false)) {
            throw 'Cancelled by user.'
        }
    }

    $timestamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    if (Test-Path -LiteralPath $pwaInfo.IconPath -PathType Leaf) {
        $currentIconBackup = Join-Path $BackupFolder "current-before-rollback-$timestamp-$iconLeaf"
        Copy-FileRobust -SourcePath $pwaInfo.IconPath -DestinationPath $currentIconBackup
        Write-Ok "Current Chrome/PWA icon saved before rollback: $currentIconBackup"
    }
    if (Test-Path -LiteralPath $pwaInfo.Md5Path -PathType Leaf) {
        $currentMd5Backup = Join-Path $BackupFolder "current-before-rollback-$timestamp-$md5Leaf"
        Copy-FileRobust -SourcePath $pwaInfo.Md5Path -DestinationPath $currentMd5Backup
    }
    if (Test-Path -LiteralPath $shortcutPath -PathType Leaf) {
        $currentShortcutBackup = Join-Path $BackupFolder "current-before-rollback-$timestamp-$([System.IO.Path]::GetFileName($shortcutPath))"
        Copy-FileRobust -SourcePath $shortcutPath -DestinationPath $currentShortcutBackup
    }
    if (Test-Path -LiteralPath $pwaInfo.InternalShortcutPath -PathType Leaf) {
        $currentInternalBackup = Join-Path $BackupFolder "current-before-rollback-$timestamp-internal-shortcut.lnk"
        Copy-FileRobust -SourcePath $pwaInfo.InternalShortcutPath -DestinationPath $currentInternalBackup
    }

    Copy-FileRobust -SourcePath $backupIconPath -DestinationPath $pwaInfo.IconPath
    if (Test-Path -LiteralPath $backupMd5Path -PathType Leaf) {
        Copy-FileRobust -SourcePath $backupMd5Path -DestinationPath $pwaInfo.Md5Path
    }
    else {
        Set-BinaryMd5ForFile -Path $pwaInfo.IconPath -Md5Path $pwaInfo.Md5Path
    }
    Write-Ok 'Chrome/PWA source icon restored from backup.'

    if (Test-Path -LiteralPath $backupShortcutPath -PathType Leaf) {
        Copy-FileRobust -SourcePath $backupShortcutPath -DestinationPath $shortcutPath
        Write-Ok 'Desktop shortcut restored from backup.'
    }
    if (Test-Path -LiteralPath $shortcutPath -PathType Leaf) {
        Set-ShortcutIconLocation -ShortcutPath $shortcutPath -IconLocation "$($pwaInfo.IconPath),0"
        Write-Ok 'Desktop shortcut IconLocation synced to restored Chrome/PWA source icon.'
    }

    if (Test-Path -LiteralPath $backupInternalShortcutPath -PathType Leaf) {
        Copy-FileRobust -SourcePath $backupInternalShortcutPath -DestinationPath $pwaInfo.InternalShortcutPath
        Write-Ok 'Chrome/PWA internal shortcut restored from backup.'
    }
    if (Test-Path -LiteralPath $pwaInfo.InternalShortcutPath -PathType Leaf) {
        Set-ShortcutIconLocation -ShortcutPath $pwaInfo.InternalShortcutPath -IconLocation "$($pwaInfo.IconPath),0"
    }

    if (-not $NoRefresh) {
        Refresh-ShellIconCache
    }

    Write-Host ''
    Write-Ok 'Chrome/PWA rollback done.'
    Write-Host "Restored icon source: $($pwaInfo.IconPath)"
    Write-Host "Used backup: $BackupFolder"
    Write-Host ''
    Write-Host 'If the desktop still shows the old icon, right-click the desktop and choose Refresh, or restart Chrome/PWA.' -ForegroundColor Yellow
}

function Invoke-ShortcutOnlyPatch {
    param(
        [pscustomobject]$ResolvedApp,
        [string]$ShortcutPath,
        [string]$ImagePath,
        [string]$OutputIconPath,
        [string]$PreviousShortcutIcon
    )

    if ([System.IO.Path]::GetExtension($ShortcutPath).ToLowerInvariant() -ne '.lnk') {
        throw 'Shortcut-only patching requires a .lnk input. This Windows system executable will not be modified.'
    }

    $timestamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $backupRoot = Get-ResolvedBackupRoot -ResolvedApp $ResolvedApp
    $backupFolder = Join-Path $backupRoot $timestamp
    New-Item -ItemType Directory -Force -Path $backupFolder | Out-Null
    $shortcutBackup = Join-Path $backupFolder ([System.IO.Path]::GetFileName($ShortcutPath))
    Copy-Item -LiteralPath $ShortcutPath -Destination $shortcutBackup -Force
    $profile = Get-AppDetectionProfile -ResolvedApp $ResolvedApp -ExperimentalDepth $ExperimentalAssetScanDepth

    @(
        'AppIconChanger shortcut-only backup'
        "Created: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
        "Input app: $ShortcutPath"
        "Resolved EXE: $($ResolvedApp.ExePath)"
        "App kind: $($profile.AppKind)"
        "Detection confidence: $($profile.Confidence)"
        "Risk level: $($profile.RiskLevel)"
        "Recommended actions: $(Join-DetectionList -Values $profile.RecommendedActions)"
        "Disabled actions: $(Join-DetectionList -Values $profile.DisabledActions)"
        "Mechanism catalog version: $($profile.MechanismCatalogVersion)"
        "Mechanism rule: $($profile.MechanismRule.RuleId)"
        "Mechanism label: $($profile.MechanismRule.Label)"
        "Mechanism rollback: $($profile.MechanismRule.RollbackStrategy)"
        "Backup file: <shortcut-only>"
        "Shortcut backup file: $shortcutBackup"
        "Source image: $ImagePath"
        "Icon file: $OutputIconPath"
        "Detection reason: $($ResolvedApp.Reason)"
        'App kind: system-launcher'
        "Shortcut sync target: $ShortcutPath"
        "Previous shortcut IconLocation: $(if ($null -ne $PreviousShortcutIcon) { $PreviousShortcutIcon } else { '<none>' })"
        'Runtime asset sync: disabled'
        'EXE patch skipped: Windows system host executable'
    ) | Set-Content -LiteralPath (Join-Path $backupFolder 'backup-info.txt') -Encoding UTF8

    Set-ShortcutIconLocation -ShortcutPath $ShortcutPath -IconLocation "$OutputIconPath,0"
    Write-Ok 'Shortcut icon updated. Windows system host EXE was not modified.'
    Write-Info "Shortcut-only backup folder: $backupFolder"

    if (-not $NoRefresh) {
        Refresh-ShellIconCache
    }

    Write-Host ''
    Write-Ok 'Done.'
    Write-Host "Backup folder: $backupFolder"
    Write-Host "New icon path: $OutputIconPath"
    Write-Host ''
    Write-Host 'This shortcut launches through a Windows system host, so only the shortcut icon can be changed safely.' -ForegroundColor Yellow
}

function Invoke-ShortcutOnlyRollback {
    param(
        [pscustomobject]$ResolvedApp,
        [string]$BackupFolder,
        [string]$SelectionDescription
    )

    $backupInfo = Read-BackupInfo -BackupFolder $BackupFolder

    Write-Info "Input app: $($ResolvedApp.InputPath)"
    Write-Info "Resolved EXE: $($ResolvedApp.ExePath)"
    Write-Info "Detection reason: $($ResolvedApp.Reason)"
    Write-Info "Selected backup: $SelectionDescription"
    Write-Info "Backup folder: $BackupFolder"
    Write-Info 'Rollback mode: shortcut IconLocation only; Windows system EXE will not be restored.'

    $shortcutSyncTarget = $null
    if ($backupInfo.ContainsKey('Shortcut sync target')) {
        $shortcutSyncTarget = $backupInfo['Shortcut sync target']
    }
    elseif ($backupInfo.ContainsKey('Input app')) {
        $shortcutSyncTarget = $backupInfo['Input app']
    }
    elseif ([System.IO.Path]::GetExtension($ResolvedApp.InputPath).ToLowerInvariant() -eq '.lnk') {
        $shortcutSyncTarget = $ResolvedApp.InputPath
    }

    $previousShortcutIcon = $null
    if ($backupInfo.ContainsKey('Previous shortcut IconLocation')) {
        $previousShortcutIcon = $backupInfo['Previous shortcut IconLocation']
    }

    if ([string]::IsNullOrWhiteSpace($shortcutSyncTarget) -or $shortcutSyncTarget -eq '<none>') {
        throw 'This backup does not record a shortcut to restore.'
    }
    if ($null -eq $previousShortcutIcon -or $previousShortcutIcon -eq '<none>') {
        throw 'This backup does not record the previous shortcut IconLocation.'
    }
    if (-not (Test-Path -LiteralPath $shortcutSyncTarget -PathType Leaf)) {
        throw "Shortcut from backup info no longer exists: $shortcutSyncTarget"
    }

    if (-not $Force -and -not $NoDialogs) {
        Write-Host ''
        Write-Host 'This will restore only the shortcut IconLocation. The Windows system EXE will not be touched.' -ForegroundColor Yellow
        if (-not (Read-YesNo -Prompt 'Continue rollback?' -DefaultYes $false)) {
            throw 'Cancelled by user.'
        }
    }

    $timestamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $currentShortcutBackup = Join-Path $BackupFolder "current-before-rollback-$timestamp-$([System.IO.Path]::GetFileName($shortcutSyncTarget))"
    try {
        Copy-Item -LiteralPath $shortcutSyncTarget -Destination $currentShortcutBackup -Force -ErrorAction Stop
    }
    catch {
        $fallbackSafetyFolder = Join-Path $LocalAppData "AppIconChanger\RollbackSafety\$timestamp"
        New-Item -ItemType Directory -Force -Path $fallbackSafetyFolder | Out-Null
        $currentShortcutBackup = Join-Path $fallbackSafetyFolder ([System.IO.Path]::GetFileName($shortcutSyncTarget))
        Copy-Item -LiteralPath $shortcutSyncTarget -Destination $currentShortcutBackup -Force
        Write-Info "Backup folder is not writable. Current shortcut safety copy was saved to: $currentShortcutBackup"
    }
    Write-Ok "Current shortcut saved before rollback: $currentShortcutBackup"

    Set-ShortcutIconLocation -ShortcutPath $shortcutSyncTarget -IconLocation $previousShortcutIcon
    Write-Ok 'Shortcut IconLocation restored from backup info.'
    Write-Info "Restored shortcut: $shortcutSyncTarget"

    if ($backupInfo.ContainsKey('Shortcut icon file backup') -and $backupInfo.ContainsKey('Shortcut icon file restore target')) {
        $shortcutIconBackup = $backupInfo['Shortcut icon file backup']
        $shortcutIconRestoreTarget = $backupInfo['Shortcut icon file restore target']
        if (-not [string]::IsNullOrWhiteSpace($shortcutIconBackup) -and
            -not [string]::IsNullOrWhiteSpace($shortcutIconRestoreTarget) -and
            (Test-Path -LiteralPath $shortcutIconBackup -PathType Leaf)) {
            Copy-Item -LiteralPath $shortcutIconBackup -Destination $shortcutIconRestoreTarget -Force
            Write-Ok 'Shortcut icon file restored from icon-file backup.'
            Write-Info "Restored icon file: $shortcutIconRestoreTarget"
        }
    }

    if (-not $NoRefresh) {
        Refresh-ShellIconCache
    }

    Write-Host ''
    Write-Ok 'Shortcut-only rollback done.'
    Write-Host "Restored shortcut: $shortcutSyncTarget"
    Write-Host "Restored IconLocation: $previousShortcutIcon"
    Write-Host "Used backup: $BackupFolder"
    Write-Host ''
    Write-Host 'If the desktop still shows the old icon, right-click the desktop and choose Refresh.' -ForegroundColor Yellow
}

function Invoke-ExeRollback {
    param(
        [pscustomobject]$ResolvedApp,
        [string]$BackupFolder,
        [string]$BackupExePath,
        [string]$SelectionDescription
    )

    $backupInfo = Read-BackupInfo -BackupFolder $BackupFolder

    Write-Info "Input app: $($ResolvedApp.InputPath)"
    Write-Info "Resolved EXE: $($ResolvedApp.ExePath)"
    Write-Info "Detection reason: $($ResolvedApp.Reason)"
    Write-Info "Selected backup: $SelectionDescription"
    Write-Info "Backup folder: $BackupFolder"
    Write-Info "Backup EXE: $BackupExePath"

    if (-not $Force -and -not $NoDialogs) {
        Write-Host ''
        Write-Host 'This will restore the selected AppIconChanger backup over the current EXE.' -ForegroundColor Yellow
        if (-not (Read-YesNo -Prompt 'Continue rollback?' -DefaultYes $false)) {
            throw 'Cancelled by user.'
        }
    }

    Stop-RunningExe -Path $ResolvedApp.ExePath

    $timestamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $currentBeforeRollback = Join-Path $BackupFolder "current-before-rollback-$timestamp-$([System.IO.Path]::GetFileName($ResolvedApp.ExePath))"
    if (Test-Path -LiteralPath $ResolvedApp.ExePath -PathType Leaf) {
        Copy-Item -LiteralPath $ResolvedApp.ExePath -Destination $currentBeforeRollback -Force
        Write-Ok "Current EXE saved before rollback: $currentBeforeRollback"
    }

    Copy-Item -LiteralPath $BackupExePath -Destination $ResolvedApp.ExePath -Force
    Write-Ok 'EXE restored from backup.'

    Restore-RuntimeAssetBackup -BackupFolder $BackupFolder

    $shortcutSyncTarget = $null
    if ($backupInfo.ContainsKey('Shortcut sync target')) {
        $shortcutSyncTarget = $backupInfo['Shortcut sync target']
    }

    $previousShortcutIcon = $null
    if ($backupInfo.ContainsKey('Previous shortcut IconLocation')) {
        $previousShortcutIcon = $backupInfo['Previous shortcut IconLocation']
    }

    if (-not [string]::IsNullOrWhiteSpace($shortcutSyncTarget) -and
        $shortcutSyncTarget -ne '<none>' -and
        $null -ne $previousShortcutIcon -and
        $previousShortcutIcon -ne '<none>') {
        if (Test-Path -LiteralPath $shortcutSyncTarget -PathType Leaf) {
            Set-ShortcutIconLocation -ShortcutPath $shortcutSyncTarget -IconLocation $previousShortcutIcon
            Write-Ok 'Shortcut IconLocation restored from backup info.'
            Write-Info "Restored shortcut: $shortcutSyncTarget"
        }
        else {
            Write-Host "Shortcut from backup info no longer exists: $shortcutSyncTarget" -ForegroundColor Yellow
        }
    }

    if ($backupInfo.ContainsKey('Shortcut icon file backup') -and $backupInfo.ContainsKey('Shortcut icon file restore target')) {
        $shortcutIconBackup = $backupInfo['Shortcut icon file backup']
        $shortcutIconRestoreTarget = $backupInfo['Shortcut icon file restore target']
        if (-not [string]::IsNullOrWhiteSpace($shortcutIconBackup) -and
            -not [string]::IsNullOrWhiteSpace($shortcutIconRestoreTarget) -and
            (Test-Path -LiteralPath $shortcutIconBackup -PathType Leaf)) {
            Copy-Item -LiteralPath $shortcutIconBackup -Destination $shortcutIconRestoreTarget -Force
            Write-Ok 'Shortcut icon file restored from icon-file backup.'
            Write-Info "Restored icon file: $shortcutIconRestoreTarget"
        }
    }

    if ($backupInfo.ContainsKey('Squirrel root icon backup') -and $backupInfo.ContainsKey('Squirrel root icon restore target')) {
        $squirrelRootIconBackup = $backupInfo['Squirrel root icon backup']
        $squirrelRootIconRestoreTarget = $backupInfo['Squirrel root icon restore target']
        if (-not [string]::IsNullOrWhiteSpace($squirrelRootIconBackup) -and
            -not [string]::IsNullOrWhiteSpace($squirrelRootIconRestoreTarget) -and
            (Test-Path -LiteralPath $squirrelRootIconBackup -PathType Leaf)) {
            Copy-FileRobust -SourcePath $squirrelRootIconBackup -DestinationPath $squirrelRootIconRestoreTarget
            Write-Ok 'Squirrel shortcut icon source restored from backup.'
            Write-Info "Restored Squirrel icon source: $squirrelRootIconRestoreTarget"
        }
    }

    if (-not $NoRefresh) {
        Refresh-ShellIconCache
    }

    Write-Host ''
    Write-Ok 'Rollback done.'
    Write-Host "Restored EXE: $($ResolvedApp.ExePath)"
    Write-Host "Used backup: $BackupExePath"
    Write-Host ''
    Write-Host 'Restart the app. If the taskbar still shows the old icon, unpin/re-pin it or sign out and sign back in.' -ForegroundColor Yellow
}

function Get-SelectedBackupRestoreTarget {
    param(
        [pscustomobject]$ResolvedApp,
        [string]$SelectionPath
    )

    $backupRoot = Get-ResolvedBackupRoot -ResolvedApp $ResolvedApp
    $exeFileName = [System.IO.Path]::GetFileName($ResolvedApp.ExePath)
    $cleanSelection = $SelectionPath.Trim()
    if (($cleanSelection.StartsWith('"') -and $cleanSelection.EndsWith('"')) -or ($cleanSelection.StartsWith("'") -and $cleanSelection.EndsWith("'"))) {
        $cleanSelection = $cleanSelection.Substring(1, $cleanSelection.Length - 2).Trim()
    }

    if ([string]::IsNullOrWhiteSpace($cleanSelection)) {
        throw 'Restore backup path is empty.'
    }

    $selectionItem = Get-Item -LiteralPath $cleanSelection -ErrorAction Stop
    $isChromePwa = Test-ResolvedAppKind -ResolvedApp $ResolvedApp -Kind 'chrome-pwa'
    $isStoreApp = Test-ResolvedAppKind -ResolvedApp $ResolvedApp -Kind 'msix-store'
    $isShortcutOnly = (Test-ResolvedAppKind -ResolvedApp $ResolvedApp -Kind 'system-launcher') -or
        (Test-ResolvedAppKind -ResolvedApp $ResolvedApp -Kind 'protected-system-exe')
    if ($selectionItem.PSIsContainer) {
        $backupFolder = $selectionItem.FullName
        if ($isChromePwa -or $isStoreApp -or $isShortcutOnly) {
            $requiredInfoFile = if ($isStoreApp) { 'store-assets-info.txt' } else { 'backup-info.txt' }
            if (-not (Test-Path -LiteralPath (Join-Path $backupFolder $requiredInfoFile) -PathType Leaf)) {
                throw "The selected backup folder does not contain $requiredInfoFile : $backupFolder"
            }
            return [pscustomobject]@{
                BackupFolder = $backupFolder
                BackupExePath = if ($isShortcutOnly -and (Test-Path -LiteralPath (Join-Path $backupFolder $exeFileName) -PathType Leaf)) { Join-Path $backupFolder $exeFileName } else { $null }
                SelectionDescription = $backupFolder
            }
        }

        $backupExePath = Join-Path $backupFolder $exeFileName
        if (-not (Test-Path -LiteralPath $backupExePath -PathType Leaf)) {
            throw "The selected backup folder does not contain $exeFileName : $backupFolder"
        }
        return [pscustomobject]@{
            BackupFolder = $backupFolder
            BackupExePath = $backupExePath
            SelectionDescription = $backupFolder
        }
    }

    $backupFile = $selectionItem.FullName
    $backupFolder = Split-Path -Parent $backupFile
    if ((Test-Path -LiteralPath $backupRoot -PathType Container) -and -not $backupFolder.StartsWith($backupRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
        Write-Info 'The selected file is outside the default AppIconChanger_Backups root. It will still be used if valid.'
    }

    if ($isChromePwa -or $isStoreApp -or $isShortcutOnly) {
        $requiredInfoFile = if ($isStoreApp) { 'store-assets-info.txt' } else { 'backup-info.txt' }
        if (-not (Test-Path -LiteralPath (Join-Path $backupFolder $requiredInfoFile) -PathType Leaf)) {
            throw "The selected backup file is not inside a valid AppIconChanger backup folder: $backupFolder"
        }
        return [pscustomobject]@{
            BackupFolder = $backupFolder
            BackupExePath = if ($isShortcutOnly -and [System.IO.Path]::GetExtension($backupFile).ToLowerInvariant() -eq '.exe') { $backupFile } else { $null }
            SelectionDescription = $backupFile
        }
    }

    if ([System.IO.Path]::GetExtension($backupFile).ToLowerInvariant() -ne '.exe') {
        $defaultBackupExePath = Join-Path $backupFolder $exeFileName
        if (-not (Test-Path -LiteralPath $defaultBackupExePath -PathType Leaf)) {
            throw "The selected file is not an EXE, and no $exeFileName was found in its folder: $backupFolder"
        }
        return [pscustomobject]@{
            BackupFolder = $backupFolder
            BackupExePath = $defaultBackupExePath
            SelectionDescription = $backupFile
        }
    }

    return [pscustomobject]@{
        BackupFolder = $backupFolder
        BackupExePath = $backupFile
        SelectionDescription = $backupFile
    }
}

function Restore-LatestExeBackup {
    param([pscustomobject]$ResolvedApp)

    $exePath = $ResolvedApp.ExePath
    $backupRoot = Get-ResolvedBackupRoot -ResolvedApp $ResolvedApp

    if (Test-ResolvedAppKind -ResolvedApp $ResolvedApp -Kind 'chrome-pwa') {
        if (-not (Test-Path -LiteralPath $backupRoot -PathType Container)) {
            throw "No AppIconChanger backup folder was found for: $exePath"
        }

        $backupFolders = @(Get-ChildItem -LiteralPath $backupRoot -Directory | Where-Object {
            Test-Path -LiteralPath (Join-Path $_.FullName 'backup-info.txt') -PathType Leaf
        } | Sort-Object Name -Descending)

        if ($backupFolders.Count -eq 0) {
            throw "No Chrome/PWA backup folders were found in: $backupRoot"
        }

        $latestBackupFolder = $backupFolders[0].FullName
        Invoke-ChromePwaRollback -ResolvedApp $ResolvedApp -BackupFolder $latestBackupFolder -SelectionDescription $latestBackupFolder
        return
    }

    if (Test-ResolvedAppKind -ResolvedApp $ResolvedApp -Kind 'msix-store') {
        if (-not (Test-Path -LiteralPath $backupRoot -PathType Container)) {
            throw "No AppIconChanger backup folder was found for: $exePath"
        }

        $backupFolders = @(Get-ChildItem -LiteralPath $backupRoot -Directory | Where-Object {
            Test-Path -LiteralPath (Join-Path $_.FullName 'store-assets-info.txt') -PathType Leaf
        } | Sort-Object Name -Descending)

        if ($backupFolders.Count -eq 0) {
            throw "No MSIX/UWP visual asset backup folders were found in: $backupRoot"
        }

        $latestBackupFolder = $backupFolders[0].FullName
        Invoke-StoreAppRollback -ResolvedApp $ResolvedApp -BackupFolder $latestBackupFolder -SelectionDescription $latestBackupFolder
        return
    }

    if (Test-ResolvedAppKind -ResolvedApp $ResolvedApp -Kind 'protected-system-exe') {
        throw 'Windows system executable selected directly. No EXE rollback will be attempted. Select the original .lnk shortcut or a shortcut-only backup folder to restore IconLocation.'
    }

    if (Test-ResolvedAppKind -ResolvedApp $ResolvedApp -Kind 'system-launcher') {
        $migrated = @(Ensure-SystemLauncherLegacyBackupsMigrated -ResolvedApp $ResolvedApp)
        foreach ($folder in $migrated) {
            Write-Info "Migrated legacy shortcut-only backup: $folder"
        }

        if (-not (Test-Path -LiteralPath $backupRoot -PathType Container)) {
            throw "No shortcut-only backup folders were found in: $backupRoot"
        }

        $backupFolders = @(Get-ChildItem -LiteralPath $backupRoot -Directory | Where-Object {
            Test-Path -LiteralPath (Join-Path $_.FullName 'backup-info.txt') -PathType Leaf
        } | Sort-Object Name -Descending)

        if ($backupFolders.Count -eq 0) {
            throw "No shortcut-only backup folders were found in: $backupRoot"
        }

        $latestBackupFolder = $backupFolders[0].FullName
        Invoke-ShortcutOnlyRollback -ResolvedApp $ResolvedApp -BackupFolder $latestBackupFolder -SelectionDescription $latestBackupFolder
        return
    }

    $exeFileName = [System.IO.Path]::GetFileName($exePath)
    if (-not (Test-Path -LiteralPath $backupRoot -PathType Container)) {
        throw "No AppIconChanger backup folder was found for: $exePath"
    }

    $backupFolders = @(Get-ChildItem -LiteralPath $backupRoot -Directory | Where-Object {
        Test-Path -LiteralPath (Join-Path $_.FullName $exeFileName) -PathType Leaf
    } | Sort-Object Name -Descending)

    if ($backupFolders.Count -eq 0) {
        throw "No backup EXE named $exeFileName was found in: $backupRoot"
    }

    $latestBackupFolder = $backupFolders[0].FullName
    $backupExePath = Join-Path $latestBackupFolder $exeFileName
    Invoke-ExeRollback -ResolvedApp $ResolvedApp -BackupFolder $latestBackupFolder -BackupExePath $backupExePath -SelectionDescription $latestBackupFolder
}

function Get-BackupRecords {
    param([pscustomobject]$ResolvedApp)

    $exePath = $ResolvedApp.ExePath
    $backupRoot = Get-ResolvedBackupRoot -ResolvedApp $ResolvedApp
    $exeFileName = [System.IO.Path]::GetFileName($exePath)

    if (Test-ResolvedAppKind -ResolvedApp $ResolvedApp -Kind 'system-launcher') {
        [void](Ensure-SystemLauncherLegacyBackupsMigrated -ResolvedApp $ResolvedApp)
    }

    if (-not (Test-Path -LiteralPath $backupRoot -PathType Container)) {
        return @()
    }

    if (Test-ResolvedAppKind -ResolvedApp $ResolvedApp -Kind 'chrome-pwa') {
        $records = foreach ($folder in Get-ChildItem -LiteralPath $backupRoot -Directory | Sort-Object Name -Descending) {
            $infoPath = Join-Path $folder.FullName 'backup-info.txt'
            if (-not (Test-Path -LiteralPath $infoPath -PathType Leaf)) {
                continue
            }

            $info = Read-BackupInfo -BackupFolder $folder.FullName
            [pscustomobject]@{
                Created = if ($info.ContainsKey('Created')) { $info['Created'] } else { $folder.Name }
                BackupType = 'pwa'
                AppKind = if ($info.ContainsKey('App kind')) { $info['App kind'] } else { 'chrome-pwa' }
                RiskLevel = if ($info.ContainsKey('Risk level')) { $info['Risk level'] } else { 'medium' }
                Folder = $folder.FullName
                BackupExe = '<chrome-pwa-icon-source>'
                InputApp = if ($info.ContainsKey('Shortcut')) { $info['Shortcut'] } else { $ResolvedApp.InputPath }
                ResolvedExe = $exePath
                ShortcutSync = if ($info.ContainsKey('Shortcut')) { $info['Shortcut'] } else { $ResolvedApp.InputPath }
                HasRuntimeAssets = $true
                HasBackupInfo = $true
            }
        }

        return @($records)
    }

    if (Test-ResolvedAppKind -ResolvedApp $ResolvedApp -Kind 'msix-store') {
        $records = foreach ($folder in Get-ChildItem -LiteralPath $backupRoot -Directory | Sort-Object Name -Descending) {
            $infoPath = Join-Path $folder.FullName 'store-assets-info.txt'
            if (-not (Test-Path -LiteralPath $infoPath -PathType Leaf)) {
                continue
            }

            [pscustomobject]@{
                Created = $folder.Name
                BackupType = 'msix'
                AppKind = 'msix-store'
                RiskLevel = 'extreme experimental'
                Folder = $folder.FullName
                BackupExe = '<msix-visual-assets>'
                InputApp = $ResolvedApp.InputPath
                ResolvedExe = $exePath
                ShortcutSync = '<none>'
                HasRuntimeAssets = $true
                HasBackupInfo = $true
            }
        }

        return @($records)
    }

    if ((Test-ResolvedAppKind -ResolvedApp $ResolvedApp -Kind 'system-launcher') -or
        (Test-ResolvedAppKind -ResolvedApp $ResolvedApp -Kind 'protected-system-exe')) {
        $records = foreach ($folder in Get-ChildItem -LiteralPath $backupRoot -Directory | Sort-Object Name -Descending) {
            $infoPath = Join-Path $folder.FullName 'backup-info.txt'
            if (-not (Test-Path -LiteralPath $infoPath -PathType Leaf)) {
                continue
            }

            $info = Read-BackupInfo -BackupFolder $folder.FullName
            [pscustomobject]@{
                Created = if ($info.ContainsKey('Created')) { $info['Created'] } else { $folder.Name }
                BackupType = 'shortcut-only'
                AppKind = if ($info.ContainsKey('App kind')) { $info['App kind'] } else { $ResolvedApp.AppKind }
                RiskLevel = if ($info.ContainsKey('Risk level')) { $info['Risk level'] } else { 'safe' }
                Folder = $folder.FullName
                BackupExe = '<shortcut-only>'
                InputApp = if ($info.ContainsKey('Input app')) { $info['Input app'] } else { $ResolvedApp.InputPath }
                ResolvedExe = $exePath
                ShortcutSync = if ($info.ContainsKey('Shortcut sync target')) { $info['Shortcut sync target'] } else { $ResolvedApp.InputPath }
                HasRuntimeAssets = $false
                HasBackupInfo = $true
            }
        }

        return @($records)
    }

    $records = foreach ($folder in Get-ChildItem -LiteralPath $backupRoot -Directory | Sort-Object Name -Descending) {
        $backupExe = Join-Path $folder.FullName $exeFileName
        if (-not (Test-Path -LiteralPath $backupExe -PathType Leaf)) {
            continue
        }

        $info = Read-BackupInfo -BackupFolder $folder.FullName
        $appKind = if ($info.ContainsKey('App kind')) { $info['App kind'] } else { $ResolvedApp.AppKind }
        $hasRuntimeAssets = (Test-Path -LiteralPath (Join-Path $folder.FullName 'runtime-assets-info.txt') -PathType Leaf)
        $backupType = if ($appKind -eq 'squirrel') { 'squirrel' } else { 'exe' }
        [pscustomobject]@{
            Created = if ($info.ContainsKey('Created')) { $info['Created'] } else { $folder.Name }
            BackupType = $backupType
            AppKind = $appKind
            RiskLevel = if ($info.ContainsKey('Risk level')) { $info['Risk level'] } else { 'normal' }
            Folder = $folder.FullName
            BackupExe = $backupExe
            InputApp = if ($info.ContainsKey('Input app')) { $info['Input app'] } else { '<unknown>' }
            ResolvedExe = if ($info.ContainsKey('Resolved EXE')) { $info['Resolved EXE'] } else { $exePath }
            ShortcutSync = if ($info.ContainsKey('Shortcut sync target')) { $info['Shortcut sync target'] } else { '<none>' }
            HasRuntimeAssets = $hasRuntimeAssets
            HasBackupInfo = (Test-Path -LiteralPath (Join-Path $folder.FullName 'backup-info.txt') -PathType Leaf)
        }
    }

    return @($records)
}

function Test-BackupRecordMatchesType {
    param(
        [pscustomobject]$Record,
        [string]$Type
    )

    if ([string]::IsNullOrWhiteSpace($Type) -or $Type -eq 'all') {
        return $true
    }

    if ($Type -eq 'runtime') {
        return [bool]$Record.HasRuntimeAssets
    }

    return [string]::Equals([string]$Record.BackupType, $Type, [System.StringComparison]::OrdinalIgnoreCase)
}

function Get-FilteredBackupRecords {
    param(
        [pscustomobject]$ResolvedApp,
        [string]$Type
    )

    return @(Get-BackupRecords -ResolvedApp $ResolvedApp | Where-Object {
        Test-BackupRecordMatchesType -Record $_ -Type $Type
    })
}

function Show-BackupRecords {
    param(
        [pscustomobject]$ResolvedApp,
        [string]$Type = 'all'
    )

    Write-Host ''
    Write-Host 'AppIconChanger Backups' -ForegroundColor White
    Write-Host '======================' -ForegroundColor White
    Write-Info "Resolved EXE: $($ResolvedApp.ExePath)"
    Write-Info "Backup type filter: $Type"

    $records = @(Get-FilteredBackupRecords -ResolvedApp $ResolvedApp -Type $Type)
    if ($records.Count -eq 0) {
        Write-Host 'No backups were found.'
        return
    }

    $records | Select-Object Created, BackupType, AppKind, RiskLevel, HasRuntimeAssets, ResolvedExe, ShortcutSync, Folder | Format-Table -AutoSize
}

function Test-PathIsSafeBackupChild {
    param(
        [string]$RootPath,
        [string]$ChildPath
    )

    if ([string]::IsNullOrWhiteSpace($RootPath) -or [string]::IsNullOrWhiteSpace($ChildPath)) {
        return $false
    }

    $rootFull = [System.IO.Path]::GetFullPath($RootPath).TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
    $childFull = [System.IO.Path]::GetFullPath($ChildPath).TrimEnd('\', '/')
    if ($childFull.Length -le $rootFull.Length) {
        return $false
    }

    return $childFull.StartsWith($rootFull, [System.StringComparison]::OrdinalIgnoreCase)
}

function Invoke-BackupCleanup {
    param(
        [pscustomobject]$ResolvedApp,
        [string]$Type = 'all',
        [int]$Keep = 10,
        [switch]$PreviewOnly
    )

    if ($Keep -lt 0) {
        throw '-KeepBackups must be 0 or greater.'
    }

    $backupRoot = Get-ResolvedBackupRoot -ResolvedApp $ResolvedApp
    Write-Host ''
    Write-Host 'AppIconChanger Backup Cleanup' -ForegroundColor White
    Write-Host '=============================' -ForegroundColor White
    Write-Info "Resolved EXE: $($ResolvedApp.ExePath)"
    Write-Info "Backup root: $backupRoot"
    Write-Info "Backup type filter: $Type"
    Write-Info "Keep newest: $Keep"
    Write-Info "Mode: $(if ($PreviewOnly) { 'preview only' } else { 'delete old backups' })"

    if (-not (Test-Path -LiteralPath $backupRoot -PathType Container)) {
        Write-Host 'No backup root was found.'
        return
    }

    $records = @(Get-FilteredBackupRecords -ResolvedApp $ResolvedApp -Type $Type)
    if ($records.Count -eq 0) {
        Write-Host 'No matching backups were found.'
        return
    }

    $deleteCandidates = @($records | Select-Object -Skip $Keep)
    $keepRecords = @($records | Select-Object -First $Keep)

    Write-Host ''
    Write-Host 'Kept backups / 保留备份' -ForegroundColor Cyan
    if ($keepRecords.Count -eq 0) {
        Write-Host '<none>'
    }
    else {
        $keepRecords | Select-Object Created, BackupType, AppKind, HasRuntimeAssets, Folder | Format-Table -AutoSize
    }

    Write-Host ''
    Write-Host 'Cleanup candidates / 待清理备份' -ForegroundColor Yellow
    if ($deleteCandidates.Count -eq 0) {
        Write-Host 'No backups need cleanup.'
        return
    }

    $deleteCandidates | Select-Object Created, BackupType, AppKind, HasRuntimeAssets, Folder | Format-Table -AutoSize
    if ($PreviewOnly) {
        Write-Host ''
        Write-Host '[OK] Preview only. No backups were deleted.' -ForegroundColor Green
        return
    }

    foreach ($record in $deleteCandidates) {
        $folder = [string]$record.Folder
        if (-not (Test-PathIsSafeBackupChild -RootPath $backupRoot -ChildPath $folder)) {
            throw "Refusing to delete a backup folder outside the backup root: $folder"
        }
        if (-not (Test-Path -LiteralPath $folder -PathType Container)) {
            continue
        }

        Remove-Item -LiteralPath $folder -Recurse -Force
        Write-Ok "Deleted backup: $folder"
    }

    Write-Host ''
    Write-Host '[OK] Backup cleanup completed.' -ForegroundColor Green
}

function Test-PathLikelyNeedsAdmin {
    param([string]$Path)

    if ([string]::IsNullOrWhiteSpace($Path)) {
        return $false
    }

    $cleanPath = Resolve-Path -LiteralPath $Path -ErrorAction SilentlyContinue
    if ($cleanPath) {
        $Path = $cleanPath.Path
    }

    $protectedRoots = @(
        [Environment]::GetFolderPath('ProgramFiles'),
        [Environment]::GetFolderPath('ProgramFilesX86'),
        [Environment]::GetFolderPath('CommonDesktopDirectory'),
        [Environment]::GetFolderPath('CommonStartMenu'),
        $env:windir
    ) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }

    foreach ($root in $protectedRoots) {
        $normalizedRoot = $root.TrimEnd('\') + '\'
        if ($Path.StartsWith($normalizedRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
            return $true
        }
    }

    return $false
}

function Get-ImageSignatureSummary {
    param([string]$Path)

    if ([string]::IsNullOrWhiteSpace($Path)) {
        return '<not selected>'
    }

    $imageFile = Resolve-FilePath -Path $Path -Label 'Image'
    [byte[]]$bytes = [System.IO.File]::ReadAllBytes($imageFile)
    if ($bytes.Length -ge 4 -and $bytes[0] -eq 0 -and $bytes[1] -eq 0 -and $bytes[2] -eq 1 -and $bytes[3] -eq 0) {
        return 'Real ICO'
    }
    if ($bytes.Length -ge 8 -and $bytes[0] -eq 0x89 -and $bytes[1] -eq 0x50 -and $bytes[2] -eq 0x4E -and $bytes[3] -eq 0x47) {
        return 'PNG'
    }
    if ($bytes.Length -ge 2 -and $bytes[0] -eq 0xFF -and $bytes[1] -eq 0xD8) {
        return 'JPEG'
    }
    return 'Other readable image or unknown signature'
}

function Show-PatchPlan {
    param(
        [pscustomobject]$ResolvedApp,
        [string]$InputAppPath,
        [string]$ImagePath,
        [switch]$PatchRuntimeAssets
    )

    $exePath = $ResolvedApp.ExePath
    $isChromePwa = Test-ResolvedAppKind -ResolvedApp $ResolvedApp -Kind 'chrome-pwa'
    $isSquirrel = Test-ResolvedAppKind -ResolvedApp $ResolvedApp -Kind 'squirrel'
    $isStoreApp = Test-ResolvedAppKind -ResolvedApp $ResolvedApp -Kind 'msix-store'
    $isSystemLauncher = Test-ResolvedAppKind -ResolvedApp $ResolvedApp -Kind 'system-launcher'
    $isProtectedSystemExe = Test-ResolvedAppKind -ResolvedApp $ResolvedApp -Kind 'protected-system-exe'
    $profile = Get-AppDetectionProfile -ResolvedApp $ResolvedApp -ExperimentalDepth $ExperimentalAssetScanDepth
    $backupRoot = Get-ResolvedBackupRoot -ResolvedApp $ResolvedApp
    $syncShortcutPath = $null
    if ([System.IO.Path]::GetExtension($InputAppPath).ToLowerInvariant() -eq '.lnk') {
        $syncShortcutPath = $InputAppPath
    }

    [object[]]$assetTargets = if ($isChromePwa) {
        @()
    }
    elseif ($isSystemLauncher -or $isProtectedSystemExe) {
        @()
    }
    elseif ($isStoreApp) {
        @(Get-StoreVisualAssetTargets -StoreInfo $ResolvedApp.StoreAppInfo)
    }
    else {
        @(Get-RuntimeAssetIconTargetsForExe -ExePath $exePath -ExperimentalDepth $ExperimentalAssetScanDepth)
    }
    if ($null -eq $assetTargets) {
        $assetTargets = @()
    }
    else {
        $assetTargets = @($assetTargets)
    }
    $assetTargetCount = @($assetTargets).Length
    $needsAdmin = if ($isSystemLauncher) {
        ($syncShortcutPath -and (Test-PathLikelyNeedsAdmin -Path $syncShortcutPath))
    }
    else {
        (Test-PathLikelyNeedsAdmin -Path $exePath) -or ($syncShortcutPath -and (Test-PathLikelyNeedsAdmin -Path $syncShortcutPath))
    }

    Write-Host ''
    Write-Host 'AppIconChanger Plan' -ForegroundColor White
    Write-Host '===================' -ForegroundColor White
    Write-Host "Input: $InputAppPath"
    Write-Host "Resolved EXE: $exePath"
    Write-Host "Detection reason: $($ResolvedApp.Reason)"
    Write-Host "AppKind: $($profile.AppKind)"
    Write-Host "MechanismCatalogVersion: $($profile.MechanismCatalogVersion)"
    Write-Host "MechanismRule: $($profile.MechanismRule.RuleId)"
    Write-Host "MechanismLabel: $($profile.MechanismRule.Label)"
    Write-Host "MechanismRecognition: $($profile.MechanismRule.Recognition)"
    Write-Host "MechanismStableStrategy: $(Join-DetectionList -Values $profile.MechanismRule.StableStrategy)"
    Write-Host "MechanismDisabledReason: $($profile.MechanismRule.DisabledReason)"
    Write-Host "MechanismRollback: $($profile.MechanismRule.RollbackStrategy)"
    Write-Host "MechanismUpdateRisk: $($profile.MechanismRule.UpdateRisk)"
    Write-Host "Confidence: $($profile.Confidence)"
    Write-Host "RiskLevel: $($profile.RiskLevel)"
    Write-Host "RecommendedActions: $(Join-DetectionList -Values $profile.RecommendedActions)"
    Write-Host "DisabledActions: $(Join-DetectionList -Values $profile.DisabledActions)"
    Write-Host "Image: $(if ([string]::IsNullOrWhiteSpace($ImagePath)) { '<not selected>' } else { (Resolve-FilePath -Path $ImagePath -Label 'Image') })"
    Write-Host "Image signature: $(Get-ImageSignatureSummary -Path $ImagePath)"
    Write-Host "Shortcut to sync: $(if ($syncShortcutPath) { $syncShortcutPath } else { '<none>' })"
    Write-Host "Backup root: $backupRoot"
    Write-Host "Needs admin: $(if ($needsAdmin) { 'likely yes' } else { 'not obvious' })"
    if ($isChromePwa) {
        Write-Host 'App type: Chrome/PWA shortcut'
        Write-Host 'Will patch EXE icon resource: no (Chrome host EXE is shared and must not be modified)'
        Write-Host "Chrome/PWA app id: $($ResolvedApp.ChromePwaInfo.AppId)"
        Write-Host "Chrome/PWA icon source: $($ResolvedApp.ChromePwaInfo.IconPath)"
        Write-Host "Chrome/PWA md5 file: $($ResolvedApp.ChromePwaInfo.Md5Path)"
    }
    elseif ($isStoreApp) {
        Write-Host 'App type: MSIX/UWP/Store package'
        Write-Host 'Will patch EXE icon resource: no'
        Write-Host 'Will patch package visual assets: yes (extreme experimental)'
        Write-Host "Package full name: $($ResolvedApp.StoreAppInfo.PackageFullName)"
        Write-Host "Install location: $($ResolvedApp.StoreAppInfo.InstallLocation)"
        Write-Host "Manifest: $($ResolvedApp.StoreAppInfo.ManifestPath)"
        Write-Host "Visual asset files: $(if ($assetTargetCount -gt 0) { ($assetTargets.FullName -join '; ') } else { '<none>' })"
    }
    elseif ($isSystemLauncher) {
        Write-Host 'App type: Windows system launcher shortcut'
        Write-Host 'Will patch EXE icon resource: no (Windows system host EXE is shared/protected)'
        Write-Host 'Will update shortcut IconLocation only: yes'
        Write-Host 'Will sync runtime assets: no'
        Write-Host 'Runtime asset files: <none>'
    }
    elseif ($isProtectedSystemExe) {
        Write-Host 'App type: Windows system executable'
        Write-Host 'Will patch EXE icon resource: no'
        Write-Host 'Will sync runtime assets: no'
        Write-Host 'Runtime asset files: <none>'
    }
    elseif ($isSquirrel) {
        Write-Host 'App type: Squirrel/Update.exe shortcut'
        Write-Host "Launcher EXE: $($ResolvedApp.SquirrelInfo.UpdateExePath)"
        Write-Host "Process start EXE: $($ResolvedApp.SquirrelInfo.ProcessExePath)"
        Write-Host "Shortcut icon source: $(if ($ResolvedApp.SquirrelInfo.IconPath) { $ResolvedApp.SquirrelInfo.IconPath } else { '<none>' })"
        Write-Host 'Will patch EXE icon resource: yes'
        Write-Host "Will sync runtime assets: $(if ($PatchRuntimeAssets) { 'yes' } else { 'no' })"
        Write-Host "Experimental asset scan depth: $ExperimentalAssetScanDepth"
        Write-Host 'Will sync shortcut icon source: yes'
        if ($PatchRuntimeAssets) {
            Write-Host "Runtime asset files: $(if ($assetTargetCount -gt 0) { ($assetTargets.FullName -join '; ') } else { '<none>' })"
        }
    }
    else {
        Write-Host 'Will patch EXE icon resource: yes'
        Write-Host "Will sync runtime assets: $(if ($PatchRuntimeAssets) { 'yes' } else { 'no' })"
        Write-Host "Experimental asset scan depth: $ExperimentalAssetScanDepth"
        if ($PatchRuntimeAssets) {
            Write-Host "Runtime asset files: $(if ($assetTargetCount -gt 0) { ($assetTargets.FullName -join '; ') } else { '<none>' })"
        }
    }
    Write-Host ''
    Write-Host 'Risk summary:' -ForegroundColor Yellow
    if ($isChromePwa) {
        Write-Host '- Chrome/PWA shortcuts use a Web Applications icon source; Chrome may regenerate this from the web app manifest.'
    }
    elseif ($isStoreApp) {
        Write-Host '- MSIX/UWP visual asset patching is an extreme experimental path; permissions, package integrity, and app updates can prevent or undo it.'
    }
    elseif ($isSystemLauncher) {
        Write-Host '- This shortcut launches through a Windows system host such as WSL, cmd, PowerShell, or Explorer. AppIconChanger will not modify that shared system EXE.'
    }
    elseif ($isProtectedSystemExe) {
        Write-Host '- Windows system executables are protected/shared. AppIconChanger will not modify them.'
    }
    elseif ($isSquirrel) {
        Write-Host '- Squirrel apps use Update.exe shortcuts and app-* version folders; app updates may create a new version folder and overwrite icons.'
    }
    else {
        Write-Host '- EXE patching can invalidate software signatures and may be overwritten by app updates.'
    }
    if (-not $isChromePwa -and -not $isSystemLauncher -and -not $isProtectedSystemExe -and $PatchRuntimeAssets -and $assetTargetCount -eq 0) {
        Write-Host '- Runtime asset option is selected, but no supported runtime icon assets were found.'
    }
    if ($ExperimentalAssetScanDepth -eq 'Medium') {
        Write-Host '- Medium experimental scan can modify icon-like files in common resource folders.'
    }
    elseif ($ExperimentalAssetScanDepth -eq 'Deep') {
        Write-Host '- Deep experimental scan can modify many image files; review the listed targets carefully before applying.'
    }
    if ($needsAdmin) {
        Write-Host '- Administrator permission is likely required.'
    }
}

function Stop-RunningExe {
    param([string]$Path)

    $running = @(Get-Process -ErrorAction SilentlyContinue | Where-Object {
        try { $_.Path -and ((Get-Item -LiteralPath $_.Path).FullName -ieq $Path) } catch { $false }
    })

    if ($running.Count -eq 0) {
        return
    }

    Write-Host ''
    Write-Host 'The target exe is currently running:' -ForegroundColor Yellow
    $running | Select-Object ProcessName, Id, MainWindowTitle | Format-Table -AutoSize

    if ($Force) {
        $running | Stop-Process -Force
        Start-Sleep -Milliseconds 500
        return
    }

    if ($NoDialogs) {
        throw 'Target exe is running. Close it first or rerun with -Force.'
    }

    if (Read-YesNo -Prompt 'Close it now?' -DefaultYes $false) {
        $running | Stop-Process -Force
        Start-Sleep -Milliseconds 500
    }
    else {
        throw 'Target exe is still running. Close it before patching.'
    }
}

try {
    Write-Host ''
    Write-Host 'Patch EXE Icon - Advanced' -ForegroundColor White
    Write-Host '=========================' -ForegroundColor White
    if ($DetectOnly) {
        Write-Host 'Detection only. No files will be modified.' -ForegroundColor Yellow
    }
    elseif ($PlanOnly) {
        Write-Host 'Plan only. No files will be modified.' -ForegroundColor Yellow
    }
    elseif ($ListBackups) {
        Write-Host 'Backup listing only. No files will be modified.' -ForegroundColor Yellow
    }
    elseif ($PreviewCleanup) {
        Write-Host 'Backup cleanup preview only. No files will be modified.' -ForegroundColor Yellow
    }
    elseif ($CleanupBackups) {
        Write-Host 'This deletes old AppIconChanger backup folders after keeping the newest backups.' -ForegroundColor Yellow
    }
    elseif ($RestoreLatest -or -not [string]::IsNullOrWhiteSpace($RestoreBackupPath)) {
        Write-Host 'This restores the target EXE from a backup. The current EXE is saved first.' -ForegroundColor Yellow
    }
    else {
        Write-Host 'This modifies the program EXE resource. A backup is created first.' -ForegroundColor Yellow
    }
    Write-Host ''

    if (-not [string]::IsNullOrWhiteSpace($ExePath) -and -not [string]::IsNullOrWhiteSpace($ImagePath)) {
        $firstExtension = [System.IO.Path]::GetExtension($ExePath).ToLowerInvariant()
        $secondExtension = [System.IO.Path]::GetExtension($ImagePath).ToLowerInvariant()
        $appExtensions = @('.exe', '.lnk')
        if ($firstExtension -notin $appExtensions -and $secondExtension -in $appExtensions) {
            $tempPath = $ExePath
            $ExePath = $ImagePath
            $ImagePath = $tempPath
        }
    }

    if ([string]::IsNullOrWhiteSpace($ExePath)) {
        if ($NoDialogs) {
            throw 'Application path is required when -NoDialogs is used.'
        }

        $ExePath = Select-ExistingFile -Title 'Select a program EXE or shortcut' -Filter 'Program or shortcut (*.exe;*.lnk)|*.exe;*.lnk|Program (*.exe)|*.exe|Shortcut (*.lnk)|*.lnk' -InitialDirectory 'C:\'
    }

    if ($RestoreLatest -and -not [string]::IsNullOrWhiteSpace($RestoreBackupPath)) {
        throw 'Use either -RestoreLatest or -RestoreBackupPath, not both.'
    }

    $cleanupMode = $PreviewCleanup -or $CleanupBackups

    if ($PlanOnly -and ($RestoreLatest -or -not [string]::IsNullOrWhiteSpace($RestoreBackupPath) -or $ListBackups -or $DetectOnly -or $cleanupMode)) {
        throw 'Use -PlanOnly only for patch planning, not backup listing or rollback.'
    }

    if ($DetectOnly -and ($RestoreLatest -or -not [string]::IsNullOrWhiteSpace($RestoreBackupPath) -or $ListBackups -or $cleanupMode)) {
        throw 'Use -DetectOnly only for application detection, not backup listing or rollback.'
    }

    if ($ListBackups -and ($RestoreLatest -or -not [string]::IsNullOrWhiteSpace($RestoreBackupPath) -or $cleanupMode)) {
        throw 'Use -ListBackups only for listing backups, not rollback.'
    }

    if ($cleanupMode -and ($RestoreLatest -or -not [string]::IsNullOrWhiteSpace($RestoreBackupPath))) {
        throw 'Use backup cleanup only for cleanup, not rollback.'
    }

    if ($ListBackups) {
        $resolvedApp = Resolve-AppExecutable -InputPath $ExePath
        Show-BackupRecords -ResolvedApp $resolvedApp -Type $BackupType
        exit 0
    }

    if ($cleanupMode) {
        $resolvedApp = Resolve-AppExecutable -InputPath $ExePath
        Invoke-BackupCleanup -ResolvedApp $resolvedApp -Type $BackupType -Keep $KeepBackups -PreviewOnly:$PreviewCleanup
        exit 0
    }

    if ($DetectOnly) {
        $resolvedApp = Resolve-AppExecutable -InputPath $ExePath
        Show-AppDetection -ResolvedApp $resolvedApp
        exit 0
    }

    if ($PlanOnly) {
        $resolvedApp = Resolve-AppExecutable -InputPath $ExePath
        Show-PatchPlan -ResolvedApp $resolvedApp -InputAppPath $resolvedApp.InputPath -ImagePath $ImagePath -PatchRuntimeAssets:$PatchRuntimeAssets
        exit 0
    }

    if ($RestoreLatest) {
        $resolvedApp = Resolve-AppExecutable -InputPath $ExePath
        Restore-LatestExeBackup -ResolvedApp $resolvedApp
        exit 0
    }

    if (-not [string]::IsNullOrWhiteSpace($RestoreBackupPath)) {
        $resolvedApp = Resolve-AppExecutable -InputPath $ExePath
        $selectedBackup = Get-SelectedBackupRestoreTarget -ResolvedApp $resolvedApp -SelectionPath $RestoreBackupPath
        if (Test-ResolvedAppKind -ResolvedApp $resolvedApp -Kind 'chrome-pwa') {
            Invoke-ChromePwaRollback -ResolvedApp $resolvedApp -BackupFolder $selectedBackup.BackupFolder -SelectionDescription $selectedBackup.SelectionDescription
        }
        elseif (Test-ResolvedAppKind -ResolvedApp $resolvedApp -Kind 'msix-store') {
            Invoke-StoreAppRollback -ResolvedApp $resolvedApp -BackupFolder $selectedBackup.BackupFolder -SelectionDescription $selectedBackup.SelectionDescription
        }
        elseif ((Test-ResolvedAppKind -ResolvedApp $resolvedApp -Kind 'system-launcher') -or
            (Test-ResolvedAppKind -ResolvedApp $resolvedApp -Kind 'protected-system-exe')) {
            Invoke-ShortcutOnlyRollback -ResolvedApp $resolvedApp -BackupFolder $selectedBackup.BackupFolder -SelectionDescription $selectedBackup.SelectionDescription
        }
        else {
            Invoke-ExeRollback -ResolvedApp $resolvedApp -BackupFolder $selectedBackup.BackupFolder -BackupExePath $selectedBackup.BackupExePath -SelectionDescription $selectedBackup.SelectionDescription
        }
        exit 0
    }

    if ([string]::IsNullOrWhiteSpace($ImagePath)) {
        if ($NoDialogs) {
            throw 'Image path is required when -NoDialogs is used.'
        }

        $ImagePath = Select-ExistingFile -Title 'Select an image or ICO file' -Filter 'Images and icons (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.ico)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.ico|All files (*.*)|*.*' -InitialDirectory ([Environment]::GetFolderPath('MyPictures'))
    }

    $resolvedApp = Resolve-AppExecutable -InputPath $ExePath
    $inputAppPath = $resolvedApp.InputPath
    $ExePath = $resolvedApp.ExePath
    $ImagePath = Resolve-FilePath -Path $ImagePath -Label 'Image'

    if ([string]::IsNullOrWhiteSpace($OutputIconPath)) {
        $exeName = [System.IO.Path]::GetFileNameWithoutExtension($ExePath)
        $safeName = Get-SafeFileNamePart -Value $exeName
        $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
        $OutputIconPath = Join-Path $IconStore "$safeName.exe-icon-$stamp.ico"
    }
    else {
        $parent = Split-Path -Parent $OutputIconPath
        if ($parent) {
            New-Item -ItemType Directory -Force -Path $parent | Out-Null
        }
    }

    Write-Info "Input app: $inputAppPath"
    Write-Info "Resolved EXE: $ExePath"
    Write-Info "Detection reason: $($resolvedApp.Reason)"
    Write-Info "Source image: $ImagePath"
    Write-Info "Icon file: $OutputIconPath"
    $syncShortcutPath = $null
    if ([System.IO.Path]::GetExtension($inputAppPath).ToLowerInvariant() -eq '.lnk') {
        $syncShortcutPath = $inputAppPath
        Write-Info "Shortcut sync target: $syncShortcutPath"
    }
    $previousShortcutIcon = $null
    if ($syncShortcutPath) {
        $previousShortcutIcon = Get-ShortcutIconLocation -ShortcutPath $syncShortcutPath
        Write-Info "Current shortcut IconLocation: $previousShortcutIcon"
    }
    $detectionProfile = Get-AppDetectionProfile -ResolvedApp $resolvedApp -ExperimentalDepth $ExperimentalAssetScanDepth

    if (Test-ResolvedAppKind -ResolvedApp $resolvedApp -Kind 'protected-system-exe') {
        throw 'This is a Windows system executable. AppIconChanger will not patch or restore files under the Windows system directory.'
    }

    $imageExtension = [System.IO.Path]::GetExtension($ImagePath).ToLowerInvariant()
    if ($imageExtension -eq '.ico') {
        if (-not (Test-RealIco -Path $ImagePath)) {
            throw 'This file ends with .ico, but it is not a real Windows ICO file. Use a PNG/JPG source or a real ICO file.'
        }

        Copy-Item -LiteralPath $ImagePath -Destination $OutputIconPath -Force
        Write-Ok 'Real ICO file copied.'
    }
    else {
        Convert-ImageToIco -SourcePath $ImagePath -DestinationPath $OutputIconPath
        Write-Ok 'Image converted to a real multi-size ICO file.'
    }

    if (Test-ResolvedAppKind -ResolvedApp $resolvedApp -Kind 'system-launcher') {
        Write-Info 'Windows system launcher shortcut detected. Skipping EXE resource patch.'
        Invoke-ShortcutOnlyPatch -ResolvedApp $resolvedApp -ShortcutPath $inputAppPath -ImagePath $ImagePath -OutputIconPath $OutputIconPath -PreviousShortcutIcon $previousShortcutIcon
        exit 0
    }

    if (Test-ResolvedAppKind -ResolvedApp $resolvedApp -Kind 'msix-store') {
        if (-not $ExperimentalStoreApps) {
            throw 'MSIX/UWP handling requires -ExperimentalStoreApps.'
        }

        if (-not $Force -and -not $NoDialogs) {
            Write-Host ''
            Write-Host 'MSIX/UWP visual asset patching is extremely experimental.' -ForegroundColor Yellow
            Write-Host 'It can fail because of permissions, package integrity, or app updates. It may be undone by Store updates.' -ForegroundColor Yellow
            if (-not (Read-YesNo -Prompt 'Continue after creating a backup?' -DefaultYes $false)) {
                throw 'Cancelled by user.'
            }
        }

        $timestamp = Get-Date -Format 'yyyyMMdd-HHmmss'
        $backupRoot = Get-ResolvedBackupRoot -ResolvedApp $resolvedApp
        $backupFolder = Join-Path $backupRoot $timestamp
        New-Item -ItemType Directory -Force -Path $backupFolder | Out-Null

        @(
            'AppIconChanger MSIX/UWP backup'
            "Created: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
            "Input app: $inputAppPath"
            "Package full name: $($resolvedApp.StoreAppInfo.PackageFullName)"
            "Install location: $($resolvedApp.StoreAppInfo.InstallLocation)"
            "Manifest: $($resolvedApp.StoreAppInfo.ManifestPath)"
            "App kind: $($detectionProfile.AppKind)"
            "Detection confidence: $($detectionProfile.Confidence)"
            "Risk level: $($detectionProfile.RiskLevel)"
            "Recommended actions: $(Join-DetectionList -Values $detectionProfile.RecommendedActions)"
            "Disabled actions: $(Join-DetectionList -Values $detectionProfile.DisabledActions)"
            "Mechanism catalog version: $($detectionProfile.MechanismCatalogVersion)"
            "Mechanism rule: $($detectionProfile.MechanismRule.RuleId)"
            "Mechanism label: $($detectionProfile.MechanismRule.Label)"
            "Mechanism rollback: $($detectionProfile.MechanismRule.RollbackStrategy)"
            "Source image: $ImagePath"
            "Icon file: $OutputIconPath"
            "Detection reason: $($resolvedApp.Reason)"
            'Risk level: extreme experimental'
        ) | Set-Content -LiteralPath (Join-Path $backupFolder 'backup-info.txt') -Encoding UTF8

        $storeResult = Patch-StoreVisualAssets -ResolvedApp $resolvedApp -IconPath $OutputIconPath -BackupFolder $backupFolder
        if (-not $NoRefresh) {
            Refresh-ShellIconCache
        }

        Write-Host ''
        Write-Ok 'Done.'
        Write-Host "Backup folder: $backupFolder"
        Write-Host "New icon path: $OutputIconPath"
        if ($storeResult) {
            Write-Host "Synced MSIX/UWP visual assets: $($storeResult.AssetDirectory)"
        }
        Write-Host ''
        Write-Host 'Restart the app. Store/MSIX updates may overwrite these files.' -ForegroundColor Yellow
        exit 0
    }

    if (Test-ResolvedAppKind -ResolvedApp $resolvedApp -Kind 'chrome-pwa') {
        $changeScript = Join-Path $ScriptRoot 'Change-App-Icon.ps1'
        if (-not (Test-Path -LiteralPath $changeScript -PathType Leaf)) {
            throw "Chrome/PWA shortcut handling requires Change-App-Icon.ps1: $changeScript"
        }

        Write-Info 'Chrome/PWA shortcut detected. Skipping Chrome host EXE resource patch.'
        Write-Info 'Delegating to shortcut/PWA icon-source updater.'
        $changeArgs = New-Object System.Collections.Generic.List[string]
        $changeArgs.Add('-NoProfile')
        $changeArgs.Add('-ExecutionPolicy')
        $changeArgs.Add('Bypass')
        $changeArgs.Add('-File')
        $changeArgs.Add($changeScript)
        $changeArgs.Add($inputAppPath)
        $changeArgs.Add($ImagePath)
        $changeArgs.Add('-OutputIconPath')
        $changeArgs.Add($OutputIconPath)
        $changeArgs.Add('-NoDialogs')
        if ($NoRefresh) {
            $changeArgs.Add('-NoRefresh')
        }
        $changeOutput = & powershell.exe @($changeArgs.ToArray()) 2>&1
        $changeOutput | ForEach-Object { Write-Host $_ }
        if ($LASTEXITCODE -ne 0) {
            throw "Chrome/PWA shortcut update failed with exit code $LASTEXITCODE."
        }
        exit 0
    }

    Add-NativeResourceTools

    $groupIds = [AppIconChanger.PeResources]::GetNumericResourceIds($ExePath, 14)
    if ($groupIds.Count -eq 0) {
        throw 'This EXE does not contain a standard Windows group icon resource.'
    }

    $iconIds = [AppIconChanger.PeResources]::GetNumericResourceIds($ExePath, 3)
    $frames = @(Read-IcoFrames -Path $OutputIconPath)

    $targetIconIds = New-Object int[] $frames.Count
    for ($i = 0; $i -lt $frames.Count; $i++) {
        if ($i -lt $iconIds.Count) {
            $targetIconIds[$i] = [int]$iconIds[$i]
        }
        else {
            $targetIconIds[$i] = [int](1000 + $i)
        }
    }

    $groupId = [int]$groupIds[0]
    [UInt16[]]$languages = [AppIconChanger.PeResources]::GetResourceLanguages($ExePath, 14, $groupId)
    [byte[]]$groupData = New-GroupIconResourceBytes -Frames $frames -IconIds $targetIconIds
    [byte[][]]$iconData = New-Object 'byte[][]' $frames.Count
    for ($i = 0; $i -lt $frames.Count; $i++) {
        $iconData[$i] = [byte[]]$frames[$i].ImageData
    }

    Write-Info "Group icon resource: #$groupId"
    Write-Info "Icon resource ids: $($targetIconIds -join ', ')"
    Write-Info "Languages: $($languages -join ', ')"

    if (-not $Force -and -not $NoDialogs) {
        Write-Host ''
        Write-Host 'Patching an EXE can invalidate its signature and may be overwritten by app updates.' -ForegroundColor Yellow
        if (-not (Read-YesNo -Prompt 'Continue after creating a backup?' -DefaultYes $false)) {
            throw 'Cancelled by user.'
        }
    }

    Stop-RunningExe -Path $ExePath

    $timestamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $backupRoot = Get-ResolvedBackupRoot -ResolvedApp $resolvedApp
    $backupFolder = Join-Path $backupRoot $timestamp
    New-Item -ItemType Directory -Force -Path $backupFolder | Out-Null
    $backupPath = Join-Path $backupFolder ([System.IO.Path]::GetFileName($ExePath))
    Copy-Item -LiteralPath $ExePath -Destination $backupPath -Force
    @(
        "AppIconChanger backup"
        "Created: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
        "Input app: $inputAppPath"
        "Resolved EXE: $ExePath"
        "App kind: $($detectionProfile.AppKind)"
        "Detection confidence: $($detectionProfile.Confidence)"
        "Risk level: $($detectionProfile.RiskLevel)"
        "Recommended actions: $(Join-DetectionList -Values $detectionProfile.RecommendedActions)"
        "Disabled actions: $(Join-DetectionList -Values $detectionProfile.DisabledActions)"
        "Mechanism catalog version: $($detectionProfile.MechanismCatalogVersion)"
        "Mechanism rule: $($detectionProfile.MechanismRule.RuleId)"
        "Mechanism label: $($detectionProfile.MechanismRule.Label)"
        "Mechanism rollback: $($detectionProfile.MechanismRule.RollbackStrategy)"
        "Backup file: $backupPath"
        "Source image: $ImagePath"
        "Icon file: $OutputIconPath"
        "Detection reason: $($resolvedApp.Reason)"
        "Shortcut sync target: $(if ($syncShortcutPath) { $syncShortcutPath } else { '<none>' })"
        "Previous shortcut IconLocation: $(if ($null -ne $previousShortcutIcon) { $previousShortcutIcon } else { '<none>' })"
        "Runtime asset sync: $(if ($PatchRuntimeAssets) { 'enabled' } else { 'disabled' })"
    ) | Set-Content -LiteralPath (Join-Path $backupFolder 'backup-info.txt') -Encoding UTF8

    $squirrelRootIconBackup = $null
    $squirrelRootIconTarget = $null
    if (Test-ResolvedAppKind -ResolvedApp $resolvedApp -Kind 'squirrel') {
        Add-Content -LiteralPath (Join-Path $backupFolder 'backup-info.txt') -Encoding UTF8 -Value @(
            "App kind: squirrel"
            "Squirrel launcher EXE: $($resolvedApp.SquirrelInfo.UpdateExePath)"
            "Squirrel processStart EXE: $($resolvedApp.SquirrelInfo.ProcessExePath)"
            "Squirrel root directory: $($resolvedApp.SquirrelInfo.RootDirectory)"
        )

        if (-not [string]::IsNullOrWhiteSpace($resolvedApp.SquirrelInfo.IconPath) -and
            (Test-Path -LiteralPath $resolvedApp.SquirrelInfo.IconPath -PathType Leaf)) {
            $squirrelRootIconTarget = $resolvedApp.SquirrelInfo.IconPath
            $squirrelRootIconBackup = Join-Path $backupFolder ("squirrel-root-" + [System.IO.Path]::GetFileName($squirrelRootIconTarget))
            Copy-Item -LiteralPath $squirrelRootIconTarget -Destination $squirrelRootIconBackup -Force
            Add-Content -LiteralPath (Join-Path $backupFolder 'backup-info.txt') -Encoding UTF8 -Value @(
                "Squirrel root icon backup: $squirrelRootIconBackup"
                "Squirrel root icon restore target: $squirrelRootIconTarget"
            )
        }
    }
    Write-Ok "Backup created: $backupPath"

    [AppIconChanger.PeResources]::ReplaceIconResources($ExePath, $groupId, $languages, $targetIconIds, $iconData, $groupData)
    Write-Ok 'EXE icon resources patched.'

    if ($squirrelRootIconTarget) {
        Copy-FileRobust -SourcePath $OutputIconPath -DestinationPath $squirrelRootIconTarget
        Write-Ok 'Squirrel shortcut icon source updated.'
        Write-Info "Squirrel icon source: $squirrelRootIconTarget"
    }

    if ($syncShortcutPath) {
        if ($squirrelRootIconTarget) {
            Set-ShortcutIconLocation -ShortcutPath $syncShortcutPath -IconLocation "$squirrelRootIconTarget,0"
            Write-Ok 'Shortcut icon synced to the Squirrel icon source.'
        }
        else {
            $previousShortcutIcon = Set-ShortcutIcon -ShortcutPath $syncShortcutPath -IconPath $OutputIconPath
            Write-Ok 'Shortcut icon synced to the same ICO file.'
            Write-Info "Previous shortcut IconLocation: $previousShortcutIcon"
        }
    }

    $runtimeAssetsResult = $null
    if ($PatchRuntimeAssets) {
        $runtimeAssetsResult = Patch-RuntimeAssetIcons -ExePath $ExePath -IconPath $OutputIconPath -BackupFolder $backupFolder -ExperimentalDepth $ExperimentalAssetScanDepth
        if ($runtimeAssetsResult) {
            Add-Content -LiteralPath (Join-Path $backupFolder 'backup-info.txt') -Encoding UTF8 -Value @(
                "Runtime asset directory: $($runtimeAssetsResult.AssetDirectory)"
                "Runtime asset backup folder: $($runtimeAssetsResult.BackupFolder)"
                "Runtime asset files: $($runtimeAssetsResult.Files -join ', ')"
                "Experimental asset scan depth: $ExperimentalAssetScanDepth"
            )
        }
    }

    if (-not $NoRefresh) {
        Refresh-ShellIconCache
    }

    Write-Host ''
    Write-Ok 'Done.'
    Write-Host "Backup path: $backupPath"
    Write-Host "New icon path: $OutputIconPath"
    if ($syncShortcutPath) {
        Write-Host "Synced shortcut: $syncShortcutPath"
    }
    if ($squirrelRootIconTarget) {
        Write-Host "Synced Squirrel icon source: $squirrelRootIconTarget"
    }
    if ($runtimeAssetsResult) {
        Write-Host "Synced runtime assets: $($runtimeAssetsResult.AssetDirectory)"
    }
    Write-Host ''
    Write-Host 'Restart the app. If the taskbar or tray still shows the old icon, unpin/re-pin it or sign out and sign back in.' -ForegroundColor Yellow
}
catch {
    Write-Host ''
    Write-Bad $_.Exception.Message
    Write-Host ''
    Write-Host 'Tip: close the app first and run this command as administrator if the EXE is in a protected folder.' -ForegroundColor Yellow
    exit 1
}
