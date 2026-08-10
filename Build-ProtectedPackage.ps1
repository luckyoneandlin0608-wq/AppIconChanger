param(
    [string]$OutputRoot,
    [switch]$NoZip
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$ScriptRoot = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$ToolVersion = '0.3.0-beta-validation'
$BuildsRoot = Join-Path $ScriptRoot 'Builds'

$CoreScripts = @(
    'AppIconChanger-GUI.ps1',
    'Change-App-Icon.ps1',
    'Patch-Exe-Icon.ps1',
    'AppIconChanger-Diagnostics.ps1',
    'AppIconChanger-IssuePackage.ps1',
    'Resolve-AppIconChangerFailure.ps1',
    'New-AppIconChangerRegressionCase.ps1',
    'Test-AppIconChangerRegressionCases.ps1',
    'New-AppIconChangerFieldTestReport.ps1',
    'Test-AppIconChangerFieldEvidence.ps1',
    'Merge-AppIconChangerFieldReports.ps1',
    'Test-AppIconChangerReleaseReadiness.ps1',
    'Test-AppIconChangerGoalCoverage.ps1',
    'AppIconChanger-Updater.ps1',
    'AppIconChanger-SelfTest.ps1'
)

$FilesToCopy = @(
    'AppIconChanger-GUI.cmd',
    'AppIconChanger-GUI.vbs',
    'Change-App-Icon.cmd',
    'Patch-Exe-Icon.cmd',
    'AppIconChanger-Updater.cmd',
    'AppIconChanger-SelfTest.cmd',
    'Test-AppIconChangerFieldEvidence.cmd',
    'Merge-AppIconChangerFieldReports.cmd',
    'Test-AppIconChangerReleaseReadiness.cmd',
    'Test-AppIconChangerGoalCoverage.cmd',
    'Test-AppIconChangerRegressionCases.cmd',
    'Resolve-PowerShellHost.cmd',
    'README_zh-CN.md',
    'VALIDATION_zh-CN.md',
    'KNOWN_LIMITATIONS.md',
    'PROJECT_GOALS_zh-CN.md'
)

function Write-Step {
    param([string]$Message)
    Write-Host "[BUILD] $Message"
}

function Quote-PowerShellString {
    param([string]$Value)
    if ($null -eq $Value) {
        return "''"
    }

    return "'" + ($Value -replace "'", "''") + "'"
}

function New-RandomBytes {
    param([int]$Length)

    $bytes = New-Object byte[] $Length
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $rng.GetBytes($bytes)
    }
    finally {
        $rng.Dispose()
    }

    return $bytes
}

function Compress-Text {
    param([string]$Text)

    $bytes = [System.Text.Encoding]::UTF8.GetBytes($Text)
    $memory = New-Object System.IO.MemoryStream
    $gzip = New-Object System.IO.Compression.GzipStream($memory, [System.IO.Compression.CompressionMode]::Compress)
    try {
        $gzip.Write($bytes, 0, $bytes.Length)
    }
    finally {
        $gzip.Dispose()
    }

    $compressed = $memory.ToArray()
    $memory.Dispose()
    return $compressed
}

function Protect-Bytes {
    param(
        [byte[]]$Bytes,
        [byte[]]$Key
    )

    $iv = New-RandomBytes -Length 16
    $aes = [System.Security.Cryptography.Aes]::Create()
    try {
        $aes.Mode = [System.Security.Cryptography.CipherMode]::CBC
        $aes.Padding = [System.Security.Cryptography.PaddingMode]::PKCS7
        $aes.Key = $Key
        $aes.IV = $iv

        $encryptor = $aes.CreateEncryptor()
        try {
            $cipher = $encryptor.TransformFinalBlock($Bytes, 0, $Bytes.Length)
        }
        finally {
            $encryptor.Dispose()
        }
    }
    finally {
        $aes.Dispose()
    }

    return [pscustomobject]@{
        Iv = [Convert]::ToBase64String($iv)
        Data = [Convert]::ToBase64String($cipher)
    }
}

function New-ProtectedWrapperText {
    param(
        [string]$EntryScript,
        [string]$KeyB64,
        [object[]]$Payloads
    )

    $lines = New-Object System.Collections.Generic.List[string]

    $lines.Add('param(')
    $lines.Add('    [Parameter(ValueFromRemainingArguments = $true)]')
    $lines.Add('    [string[]]$RemainingArgs')
    $lines.Add(')')
    $lines.Add('')
    $lines.Add('Set-StrictMode -Version 2.0')
    $lines.Add('$ErrorActionPreference = ''Stop''')
    $lines.Add('')
    $lines.Add('$EntryScript = ' + (Quote-PowerShellString $EntryScript))
    $lines.Add('$ProtectedPackageVersion = ' + (Quote-PowerShellString $ToolVersion))
    $lines.Add('$KeyB64 = ' + (Quote-PowerShellString $KeyB64))
    $lines.Add('$Payloads = @{}')
    foreach ($payload in $Payloads) {
        $lines.Add('$Payloads[' + (Quote-PowerShellString $payload.Name) + '] = @{')
        $lines.Add('    Iv = ' + (Quote-PowerShellString $payload.Iv))
        $lines.Add('    Data = @''')
        $lines.Add($payload.Data)
        $lines.Add("'@")
        $lines.Add('}')
    }
    $lines.Add('')
    $lines.Add('function Quote-Arg {')
    $lines.Add('    param([string]$Value)')
    $lines.Add('    if ($null -eq $Value) {')
    $lines.Add('        return ''""''')
    $lines.Add('    }')
    $lines.Add('')
    $lines.Add('    return ''"'' + ($Value -replace ''"'', ''\"'') + ''"''')
    $lines.Add('}')
    $lines.Add('')
    $lines.Add('function Expand-ProtectedPayload {')
    $lines.Add('    param(')
    $lines.Add('        [string]$CipherB64,')
    $lines.Add('        [string]$IvB64,')
    $lines.Add('        [byte[]]$Key')
    $lines.Add('    )')
    $lines.Add('')
    $lines.Add('    $cipher = [Convert]::FromBase64String($CipherB64)')
    $lines.Add('    $iv = [Convert]::FromBase64String($IvB64)')
    $lines.Add('    $aes = [System.Security.Cryptography.Aes]::Create()')
    $lines.Add('    try {')
    $lines.Add('        $aes.Mode = [System.Security.Cryptography.CipherMode]::CBC')
    $lines.Add('        $aes.Padding = [System.Security.Cryptography.PaddingMode]::PKCS7')
    $lines.Add('        $aes.Key = $Key')
    $lines.Add('        $aes.IV = $iv')
    $lines.Add('        $decryptor = $aes.CreateDecryptor()')
    $lines.Add('        try {')
    $lines.Add('            $compressed = $decryptor.TransformFinalBlock($cipher, 0, $cipher.Length)')
    $lines.Add('        }')
    $lines.Add('        finally {')
    $lines.Add('            $decryptor.Dispose()')
    $lines.Add('        }')
    $lines.Add('    }')
    $lines.Add('    finally {')
    $lines.Add('        $aes.Dispose()')
    $lines.Add('    }')
    $lines.Add('')
    $lines.Add('    $inputStream = New-Object System.IO.MemoryStream(,$compressed)')
    $lines.Add('    $gzip = New-Object System.IO.Compression.GzipStream($inputStream, [System.IO.Compression.CompressionMode]::Decompress)')
    $lines.Add('    $outputStream = New-Object System.IO.MemoryStream')
    $lines.Add('    try {')
    $lines.Add('        $buffer = New-Object byte[] 8192')
    $lines.Add('        $read = 0')
    $lines.Add('        do {')
    $lines.Add('            $read = $gzip.Read($buffer, 0, $buffer.Length)')
    $lines.Add('            if ($read -gt 0) {')
    $lines.Add('                $outputStream.Write($buffer, 0, $read)')
    $lines.Add('            }')
    $lines.Add('        } while ($read -gt 0)')
    $lines.Add('')
    $lines.Add('        $plainBytes = $outputStream.ToArray()')
    $lines.Add('    }')
    $lines.Add('    finally {')
    $lines.Add('        $gzip.Dispose()')
    $lines.Add('        $inputStream.Dispose()')
    $lines.Add('        $outputStream.Dispose()')
    $lines.Add('    }')
    $lines.Add('')
    $lines.Add('    return [System.Text.Encoding]::UTF8.GetString($plainBytes)')
    $lines.Add('}')
    $lines.Add('')
    $lines.Add('$tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("AppIconChanger-Protected-" + [Guid]::NewGuid().ToString(''N''))')
    $lines.Add('try {')
    $lines.Add('    New-Item -ItemType Directory -Force -Path $tempRoot | Out-Null')
    $lines.Add('    $packageRoot = $PSScriptRoot')
    $lines.Add('    if ([string]::IsNullOrWhiteSpace($packageRoot)) {')
    $lines.Add('        $packageRoot = Split-Path -Parent $MyInvocation.MyCommand.Path')
    $lines.Add('    }')
    $lines.Add('    if (-not [string]::IsNullOrWhiteSpace($packageRoot)) {')
    $lines.Add('        $resourceRoot = Join-Path $packageRoot ''Resources''')
    $lines.Add('        if (Test-Path -LiteralPath $resourceRoot -PathType Container) {')
    $lines.Add('            Copy-Item -LiteralPath $resourceRoot -Destination (Join-Path $tempRoot ''Resources'') -Recurse -Force')
    $lines.Add('        }')
    $lines.Add('    }')
    $lines.Add('    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)')
    $lines.Add('    $key = [Convert]::FromBase64String($KeyB64)')
    $lines.Add('')
    $lines.Add('    foreach ($name in $Payloads.Keys) {')
    $lines.Add('        $target = Join-Path $tempRoot $name')
    $lines.Add('        $plain = Expand-ProtectedPayload -CipherB64 $Payloads[$name].Data -IvB64 $Payloads[$name].Iv -Key $key')
    $lines.Add('        [System.IO.File]::WriteAllText($target, $plain, $utf8NoBom)')
    $lines.Add('    }')
    $lines.Add('')
    $lines.Add('    $entryPath = Join-Path $tempRoot $EntryScript')
    $lines.Add('    if (-not (Test-Path -LiteralPath $entryPath -PathType Leaf)) {')
    $lines.Add('        throw "Protected payload is missing entry script: $EntryScript"')
    $lines.Add('    }')
    $lines.Add('')
    $lines.Add('    $hostPath = (Get-Process -Id $PID).Path')
    $lines.Add('    if ([string]::IsNullOrWhiteSpace($hostPath)) {')
    $lines.Add('        $hostPath = ''powershell.exe''')
    $lines.Add('    }')
    $lines.Add('')
    $lines.Add('    $arguments = ''-NoProfile -ExecutionPolicy Bypass''')
    $lines.Add('    if ($EntryScript -eq ''AppIconChanger-GUI.ps1'') {')
    $lines.Add('        $arguments += '' -STA''')
    $lines.Add('    }')
    $lines.Add('    $arguments += '' -File '' + (Quote-Arg $entryPath)')
    $lines.Add('    foreach ($arg in @($RemainingArgs)) {')
    $lines.Add('        $arguments += '' '' + (Quote-Arg $arg)')
    $lines.Add('    }')
    $lines.Add('')
    $lines.Add('    $startInfo = New-Object System.Diagnostics.ProcessStartInfo')
    $lines.Add('    $startInfo.FileName = $hostPath')
    $lines.Add('    $startInfo.Arguments = $arguments')
    $lines.Add('    $startInfo.WorkingDirectory = $tempRoot')
    $lines.Add('    $startInfo.UseShellExecute = $false')
    $lines.Add('    $startInfo.RedirectStandardOutput = $true')
    $lines.Add('    $startInfo.RedirectStandardError = $true')
    $lines.Add('    $startInfo.CreateNoWindow = $true')
    $lines.Add('')
    $lines.Add('    $process = New-Object System.Diagnostics.Process')
    $lines.Add('    $process.StartInfo = $startInfo')
    $lines.Add('    [void]$process.Start()')
    $lines.Add('    $stdoutTask = $process.StandardOutput.ReadToEndAsync()')
    $lines.Add('    $stderrTask = $process.StandardError.ReadToEndAsync()')
    $lines.Add('    $process.WaitForExit()')
    $lines.Add('    $stdout = $stdoutTask.Result')
    $lines.Add('    $stderr = $stderrTask.Result')
    $lines.Add('    if (-not [string]::IsNullOrEmpty($stdout)) {')
    $lines.Add('        [Console]::Out.Write($stdout)')
    $lines.Add('    }')
    $lines.Add('    if (-not [string]::IsNullOrEmpty($stderr)) {')
    $lines.Add('        [Console]::Error.Write($stderr)')
    $lines.Add('    }')
    $lines.Add('    if ($process.ExitCode -ne 0) {')
    $lines.Add('        exit $process.ExitCode')
    $lines.Add('    }')
    $lines.Add('}')
    $lines.Add('catch {')
    $lines.Add('    Write-Error $_')
    $lines.Add('    exit 1')
    $lines.Add('}')
    $lines.Add('finally {')
    $lines.Add('    if (Test-Path -LiteralPath $tempRoot) {')
    $lines.Add('        Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue')
    $lines.Add('    }')
    $lines.Add('}')
    $lines.Add('')

    return ($lines -join [Environment]::NewLine)
}

foreach ($fileName in $CoreScripts + $FilesToCopy) {
    $path = Join-Path $ScriptRoot $fileName
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Missing required file: $path"
    }
}

if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
    New-Item -ItemType Directory -Force -Path $BuildsRoot | Out-Null
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $OutputRoot = Join-Path $BuildsRoot "AppIconChanger-Protected-$stamp"
}

$OutputRoot = [System.IO.Path]::GetFullPath($OutputRoot)
if (Test-Path -LiteralPath $OutputRoot) {
    throw "Output folder already exists: $OutputRoot"
}

Write-Step "Source: $ScriptRoot"
Write-Step "Output: $OutputRoot"

New-Item -ItemType Directory -Force -Path $OutputRoot | Out-Null
$key = New-RandomBytes -Length 32
$keyB64 = [Convert]::ToBase64String($key)

$payloads = @()
foreach ($fileName in $CoreScripts) {
    $sourcePath = Join-Path $ScriptRoot $fileName
    $text = [System.IO.File]::ReadAllText($sourcePath, [System.Text.Encoding]::UTF8)
    $compressed = Compress-Text -Text $text
    $protected = Protect-Bytes -Bytes $compressed -Key $key
    $payloads += [pscustomobject]@{
        Name = $fileName
        Iv = $protected.Iv
        Data = $protected.Data
    }
}

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
foreach ($entryScript in $CoreScripts) {
    $wrapperText = New-ProtectedWrapperText -EntryScript $entryScript -KeyB64 $keyB64 -Payloads $payloads
    $targetPath = Join-Path $OutputRoot $entryScript
    [System.IO.File]::WriteAllText($targetPath, $wrapperText, $utf8NoBom)
}

foreach ($fileName in $FilesToCopy) {
    Copy-Item -LiteralPath (Join-Path $ScriptRoot $fileName) -Destination (Join-Path $OutputRoot $fileName) -Force
}

$resourceSourceRoot = Join-Path $ScriptRoot 'Resources'
if (Test-Path -LiteralPath $resourceSourceRoot -PathType Container) {
    Copy-Item -LiteralPath $resourceSourceRoot -Destination (Join-Path $OutputRoot 'Resources') -Recurse -Force
}

$note = @'
AppIconChanger 受保护包说明
===========================

这个目录中的核心 .ps1 是受保护运行壳，内部包含压缩后的 AES 加密载荷。
普通用户打开文件时不会直接看到完整源码。

重要边界：
- 这不是不可破解的 DRM。脚本必须在本机解密后才能运行，因此专业逆向仍然可以还原。
- 目标是防止普通查看、误改、二次传播时随手复制源码。
- 原始源码应继续保存在开发目录，后续维护不要直接修改这个受保护包。
- 旧的冻结分享包不会被这个构建脚本修改。

推荐分发入口：
- AppIconChanger-GUI.vbs
- AppIconChanger-GUI.cmd

验收入口：
- AppIconChanger-SelfTest.cmd
- New-AppIconChangerFieldTestReport.cmd
- Test-AppIconChangerFieldEvidence.cmd
- Merge-AppIconChangerFieldReports.cmd
- Test-AppIconChangerReleaseReadiness.cmd
- Test-AppIconChangerGoalCoverage.cmd
- Test-AppIconChangerRegressionCases.cmd
'@
[System.IO.File]::WriteAllText((Join-Path $OutputRoot 'PROTECTED_PACKAGE_NOTE_zh-CN.txt'), $note, $utf8NoBom)

$zipPath = $null
if (-not $NoZip) {
    $zipPath = "$OutputRoot.zip"
    if (Test-Path -LiteralPath $zipPath) {
        throw "Zip already exists: $zipPath"
    }

    Compress-Archive -Path (Join-Path $OutputRoot '*') -DestinationPath $zipPath -CompressionLevel Optimal
}

Write-Host ''
Write-Host '[OK] Protected package created.'
Write-Host "Folder: $OutputRoot"
if ($zipPath) {
    Write-Host "Zip:    $zipPath"
}
Write-Host ''
Write-Host 'Note: this protects source from casual viewing, but it is not unbreakable DRM.'
