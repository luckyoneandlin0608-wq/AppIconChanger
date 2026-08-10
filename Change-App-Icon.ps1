param(
    [Parameter(Position = 0)]
    [string]$ShortcutPath,

    [Parameter(Position = 1)]
    [string]$ImagePath,

    [string]$OutputIconPath,

    [switch]$NoDialogs,

    [switch]$NoRefresh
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

function New-UserDesktopShortcutCopy {
    param(
        [string]$SourceShortcutPath,
        [string]$IconPath
    )

    $desktop = [Environment]::GetFolderPath('Desktop')
    $baseName = [System.IO.Path]::GetFileNameWithoutExtension($SourceShortcutPath)
    $candidate = Join-Path $desktop "$baseName.lnk"

    $sourceFull = (Get-Item -LiteralPath $SourceShortcutPath).FullName
    if ((Test-Path -LiteralPath $candidate) -and ((Get-Item -LiteralPath $candidate).FullName -ieq $sourceFull)) {
        $candidate = Join-Path $desktop "$baseName Custom.lnk"
    }

    if (Test-Path -LiteralPath $candidate) {
        for ($i = 1; $i -le 99; $i++) {
            $next = Join-Path $desktop "$baseName Custom $i.lnk"
            if (-not (Test-Path -LiteralPath $next)) {
                $candidate = $next
                break
            }
        }
    }

    $shell = New-Object -ComObject WScript.Shell
    $source = $shell.CreateShortcut($SourceShortcutPath)
    $copy = $shell.CreateShortcut($candidate)
    $copy.TargetPath = $source.TargetPath
    $copy.Arguments = $source.Arguments
    $copy.WorkingDirectory = $source.WorkingDirectory
    $copy.Description = $source.Description
    $copy.WindowStyle = $source.WindowStyle
    $copy.IconLocation = "$IconPath,0"
    $copy.Save()

    return $candidate
}

function Set-ShortcutIcon {
    param(
        [string]$ShortcutPath,
        [string]$IconPath
    )

    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($ShortcutPath)
    $before = $shortcut.IconLocation
    $shortcut.IconLocation = "$IconPath,0"
    $shortcut.Save()

    return $before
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
    $expectedDirName = "_crx_$appId"
    if ((Split-Path -Leaf $webAppDir) -ine $expectedDirName) {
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

function Sync-ChromePwaIconSource {
    param(
        [pscustomobject]$PwaInfo,
        [string]$ShortcutPath,
        [string]$IconPath,
        [string]$SourceImagePath
    )

    $backupRoot = Join-Path $PwaInfo.WebAppDir 'AppIconChanger_Backups'
    $backupFolder = Join-Path $backupRoot (Get-Date -Format 'yyyyMMdd-HHmmss')
    New-Item -ItemType Directory -Force -Path $backupFolder | Out-Null

    $sourceIconBackup = Join-Path $backupFolder ([System.IO.Path]::GetFileName($PwaInfo.IconPath))
    Copy-Item -LiteralPath $PwaInfo.IconPath -Destination $sourceIconBackup -Force
    $md5Backup = $null
    if (Test-Path -LiteralPath $PwaInfo.Md5Path -PathType Leaf) {
        $md5Backup = Join-Path $backupFolder ([System.IO.Path]::GetFileName($PwaInfo.Md5Path))
        Copy-Item -LiteralPath $PwaInfo.Md5Path -Destination $md5Backup -Force
    }
    $shortcutBackup = Join-Path $backupFolder ([System.IO.Path]::GetFileName($ShortcutPath))
    Copy-Item -LiteralPath $ShortcutPath -Destination $shortcutBackup -Force
    $internalShortcutBackup = '<none>'
    if (Test-Path -LiteralPath $PwaInfo.InternalShortcutPath -PathType Leaf) {
        $internalShortcutBackup = Join-Path $backupFolder 'internal-shortcut.lnk'
        Copy-Item -LiteralPath $PwaInfo.InternalShortcutPath -Destination $internalShortcutBackup -Force
    }

    Copy-Item -LiteralPath $IconPath -Destination $PwaInfo.IconPath -Force
    Set-BinaryMd5ForFile -Path $PwaInfo.IconPath -Md5Path $PwaInfo.Md5Path

    $before = Set-ShortcutIcon -ShortcutPath $ShortcutPath -IconPath $PwaInfo.IconPath
    if (Test-Path -LiteralPath $PwaInfo.InternalShortcutPath -PathType Leaf) {
        [void](Set-ShortcutIcon -ShortcutPath $PwaInfo.InternalShortcutPath -IconPath $PwaInfo.IconPath)
    }

    $appKind = if ([System.IO.Path]::GetFileName($PwaInfo.TargetPath) -ieq 'msedge_proxy.exe') { 'edge-pwa' } else { 'chrome-pwa' }
    @(
        'AppIconChanger Chrome PWA icon backup'
        "Created: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
        "Input app: $ShortcutPath"
        "Resolved EXE: $($PwaInfo.TargetPath)"
        "App kind: $appKind"
        'Detection confidence: high'
        'Risk level: normal'
        'Recommended actions: pwa-icon-source, shortcut-icon, refresh-cache'
        'Disabled actions: host-exe-resource'
        'Mechanism catalog version: appiconchanger.mechanism-catalog.v1'
        "Mechanism rule: $appKind"
        'Mechanism label: Chrome / Edge PWA'
        'Mechanism rollback: Restore the Web Applications source icon, .ico.md5, internal shortcut, and desktop shortcut IconLocation.'
        'Backup file: <pwa-icon-source>'
        "Shortcut backup file: $shortcutBackup"
        "Source image: $(if ([string]::IsNullOrWhiteSpace($SourceImagePath)) { $IconPath } else { $SourceImagePath })"
        "Icon file: $IconPath"
        "Detection reason: Chrome/PWA shortcut (--app-id=$($PwaInfo.AppId))"
        "Shortcut sync target: $ShortcutPath"
        "Previous shortcut IconLocation: $before"
        'Runtime asset sync: disabled'
        "PWA app id: $($PwaInfo.AppId)"
        "PWA web app dir: $($PwaInfo.WebAppDir)"
        "PWA icon source: $($PwaInfo.IconPath)"
        "PWA md5 file: $($PwaInfo.Md5Path)"
        "PWA source icon backup: $sourceIconBackup"
        "PWA md5 backup: $(if ($md5Backup) { $md5Backup } else { '<none>' })"
        "PWA internal shortcut: $($PwaInfo.InternalShortcutPath)"
        "PWA internal shortcut backup: $internalShortcutBackup"
        "Shortcut: $ShortcutPath"
        "App id: $($PwaInfo.AppId)"
        "Web app dir: $($PwaInfo.WebAppDir)"
        "Icon source: $($PwaInfo.IconPath)"
    ) | Set-Content -LiteralPath (Join-Path $backupFolder 'backup-info.txt') -Encoding UTF8

    return [pscustomobject]@{
        PreviousIconLocation = $before
        BackupFolder = $backupFolder
        IconSource = $PwaInfo.IconPath
    }
}

try {
    Write-Host ''
    Write-Host 'App Icon Changer' -ForegroundColor White
    Write-Host '================' -ForegroundColor White

    if (-not [string]::IsNullOrWhiteSpace($ShortcutPath) -and -not [string]::IsNullOrWhiteSpace($ImagePath)) {
        $firstExtension = [System.IO.Path]::GetExtension($ShortcutPath).ToLowerInvariant()
        $secondExtension = [System.IO.Path]::GetExtension($ImagePath).ToLowerInvariant()
        if ($firstExtension -ne '.lnk' -and $secondExtension -eq '.lnk') {
            $tempPath = $ShortcutPath
            $ShortcutPath = $ImagePath
            $ImagePath = $tempPath
        }
    }

    if (-not [string]::IsNullOrWhiteSpace($ShortcutPath) -and [string]::IsNullOrWhiteSpace($ImagePath)) {
        $onlyExtension = [System.IO.Path]::GetExtension($ShortcutPath).ToLowerInvariant()
        if ($onlyExtension -ne '.lnk') {
            $ImagePath = $ShortcutPath
            $ShortcutPath = $null
        }
    }

    if ([string]::IsNullOrWhiteSpace($ShortcutPath)) {
        if ($NoDialogs) {
            throw 'Shortcut path is required when -NoDialogs is used.'
        }

        $desktop = [Environment]::GetFolderPath('Desktop')
        $ShortcutPath = Select-ExistingFile -Title 'Select the shortcut to change' -Filter 'Shortcut (*.lnk)|*.lnk' -InitialDirectory $desktop
    }

    if ([string]::IsNullOrWhiteSpace($ImagePath)) {
        if ($NoDialogs) {
            throw 'Image path is required when -NoDialogs is used.'
        }

        $ImagePath = Select-ExistingFile -Title 'Select an image or ICO file' -Filter 'Images and icons (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.ico)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.ico|All files (*.*)|*.*' -InitialDirectory ([Environment]::GetFolderPath('MyPictures'))
    }

    $ShortcutPath = Resolve-FilePath -Path $ShortcutPath -Label 'Shortcut'
    $ImagePath = Resolve-FilePath -Path $ImagePath -Label 'Image'

    if ([System.IO.Path]::GetExtension($ShortcutPath).ToLowerInvariant() -ne '.lnk') {
        throw "Shortcut must be a .lnk file: $ShortcutPath"
    }

    if ([string]::IsNullOrWhiteSpace($OutputIconPath)) {
        $shortcutName = [System.IO.Path]::GetFileNameWithoutExtension($ShortcutPath)
        $safeName = Get-SafeFileNamePart -Value $shortcutName
        $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
        $OutputIconPath = Join-Path $IconStore "$safeName-$stamp.ico"
    }
    else {
        $parent = Split-Path -Parent $OutputIconPath
        if ($parent) {
            New-Item -ItemType Directory -Force -Path $parent | Out-Null
        }
    }

    Write-Info "Shortcut: $ShortcutPath"
    Write-Info "Source image: $ImagePath"
    Write-Info "Icon file: $OutputIconPath"
    $chromePwaInfo = Get-ShortcutChromePwaInfo -ShortcutPath $ShortcutPath
    if ($chromePwaInfo) {
        Write-Info "Chrome/PWA app id: $($chromePwaInfo.AppId)"
        Write-Info "Chrome/PWA icon source: $($chromePwaInfo.IconPath)"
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

    $beforeIcon = $null
    $chromePwaResult = $null
    try {
        if ($chromePwaInfo) {
            $chromePwaResult = Sync-ChromePwaIconSource -PwaInfo $chromePwaInfo -ShortcutPath $ShortcutPath -IconPath $OutputIconPath -SourceImagePath $ImagePath
            $beforeIcon = $chromePwaResult.PreviousIconLocation
            Write-Ok 'Chrome/PWA source icon updated.'
            Write-Ok 'Shortcut icon synced to the Chrome/PWA source icon.'
        }
        else {
            $beforeIcon = Set-ShortcutIcon -ShortcutPath $ShortcutPath -IconPath $OutputIconPath
            Write-Ok 'Shortcut icon updated.'
        }
    }
    catch {
        Write-Bad "Could not save the selected shortcut: $($_.Exception.Message)"
        Write-Host ''
        Write-Host 'This usually happens when the shortcut is on the Public Desktop or in a protected folder.' -ForegroundColor Yellow
        Write-Host 'Run Change-App-Icon.cmd as administrator to edit that shortcut directly.' -ForegroundColor Yellow

        if (-not $NoDialogs) {
            if (Read-YesNo -Prompt 'Create a writable copy on your own desktop instead?' -DefaultYes $true) {
                $copyPath = New-UserDesktopShortcutCopy -SourceShortcutPath $ShortcutPath -IconPath $OutputIconPath
                Write-Ok "Created custom shortcut copy: $copyPath"
            }
            else {
                throw 'Shortcut was not changed.'
            }
        }
        else {
            throw
        }
    }

    if (-not $NoRefresh) {
        Refresh-ShellIconCache
    }
    Write-Host ''
    Write-Ok 'Done.'
    if ($beforeIcon -ne $null) {
        Write-Host "Previous IconLocation: $beforeIcon"
    }
    Write-Host "New icon path: $OutputIconPath"
    if ($chromePwaResult) {
        Write-Host "Chrome/PWA icon source: $($chromePwaResult.IconSource)"
        Write-Host "Chrome/PWA backup: $($chromePwaResult.BackupFolder)"
    }
    Write-Host ''
    Write-Host 'If the desktop still shows the old icon, right-click the desktop and choose Refresh, or unpin and re-pin the taskbar shortcut.' -ForegroundColor Yellow
}
catch {
    Write-Host ''
    Write-Bad $_.Exception.Message
    Write-Host ''
    Write-Host 'Tip: use PNG/JPG source images. Do not rename PNG/JPG files to .ico manually.' -ForegroundColor Yellow
    exit 1
}
