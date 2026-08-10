param(
    [string]$OutputRoot,
    [string]$ProductIconPath,
    [switch]$NoZip,
    [switch]$KeepBuildSource,
    [switch]$IncludeLegacyTools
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

$NativeEntries = @(
    [pscustomobject]@{ ExeName = 'AppIconChanger.exe'; EntryScript = 'AppIconChanger-GUI.ps1'; Target = 'winexe'; IsGui = $true },
    [pscustomobject]@{ ExeName = 'AppIconChanger-SelfTest.exe'; EntryScript = 'AppIconChanger-SelfTest.ps1'; Target = 'exe'; IsGui = $false },
    [pscustomobject]@{ ExeName = 'AppIconChanger-Updater.exe'; EntryScript = 'AppIconChanger-Updater.ps1'; Target = 'winexe'; IsGui = $true }
)

$LegacyEntries = @(
    [pscustomobject]@{ ExeName = 'Change-App-Icon.exe'; EntryScript = 'Change-App-Icon.ps1'; Target = 'exe'; IsGui = $false },
    [pscustomobject]@{ ExeName = 'Patch-Exe-Icon.exe'; EntryScript = 'Patch-Exe-Icon.ps1'; Target = 'exe'; IsGui = $false },
    [pscustomobject]@{ ExeName = 'AppIconChanger-Diagnostics.exe'; EntryScript = 'AppIconChanger-Diagnostics.ps1'; Target = 'exe'; IsGui = $false },
    [pscustomobject]@{ ExeName = 'AppIconChanger-IssuePackage.exe'; EntryScript = 'AppIconChanger-IssuePackage.ps1'; Target = 'exe'; IsGui = $false },
    [pscustomobject]@{ ExeName = 'Resolve-AppIconChangerFailure.exe'; EntryScript = 'Resolve-AppIconChangerFailure.ps1'; Target = 'exe'; IsGui = $false },
    [pscustomobject]@{ ExeName = 'New-AppIconChangerRegressionCase.exe'; EntryScript = 'New-AppIconChangerRegressionCase.ps1'; Target = 'exe'; IsGui = $false },
    [pscustomobject]@{ ExeName = 'Test-AppIconChangerRegressionCases.exe'; EntryScript = 'Test-AppIconChangerRegressionCases.ps1'; Target = 'exe'; IsGui = $false },
    [pscustomobject]@{ ExeName = 'New-AppIconChangerFieldTestReport.exe'; EntryScript = 'New-AppIconChangerFieldTestReport.ps1'; Target = 'exe'; IsGui = $false },
    [pscustomobject]@{ ExeName = 'Test-AppIconChangerFieldEvidence.exe'; EntryScript = 'Test-AppIconChangerFieldEvidence.ps1'; Target = 'exe'; IsGui = $false },
    [pscustomobject]@{ ExeName = 'Merge-AppIconChangerFieldReports.exe'; EntryScript = 'Merge-AppIconChangerFieldReports.ps1'; Target = 'exe'; IsGui = $false },
    [pscustomobject]@{ ExeName = 'Test-AppIconChangerReleaseReadiness.exe'; EntryScript = 'Test-AppIconChangerReleaseReadiness.ps1'; Target = 'exe'; IsGui = $false },
    [pscustomobject]@{ ExeName = 'Test-AppIconChangerGoalCoverage.exe'; EntryScript = 'Test-AppIconChangerGoalCoverage.ps1'; Target = 'exe'; IsGui = $false }
)

$Entries = @($NativeEntries)
if ($IncludeLegacyTools) {
    $Entries += $LegacyEntries
}

$FilesToCopy = @(
    'README_zh-CN.md',
    'NATIVE_CORE_MIGRATION_zh-CN.md',
    'VALIDATION_zh-CN.md',
    'KNOWN_LIMITATIONS.md',
    'PROJECT_GOALS_zh-CN.md'
)

function Write-Step {
    param([string]$Message)
    Write-Host "[BUILD] $Message"
}

function Quote-CSharpString {
    param([string]$Value)
    if ($null -eq $Value) {
        return 'null'
    }

    return '"' + ($Value -replace '\\', '\\' -replace '"', '\"') + '"'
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

function Resolve-CSharpCompiler {
    $candidates = @(
        (Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'),
        (Join-Path $env:windir 'Microsoft.NET\Framework\v4.0.30319\csc.exe')
    )

    $pathCompiler = Get-Command csc.exe -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source
    if ($pathCompiler) {
        $candidates = @($pathCompiler) + $candidates
    }

    foreach ($candidate in $candidates | Select-Object -Unique) {
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            return $candidate
        }
    }

    throw 'Cannot find csc.exe. Install .NET Framework developer tools or Windows SDK.'
}

function Resolve-ProductIconPath {
    param([string]$Path)

    if (-not [string]::IsNullOrWhiteSpace($Path)) {
        $candidate = [System.IO.Path]::GetFullPath($Path)
        if (-not (Test-Path -LiteralPath $candidate -PathType Leaf)) {
            throw "Product icon does not exist: $candidate"
        }
        return $candidate
    }

    $localIcon = Join-Path $ScriptRoot 'Resources\ProductIcon.ico'
    if (Test-Path -LiteralPath $localIcon -PathType Leaf) {
        return $localIcon
    }

    throw "Product icon was not found. Expected: $localIcon"
}

function Assert-IcoFile {
    param([string]$Path)

    [byte[]]$bytes = [System.IO.File]::ReadAllBytes($Path)
    if ($bytes.Length -lt 4 -or $bytes[0] -ne 0 -or $bytes[1] -ne 0 -or $bytes[2] -ne 1 -or $bytes[3] -ne 0) {
        throw "Product icon is not a real ICO file: $Path"
    }
}

function New-LauncherSource {
    param(
        [string]$EntryScript,
        [bool]$IsGuiEntry,
        [string]$KeyB64,
        [object[]]$Payloads
    )

    $payloadLines = New-Object System.Collections.Generic.List[string]
    foreach ($payload in $Payloads) {
        $payloadLines.Add('        Payloads.Add(' + (Quote-CSharpString $payload.Name) + ', new Payload(' + (Quote-CSharpString $payload.Iv) + ', ' + (Quote-CSharpString $payload.Data) + '));')
    }

    $source = @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

[assembly: AssemblyTitle("App Icon Changer / 应用图标更换器")]
[assembly: AssemblyDescription("Experimental EXE package launcher for App Icon Changer")]
[assembly: AssemblyCompany("AppIconChanger")]
[assembly: AssemblyProduct("App Icon Changer / 应用图标更换器")]
[assembly: AssemblyVersion("0.3.0.0")]
[assembly: AssemblyFileVersion("0.3.0.0")]

internal sealed class Payload
{
    public readonly string Iv;
    public readonly string Data;

    public Payload(string iv, string data)
    {
        Iv = iv;
        Data = data;
    }
}

internal static class Program
{
    private const string EntryScript = "__ENTRY_SCRIPT__";
    private const bool IsGuiEntry = __IS_GUI_ENTRY__;
    private const string KeyB64 = "__KEY_B64__";
    private const string ToolVersion = "__TOOL_VERSION__";

    private static readonly Dictionary<string, Payload> Payloads = new Dictionary<string, Payload>(StringComparer.OrdinalIgnoreCase);

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
__PAYLOAD_LINES__
            string tempRoot = Path.Combine(Path.GetTempPath(), "AppIconChanger-Exe-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);

            try
            {
                byte[] key = Convert.FromBase64String(KeyB64);
                foreach (KeyValuePair<string, Payload> pair in Payloads)
                {
                    string target = Path.Combine(tempRoot, pair.Key);
                    string plain = ExpandPayload(pair.Value.Data, pair.Value.Iv, key);
                    File.WriteAllText(target, plain, new UTF8Encoding(false));
                }

                string entryPath = Path.Combine(tempRoot, EntryScript);
                if (!File.Exists(entryPath))
                {
                    throw new FileNotFoundException("Missing embedded entry script.", entryPath);
                }

                string host = SelectPowerShellHost(tempRoot, entryPath);
                return RunPowerShell(host, tempRoot, entryPath, args, IsGuiEntry, !IsGuiEntry);
            }
            finally
            {
                TryDeleteDirectory(tempRoot);
            }
        }
        catch (Exception ex)
        {
            ReportError(ex.ToString());
            return 1;
        }
    }

    private static string ExpandPayload(string cipherB64, string ivB64, byte[] key)
    {
        byte[] cipher = Convert.FromBase64String(cipherB64);
        byte[] iv = Convert.FromBase64String(ivB64);
        byte[] compressed;

        using (Aes aes = Aes.Create())
        {
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            aes.Key = key;
            aes.IV = iv;
            using (ICryptoTransform decryptor = aes.CreateDecryptor())
            {
                compressed = decryptor.TransformFinalBlock(cipher, 0, cipher.Length);
            }
        }

        using (MemoryStream input = new MemoryStream(compressed))
        using (GZipStream gzip = new GZipStream(input, CompressionMode.Decompress))
        using (MemoryStream output = new MemoryStream())
        {
            byte[] buffer = new byte[8192];
            int read;
            while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
            {
                output.Write(buffer, 0, read);
            }

            return Encoding.UTF8.GetString(output.ToArray());
        }
    }

    private static string SelectPowerShellHost(string tempRoot, string entryPath)
    {
        List<string> candidates = FindPowerShellCandidates();
        if (candidates.Count == 0)
        {
            throw new InvalidOperationException("PowerShell was not found on this computer.");
        }

        if (!IsGuiEntry)
        {
            return candidates[0];
        }

        string guiScript = Path.Combine(tempRoot, "AppIconChanger-GUI.ps1");
        foreach (string candidate in candidates)
        {
            int exitCode = RunPowerShell(candidate, tempRoot, guiScript, new string[] { "-SelfTest" }, true, false);
            if (exitCode == 0)
            {
                return candidate;
            }
        }

        return candidates[candidates.Count - 1];
    }

    private static int RunPowerShell(string host, string workingDirectory, string scriptPath, string[] args, bool sta, bool writeOutput)
    {
        string arguments = "-NoProfile -ExecutionPolicy Bypass";
        if (sta)
        {
            arguments += " -STA";
        }

        arguments += " -File " + QuoteArg(scriptPath);
        foreach (string arg in args ?? new string[0])
        {
            arguments += " " + QuoteArg(arg);
        }

        using (Process process = new Process())
        {
            process.StartInfo.FileName = host;
            process.StartInfo.Arguments = arguments;
            process.StartInfo.WorkingDirectory = workingDirectory;
            process.StartInfo.UseShellExecute = false;
            process.StartInfo.CreateNoWindow = true;
            process.StartInfo.RedirectStandardOutput = true;
            process.StartInfo.RedirectStandardError = true;
            process.StartInfo.EnvironmentVariables["APPICONCHANGER_LAUNCHER_EXE"] = Process.GetCurrentProcess().MainModule.FileName;
            process.StartInfo.EnvironmentVariables["APPICONCHANGER_LAUNCHER_PID"] = Process.GetCurrentProcess().Id.ToString();
            process.StartInfo.EnvironmentVariables["APPICONCHANGER_TOOL_VERSION"] = ToolVersion;

            StringBuilder stdout = new StringBuilder();
            StringBuilder stderr = new StringBuilder();
            process.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
            {
                if (e.Data != null)
                {
                    stdout.AppendLine(e.Data);
                }
            };
            process.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
            {
                if (e.Data != null)
                {
                    stderr.AppendLine(e.Data);
                }
            };

            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            process.WaitForExit();

            if (writeOutput)
            {
                string outText = stdout.ToString();
                string errText = stderr.ToString();
                if (outText.Length > 0)
                {
                    Console.Out.Write(outText);
                }
                if (errText.Length > 0)
                {
                    Console.Error.Write(errText);
                }
            }

            return process.ExitCode;
        }
    }

    private static List<string> FindPowerShellCandidates()
    {
        List<string> result = new List<string>();
        HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        AddIfExists(result, seen, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7", "pwsh.exe"));
        AddFromPath(result, seen, "pwsh.exe");
        AddFromPath(result, seen, "powershell.exe");
        AddIfExists(result, seen, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "WindowsPowerShell", "v1.0", "powershell.exe"));
        AddIfExists(result, seen, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SysWOW64", "WindowsPowerShell", "v1.0", "powershell.exe"));

        return result;
    }

    private static void AddFromPath(List<string> result, HashSet<string> seen, string fileName)
    {
        string pathValue = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        string[] parts = pathValue.Split(new char[] { Path.PathSeparator }, StringSplitOptions.RemoveEmptyEntries);
        foreach (string rawPart in parts)
        {
            string part = rawPart.Trim().Trim('"');
            if (part.Length == 0)
            {
                continue;
            }

            AddIfExists(result, seen, Path.Combine(part, fileName));
        }
    }

    private static void AddIfExists(List<string> result, HashSet<string> seen, string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch
        {
            return;
        }

        if (!File.Exists(fullPath) || seen.Contains(fullPath))
        {
            return;
        }

        seen.Add(fullPath);
        result.Add(fullPath);
    }

    private static string QuoteArg(string value)
    {
        if (value == null)
        {
            return "\"\"";
        }

        StringBuilder builder = new StringBuilder();
        builder.Append('"');
        int backslashes = 0;
        foreach (char ch in value)
        {
            if (ch == '\\')
            {
                backslashes++;
            }
            else if (ch == '"')
            {
                builder.Append('\\', backslashes * 2 + 1);
                builder.Append('"');
                backslashes = 0;
            }
            else
            {
                builder.Append('\\', backslashes);
                builder.Append(ch);
                backslashes = 0;
            }
        }

        builder.Append('\\', backslashes * 2);
        builder.Append('"');
        return builder.ToString();
    }

    private static void TryDeleteDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return;
        }

        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                Directory.Delete(path, true);
                return;
            }
            catch
            {
                System.Threading.Thread.Sleep(150);
            }
        }
    }

    private static void ReportError(string message)
    {
        try
        {
            Console.Error.WriteLine(message);
        }
        catch
        {
        }

        if (IsGuiEntry)
        {
            try
            {
                MessageBox.Show(message, "App Icon Changer / 应用图标更换器", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch
            {
            }
        }
    }
}
'@

    $source = $source.Replace('__ENTRY_SCRIPT__', $EntryScript.Replace('\', '\\').Replace('"', '\"'))
    $source = $source.Replace('__IS_GUI_ENTRY__', ($(if ($IsGuiEntry) { 'true' } else { 'false' })))
    $source = $source.Replace('__KEY_B64__', $KeyB64)
    $source = $source.Replace('__TOOL_VERSION__', $ToolVersion)
    $source = $source.Replace('__PAYLOAD_LINES__', ($payloadLines -join [Environment]::NewLine))

    return $source
}

function Get-NativeCoreSource {
    $nativeCoreRoot = Join-Path $ScriptRoot 'NativeCore'
    $nativeCoreFiles = @(Get-ChildItem -LiteralPath $nativeCoreRoot -Filter '*.cs' -File | Sort-Object Name)
    if ($nativeCoreFiles.Count -eq 0) {
        throw "No native Core sources were found: $nativeCoreRoot"
    }

    return (($nativeCoreFiles | ForEach-Object {
        [System.IO.File]::ReadAllText($_.FullName, [System.Text.Encoding]::UTF8)
    }) -join ([Environment]::NewLine + [Environment]::NewLine))
}

function New-NativeUpdaterSource {
    $nativeCoreSource = Get-NativeCoreSource
    $source = @'
using System;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("App Icon Changer Native Updater / 原生更新器")]
[assembly: AssemblyDescription("Native self icon updater for App Icon Changer")]
[assembly: AssemblyCompany("AppIconChanger")]
[assembly: AssemblyProduct("App Icon Changer / 应用图标更换器")]
[assembly: AssemblyVersion("0.3.0.0")]
[assembly: AssemblyFileVersion("0.3.0.0")]

__NATIVE_CORE_SOURCE__

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            return NativeSelfIconUpdaterService.Run(args);
        }
        catch (Exception ex)
        {
            bool quiet = HasArg(args, "-Quiet");
            string message = ex.Message;
            NativeSelfIconUpdaterService.WriteFailureLog(args, ex.ToString());
            Console.Error.WriteLine(message);
            if (!quiet)
            {
                MessageBox.Show(
                    message,
                    "App Icon Changer Native Updater / 原生更新器",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
            return 1;
        }
    }

    private static bool HasArg(string[] args, string expected)
    {
        foreach (string arg in args ?? new string[0])
        {
            if (string.Equals(arg, expected, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}
'@
    return $source.Replace('__NATIVE_CORE_SOURCE__', $nativeCoreSource)
}

function New-NativeSelfTestSource {
    $nativeCoreSource = Get-NativeCoreSource
    $source = @'
using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

[assembly: AssemblyTitle("App Icon Changer Native Self Test / 原生自检")]
[assembly: AssemblyDescription("Native Core self-test for App Icon Changer")]
[assembly: AssemblyCompany("AppIconChanger")]
[assembly: AssemblyProduct("App Icon Changer / 应用图标更换器")]
[assembly: AssemblyVersion("0.3.0.0")]
[assembly: AssemblyFileVersion("0.3.0.0")]

__NATIVE_CORE_SOURCE__

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            NativeShortcutService.SelfTest();
            NativeAppDetectionService.SelfTest();
            NativePwaService.SelfTest();
            NativeExeIconService.SelfTest();
            NativeDiagnosticsService.SelfTest();
            NativeBackupMaintenanceService.SelfTest();
            NativeSelfIconUpdaterService.SelfTest();
            string output = "AppIconChanger native production self-test passed.";
            Console.WriteLine(output);
            WriteResult(FindValue(args, "--result", "-ReportPath"), output);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.ToString());
            WriteResult(FindValue(args, "--result", "-ReportPath"), "FAILED\r\n" + ex.ToString());
            return 1;
        }
    }

    private static string FindValue(string[] args, string first, string second)
    {
        for (int i = 0; i < (args == null ? 0 : args.Length - 1); i++)
        {
            if (string.Equals(args[i], first, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(args[i], second, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }
        return string.Empty;
    }

    private static void WriteResult(string path, string text)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        string full = Path.GetFullPath(path);
        string parent = Path.GetDirectoryName(full);
        if (!string.IsNullOrWhiteSpace(parent)) Directory.CreateDirectory(parent);
        File.WriteAllText(full, text, new UTF8Encoding(false));
    }
}
'@
    return $source.Replace('__NATIVE_CORE_SOURCE__', $nativeCoreSource)
}

function New-NativeGuiSource {
    param(
        [string]$KeyB64,
        [object[]]$Payloads
    )

    $payloadLines = New-Object System.Collections.Generic.List[string]
    foreach ($payload in $Payloads) {
        $payloadLines.Add('        Payloads.Add(' + (Quote-CSharpString $payload.Name) + ', new Payload(' + (Quote-CSharpString $payload.Iv) + ', ' + (Quote-CSharpString $payload.Data) + '));')
    }

    $nativeCoreSource = Get-NativeCoreSource

    $source = @'
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("App Icon Changer / 应用图标更换器")]
[assembly: AssemblyDescription("Native WinForms GUI shell for App Icon Changer")]
[assembly: AssemblyCompany("AppIconChanger")]
[assembly: AssemblyProduct("App Icon Changer / 应用图标更换器")]
[assembly: AssemblyVersion("0.3.0.0")]
[assembly: AssemblyFileVersion("0.3.0.0")]

internal sealed class Payload
{
    public readonly string Iv;
    public readonly string Data;

    public Payload(string iv, string data)
    {
        Iv = iv;
        Data = data;
    }
}

internal sealed class ScriptResult
{
    public readonly int ExitCode;
    public readonly string Output;

    public ScriptResult(int exitCode, string output)
    {
        ExitCode = exitCode;
        Output = output ?? string.Empty;
    }
}

__NATIVE_CORE_SOURCE__

internal sealed class RuntimeContext : IDisposable
{
    private readonly string keyB64;
    private readonly Dictionary<string, Payload> payloads;
    private readonly string tempRoot;
    private string powerShellHost;
    private bool disposed;

    private RuntimeContext(string keyB64Value, Dictionary<string, Payload> payloadMap, string root)
    {
        keyB64 = keyB64Value;
        payloads = payloadMap;
        tempRoot = root;
    }

    public string TempRoot
    {
        get { return tempRoot; }
    }

    public string IconStore
    {
        get
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(local))
            {
                local = tempRoot;
            }
            return Path.Combine(local, "AppIconChanger", "Icons");
        }
    }

    public string PowerShellHost
    {
        get
        {
            if (string.IsNullOrWhiteSpace(powerShellHost))
            {
                powerShellHost = SelectPowerShellHost();
            }
            return powerShellHost;
        }
    }

    public static RuntimeContext Create(string keyB64Value, Dictionary<string, Payload> payloadMap)
    {
        string root = Path.Combine(Path.GetTempPath(), "AppIconChanger-NativeGui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        RuntimeContext context = new RuntimeContext(keyB64Value, payloadMap, root);
        return context;
    }

    public string GetScriptPath(string scriptName)
    {
        return Path.Combine(tempRoot, scriptName);
    }

    public ScriptResult RunScript(string scriptName, IList<string> args, bool elevated)
    {
        EnsurePayloadExpanded(scriptName);
        string scriptPath = GetScriptPath(scriptName);
        if (!File.Exists(scriptPath))
        {
            throw new FileNotFoundException("Missing embedded script.", scriptPath);
        }

        if (elevated)
        {
            return RunScriptElevated(scriptPath, args);
        }

        return RunPowerShell(PowerShellHost, tempRoot, scriptPath, args, true, false);
    }

    public string ResolveWindowIconPath()
    {
        List<string> candidates = new List<string>();
        string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
        if (!string.IsNullOrWhiteSpace(exeDir))
        {
            candidates.Add(Path.Combine(exeDir, "Resources", "ProductIcon.ico"));
        }
        candidates.Add(Path.Combine(tempRoot, "Resources", "ProductIcon.ico"));

        string installDir = GetInstalledDir();
        if (!string.IsNullOrWhiteSpace(installDir))
        {
            candidates.Add(Path.Combine(installDir, "Resources", "ProductIcon.ico"));
        }

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    public string ResolveUiFontPath()
    {
        List<string> candidates = new List<string>();
        string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
        if (!string.IsNullOrWhiteSpace(exeDir))
        {
            candidates.Add(Path.Combine(exeDir, "Resources", "Fonts", "MaoKenTangYuan.ttf"));
        }
        candidates.Add(Path.Combine(tempRoot, "Resources", "Fonts", "MaoKenTangYuan.ttf"));

        string installDir = GetInstalledDir();
        if (!string.IsNullOrWhiteSpace(installDir))
        {
            candidates.Add(Path.Combine(installDir, "Resources", "Fonts", "MaoKenTangYuan.ttf"));
        }

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    public string GetInstalledDir()
    {
        try
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\AppIconChanger", false))
            {
                if (key != null)
                {
                    string value = key.GetValue("InstallLocation") as string;
                    if (!string.IsNullOrWhiteSpace(value) && Directory.Exists(value))
                    {
                        return Path.GetFullPath(value);
                    }
                }
            }
        }
        catch
        {
        }

        string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
        if (!string.IsNullOrWhiteSpace(exeDir) && File.Exists(Path.Combine(exeDir, "AppIconChanger.exe")))
        {
            return exeDir;
        }

        return null;
    }

    private void EnsurePayloadExpanded(string scriptName)
    {
        Payload payload;
        if (string.IsNullOrWhiteSpace(scriptName) || !payloads.TryGetValue(scriptName, out payload))
        {
            throw new FileNotFoundException("Missing embedded script payload.", scriptName);
        }
        string target = Path.Combine(tempRoot, scriptName);
        if (File.Exists(target))
        {
            return;
        }
        byte[] key = Convert.FromBase64String(keyB64);
        string plain = ExpandPayload(payload.Data, payload.Iv, key);
        File.WriteAllText(target, plain, new UTF8Encoding(false));
    }

    private static string ExpandPayload(string cipherB64, string ivB64, byte[] key)
    {
        byte[] cipher = Convert.FromBase64String(cipherB64);
        byte[] iv = Convert.FromBase64String(ivB64);
        byte[] compressed;

        using (Aes aes = Aes.Create())
        {
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            aes.Key = key;
            aes.IV = iv;
            using (ICryptoTransform decryptor = aes.CreateDecryptor())
            {
                compressed = decryptor.TransformFinalBlock(cipher, 0, cipher.Length);
            }
        }

        using (MemoryStream input = new MemoryStream(compressed))
        using (GZipStream gzip = new GZipStream(input, CompressionMode.Decompress))
        using (MemoryStream output = new MemoryStream())
        {
            byte[] buffer = new byte[8192];
            int read;
            while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
            {
                output.Write(buffer, 0, read);
            }

            return Encoding.UTF8.GetString(output.ToArray());
        }
    }

    private ScriptResult RunScriptElevated(string scriptPath, IList<string> args)
    {
        string runId = Guid.NewGuid().ToString("N");
        string workRoot = Path.Combine(Path.GetTempPath(), "AppIconChanger-Elevated-" + runId);
        Directory.CreateDirectory(workRoot);

        string wrapperPath = Path.Combine(workRoot, "run-elevated.ps1");
        string stdoutPath = Path.Combine(workRoot, "stdout.txt");
        string stderrPath = Path.Combine(workRoot, "stderr.txt");
        string exitPath = Path.Combine(workRoot, "exit.txt");

        StringBuilder call = new StringBuilder();
        call.Append("& ");
        call.Append(QuotePowerShellString(PowerShellHost));
        call.Append(" -NoProfile -ExecutionPolicy Bypass -File ");
        call.Append(QuotePowerShellString(scriptPath));
        foreach (string arg in args ?? new string[0])
        {
            call.Append(" ");
            call.Append(QuotePowerShellString(arg));
        }

        string wrapper =
            "$ErrorActionPreference = 'Continue'\r\n" +
            "$stdoutPath = " + QuotePowerShellString(stdoutPath) + "\r\n" +
            "$stderrPath = " + QuotePowerShellString(stderrPath) + "\r\n" +
            "$exitPath = " + QuotePowerShellString(exitPath) + "\r\n" +
            call.ToString() + " > $stdoutPath 2> $stderrPath\r\n" +
            "$code = $LASTEXITCODE\r\n" +
            "if ($null -eq $code) { $code = 0 }\r\n" +
            "Set-Content -LiteralPath $exitPath -Value ([string]$code) -Encoding ASCII\r\n" +
            "exit $code\r\n";
        File.WriteAllText(wrapperPath, wrapper, new UTF8Encoding(false));

        try
        {
            using (Process process = new Process())
            {
                process.StartInfo.FileName = PowerShellHost;
                process.StartInfo.Arguments = "-NoProfile -ExecutionPolicy Bypass -File " + QuoteArg(wrapperPath);
                process.StartInfo.UseShellExecute = true;
                process.StartInfo.Verb = "runas";
                process.StartInfo.WindowStyle = ProcessWindowStyle.Hidden;
                try
                {
                    process.Start();
                    process.WaitForExit();
                }
                catch
                {
                    throw new InvalidOperationException("用户取消了管理员权限请求，或 UAC 未批准。");
                }
            }

            string stdout = File.Exists(stdoutPath) ? File.ReadAllText(stdoutPath, Encoding.UTF8) : string.Empty;
            string stderr = File.Exists(stderrPath) ? File.ReadAllText(stderrPath, Encoding.UTF8) : string.Empty;
            int exitCode = 1;
            if (File.Exists(exitPath))
            {
                int.TryParse(File.ReadAllText(exitPath).Trim(), out exitCode);
            }

            string combined = (stdout + "\r\n" + stderr).Trim();
            if (exitCode != 0)
            {
                throw new InvalidOperationException("Elevated command failed with exit code " + exitCode.ToString() + ".\r\n" + combined);
            }

            return new ScriptResult(exitCode, combined);
        }
        finally
        {
            TryDeleteDirectory(workRoot);
        }
    }

    private static ScriptResult RunPowerShell(string host, string workingDirectory, string scriptPath, IList<string> args, bool hidden, bool writeOutput)
    {
        string arguments = "-NoProfile -ExecutionPolicy Bypass -File " + QuoteArg(scriptPath);
        foreach (string arg in args ?? new string[0])
        {
            arguments += " " + QuoteArg(arg);
        }

        using (Process process = new Process())
        {
            process.StartInfo.FileName = host;
            process.StartInfo.Arguments = arguments;
            process.StartInfo.WorkingDirectory = workingDirectory;
            process.StartInfo.UseShellExecute = false;
            process.StartInfo.CreateNoWindow = hidden;
            process.StartInfo.RedirectStandardOutput = true;
            process.StartInfo.RedirectStandardError = true;
            process.StartInfo.EnvironmentVariables["APPICONCHANGER_LAUNCHER_EXE"] = Application.ExecutablePath;
            process.StartInfo.EnvironmentVariables["APPICONCHANGER_LAUNCHER_PID"] = Process.GetCurrentProcess().Id.ToString();
            process.StartInfo.EnvironmentVariables["APPICONCHANGER_NATIVE_GUI"] = "1";

            StringBuilder stdout = new StringBuilder();
            StringBuilder stderr = new StringBuilder();
            process.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
            {
                if (e.Data != null)
                {
                    stdout.AppendLine(e.Data);
                }
            };
            process.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
            {
                if (e.Data != null)
                {
                    stderr.AppendLine(e.Data);
                }
            };

            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            process.WaitForExit();

            string combined = (stdout.ToString() + "\r\n" + stderr.ToString()).Trim();
            if (writeOutput)
            {
                if (stdout.Length > 0)
                {
                    Console.Out.Write(stdout.ToString());
                }
                if (stderr.Length > 0)
                {
                    Console.Error.Write(stderr.ToString());
                }
            }

            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException("Command failed with exit code " + process.ExitCode.ToString() + ".\r\n" + combined);
            }

            return new ScriptResult(process.ExitCode, combined);
        }
    }

    private static string SelectPowerShellHost()
    {
        List<string> candidates = FindPowerShellCandidates();
        if (candidates.Count == 0)
        {
            throw new InvalidOperationException("PowerShell was not found on this computer.");
        }

        return candidates[0];
    }

    private static List<string> FindPowerShellCandidates()
    {
        List<string> result = new List<string>();
        HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        AddIfExists(result, seen, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7", "pwsh.exe"));
        AddFromPath(result, seen, "pwsh.exe");
        AddFromPath(result, seen, "powershell.exe");
        AddIfExists(result, seen, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "WindowsPowerShell", "v1.0", "powershell.exe"));
        AddIfExists(result, seen, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SysWOW64", "WindowsPowerShell", "v1.0", "powershell.exe"));

        return result;
    }

    private static void AddFromPath(List<string> result, HashSet<string> seen, string fileName)
    {
        string pathValue = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        string[] parts = pathValue.Split(new char[] { Path.PathSeparator }, StringSplitOptions.RemoveEmptyEntries);
        foreach (string rawPart in parts)
        {
            string part = rawPart.Trim().Trim('"');
            if (part.Length == 0)
            {
                continue;
            }

            AddIfExists(result, seen, Path.Combine(part, fileName));
        }
    }

    private static void AddIfExists(List<string> result, HashSet<string> seen, string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch
        {
            return;
        }

        if (!File.Exists(fullPath) || seen.Contains(fullPath))
        {
            return;
        }

        seen.Add(fullPath);
        result.Add(fullPath);
    }

    public static string QuoteArg(string value)
    {
        if (value == null)
        {
            return "\"\"";
        }

        StringBuilder builder = new StringBuilder();
        builder.Append('"');
        int backslashes = 0;
        foreach (char ch in value)
        {
            if (ch == '\\')
            {
                backslashes++;
            }
            else if (ch == '"')
            {
                builder.Append('\\', backslashes * 2 + 1);
                builder.Append('"');
                backslashes = 0;
            }
            else
            {
                builder.Append('\\', backslashes);
                builder.Append(ch);
                backslashes = 0;
            }
        }

        builder.Append('\\', backslashes * 2);
        builder.Append('"');
        return builder.ToString();
    }

    private static string QuotePowerShellString(string value)
    {
        if (value == null)
        {
            return "''";
        }

        return "'" + value.Replace("'", "''") + "'";
    }

    private static void TryDeleteDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return;
        }

        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Directory.Delete(path, true);
                return;
            }
            catch
            {
                Thread.Sleep(150);
            }
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        TryDeleteDirectory(tempRoot);
    }
}

internal sealed class BackupListItem
{
    public readonly string Folder;
    public readonly string BackupType;
    public readonly bool HasRuntimeAssets;
    public readonly string Display;

    public BackupListItem(string folder, string backupType, bool hasRuntimeAssets, string display)
    {
        Folder = folder;
        BackupType = backupType;
        HasRuntimeAssets = hasRuntimeAssets;
        Display = display;
    }

    public override string ToString()
    {
        return Display;
    }
}

internal static class UiPaint
{
    public static Color ResolveBackColor(Control control)
    {
        Control current = control == null ? null : control.Parent;
        while (current != null)
        {
            SoftCardPanel soft = current as SoftCardPanel;
            if (soft != null)
            {
                return soft.FillColor;
            }
            if (current.BackColor.A == 255)
            {
                return current.BackColor;
            }
            current = current.Parent;
        }

        return Color.FromArgb(255, 245, 250);
    }

    public static GraphicsPath CreateRoundRect(Rectangle rect, int radius)
    {
        int diameter = Math.Max(2, radius * 2);
        GraphicsPath path = new GraphicsPath();
        path.AddArc(rect.Left, rect.Top, diameter, diameter, 180, 90);
        path.AddArc(rect.Right - diameter, rect.Top, diameter, diameter, 270, 90);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}

internal sealed class SoftCardPanel : TableLayoutPanel
{
    public Color FillColor = Color.FromArgb(255, 253, 255);
    public Color FillColor2 = Color.Empty;
    public Color BorderColor = Color.FromArgb(247, 209, 229);
    public Color ShadowColor = Color.FromArgb(28, 220, 155, 190);
    public int Radius = 18;

    public SoftCardPanel()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        Color parentColor = Color.FromArgb(248, 241, 253);
        if (Parent != null && Parent.BackColor.A == 255)
        {
            parentColor = Parent.BackColor;
        }
        e.Graphics.Clear(parentColor);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle rect = new Rectangle(0, 0, ClientSize.Width - 4, ClientSize.Height - 5);
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        Rectangle shadowRect = rect;
        shadowRect.Offset(2, 3);
        using (GraphicsPath shadowPath = UiPaint.CreateRoundRect(shadowRect, Radius))
        using (SolidBrush shadowBrush = new SolidBrush(ShadowColor))
        {
            e.Graphics.FillPath(shadowBrush, shadowPath);
        }

        using (GraphicsPath path = UiPaint.CreateRoundRect(rect, Radius))
        using (Pen pen = new Pen(BorderColor))
        {
            if (!FillColor2.IsEmpty)
            {
                using (LinearGradientBrush brush = new LinearGradientBrush(rect, FillColor, FillColor2, 0F))
                {
                    e.Graphics.FillPath(brush, path);
                }
            }
            else
            {
                using (SolidBrush brush = new SolidBrush(FillColor))
                {
                    e.Graphics.FillPath(brush, path);
                }
            }
            e.Graphics.DrawPath(pen, path);
        }
    }
}

internal sealed class SoftButton : Button
{
    public bool PrimaryStyle;
    private bool hover;
    private bool pressed;

    public SoftButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        hover = false;
        pressed = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs mevent)
    {
        pressed = true;
        Invalidate();
        base.OnMouseDown(mevent);
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        pressed = false;
        Invalidate();
        base.OnMouseUp(mevent);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(UiPaint.ResolveBackColor(this));
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        Color border;
        Color text;
        using (GraphicsPath path = UiPaint.CreateRoundRect(rect, 14))
        {
            if (PrimaryStyle)
            {
                Color start = pressed ? Color.FromArgb(218, 103, 166) : hover ? Color.FromArgb(255, 145, 190) : Color.FromArgb(250, 123, 177);
                Color end = pressed ? Color.FromArgb(112, 94, 205) : hover ? Color.FromArgb(153, 132, 244) : Color.FromArgb(137, 118, 232);
                using (LinearGradientBrush brush = new LinearGradientBrush(rect, start, end, 0F))
                {
                    e.Graphics.FillPath(brush, path);
                }
                border = Color.FromArgb(232, 185, 228);
                text = Color.White;
            }
            else
            {
                Color fill = pressed ? Color.FromArgb(244, 232, 252) : hover ? Color.FromArgb(255, 243, 250) : Color.FromArgb(255, 252, 255);
                using (SolidBrush brush = new SolidBrush(fill))
                {
                    e.Graphics.FillPath(brush, path);
                }
                border = hover ? Color.FromArgb(238, 184, 223) : Color.FromArgb(226, 213, 241);
                text = Color.FromArgb(64, 53, 82);
            }

            using (Pen pen = new Pen(border))
            {
                e.Graphics.DrawPath(pen, path);
            }
        }

        TextRenderer.DrawText(e.Graphics, Text, Font, rect, Enabled ? text : SystemColors.GrayText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}

internal sealed class SoftInputPanel : Panel
{
    public Color FillColor = Color.FromArgb(255, 252, 255);
    public Color BorderColor = Color.FromArgb(239, 199, 224);

    public SoftInputPanel()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Padding = new Padding(10, 7, 10, 3);
        Height = 36;
        MinimumSize = new Size(0, 36);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(UiPaint.ResolveBackColor(this));
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle rect = new Rectangle(0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        using (GraphicsPath path = UiPaint.CreateRoundRect(rect, 12))
        using (SolidBrush brush = new SolidBrush(FillColor))
        using (Pen pen = new Pen(BorderColor))
        {
            e.Graphics.FillPath(brush, path);
            e.Graphics.DrawPath(pen, path);
        }
    }
}

internal sealed class NativeMainForm : Form
{
    private const int DwmWindowCornerPreference = 33;
    private const int DwmBorderColor = 34;
    private const int DwmCaptionColor = 35;
    private const int DwmTextColor = 36;
    private const int DwmRoundCorners = 2;
    private const int WmNcHitTest = 0x0084;
    private const int WmNcLeftButtonDown = 0x00A1;
    private const int HtCaption = 2;
    private const int HtLeft = 10;
    private const int HtRight = 11;
    private const int HtTop = 12;
    private const int HtTopLeft = 13;
    private const int HtTopRight = 14;
    private const int HtBottom = 15;
    private const int HtBottomLeft = 16;
    private const int HtBottomRight = 17;
    private const int ResizeGripSize = 8;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int attributeValue, int attributeSize);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    private static PrivateFontCollection softFontCollection;
    private static FontFamily softFontFamily;
    private static bool softFontLoadAttempted;

    private readonly RuntimeContext runtime;
    private readonly TextBox appBox;
    private readonly TextBox imageBox;
    private readonly TextBox logBox;
    private readonly TextBox rollbackBox;
    private readonly ListBox backupList;
    private readonly ComboBox backupTypeBox;
    private readonly Label detectionLabel;
    private readonly Label detectionTypeLabel;
    private readonly Label detectionRiskLabel;
    private readonly Label detectionRecommendedLabel;
    private readonly Label detectionDisabledLabel;
    private readonly Label detectionEvidenceLabel;
    private readonly Label selectAllReasonLabel;
    private readonly Label exeOptionReasonLabel;
    private readonly Label runtimeOptionReasonLabel;
    private readonly Label experimentalOptionReasonLabel;
    private readonly Label statusLabel;
    private readonly CheckBox patchExeBox;
    private readonly CheckBox patchRuntimeBox;
    private readonly CheckBox refreshCacheBox;
    private readonly CheckBox selectAllBox;
    private readonly CheckBox experimentalAssetsBox;
    private readonly ComboBox experimentalDepthBox;
    private readonly CheckBox experimentalStoreBox;
    private readonly Button applyButton;
    private readonly Button precheckButton;
    private readonly Button diagnosticsButton;
    private readonly Button issuePackageButton;
    private readonly Button selfIconButton;
    private readonly Button rollbackLatestButton;
    private readonly Button rollbackSelectedButton;
    private readonly Button refreshBackupsButton;
    private readonly Button previewCleanupButton;
    private readonly Button cleanupBackupsButton;
    private readonly Button copyLogButton;
    private readonly ToolTip tips;
    private bool updatingOptionsFromDetection;
    private DetectionInfo lastDetectionInfo;

    public NativeMainForm(RuntimeContext runtimeContext)
    {
        runtime = runtimeContext;
        LoadSoftFont(runtime);
        Text = "App Icon Changer / 应用图标更换器";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.None;
        MinimumSize = new Size(1080, 700);
        Size = new Size(1220, 820);
        Font = NewBodyFont(9.25F, FontStyle.Regular);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        BackColor = Color.FromArgb(255, 245, 250);
        ForeColor = Color.FromArgb(54, 42, 62);

        string iconPath = runtime.ResolveWindowIconPath();
        if (!string.IsNullOrWhiteSpace(iconPath) && File.Exists(iconPath))
        {
            try
            {
                Icon = new Icon(iconPath);
            }
            catch
            {
            }
        }

        tips = new ToolTip();
        tips.AutoPopDelay = 10000;
        tips.InitialDelay = 350;
        tips.ReshowDelay = 100;

        TableLayoutPanel root = new TableLayoutPanel();
        root.Dock = DockStyle.Fill;
        root.Padding = new Padding(18, 16, 18, 14);
        root.BackColor = Color.Transparent;
        root.RowCount = 5;
        root.ColumnCount = 1;
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40F));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
        Controls.Add(root);

        TableLayoutPanel titleBar = NewWindowTitleBar();
        PictureBox titleIcon = new PictureBox();
        titleIcon.SizeMode = PictureBoxSizeMode.CenterImage;
        titleIcon.Dock = DockStyle.Fill;
        titleIcon.Margin = new Padding(0, 0, 8, 0);
        if (Icon != null)
        {
            titleIcon.Image = Icon.ToBitmap();
        }
        titleBar.Controls.Add(titleIcon, 0, 0);
        AttachWindowDrag(titleIcon);

        Label windowTitle = new Label();
        windowTitle.Text = "App Icon Changer / 应用图标更换器";
        windowTitle.Dock = DockStyle.Fill;
        windowTitle.TextAlign = ContentAlignment.MiddleLeft;
        windowTitle.Font = NewSectionFont(9.25F, FontStyle.Regular);
        windowTitle.ForeColor = Color.FromArgb(88, 54, 94);
        titleBar.Controls.Add(windowTitle, 1, 0);
        AttachWindowDrag(windowTitle);

        FlowLayoutPanel chromeButtons = NewChromeButtonPanel();
        Button minimizeButton = NewChromeButton("-");
        minimizeButton.Click += delegate { WindowState = FormWindowState.Minimized; };
        chromeButtons.Controls.Add(minimizeButton);
        Button maximizeButton = NewChromeButton("[]");
        maximizeButton.Click += delegate
        {
            WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
        };
        chromeButtons.Controls.Add(maximizeButton);
        Button closeButton = NewChromeButton("X");
        closeButton.Click += delegate { Close(); };
        chromeButtons.Controls.Add(closeButton);
        titleBar.Controls.Add(chromeButtons, 2, 0);
        AttachWindowDrag(titleBar);
        root.Controls.Add(titleBar, 0, 0);

        TableLayoutPanel header = NewHeaderCard();
        PictureBox productIcon = new PictureBox();
        productIcon.SizeMode = PictureBoxSizeMode.CenterImage;
        productIcon.Margin = new Padding(0, 0, 14, 0);
        productIcon.Dock = DockStyle.Fill;
        if (Icon != null)
        {
            productIcon.Image = Icon.ToBitmap();
        }
        header.Controls.Add(productIcon, 0, 0);
        header.SetRowSpan(productIcon, 2);

        Label title = new Label();
        title.Text = "App Icon Changer";
        title.Font = NewTitleFont(24F, FontStyle.Regular);
        title.AutoSize = true;
        title.Margin = new Padding(0, 0, 0, 2);
        title.ForeColor = Color.FromArgb(70, 45, 76);
        header.Controls.Add(title, 1, 0);

        Label subtitle = NewHintLabel("应用图标更换器 · 先拖入桌面快捷方式，再选择图片；增强项用于任务栏和托盘图标\r\nNative GUI process, powered by the existing stable backend scripts.");
        subtitle.Margin = new Padding(1, 0, 0, 0);
        header.Controls.Add(subtitle, 1, 1);
        root.Controls.Add(header, 0, 1);

        Panel content = new Panel();
        content.Dock = DockStyle.Fill;
        content.AutoScroll = true;
        content.BackColor = Color.Transparent;
        root.Controls.Add(content, 0, 3);

        TableLayoutPanel stack = new TableLayoutPanel();
        stack.Dock = DockStyle.Top;
        stack.AutoSize = true;
        stack.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        stack.ColumnCount = 2;
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58F));
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42F));
        stack.Padding = new Padding(0, 0, 10, 0);
        content.Controls.Add(stack);

        TableLayoutPanel targetCard = NewCard();
        targetCard.Dock = DockStyle.Fill;
        SetCardStyle(targetCard, Color.FromArgb(255, 253, 255), Color.Empty, Color.FromArgb(246, 212, 231));
        targetCard.Controls.Add(NewSectionTitle("选择目标和图片", "Target and icon image"), 0, 0);
        targetCard.Controls.Add(NewHintLabel("支持直接拖入 .lnk、EXE、PNG、JPG 或真实 ICO。输入框只接收对应类型，避免误识别。"), 0, 1);

        TableLayoutPanel targetGrid = NewFieldGrid();
        targetGrid.Controls.Add(NewLabel("目标应用", "Shortcut .lnk or program EXE"), 0, 0);
        targetGrid.SetColumnSpan(targetGrid.GetControlFromPosition(0, 0), 2);
        appBox = NewTextBox();
        targetGrid.Controls.Add(NewTextBoxHost(appBox), 0, 1);
        Button browseAppButton = NewButton("浏览", 116, false);
        tips.SetToolTip(browseAppButton, "Select shortcut or program EXE");
        browseAppButton.Click += delegate { BrowseAppPath(); };
        targetGrid.Controls.Add(browseAppButton, 1, 1);

        targetGrid.Controls.Add(NewLabel("图标图片", "Image or ICO"), 0, 2);
        targetGrid.SetColumnSpan(targetGrid.GetControlFromPosition(0, 2), 2);
        imageBox = NewTextBox();
        targetGrid.Controls.Add(NewTextBoxHost(imageBox), 0, 3);
        Button browseImageButton = NewButton("浏览", 116, false);
        tips.SetToolTip(browseImageButton, "Select image or ICO");
        browseImageButton.Click += delegate { BrowseImagePath(); };
        targetGrid.Controls.Add(browseImageButton, 1, 3);
        targetCard.Controls.Add(targetGrid, 0, 2);
        TableLayoutPanel detectionPanel = NewDetectionSummaryPanel();
        detectionLabel = NewDetectionLine("自动识别 / Auto detection", true);
        detectionTypeLabel = NewDetectionLine("类型 / Type: 等待选择目标应用 / Waiting for target app", false);
        detectionRiskLabel = NewDetectionLine("风险 / Risk: -", false);
        detectionRecommendedLabel = NewDetectionLine("推荐 / Recommended: -", false);
        detectionDisabledLabel = NewDetectionLine("禁用 / Disabled: -", false);
        detectionEvidenceLabel = NewDetectionLine("证据 / Evidence: -", false);
        detectionPanel.Controls.Add(detectionLabel, 0, 0);
        detectionPanel.Controls.Add(detectionTypeLabel, 0, 1);
        detectionPanel.Controls.Add(detectionRiskLabel, 0, 2);
        detectionPanel.Controls.Add(detectionRecommendedLabel, 0, 3);
        detectionPanel.Controls.Add(detectionDisabledLabel, 0, 4);
        detectionPanel.Controls.Add(detectionEvidenceLabel, 0, 5);
        targetCard.Controls.Add(detectionPanel, 0, 3);
        stack.Controls.Add(targetCard, 0, 0);

        TableLayoutPanel optionsCard = NewCard();
        optionsCard.Dock = DockStyle.Fill;
        SetCardStyle(optionsCard, Color.FromArgb(255, 250, 253), Color.Empty, Color.FromArgb(248, 205, 228));
        optionsCard.Controls.Add(NewSectionTitle("选择方案", "Stable first, advanced optional"), 0, 0);
        optionsCard.Controls.Add(NewHintLabel("默认适合普通桌面快捷方式。任务栏、托盘或会重写快捷方式的应用，建议勾选 EXE 图标资源并刷新缓存。"), 0, 1);

        FlowLayoutPanel quickOptions = NewFlowPanel();
        selectAllBox = NewCheckBox("一键全选");
        tips.SetToolTip(selectAllBox, "Enable all enhanced options");
        quickOptions.Controls.Add(selectAllBox);
        optionsCard.Controls.Add(quickOptions, 0, 2);
        selectAllReasonLabel = NewOptionReasonLabel("");
        optionsCard.Controls.Add(selectAllReasonLabel, 0, 3);

        TableLayoutPanel optionsGrid = NewOptionsGrid();
        patchExeBox = NewCheckBox("同步 EXE 图标资源（任务栏）");
        tips.SetToolTip(patchExeBox, "Sync EXE icon resource for taskbar and Alt+Tab.");
        optionsGrid.Controls.Add(patchExeBox, 0, 0);
        exeOptionReasonLabel = NewOptionReasonLabel("");
        optionsGrid.Controls.Add(exeOptionReasonLabel, 0, 1);

        patchRuntimeBox = NewCheckBox("同步运行时资产（托盘）");
        tips.SetToolTip(patchRuntimeBox, "Sync runtime icon assets used by tray or small task panels.");
        optionsGrid.Controls.Add(patchRuntimeBox, 0, 2);
        runtimeOptionReasonLabel = NewOptionReasonLabel("");
        optionsGrid.Controls.Add(runtimeOptionReasonLabel, 0, 3);

        refreshCacheBox = NewCheckBox("刷新 Windows 图标缓存（增强必选）");
        tips.SetToolTip(refreshCacheBox, "Refresh Explorer and Shell icon cache after changing enhanced targets.");
        refreshCacheBox.Checked = true;
        optionsGrid.Controls.Add(refreshCacheBox, 0, 4);

        experimentalAssetsBox = NewCheckBox("实验覆盖：更多资产");
        tips.SetToolTip(experimentalAssetsBox, "Scan common app resource folders for icon-like assets.");
        optionsGrid.Controls.Add(experimentalAssetsBox, 0, 5);
        experimentalOptionReasonLabel = NewOptionReasonLabel("");
        optionsGrid.Controls.Add(experimentalOptionReasonLabel, 0, 6);
        optionsCard.Controls.Add(optionsGrid, 0, 4);

        TableLayoutPanel experimentalRow = NewFieldGrid();
        experimentalRow.Controls.Add(NewLabel("扫描深度", "Asset scan depth"), 0, 0);
        experimentalRow.SetColumnSpan(experimentalRow.GetControlFromPosition(0, 0), 2);
        experimentalDepthBox = new ComboBox();
        experimentalDepthBox.DropDownStyle = ComboBoxStyle.DropDownList;
        experimentalDepthBox.Items.AddRange(new object[] { "浅 / Shallow：命名白名单", "中 / Medium：常见资源目录", "深 / Deep：递归扫描（高风险）" });
        experimentalDepthBox.SelectedIndex = 0;
        experimentalDepthBox.Enabled = false;
        experimentalDepthBox.Dock = DockStyle.Fill;
        experimentalDepthBox.Margin = new Padding(0, 2, 12, 8);
        experimentalRow.Controls.Add(experimentalDepthBox, 0, 1);
        experimentalRow.SetColumnSpan(experimentalDepthBox, 2);
        experimentalStoreBox = NewCheckBox("MSIX/UWP 高风险实验项");
        tips.SetToolTip(experimentalStoreBox, "Experimental only. Store apps may fail or revert because of package integrity and permissions.");
        experimentalRow.Controls.Add(experimentalStoreBox, 0, 2);
        experimentalRow.SetColumnSpan(experimentalStoreBox, 2);
        experimentalRow.Visible = false;
        optionsCard.Controls.Add(experimentalRow, 0, 5);
        stack.Controls.Add(optionsCard, 1, 0);

        TableLayoutPanel actionCard = NewCard();
        actionCard.AutoSize = false;
        actionCard.Height = 150;
        SetCardStyle(actionCard, Color.FromArgb(255, 242, 249), Color.FromArgb(250, 246, 255), Color.FromArgb(246, 194, 222));
        actionCard.Controls.Add(NewSectionTitle("执行", "Apply, check and recover"), 0, 0);
        FlowLayoutPanel actionRow = NewFlowPanel();
        applyButton = NewButton("应用方案", 150, true);
        tips.SetToolTip(applyButton, "Apply selected icon plan");
        applyButton.Click += delegate { InvokeApply(); };
        actionRow.Controls.Add(applyButton);
        precheckButton = NewButton("预检查", 120, false);
        tips.SetToolTip(precheckButton, "Preview what will be changed");
        precheckButton.Click += delegate { InvokePrecheck(); };
        actionRow.Controls.Add(precheckButton);
        rollbackLatestButton = NewButton("回滚最近", 132, false);
        rollbackLatestButton.Click += delegate { InvokeRollback(false); };
        actionRow.Controls.Add(rollbackLatestButton);
        diagnosticsButton = NewButton("导出诊断", 132, false);
        diagnosticsButton.Click += delegate { InvokeDiagnostics(); };
        actionRow.Controls.Add(diagnosticsButton);
        issuePackageButton = NewButton("问题包", 120, false);
        tips.SetToolTip(issuePackageButton, "Export issue package with diagnostics, recent log and failure suggestions.");
        issuePackageButton.Click += delegate { InvokeIssuePackage(); };
        actionRow.Controls.Add(issuePackageButton);
        selfIconButton = NewButton("本工具图标", 140, false);
        selfIconButton.Click += delegate { InvokeSelfIcon(); };
        actionRow.Controls.Add(selfIconButton);
        actionCard.Controls.Add(actionRow, 0, 1);

        FlowLayoutPanel folderRow = NewFlowPanel();
        Button openExeFolderButton = NewButton("打开 EXE 文件夹", 170, false);
        openExeFolderButton.Click += delegate { OpenExeFolder(); };
        folderRow.Controls.Add(openExeFolderButton);
        Button openIconFolderButton = NewButton("打开 Icons 文件夹", 170, false);
        openIconFolderButton.Click += delegate { OpenIconFolder(); };
        folderRow.Controls.Add(openIconFolderButton);
        Button backupManagerButton = NewButton("备份管理", 130, false);
        folderRow.Controls.Add(backupManagerButton);
        actionCard.Controls.Add(folderRow, 0, 2);
        root.Controls.Add(actionCard, 0, 2);

        TableLayoutPanel backupCard = NewCard();
        backupCard.Visible = false;
        SetCardStyle(backupCard, Color.FromArgb(255, 252, 255), Color.Empty, Color.FromArgb(235, 214, 242));
        backupCard.Controls.Add(NewSectionTitle("备份管理", "Select an old backup when needed"), 0, 0);
        FlowLayoutPanel backupFilterRow = NewFlowPanel();
        Label backupTypeLabel = NewHintLabel("备份类型 / Backup type");
        backupTypeLabel.Margin = new Padding(0, 7, 10, 0);
        backupFilterRow.Controls.Add(backupTypeLabel);
        backupTypeBox = new ComboBox();
        backupTypeBox.DropDownStyle = ComboBoxStyle.DropDownList;
        backupTypeBox.Width = 260;
        backupTypeBox.Height = 34;
        backupTypeBox.Margin = new Padding(0, 0, 10, 10);
        backupTypeBox.Items.AddRange(new object[] {
            "全部 / All",
            "EXE 图标资源 / EXE",
            "仅快捷方式 / Shortcut-only",
            "PWA 图标源 / PWA",
            "Squirrel / Electron",
            "MSIX/UWP",
            "包含运行时资产 / Runtime assets"
        });
        backupTypeBox.SelectedIndex = 0;
        backupFilterRow.Controls.Add(backupTypeBox);
        backupCard.Controls.Add(backupFilterRow, 0, 1);
        FlowLayoutPanel backupActionRow = NewFlowPanel();
        refreshBackupsButton = NewButton("刷新列表", 120, false);
        refreshBackupsButton.Click += delegate { RefreshBackupList(); };
        backupActionRow.Controls.Add(refreshBackupsButton);
        rollbackSelectedButton = NewButton("回滚选中", 130, false);
        rollbackSelectedButton.Click += delegate { InvokeRollback(true); };
        backupActionRow.Controls.Add(rollbackSelectedButton);
        previewCleanupButton = NewButton("预览清理", 130, false);
        previewCleanupButton.Click += delegate { InvokeBackupCleanup(true); };
        backupActionRow.Controls.Add(previewCleanupButton);
        cleanupBackupsButton = NewButton("清理旧备份", 140, false);
        cleanupBackupsButton.Click += delegate { InvokeBackupCleanup(false); };
        backupActionRow.Controls.Add(cleanupBackupsButton);
        backupCard.Controls.Add(backupActionRow, 0, 2);
        backupList = new ListBox();
        backupList.Dock = DockStyle.Top;
        backupList.Height = 90;
        backupList.Margin = new Padding(0, 2, 0, 10);
        backupList.HorizontalScrollbar = true;
        backupCard.Controls.Add(backupList, 0, 3);
        TableLayoutPanel rollbackGrid = NewFieldGrid();
        rollbackGrid.Controls.Add(NewLabel("指定备份文件或目录", "Optional backup file or folder"), 0, 0);
        rollbackGrid.SetColumnSpan(rollbackGrid.GetControlFromPosition(0, 0), 2);
        rollbackBox = NewTextBox();
        rollbackGrid.Controls.Add(NewTextBoxHost(rollbackBox), 0, 1);
        Button browseRollbackButton = NewButton("浏览", 116, false);
        browseRollbackButton.Click += delegate { BrowseRollbackPath(); };
        rollbackGrid.Controls.Add(browseRollbackButton, 1, 1);
        backupCard.Controls.Add(rollbackGrid, 0, 4);
        stack.Controls.Add(backupCard, 0, 1);
        stack.SetColumnSpan(backupCard, 2);

        backupManagerButton.Click += delegate
        {
            backupCard.Visible = !backupCard.Visible;
            backupManagerButton.Text = backupCard.Visible ? "隐藏备份" : "备份管理";
            if (backupCard.Visible)
            {
                RefreshBackupList();
            }
        };

        TableLayoutPanel logPanel = NewCard();
        logPanel.Dock = DockStyle.Top;
        logPanel.AutoSize = false;
        logPanel.Height = 132;
        logPanel.Margin = new Padding(0, 10, 0, 8);
        SetCardStyle(logPanel, Color.FromArgb(255, 253, 255), Color.Empty, Color.FromArgb(238, 220, 244));
        TableLayoutPanel logHeader = new TableLayoutPanel();
        logHeader.Dock = DockStyle.Top;
        logHeader.AutoSize = true;
        logHeader.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        logHeader.ColumnCount = 2;
        logHeader.Margin = new Padding(0);
        logHeader.Padding = new Padding(0);
        logHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        logHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170F));
        logHeader.Controls.Add(NewSectionTitle("日志", "Log"), 0, 0);
        copyLogButton = NewButton("复制完整日志", 150, false);
        copyLogButton.Margin = new Padding(0, 0, 0, 8);
        tips.SetToolTip(copyLogButton, "Copy the full GUI log to clipboard");
        copyLogButton.Click += delegate { InvokeCopyLog(); };
        logHeader.Controls.Add(copyLogButton, 1, 0);
        logPanel.Controls.Add(logHeader, 0, 0);
        logBox = new TextBox();
        logBox.Multiline = true;
        logBox.ReadOnly = true;
        logBox.ScrollBars = ScrollBars.Vertical;
        logBox.Font = NewMonoFont(9F, FontStyle.Regular);
        logBox.BackColor = Color.FromArgb(255, 255, 255);
        logBox.BorderStyle = BorderStyle.None;
        logBox.Dock = DockStyle.Fill;
        logBox.Margin = new Padding(0, 4, 0, 0);
        logPanel.Controls.Add(logBox, 0, 1);
        stack.Controls.Add(logPanel, 0, 2);
        stack.SetColumnSpan(logPanel, 2);

        statusLabel = new Label();
        statusLabel.Text = "就绪 / Ready";
        statusLabel.Dock = DockStyle.Fill;
        statusLabel.ForeColor = Color.FromArgb(122, 88, 118);
        statusLabel.TextAlign = ContentAlignment.MiddleLeft;
        statusLabel.Padding = new Padding(4, 0, 0, 0);
        root.Controls.Add(statusLabel, 0, 4);

        selectAllBox.CheckedChanged += delegate
        {
            if (updatingOptionsFromDetection)
            {
                return;
            }
            if (selectAllBox.Checked)
            {
                patchExeBox.Checked = true;
                patchRuntimeBox.Checked = true;
                refreshCacheBox.Checked = true;
                experimentalAssetsBox.Checked = true;
            }
            else
            {
                patchExeBox.Checked = false;
                patchRuntimeBox.Checked = false;
                refreshCacheBox.Checked = false;
                experimentalAssetsBox.Checked = false;
            }
            UpdateRefreshRequirement();
        };
        experimentalAssetsBox.CheckedChanged += delegate
        {
            if (updatingOptionsFromDetection)
            {
                return;
            }
            experimentalRow.Visible = experimentalAssetsBox.Checked;
            experimentalDepthBox.Enabled = experimentalAssetsBox.Checked;
            if (experimentalAssetsBox.Checked)
            {
                patchRuntimeBox.Checked = true;
                patchExeBox.Checked = true;
            }
            UpdateRefreshRequirement();
        };
        patchRuntimeBox.CheckedChanged += delegate
        {
            if (updatingOptionsFromDetection)
            {
                return;
            }
            if (patchRuntimeBox.Checked)
            {
                patchExeBox.Checked = true;
            }
            UpdateRefreshRequirement();
        };
        patchExeBox.CheckedChanged += delegate
        {
            if (updatingOptionsFromDetection)
            {
                return;
            }
            if (!patchExeBox.Checked)
            {
                patchRuntimeBox.Checked = false;
            }
            UpdateRefreshRequirement();
        };
        refreshCacheBox.CheckedChanged += delegate { UpdateRefreshRequirement(); };

        EnableDrop(appBox, true);
        EnableDrop(imageBox, false);
        EnableDrop(rollbackBox, true);
        appBox.Leave += delegate { AutoDetectTarget(false); };
        UpdateRefreshRequirement();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyNativeWindowTheme();
    }

    private void ApplyNativeWindowTheme()
    {
        try
        {
            int corner = DwmRoundCorners;
            DwmSetWindowAttribute(Handle, DwmWindowCornerPreference, ref corner, Marshal.SizeOf(typeof(int)));

            int border = ToColorRef(Color.FromArgb(246, 174, 214));
            DwmSetWindowAttribute(Handle, DwmBorderColor, ref border, Marshal.SizeOf(typeof(int)));

            int caption = ToColorRef(Color.FromArgb(255, 239, 247));
            DwmSetWindowAttribute(Handle, DwmCaptionColor, ref caption, Marshal.SizeOf(typeof(int)));

            int text = ToColorRef(Color.FromArgb(78, 48, 86));
            DwmSetWindowAttribute(Handle, DwmTextColor, ref text, Marshal.SizeOf(typeof(int)));
        }
        catch
        {
        }
    }

    private static int ToColorRef(Color color)
    {
        return color.R | (color.G << 8) | (color.B << 16);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmNcHitTest && WindowState == FormWindowState.Normal)
        {
            Point point = PointToClient(new Point(GetSignedLowWord(m.LParam), GetSignedHighWord(m.LParam)));
            int left = point.X <= ResizeGripSize ? 1 : 0;
            int right = point.X >= ClientSize.Width - ResizeGripSize ? 1 : 0;
            int top = point.Y <= ResizeGripSize ? 1 : 0;
            int bottom = point.Y >= ClientSize.Height - ResizeGripSize ? 1 : 0;

            if (top == 1 && left == 1)
            {
                m.Result = (IntPtr)HtTopLeft;
                return;
            }
            if (top == 1 && right == 1)
            {
                m.Result = (IntPtr)HtTopRight;
                return;
            }
            if (bottom == 1 && left == 1)
            {
                m.Result = (IntPtr)HtBottomLeft;
                return;
            }
            if (bottom == 1 && right == 1)
            {
                m.Result = (IntPtr)HtBottomRight;
                return;
            }
            if (left == 1)
            {
                m.Result = (IntPtr)HtLeft;
                return;
            }
            if (right == 1)
            {
                m.Result = (IntPtr)HtRight;
                return;
            }
            if (top == 1)
            {
                m.Result = (IntPtr)HtTop;
                return;
            }
            if (bottom == 1)
            {
                m.Result = (IntPtr)HtBottom;
                return;
            }
        }

        base.WndProc(ref m);
    }

    private static int GetSignedLowWord(IntPtr value)
    {
        return unchecked((short)((long)value & 0xFFFF));
    }

    private static int GetSignedHighWord(IntPtr value)
    {
        return unchecked((short)(((long)value >> 16) & 0xFFFF));
    }

    private void AttachWindowDrag(Control control)
    {
        control.MouseDown += delegate(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                ReleaseCapture();
                SendMessage(Handle, WmNcLeftButtonDown, (IntPtr)HtCaption, IntPtr.Zero);
            }
        };
    }

    public void AssertSelfTest()
    {
        if (appBox == null || imageBox == null || logBox == null || statusLabel == null ||
            detectionLabel == null || detectionTypeLabel == null || detectionRiskLabel == null ||
            detectionRecommendedLabel == null || detectionDisabledLabel == null || detectionEvidenceLabel == null ||
            selectAllReasonLabel == null || exeOptionReasonLabel == null || runtimeOptionReasonLabel == null || experimentalOptionReasonLabel == null)
        {
            throw new InvalidOperationException("Native GUI self-test failed: missing required controls.");
        }
        if (precheckButton == null || applyButton == null || diagnosticsButton == null || issuePackageButton == null || selfIconButton == null ||
            backupTypeBox == null || refreshBackupsButton == null || rollbackSelectedButton == null || previewCleanupButton == null || cleanupBackupsButton == null ||
            copyLogButton == null)
        {
            throw new InvalidOperationException("Native GUI self-test failed: missing required buttons.");
        }
        if (Icon == null)
        {
            throw new InvalidOperationException("Native GUI self-test failed: missing product icon.");
        }

        AssertDetectionUiBehavior();
        AssertLogCopyBehavior();
        AssertFailureDialogBehavior();
        AssertLayoutHealth();
    }

    private void AssertDetectionUiBehavior()
    {
        ResetDetectionUi("自动识别：等待选择目标应用 / Auto detection: waiting for target app");
        if (!detectionTypeLabel.Text.Contains("等待选择目标应用") ||
            !string.IsNullOrWhiteSpace(exeOptionReasonLabel.Text) ||
            !string.IsNullOrWhiteSpace(runtimeOptionReasonLabel.Text))
        {
            throw new InvalidOperationException("Native GUI self-test failed: detection reset state is invalid.");
        }

        DetectionInfo launcherInfo = new DetectionInfo();
        launcherInfo.AppKind = "wsl-ollama";
        launcherInfo.ExecutionKind = "shortcut";
        launcherInfo.Confidence = "high";
        launcherInfo.RiskLevel = "safe";
        launcherInfo.RecommendedActions = "shortcut-icon,refresh-cache";
        launcherInfo.DisabledActions = "host-exe-resource,system-exe-write,runtime-assets";
        launcherInfo.ResolvedExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "wsl.exe");
        launcherInfo.Reason = "shortcut target";
        launcherInfo.BackupRoot = Path.Combine(Path.GetTempPath(), "AppIconChanger-SelfTest-Backups");

        ApplyDetectionInfo(launcherInfo);

        if (patchExeBox.Enabled || patchRuntimeBox.Enabled || experimentalAssetsBox.Enabled || selectAllBox.Enabled)
        {
            throw new InvalidOperationException("Native GUI self-test failed: disabled detection options did not take effect.");
        }
        if (!detectionRecommendedLabel.Text.Contains("只改快捷方式") || !detectionDisabledLabel.Text.Contains("系统 EXE 禁止写入"))
        {
            throw new InvalidOperationException("Native GUI self-test failed: detection summary did not include recommendation and disabled reason.");
        }
        if (!exeOptionReasonLabel.Text.Contains("宿主 EXE") ||
            string.IsNullOrWhiteSpace(runtimeOptionReasonLabel.Text) ||
            string.IsNullOrWhiteSpace(experimentalOptionReasonLabel.Text) ||
            string.IsNullOrWhiteSpace(selectAllReasonLabel.Text))
        {
            throw new InvalidOperationException("Native GUI self-test failed: option-level disabled reasons are missing.");
        }

        ResetDetectionUi("自动识别：等待选择目标应用 / Auto detection: waiting for target app");
    }

    private void AssertLogCopyBehavior()
    {
        string previous = logBox.Text;
        try
        {
            logBox.Clear();
            AppendLog("[INFO] Native GUI log copy self-test.");
            string text = BuildFullLogText();
            if (!text.Contains("Native GUI log copy self-test"))
            {
                throw new InvalidOperationException("Native GUI self-test failed: full log text was not generated.");
            }
        }
        finally
        {
            logBox.Text = previous;
            logBox.SelectionStart = logBox.TextLength;
            logBox.ScrollToCaret();
        }
    }

    private void AssertFailureDialogBehavior()
    {
        DetectionInfo launcherInfo = new DetectionInfo();
        launcherInfo.AppKind = "wsl-ollama";
        launcherInfo.ExecutionKind = "shortcut";
        launcherInfo.Confidence = "high";
        launcherInfo.RiskLevel = "safe";
        launcherInfo.RecommendedActions = "shortcut-icon,refresh-cache";
        launcherInfo.DisabledActions = "host-exe-resource,system-exe-write,runtime-assets";
        launcherInfo.ResolvedExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "wsl.exe");
        launcherInfo.Reason = "shortcut target";
        launcherInfo.BackupRoot = Path.Combine(Path.GetTempPath(), "AppIconChanger-SelfTest-Backups");

        ApplyDetectionInfo(launcherInfo);
        appBox.Text = launcherInfo.ResolvedExe;
        imageBox.Text = Path.Combine(Path.GetTempPath(), "missing-icon.png");

        string message = BuildFailureDialogText("正在回滚最近备份... / Restoring latest backup...", new UnauthorizedAccessException("Access to the path '" + launcherInfo.ResolvedExe + "' is denied."));
        if (!message.Contains("失败对象 / Target") ||
            !message.Contains("是否管理员 / Administrator") ||
            !message.Contains("建议下一步 / Suggested next steps") ||
            !message.Contains("管理员权限"))
        {
            throw new InvalidOperationException("Native GUI self-test failed: structured failure dialog text is incomplete.");
        }

        appBox.Clear();
        imageBox.Clear();
        ResetDetectionUi("自动识别：等待选择目标应用 / Auto detection: waiting for target app");
    }

    private void AssertLayoutHealth()
    {
        AssertLayoutHealthForForm(this, "100%");
        float[] scales = new float[] { 1.25F, 1.5F, 2F };
        foreach (float scale in scales)
        {
            using (NativeMainForm scaledForm = new NativeMainForm(runtime))
            {
                scaledForm.ShowInTaskbar = false;
                scaledForm.StartPosition = FormStartPosition.Manual;
                scaledForm.Location = new Point(-32000, -32000);
                scaledForm.Size = new Size((int)Math.Round(1220F * scale), (int)Math.Round(820F * scale));
                scaledForm.Scale(new SizeF(scale, scale));
                AssertLayoutHealthForForm(scaledForm, ((int)Math.Round(scale * 100F)).ToString() + "%");
            }
        }
    }

    private static void AssertLayoutHealthForForm(NativeMainForm form, string scaleName)
    {
        PrepareControlLayout(form);
        List<string> problems = new List<string>();
        AuditControlLayout(form, scaleName, problems);
        if (problems.Count > 0)
        {
            int take = Math.Min(problems.Count, 8);
            string[] shown = new string[take];
            for (int i = 0; i < take; i++)
            {
                shown[i] = problems[i];
            }
            throw new InvalidOperationException("Native GUI layout self-test failed at " + scaleName + ": " + string.Join("; ", shown));
        }
    }

    private static void PrepareControlLayout(Control control)
    {
        control.CreateControl();
        control.PerformLayout();
        foreach (Control child in control.Controls)
        {
            PrepareControlLayout(child);
        }
    }

    private static void AuditControlLayout(Control control, string scaleName, List<string> problems)
    {
        foreach (Control child in control.Controls)
        {
            if (!child.Visible)
            {
                continue;
            }

            if (child.Width <= 0 || child.Height <= 0)
            {
                problems.Add(DescribeControl(child) + " has non-positive size at " + scaleName);
            }

            SoftInputPanel inputPanel = child as SoftInputPanel;
            if (inputPanel != null)
            {
                TextBox textBox = null;
                foreach (Control inputChild in inputPanel.Controls)
                {
                    textBox = inputChild as TextBox;
                    if (textBox != null)
                    {
                        break;
                    }
                }
                if (textBox != null)
                {
                    int preferred = TextRenderer.MeasureText("路径 Path", textBox.Font).Height + inputPanel.Padding.Top + inputPanel.Padding.Bottom + 4;
                    if (inputPanel.Height < preferred)
                    {
                        problems.Add(DescribeControl(inputPanel) + " is shorter than text preferred height at " + scaleName);
                    }
                }
            }

            Button button = child as Button;
            if (button != null)
            {
                Size measured = TextRenderer.MeasureText(button.Text, button.Font);
                if (button.Height < measured.Height + 12 || button.Width < measured.Width + 18)
                {
                    problems.Add(DescribeControl(button) + " may clip text at " + scaleName);
                }
            }

            Label label = child as Label;
            if (label != null && label.AutoSize)
            {
                int maxWidth = label.MaximumSize.Width > 0 ? label.MaximumSize.Width : Math.Max(label.Width, 1);
                Size measured = TextRenderer.MeasureText(label.Text, label.Font, new Size(maxWidth, 0), TextFormatFlags.WordBreak);
                if (label.Height + 4 < measured.Height)
                {
                    problems.Add(DescribeControl(label) + " may clip label text at " + scaleName);
                }
            }

            Control parent = child.Parent;
            if (parent != null && parent.ClientSize.Width > 0)
            {
                bool parentScrolls = parent is ScrollableControl && ((ScrollableControl)parent).AutoScroll;
                int horizontalTolerance = parentScrolls ? 36 : 12;
                if (child.Left < -12 || child.Right > parent.ClientSize.Width + horizontalTolerance)
                {
                    problems.Add(DescribeControl(child) + " overflows horizontally at " + scaleName);
                }
                if (!parentScrolls && parent.ClientSize.Height > 0 && (child.Top < -12 || child.Bottom > parent.ClientSize.Height + 12))
                {
                    problems.Add(DescribeControl(child) + " overflows vertically at " + scaleName);
                }
            }

            AuditControlLayout(child, scaleName, problems);
        }
    }

    private static string DescribeControl(Control control)
    {
        string text = control.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            text = control.Name;
        }
        if (string.IsNullOrWhiteSpace(text))
        {
            text = control.GetType().Name;
        }
        text = text.Replace("\r", " ").Replace("\n", " ").Trim();
        if (text.Length > 40)
        {
            text = text.Substring(0, 40) + "...";
        }
        return control.GetType().Name + " [" + text + "]";
    }

    private static TableLayoutPanel NewHeaderCard()
    {
        SoftCardPanel header = new SoftCardPanel();
        header.Dock = DockStyle.Top;
        header.AutoSize = true;
        header.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        header.ColumnCount = 2;
        header.RowCount = 2;
        header.Padding = new Padding(18, 16, 18, 16);
        header.Margin = new Padding(0, 0, 0, 14);
        header.FillColor = Color.FromArgb(255, 238, 247);
        header.FillColor2 = Color.FromArgb(246, 241, 255);
        header.BorderColor = Color.FromArgb(248, 190, 221);
        header.ShadowColor = Color.FromArgb(32, 218, 151, 187);
        header.Radius = 24;
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 54F));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        return header;
    }

    private static TableLayoutPanel NewWindowTitleBar()
    {
        TableLayoutPanel titleBar = new TableLayoutPanel();
        titleBar.Dock = DockStyle.Fill;
        titleBar.ColumnCount = 3;
        titleBar.RowCount = 1;
        titleBar.Padding = new Padding(4, 0, 0, 6);
        titleBar.Margin = new Padding(0, 0, 0, 4);
        titleBar.BackColor = Color.Transparent;
        titleBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 34F));
        titleBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        titleBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 132F));
        titleBar.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        return titleBar;
    }

    private static FlowLayoutPanel NewChromeButtonPanel()
    {
        FlowLayoutPanel panel = new FlowLayoutPanel();
        panel.Dock = DockStyle.Fill;
        panel.FlowDirection = FlowDirection.LeftToRight;
        panel.WrapContents = false;
        panel.Margin = new Padding(0);
        panel.Padding = new Padding(0);
        return panel;
    }

    private static Button NewChromeButton(string text)
    {
        SoftButton button = new SoftButton();
        button.Text = text;
        button.Width = 36;
        button.Height = 28;
        button.Margin = new Padding(5, 2, 0, 0);
        button.PrimaryStyle = text == "X";
        button.Font = NewSectionFont(8.5F, FontStyle.Regular);
        return button;
    }

    private static Font NewTitleFont(float size, FontStyle style)
    {
        Font soft = NewSoftFont(size, style);
        if (soft != null)
        {
            return soft;
        }
        return NewPreferredFont(new string[] { "Noto Sans SC Medium", "Yu Gothic UI Semibold", "Microsoft YaHei UI" }, size, style);
    }

    private static Font NewSectionFont(float size, FontStyle style)
    {
        Font soft = NewSoftFont(size, style);
        if (soft != null)
        {
            return soft;
        }
        return NewPreferredFont(new string[] { "Noto Sans SC Medium", "Microsoft YaHei UI", "Yu Gothic UI Semibold" }, size, style);
    }

    private static Font NewBodyFont(float size, FontStyle style)
    {
        return NewPreferredFont(new string[] { "Noto Sans SC", "Microsoft YaHei UI", "Segoe UI Variable Text", "Segoe UI" }, size, style);
    }

    private static Font NewHintFont(float size, FontStyle style)
    {
        return NewPreferredFont(new string[] { "Noto Sans SC Light", "Noto Sans SC", "Microsoft YaHei UI Light", "Microsoft YaHei UI" }, size, style);
    }

    private static Font NewMonoFont(float size, FontStyle style)
    {
        return NewPreferredFont(new string[] { "Cascadia Mono", "Consolas", "Courier New" }, size, style);
    }

    private static void LoadSoftFont(RuntimeContext runtime)
    {
        if (softFontLoadAttempted)
        {
            return;
        }

        softFontLoadAttempted = true;
        try
        {
            string path = runtime.ResolveUiFontPath();
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return;
            }

            softFontCollection = new PrivateFontCollection();
            softFontCollection.AddFontFile(path);
            if (softFontCollection.Families != null && softFontCollection.Families.Length > 0)
            {
                softFontFamily = softFontCollection.Families[0];
            }
        }
        catch
        {
            softFontFamily = null;
        }
    }

    private static Font NewSoftFont(float size, FontStyle style)
    {
        if (softFontFamily == null)
        {
            return null;
        }

        try
        {
            FontStyle actualStyle = softFontFamily.IsStyleAvailable(style) ? style : FontStyle.Regular;
            return new Font(softFontFamily, size, actualStyle);
        }
        catch
        {
            return null;
        }
    }

    private static Font NewPreferredFont(string[] names, float size, FontStyle style)
    {
        foreach (string name in names)
        {
            try
            {
                Font font = new Font(name, size, style);
                if (font.FontFamily != null && string.Equals(font.FontFamily.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return font;
                }
                font.Dispose();
            }
            catch
            {
            }
        }

        return new Font(FontFamily.GenericSansSerif, size, style);
    }

    private static void SetCardStyle(TableLayoutPanel panel, Color fill, Color fill2, Color border)
    {
        SoftCardPanel soft = panel as SoftCardPanel;
        if (soft == null)
        {
            return;
        }

        soft.FillColor = fill;
        soft.FillColor2 = fill2;
        soft.BorderColor = border;
    }

    private static TableLayoutPanel NewCard()
    {
        SoftCardPanel card = new SoftCardPanel();
        card.Dock = DockStyle.Top;
        card.AutoSize = true;
        card.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        card.ColumnCount = 1;
        card.Padding = new Padding(18, 15, 18, 15);
        card.Margin = new Padding(0, 0, 0, 14);
        card.FillColor = Color.FromArgb(255, 253, 255);
        card.BorderColor = Color.FromArgb(246, 212, 231);
        card.ShadowColor = Color.FromArgb(22, 220, 155, 190);
        card.Radius = 18;
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        return card;
    }

    private static Label NewSectionTitle(string chinese, string english)
    {
        Label label = new Label();
        label.Text = chinese + "  /  " + english;
        label.AutoSize = true;
        label.Font = NewSectionFont(10.5F, FontStyle.Regular);
        label.ForeColor = Color.FromArgb(104, 58, 105);
        label.Margin = new Padding(0, 0, 0, 6);
        return label;
    }

    private static Label NewHintLabel(string text)
    {
        Label label = new Label();
        label.Text = text;
        label.AutoSize = true;
        label.MaximumSize = new Size(1040, 0);
        label.Font = NewHintFont(9F, FontStyle.Regular);
        label.ForeColor = Color.FromArgb(132, 102, 130);
        label.Margin = new Padding(0, 0, 0, 10);
        return label;
    }

    private static TableLayoutPanel NewDetectionSummaryPanel()
    {
        SoftCardPanel panel = new SoftCardPanel();
        panel.Dock = DockStyle.Top;
        panel.AutoSize = true;
        panel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        panel.ColumnCount = 1;
        panel.Padding = new Padding(12, 10, 12, 10);
        panel.Margin = new Padding(0, 4, 0, 0);
        panel.FillColor = Color.FromArgb(255, 249, 253);
        panel.FillColor2 = Color.FromArgb(250, 246, 255);
        panel.BorderColor = Color.FromArgb(248, 207, 229);
        panel.ShadowColor = Color.FromArgb(14, 220, 155, 190);
        panel.Radius = 14;
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        return panel;
    }

    private static Label NewDetectionLine(string text, bool title)
    {
        Label label = new Label();
        label.Text = text;
        label.AutoSize = true;
        label.MaximumSize = new Size(680, 0);
        label.Font = title ? NewSectionFont(9.5F, FontStyle.Regular) : NewHintFont(8.75F, FontStyle.Regular);
        label.ForeColor = title ? Color.FromArgb(104, 58, 105) : Color.FromArgb(122, 88, 124);
        label.Margin = title ? new Padding(0, 0, 0, 5) : new Padding(0, 1, 0, 3);
        return label;
    }

    private static Label NewOptionReasonLabel(string text)
    {
        Label label = new Label();
        label.Text = text;
        label.AutoSize = true;
        label.MaximumSize = new Size(500, 0);
        label.Font = NewHintFont(8.25F, FontStyle.Regular);
        label.ForeColor = Color.FromArgb(146, 78, 118);
        label.Margin = new Padding(24, -6, 0, 7);
        label.Visible = !string.IsNullOrWhiteSpace(text);
        return label;
    }

    private static Label NewLabel(string chinese, string english)
    {
        Label label = new Label();
        label.Text = chinese + "\r\n" + english;
        label.AutoSize = true;
        label.Font = NewBodyFont(9.25F, FontStyle.Regular);
        label.ForeColor = Color.FromArgb(82, 58, 86);
        label.Margin = new Padding(0, 6, 0, 4);
        return label;
    }

    private static TextBox NewTextBox()
    {
        TextBox box = new TextBox();
        box.Dock = DockStyle.Fill;
        box.Margin = new Padding(0);
        box.BorderStyle = BorderStyle.None;
        box.BackColor = Color.FromArgb(255, 252, 255);
        box.ForeColor = Color.FromArgb(54, 42, 62);
        box.Font = NewBodyFont(9.25F, FontStyle.Regular);
        return box;
    }

    private static Control NewTextBoxHost(TextBox box)
    {
        SoftInputPanel host = new SoftInputPanel();
        int preferredHeight = TextRenderer.MeasureText("路径 Path", box.Font).Height + host.Padding.Top + host.Padding.Bottom + 6;
        if (preferredHeight > host.Height)
        {
            host.Height = preferredHeight;
            host.MinimumSize = new Size(0, preferredHeight);
        }
        host.Dock = DockStyle.Fill;
        host.Margin = new Padding(0, 2, 12, 10);
        host.Controls.Add(box);
        return host;
    }

    private static Button NewButton(string text, int width, bool primary)
    {
        SoftButton button = new SoftButton();
        button.Text = text;
        button.Width = width;
        button.Height = 38;
        button.Margin = new Padding(0, 0, 10, 10);
        button.PrimaryStyle = primary;
        button.Font = NewSectionFont(9.25F, primary ? FontStyle.Regular : FontStyle.Regular);
        return button;
    }

    private static CheckBox NewCheckBox(string text)
    {
        CheckBox box = new CheckBox();
        box.Text = text;
        box.AutoSize = true;
        box.Margin = new Padding(0, 5, 18, 9);
        box.Font = NewBodyFont(9.25F, FontStyle.Regular);
        box.ForeColor = Color.FromArgb(76, 56, 82);
        return box;
    }

    private static FlowLayoutPanel NewFlowPanel()
    {
        FlowLayoutPanel panel = new FlowLayoutPanel();
        panel.Dock = DockStyle.Top;
        panel.AutoSize = true;
        panel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        panel.WrapContents = true;
        panel.Margin = new Padding(0, 0, 0, 0);
        panel.Padding = new Padding(0);
        return panel;
    }

    private static TableLayoutPanel NewFieldGrid()
    {
        TableLayoutPanel grid = new TableLayoutPanel();
        grid.Dock = DockStyle.Top;
        grid.AutoSize = true;
        grid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        grid.ColumnCount = 2;
        grid.Margin = new Padding(0);
        grid.Padding = new Padding(0);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130F));
        return grid;
    }

    private static TableLayoutPanel NewOptionsGrid()
    {
        TableLayoutPanel grid = new TableLayoutPanel();
        grid.Dock = DockStyle.Top;
        grid.AutoSize = true;
        grid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        grid.ColumnCount = 1;
        grid.Margin = new Padding(0);
        grid.Padding = new Padding(0);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        return grid;
    }

    private void EnableDrop(TextBox box, bool allowAppPath)
    {
        box.AllowDrop = true;
        box.DragEnter += delegate(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effect = DragDropEffects.Copy;
            }
        };
        box.DragDrop += delegate(object sender, DragEventArgs e)
        {
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0)
            {
                return;
            }
            string path = files[0];
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (box == imageBox)
            {
                if (!IsImageExtension(ext))
                {
                    ShowError("这里需要拖入图片或 ICO。 / Drop an image or ICO file here.");
                    return;
                }
            }
            else if (allowAppPath && box == appBox)
            {
                if (ext != ".lnk" && ext != ".exe")
                {
                    ShowError("这里需要拖入 .lnk 快捷方式或 EXE。 / Drop a .lnk shortcut or EXE here.");
                    return;
                }
            }
            box.Text = path;
            if (object.ReferenceEquals(box, appBox))
            {
                AutoDetectTarget(false);
            }
        };
    }

    private void AutoDetectTarget(bool appendLog)
    {
        string path = GetAppPathOrEmpty();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(NormalizePath(path)))
        {
            ResetDetectionUi("自动识别：等待选择目标应用 / Auto detection: waiting for target app");
            return;
        }

        DetectionInfo nativeInfo;
        string nativeReport;
        if (NativeAppDetectionService.TryDetect(path, GetExperimentalDepthValue(), out nativeInfo, out nativeReport))
        {
            ApplyDetectionInfo(nativeInfo);
            if (appendLog)
            {
                AppendLog(nativeReport);
            }
            return;
        }

        ResetDetectionUi("原生核心暂不支持此目标 / Unsupported by Native Core");
        AppendLog("[WARN] 原生核心无法安全识别此目标，未启动 PowerShell 兼容后端。 / Native Core could not safely classify this target; no PowerShell compatibility process was started.");
    }

    private void ResetDetectionUi(string text)
    {
        detectionLabel.Text = "自动识别 / Auto detection";
        detectionTypeLabel.Text = string.IsNullOrWhiteSpace(text)
            ? "类型 / Type: 等待选择目标应用 / Waiting for target app"
            : "类型 / Type: " + text;
        detectionRiskLabel.Text = "风险 / Risk: -";
        detectionRecommendedLabel.Text = "推荐 / Recommended: -";
        detectionDisabledLabel.Text = "禁用 / Disabled: -";
        detectionEvidenceLabel.Text = "证据 / Evidence: -";
        ClearOptionReasonLabels();
        lastDetectionInfo = null;
        detectionLabel.ForeColor = Color.FromArgb(118, 74, 116);
        detectionRiskLabel.ForeColor = Color.FromArgb(122, 88, 124);
        detectionDisabledLabel.ForeColor = Color.FromArgb(122, 88, 124);
        applyButton.Enabled = true;
        selectAllBox.Enabled = true;
        patchExeBox.Enabled = true;
        patchRuntimeBox.Enabled = true;
        experimentalAssetsBox.Enabled = true;
        experimentalStoreBox.Enabled = true;
        UpdateRefreshRequirement();
    }

    private void ClearOptionReasonLabels()
    {
        SetOptionReason(selectAllReasonLabel, "");
        SetOptionReason(exeOptionReasonLabel, "");
        SetOptionReason(runtimeOptionReasonLabel, "");
        SetOptionReason(experimentalOptionReasonLabel, "");
    }

    private static void SetOptionReason(Label label, string reason)
    {
        if (label == null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            label.Text = "";
            label.Visible = false;
            return;
        }

        label.Text = "原因 / Reason: " + reason;
        label.Visible = true;
    }

    private static string BuildDisabledReasonText(DetectionInfo info, params string[] actions)
    {
        if (info == null || actions == null || actions.Length == 0)
        {
            return "";
        }

        List<string> reasons = new List<string>();
        foreach (string action in actions)
        {
            if (info.HasDisabledAction(action))
            {
                string reason = MapDisabledReason(action);
                if (!string.IsNullOrWhiteSpace(reason) && !reasons.Contains(reason))
                {
                    reasons.Add(reason);
                }
            }
        }

        return string.Join("；", reasons.ToArray());
    }

    private static string MapAppKindLabel(string appKind)
    {
        string value = NormalizeToken(appKind);
        if (value == "standard-lnk")
        {
            return "普通快捷方式";
        }
        if (value == "standard-exe")
        {
            return "标准 EXE";
        }
        if (value == "flutter")
        {
            return "Flutter 应用";
        }
        if (value == "squirrel")
        {
            return "Squirrel / Electron 更新器";
        }
        if (value == "chrome-pwa")
        {
            return "Chrome PWA";
        }
        if (value == "edge-pwa")
        {
            return "Edge PWA";
        }
        if (value == "electron-nsis" || value == "electron-portable")
        {
            return "Electron 应用";
        }
        if (value == "dotnet-wpf-winforms")
        {
            return ".NET 桌面应用";
        }
        if (value == "wsl-ollama")
        {
            return "WSL / Ollama 启动器";
        }
        if (value == "system-launcher")
        {
            return "系统启动器";
        }
        if (value == "protected-system-exe")
        {
            return "受保护系统 EXE";
        }
        if (value == "msix-uwp-store" || value == "msix-store")
        {
            return "MSIX / Store 应用";
        }
        if (value == "generic-assets")
        {
            return "通用资源应用";
        }
        if (value == "unsupported")
        {
            return "暂不支持";
        }

        return string.IsNullOrWhiteSpace(appKind) ? "未知机制" : appKind;
    }

    private static string MapRiskLabel(string riskLevel)
    {
        string value = NormalizeToken(riskLevel);
        if (value == "safe")
        {
            return "安全";
        }
        if (value == "normal")
        {
            return "普通";
        }
        if (value == "caution" || value == "warning")
        {
            return "谨慎";
        }
        if (value == "experimental")
        {
            return "实验";
        }
        if (value == "high")
        {
            return "高风险";
        }
        if (value == "blocked")
        {
            return "不建议修改";
        }

        return string.IsNullOrWhiteSpace(riskLevel) ? "未知" : riskLevel;
    }

    private static string MapActionLabel(string action)
    {
        string value = NormalizeToken(action);
        if (value == "shortcut-icon")
        {
            return "只改快捷方式";
        }
        if (value == "exe-resource")
        {
            return "同步 EXE 图标资源";
        }
        if (value == "runtime-assets")
        {
            return "同步运行时图标资产";
        }
        if (value == "refresh-cache")
        {
            return "刷新图标缓存";
        }
        if (value == "pwa-icon-source")
        {
            return "同步 PWA 图标源";
        }
        if (value == "squirrel-app-icon")
        {
            return "同步 Squirrel app.ico";
        }
        if (value == "generic-named-assets")
        {
            return "同步命名白名单资产";
        }
        if (value == "msix-visual-assets")
        {
            return "MSIX 视觉资产（实验）";
        }

        return string.IsNullOrWhiteSpace(action) ? "" : action.Trim();
    }

    private static string MapDisabledReason(string action)
    {
        string value = NormalizeToken(action);
        if (value == "exe-resource")
        {
            return "EXE 图标资源不适合当前目标";
        }
        if (value == "host-exe-resource")
        {
            return "宿主 EXE 不应修改，例如浏览器、Update.exe 或系统启动器";
        }
        if (value == "runtime-assets")
        {
            return "未识别到可安全同步的运行时图标资产";
        }
        if (value == "system-exe-write")
        {
            return "系统 EXE 禁止写入，仅允许快捷方式级修改";
        }
        if (value == "pwa-icon-source")
        {
            return "未找到可安全替换的 PWA 源图标";
        }
        if (value == "msix-visual-assets")
        {
            return "MSIX / Store 应用属于极高风险实验项";
        }
        if (value == "generic-named-assets")
        {
            return "通用资源扫描未开启或未命中安全白名单";
        }

        return string.IsNullOrWhiteSpace(action) ? "" : action.Trim();
    }

    private static string FormatActionList(string values, bool disabled)
    {
        string[] parts = SplitCsv(values);
        if (parts.Length == 0)
        {
            return "无 / None";
        }

        List<string> mapped = new List<string>();
        foreach (string part in parts)
        {
            string text = disabled ? MapDisabledReason(part) : MapActionLabel(part);
            if (!string.IsNullOrWhiteSpace(text))
            {
                mapped.Add(text);
            }
        }

        return mapped.Count == 0 ? "无 / None" : string.Join("；", mapped.ToArray());
    }

    private static string[] SplitCsv(string values)
    {
        if (string.IsNullOrWhiteSpace(values))
        {
            return new string[0];
        }

        List<string> result = new List<string>();
        string[] parts = values.Split(',');
        foreach (string part in parts)
        {
            string item = part.Trim();
            if (item.Length > 0 && item != "<none>")
            {
                result.Add(item);
            }
        }

        return result.ToArray();
    }

    private static string NormalizeToken(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? "" : value.Trim().ToLowerInvariant();
    }

    private static string CompactPathForUi(string path, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "<none>";
        }
        if (path.Length <= maxLength)
        {
            return path;
        }

        try
        {
            string root = Path.GetPathRoot(path);
            string name = Path.GetFileName(path);
            if (!string.IsNullOrWhiteSpace(root) && !string.IsNullOrWhiteSpace(name))
            {
                string compact = root + "..." + Path.DirectorySeparatorChar + name;
                if (compact.Length <= maxLength)
                {
                    return compact;
                }
            }
        }
        catch
        {
        }

        int tailLength = Math.Min(maxLength - 6, path.Length);
        if (tailLength <= 0)
        {
            return path;
        }

        return "..." + path.Substring(path.Length - tailLength);
    }

    private static DetectionInfo ParseDetectionInfo(string output)
    {
        DetectionInfo info = new DetectionInfo();
        if (string.IsNullOrWhiteSpace(output))
        {
            return info;
        }

        string[] lines = output.Replace("\r\n", "\n").Split('\n');
        foreach (string raw in lines)
        {
            string line = raw.Trim();
            int colon = line.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            string key = line.Substring(0, colon).Trim();
            string value = line.Substring(colon + 1).Trim();
            if (string.Equals(key, "AppKind", StringComparison.OrdinalIgnoreCase))
            {
                info.AppKind = value;
            }
            else if (string.Equals(key, "ExecutionKind", StringComparison.OrdinalIgnoreCase))
            {
                info.ExecutionKind = value;
            }
            else if (string.Equals(key, "Confidence", StringComparison.OrdinalIgnoreCase))
            {
                info.Confidence = value;
            }
            else if (string.Equals(key, "RiskLevel", StringComparison.OrdinalIgnoreCase))
            {
                info.RiskLevel = value;
            }
            else if (string.Equals(key, "RecommendedActions", StringComparison.OrdinalIgnoreCase))
            {
                info.RecommendedActions = value;
            }
            else if (string.Equals(key, "DisabledActions", StringComparison.OrdinalIgnoreCase))
            {
                info.DisabledActions = value;
            }
            else if (string.Equals(key, "Resolved EXE", StringComparison.OrdinalIgnoreCase))
            {
                info.ResolvedExe = value;
            }
            else if (string.Equals(key, "Detection reason", StringComparison.OrdinalIgnoreCase))
            {
                info.Reason = value;
            }
            else if (string.Equals(key, "Backup root", StringComparison.OrdinalIgnoreCase))
            {
                info.BackupRoot = value;
            }
        }

        return info;
    }

    private void ApplyDetectionInfo(DetectionInfo info)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.AppKind))
        {
            ResetDetectionUi("自动识别：未能识别目标机制 / Auto detection: unknown target mechanism");
            return;
        }

        lastDetectionInfo = info;
        updatingOptionsFromDetection = true;
        try
        {
            applyButton.Enabled = true;
            selectAllBox.Checked = false;
            patchExeBox.Checked = false;
            patchRuntimeBox.Checked = false;
            experimentalAssetsBox.Checked = false;
            experimentalDepthBox.Enabled = false;
            experimentalStoreBox.Checked = false;

            selectAllBox.Enabled = true;
            patchExeBox.Enabled = true;
            patchRuntimeBox.Enabled = true;
            experimentalAssetsBox.Enabled = true;
            experimentalStoreBox.Enabled = true;
            ClearOptionReasonLabels();

            bool disableExe = info.HasDisabledAction("exe-resource") ||
                info.HasDisabledAction("host-exe-resource") ||
                info.HasDisabledAction("system-exe-write");
            bool disableRuntime = info.HasDisabledAction("runtime-assets") ||
                info.HasDisabledAction("system-exe-write");
            bool disableExperimentalAssets = disableRuntime ||
                info.HasDisabledAction("generic-named-assets");

            if (info.HasRecommendedAction("exe-resource"))
            {
                patchExeBox.Checked = true;
            }
            if (info.HasRecommendedAction("runtime-assets"))
            {
                patchExeBox.Checked = true;
                patchRuntimeBox.Checked = true;
            }
            if (info.HasRecommendedAction("msix-visual-assets"))
            {
                experimentalStoreBox.Checked = true;
            }
            if (info.HasRecommendedAction("refresh-cache"))
            {
                refreshCacheBox.Checked = true;
            }

            if (disableExe)
            {
                patchExeBox.Checked = false;
                patchExeBox.Enabled = false;
                selectAllBox.Enabled = false;
                SetOptionReason(exeOptionReasonLabel, BuildDisabledReasonText(info, "host-exe-resource", "system-exe-write", "exe-resource"));
                SetOptionReason(selectAllReasonLabel, "当前目标有被禁用的增强项，已关闭一键全选。 / Enhanced options are partly disabled for this target.");
            }
            if (disableRuntime)
            {
                patchRuntimeBox.Checked = false;
                patchRuntimeBox.Enabled = false;
                SetOptionReason(runtimeOptionReasonLabel, BuildDisabledReasonText(info, "runtime-assets", "system-exe-write"));
            }
            if (disableExperimentalAssets)
            {
                experimentalAssetsBox.Checked = false;
                experimentalAssetsBox.Enabled = false;
                experimentalDepthBox.Enabled = false;
                SetOptionReason(experimentalOptionReasonLabel, BuildDisabledReasonText(info, "runtime-assets", "system-exe-write", "generic-named-assets"));
            }

            if (string.Equals(info.RiskLevel, "blocked", StringComparison.OrdinalIgnoreCase))
            {
                applyButton.Enabled = false;
            }
        }
        finally
        {
            updatingOptionsFromDetection = false;
        }

        string appKindLabel = MapAppKindLabel(info.AppKind);
        string riskLabel = MapRiskLabel(info.RiskLevel);
        string recommended = FormatActionList(info.RecommendedActions, false);
        string disabled = FormatActionList(info.DisabledActions, true);
        string confidence = string.IsNullOrWhiteSpace(info.Confidence) ? "未知" : info.Confidence;
        string reason = string.IsNullOrWhiteSpace(info.Reason) ? "未提供识别原因" : info.Reason;
        string exe = CompactPathForUi(info.ResolvedExe, 74);

        detectionLabel.Text = "自动识别 / Auto detection: " + appKindLabel;
        detectionTypeLabel.Text = "类型 / Type: " + appKindLabel + " (" + info.AppKind + ")";
        detectionRiskLabel.Text = "风险 / Risk: " + riskLabel + " · 置信度 / Confidence: " + confidence;
        detectionRecommendedLabel.Text = "推荐 / Recommended: " + recommended;
        detectionDisabledLabel.Text = "禁用原因 / Disabled reasons: " + disabled;
        detectionEvidenceLabel.Text = "证据 / Evidence: " + reason + " · EXE: " + exe;
        detectionLabel.ForeColor = string.Equals(info.RiskLevel, "blocked", StringComparison.OrdinalIgnoreCase)
            ? Color.FromArgb(150, 58, 88)
            : Color.FromArgb(98, 62, 108);
        detectionRiskLabel.ForeColor = string.Equals(info.RiskLevel, "blocked", StringComparison.OrdinalIgnoreCase)
            ? Color.FromArgb(150, 58, 88)
            : Color.FromArgb(122, 88, 124);
        detectionDisabledLabel.ForeColor = string.IsNullOrWhiteSpace(info.DisabledActions)
            ? Color.FromArgb(122, 88, 124)
            : Color.FromArgb(142, 70, 112);
        UpdateRefreshRequirement();
    }

    private void BrowseAppPath()
    {
        using (OpenFileDialog dialog = new OpenFileDialog())
        {
            dialog.Title = "选择快捷方式或程序 EXE / Select shortcut or program EXE";
            dialog.Filter = "Shortcut or program (*.lnk;*.exe)|*.lnk;*.exe|Shortcut (*.lnk)|*.lnk|Program (*.exe)|*.exe";
            dialog.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                appBox.Text = dialog.FileName;
                AutoDetectTarget(false);
            }
        }
    }

    private void BrowseImagePath()
    {
        using (OpenFileDialog dialog = new OpenFileDialog())
        {
            dialog.Title = "选择图片或 ICO / Select image or ICO";
            dialog.Filter = "Images and icons (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.ico)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.ico|All files (*.*)|*.*";
            dialog.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                imageBox.Text = dialog.FileName;
            }
        }
    }

    private void BrowseRollbackPath()
    {
        using (OpenFileDialog dialog = new OpenFileDialog())
        {
            dialog.Title = "选择回滚备份文件 / Select backup file";
            dialog.Filter = "Backup files (*.exe;*.txt)|*.exe;*.txt|All files (*.*)|*.*";
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                rollbackBox.Text = dialog.FileName;
            }
        }
    }

    private void UpdateRefreshRequirement()
    {
        bool requiresRefresh = patchExeBox.Checked || patchRuntimeBox.Checked;
        if (requiresRefresh)
        {
            refreshCacheBox.Checked = true;
            refreshCacheBox.Enabled = false;
            refreshCacheBox.Text = "刷新 Windows 图标缓存（增强必选） / Refresh icon cache (required)";
        }
        else
        {
            refreshCacheBox.Enabled = true;
            refreshCacheBox.Text = "刷新 Windows 图标缓存（增强必选）";
        }
    }

    private void InvokePrecheck()
    {
        RunWithUi("正在预检查... / Checking plan...", "预检查完成 / Plan ready", delegate
        {
            AutoDetectTarget(false);
            string text;
            if (CanUseNativeExePath())
            {
                text = NativeExeIconService.Plan(GetAppPath(), GetImagePathOrEmpty(), patchRuntimeBox.Checked, GetExperimentalDepthValue());
            }
            else if (UseAdvanced())
            {
                throw new InvalidOperationException("此增强目标尚未由原生核心支持。MSIX/UWP 当前只诊断、不修改，也不会启动 PowerShell 兼容后端。 / This enhanced target is not supported by Native Core. MSIX/UWP is diagnostics-only and no PowerShell compatibility backend will be started.");
            }
            else
            {
                text = GetBasicPlanText();
            }

            AppendLog(text);
            MessageBox.Show(this, TrimForDialog(text), "预检查结果 / Plan result", MessageBoxButtons.OK, MessageBoxIcon.Information);
        });
    }

    private void InvokeApply()
    {
        RunWithUi("正在应用所选方案... / Applying...", "图标已处理 / Icon processed", delegate
        {
            RequireAppPath();
            RequireImagePath();
            AutoDetectTarget(false);
            if (UseAdvanced())
            {
                string confirmText = "增强方案会修改 EXE 图标资源并先创建备份；如果输入的是 .lnk，还会同步更新这个快捷方式图标。\r\n\r\n如果目标程序正在运行，工具会先关闭它，未保存的数据可能丢失。继续？\r\n\r\nEnhanced mode patches EXE icon resources after creating a backup. If the input is a .lnk, that shortcut icon will also be synced.\r\n\r\nIf the target app is running, it will be closed first and unsaved data may be lost. Continue?";
                if (experimentalAssetsBox.Checked)
                {
                    confirmText += "\r\n\r\n已启用实验覆盖，扫描深度 / Experimental scan depth: " + GetExperimentalDepthValue() + "。请先确认预检查列出的目标文件 / Confirm targets in the plan first.";
                }
                if (experimentalStoreBox.Checked)
                {
                    confirmText += "\r\n\r\n已启用 MSIX/UWP 极高风险实验项 / High-risk MSIX/UWP option is enabled. It may fail or revert because of permissions, package integrity or app updates.";
                }
                DialogResult answer = MessageBox.Show(this, confirmText, "确认应用增强方案 / Confirm enhanced apply", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (answer != DialogResult.Yes)
                {
                    AppendLog("[INFO] 用户取消增强方案。 / User cancelled enhanced apply.");
                    return;
                }

                bool advancedElevated = false;
                if (!IsAdmin())
                {
                    DialogResult adminAnswer = MessageBox.Show(this, "增强方案通常需要管理员权限。是否申请一次管理员权限并直接执行当前修复？\r\n\r\nEnhanced mode usually needs administrator permission. Request UAC once and continue?", "需要管理员权限 / Administrator permission required", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (adminAnswer != DialogResult.Yes)
                    {
                        AppendLog("[INFO] 用户取消管理员权限请求。 / User cancelled administrator permission request.");
                        return;
                    }
                    advancedElevated = true;
                }

                string output;
                if (CanUseNativeExePath())
                {
                    output = advancedElevated
                        ? RunElevatedNativeExeApply(GetAppPath(), GetImagePath(), runtime.IconStore, refreshCacheBox.Checked, patchRuntimeBox.Checked, GetExperimentalDepthValue())
                        : NativeExeIconService.Apply(GetAppPath(), GetImagePath(), runtime.IconStore, refreshCacheBox.Checked, patchRuntimeBox.Checked, GetExperimentalDepthValue()).Output;
                }
                else
                {
                    throw new InvalidOperationException("此目标不能通过原生增强路径安全修改，操作已停止。 / This target cannot be safely modified by the native enhanced path; operation stopped.");
                }
                AppendLog(output);
                MessageBox.Show(this, "图标处理完成。请重新启动目标应用；必要时取消固定后重新固定任务栏图标。\r\n\r\nDone. Restart the target app; if needed, unpin and re-pin the taskbar icon.", "App Icon Changer / 应用图标更换器", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (Path.GetExtension(GetAppPath()).ToLowerInvariant() != ".lnk")
            {
                throw new InvalidOperationException("基础方案只支持 .lnk 快捷方式。要处理 EXE，请勾选“同步 EXE 图标资源”。 / Basic mode only supports .lnk shortcuts. To handle EXE icons, enable Sync EXE icon.");
            }

            List<string> args = new List<string>();
            args.Add(GetAppPath());
            args.Add(GetImagePath());
            args.Add("-NoDialogs");
            if (!refreshCacheBox.Checked)
            {
                args.Add("-NoRefresh");
            }

            bool basicElevated = false;
            if (!IsAdmin() && ShortcutLikelyNeedsAdmin(GetAppPath()))
            {
                DialogResult answer = MessageBox.Show(this, "这个快捷方式位于公共桌面或系统开始菜单，通常需要管理员权限。是否申请一次管理员权限并直接应用图标？\r\n\r\nThis shortcut is on the public desktop or system Start Menu and usually needs administrator permission. Request UAC once and apply?", "需要管理员权限 / Administrator permission required", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (answer != DialogResult.Yes)
                {
                    AppendLog("[INFO] 用户取消管理员权限请求。 / User cancelled administrator permission request.");
                    return;
                }
                basicElevated = true;
            }

            try
            {
                string output = ApplyBasicShortcut(args, basicElevated);
                AppendLog(output);
                MessageBox.Show(this, "快捷方式图标处理完成。 / Shortcut icon processed.", "App Icon Changer / 应用图标更换器", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                if (!basicElevated && !IsAdmin() && LooksLikeAccessDenied(ex.Message))
                {
                    DialogResult answer = MessageBox.Show(this, "保存快捷方式失败，可能需要管理员权限。是否申请一次管理员权限并直接重试？\r\n\r\nSaving the shortcut failed and may require administrator permission. Request UAC once and retry?", "需要管理员权限 / Administrator permission required", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (answer == DialogResult.Yes)
                    {
                        string output = ApplyBasicShortcut(args, true);
                        AppendLog(output);
                        MessageBox.Show(this, "快捷方式图标处理完成。 / Shortcut icon processed.", "App Icon Changer / 应用图标更换器", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                }
                throw;
            }
        });
    }

    private string ApplyBasicShortcut(List<string> compatibilityArgs, bool elevated)
    {
        string shortcutPath = GetAppPath();
        string pwaBackupRoot = ResolveChromePwaBackupRoot(shortcutPath);
        if (!string.IsNullOrWhiteSpace(pwaBackupRoot))
        {
            AppendLog("[INFO] Chrome/Edge PWA uses Native Core to synchronize its source icon, binary MD5 and shortcuts.");
            if (!elevated)
            {
                return NativePwaService.Apply(shortcutPath, GetImagePath(), runtime.IconStore, refreshCacheBox.Checked).Output;
            }
            return RunElevatedNativePwaApply(shortcutPath, GetImagePath(), runtime.IconStore, refreshCacheBox.Checked);
        }

        if (!elevated)
        {
            NativeShortcutApplyResult result = NativeShortcutService.Apply(
                shortcutPath,
                GetImagePath(),
                runtime.IconStore,
                refreshCacheBox.Checked,
                GetNativeShortcutBackupRoot(shortcutPath),
                lastDetectionInfo == null ? "standard-lnk" : lastDetectionInfo.AppKind,
                lastDetectionInfo == null ? "safe" : lastDetectionInfo.RiskLevel);
            return result.Output;
        }

        return RunElevatedNativeShortcutApply(
            shortcutPath,
            GetImagePath(),
            runtime.IconStore,
            refreshCacheBox.Checked,
            GetNativeShortcutBackupRoot(shortcutPath),
            lastDetectionInfo == null ? "standard-lnk" : lastDetectionInfo.AppKind,
            lastDetectionInfo == null ? "safe" : lastDetectionInfo.RiskLevel);
    }

    private bool CanUseNativeExePath()
    {
        if (!patchExeBox.Checked || experimentalStoreBox.Checked)
        {
            return false;
        }
        if (lastDetectionInfo == null)
        {
            return false;
        }
        return !string.Equals(lastDetectionInfo.AppKind, "chrome-pwa", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(lastDetectionInfo.AppKind, "edge-pwa", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(lastDetectionInfo.AppKind, "system-launcher", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(lastDetectionInfo.AppKind, "wsl-ollama", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(lastDetectionInfo.AppKind, "protected-system-exe", StringComparison.OrdinalIgnoreCase);
    }

    private string GetNativeShortcutBackupRoot(string shortcutPath)
    {
        if (lastDetectionInfo != null && !string.IsNullOrWhiteSpace(lastDetectionInfo.BackupRoot))
        {
            return lastDetectionInfo.BackupRoot;
        }
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(local, "AppIconChanger", "Backups", "Shortcuts", Path.GetFileNameWithoutExtension(shortcutPath));
    }

    private static string RunElevatedNativeShortcutApply(string shortcutPath, string imagePath, string iconStore, bool refreshCache, string backupRoot, string appKind, string riskLevel)
    {
        string resultPath = Path.Combine(Path.GetTempPath(), "AppIconChanger-NativeResult-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            StringBuilder arguments = new StringBuilder();
            arguments.Append("--native-shortcut-apply --shortcut ");
            arguments.Append(RuntimeContext.QuoteArg(shortcutPath));
            arguments.Append(" --image ");
            arguments.Append(RuntimeContext.QuoteArg(imagePath));
            arguments.Append(" --icon-store ");
            arguments.Append(RuntimeContext.QuoteArg(iconStore));
            arguments.Append(" --result ");
            arguments.Append(RuntimeContext.QuoteArg(resultPath));
            arguments.Append(" --backup-root ");
            arguments.Append(RuntimeContext.QuoteArg(backupRoot));
            arguments.Append(" --app-kind ");
            arguments.Append(RuntimeContext.QuoteArg(appKind));
            arguments.Append(" --risk-level ");
            arguments.Append(RuntimeContext.QuoteArg(riskLevel));
            if (!refreshCache)
            {
                arguments.Append(" --no-refresh");
            }

            ProcessStartInfo startInfo = new ProcessStartInfo();
            startInfo.FileName = Application.ExecutablePath;
            startInfo.Arguments = arguments.ToString();
            startInfo.UseShellExecute = true;
            startInfo.Verb = "runas";
            startInfo.WindowStyle = ProcessWindowStyle.Hidden;
            try
            {
                using (Process process = Process.Start(startInfo))
                {
                    if (process == null)
                    {
                        throw new InvalidOperationException("Unable to start elevated Native Core helper.");
                    }
                    process.WaitForExit();
                    string output = File.Exists(resultPath) ? File.ReadAllText(resultPath, Encoding.UTF8) : string.Empty;
                    if (process.ExitCode != 0)
                    {
                        throw new InvalidOperationException(string.IsNullOrWhiteSpace(output) ? "Elevated Native Core command failed." : output);
                    }
                    return output;
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("用户取消了管理员权限请求，或原生提权执行失败。 / UAC was cancelled or the native elevated command failed. " + ex.Message, ex);
            }
        }
        finally
        {
            try
            {
                if (File.Exists(resultPath))
                {
                    File.Delete(resultPath);
                }
            }
            catch
            {
            }
        }
    }

    private static string RunElevatedNativeShortcutRestore(string shortcutPath, string backupRoot, string backupFolder, bool refreshCache)
    {
        string resultPath = Path.Combine(Path.GetTempPath(), "AppIconChanger-NativeRestoreResult-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            StringBuilder arguments = new StringBuilder();
            arguments.Append("--native-shortcut-restore --shortcut ");
            arguments.Append(RuntimeContext.QuoteArg(shortcutPath));
            arguments.Append(" --backup-root ");
            arguments.Append(RuntimeContext.QuoteArg(backupRoot));
            arguments.Append(" --result ");
            arguments.Append(RuntimeContext.QuoteArg(resultPath));
            if (!string.IsNullOrWhiteSpace(backupFolder))
            {
                arguments.Append(" --backup-folder ");
                arguments.Append(RuntimeContext.QuoteArg(backupFolder));
            }
            if (!refreshCache)
            {
                arguments.Append(" --no-refresh");
            }

            ProcessStartInfo startInfo = new ProcessStartInfo();
            startInfo.FileName = Application.ExecutablePath;
            startInfo.Arguments = arguments.ToString();
            startInfo.UseShellExecute = true;
            startInfo.Verb = "runas";
            startInfo.WindowStyle = ProcessWindowStyle.Hidden;
            try
            {
                using (Process process = Process.Start(startInfo))
                {
                    if (process == null)
                    {
                        throw new InvalidOperationException("Unable to start elevated Native Core restore helper.");
                    }
                    process.WaitForExit();
                    string output = File.Exists(resultPath) ? File.ReadAllText(resultPath, Encoding.UTF8) : string.Empty;
                    if (process.ExitCode != 0)
                    {
                        throw new InvalidOperationException(string.IsNullOrWhiteSpace(output) ? "Elevated Native Core restore failed." : output);
                    }
                    return output;
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("用户取消了管理员权限请求，或原生快捷方式回滚失败。 / UAC was cancelled or native shortcut restore failed. " + ex.Message, ex);
            }
        }
        finally
        {
            try
            {
                if (File.Exists(resultPath))
                {
                    File.Delete(resultPath);
                }
            }
            catch
            {
            }
        }
    }

    private static string RunElevatedNativePwaApply(string shortcutPath, string imagePath, string iconStore, bool refreshCache)
    {
        string resultPath = Path.Combine(Path.GetTempPath(), "AppIconChanger-NativePwaResult-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            StringBuilder arguments = new StringBuilder();
            arguments.Append("--native-pwa-apply --shortcut ");
            arguments.Append(RuntimeContext.QuoteArg(shortcutPath));
            arguments.Append(" --image ");
            arguments.Append(RuntimeContext.QuoteArg(imagePath));
            arguments.Append(" --icon-store ");
            arguments.Append(RuntimeContext.QuoteArg(iconStore));
            arguments.Append(" --result ");
            arguments.Append(RuntimeContext.QuoteArg(resultPath));
            if (!refreshCache)
            {
                arguments.Append(" --no-refresh");
            }
            return RunElevatedNativeSelf(arguments.ToString(), resultPath, "PWA apply");
        }
        finally
        {
            TryDeleteResultFile(resultPath);
        }
    }

    private static string RunElevatedNativePwaRestore(string shortcutPath, string backupFolder, bool refreshCache)
    {
        string resultPath = Path.Combine(Path.GetTempPath(), "AppIconChanger-NativePwaRestoreResult-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            StringBuilder arguments = new StringBuilder();
            arguments.Append("--native-pwa-restore --shortcut ");
            arguments.Append(RuntimeContext.QuoteArg(shortcutPath));
            arguments.Append(" --result ");
            arguments.Append(RuntimeContext.QuoteArg(resultPath));
            if (!string.IsNullOrWhiteSpace(backupFolder))
            {
                arguments.Append(" --backup-folder ");
                arguments.Append(RuntimeContext.QuoteArg(backupFolder));
            }
            if (!refreshCache)
            {
                arguments.Append(" --no-refresh");
            }
            return RunElevatedNativeSelf(arguments.ToString(), resultPath, "PWA restore");
        }
        finally
        {
            TryDeleteResultFile(resultPath);
        }
    }

    private static string RunElevatedNativeExeApply(string inputPath, string imagePath, string iconStore, bool refreshCache, bool patchRuntimeAssets, string scanDepth)
    {
        string resultPath = Path.Combine(Path.GetTempPath(), "AppIconChanger-NativeExeResult-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            StringBuilder arguments = new StringBuilder();
            arguments.Append("--native-exe-apply --input ");
            arguments.Append(RuntimeContext.QuoteArg(inputPath));
            arguments.Append(" --image ");
            arguments.Append(RuntimeContext.QuoteArg(imagePath));
            arguments.Append(" --icon-store ");
            arguments.Append(RuntimeContext.QuoteArg(iconStore));
            arguments.Append(" --result ");
            arguments.Append(RuntimeContext.QuoteArg(resultPath));
            if (patchRuntimeAssets) arguments.Append(" --patch-runtime");
            arguments.Append(" --scan-depth ");
            arguments.Append(RuntimeContext.QuoteArg(scanDepth));
            if (!refreshCache) arguments.Append(" --no-refresh");
            return RunElevatedNativeSelf(arguments.ToString(), resultPath, "EXE apply");
        }
        finally
        {
            TryDeleteResultFile(resultPath);
        }
    }

    private static string RunElevatedNativeExeRestore(string inputPath, string backupFolder, bool refreshCache)
    {
        string resultPath = Path.Combine(Path.GetTempPath(), "AppIconChanger-NativeExeRestoreResult-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            StringBuilder arguments = new StringBuilder();
            arguments.Append("--native-exe-restore --input ");
            arguments.Append(RuntimeContext.QuoteArg(inputPath));
            arguments.Append(" --result ");
            arguments.Append(RuntimeContext.QuoteArg(resultPath));
            if (!string.IsNullOrWhiteSpace(backupFolder))
            {
                arguments.Append(" --backup-folder ");
                arguments.Append(RuntimeContext.QuoteArg(backupFolder));
            }
            if (!refreshCache) arguments.Append(" --no-refresh");
            return RunElevatedNativeSelf(arguments.ToString(), resultPath, "EXE restore");
        }
        finally
        {
            TryDeleteResultFile(resultPath);
        }
    }

    private static string RunElevatedNativeSelf(string arguments, string resultPath, string operation)
    {
        ProcessStartInfo startInfo = new ProcessStartInfo();
        startInfo.FileName = Application.ExecutablePath;
        startInfo.Arguments = arguments;
        startInfo.UseShellExecute = true;
        startInfo.Verb = "runas";
        startInfo.WindowStyle = ProcessWindowStyle.Hidden;
        try
        {
            using (Process process = Process.Start(startInfo))
            {
                if (process == null)
                {
                    throw new InvalidOperationException("Unable to start elevated Native Core helper.");
                }
                process.WaitForExit();
                string output = File.Exists(resultPath) ? File.ReadAllText(resultPath, Encoding.UTF8) : string.Empty;
                if (process.ExitCode != 0)
                {
                    throw new InvalidOperationException(string.IsNullOrWhiteSpace(output) ? "Elevated Native Core " + operation + " failed." : output);
                }
                return output;
            }
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("用户取消了管理员权限请求，或原生 " + operation + " 失败。 / UAC was cancelled or native " + operation + " failed. " + ex.Message, ex);
        }
    }

    private static void TryDeleteResultFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }

    private static bool IsShortcutOnlyBackupFolder(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return false;
        }
        string infoPath = Path.Combine(folder, "backup-info.txt");
        if (!File.Exists(infoPath))
        {
            return false;
        }
        try
        {
            foreach (string line in File.ReadAllLines(infoPath, Encoding.UTF8))
            {
                if (line.StartsWith("Backup type:", StringComparison.OrdinalIgnoreCase) &&
                    line.Substring("Backup type:".Length).Trim().Equals("shortcut-only", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch
        {
        }
        return false;
    }

    private static bool IsPwaBackupFolder(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return false;
        }
        string infoPath = Path.Combine(folder, "backup-info.txt");
        if (!File.Exists(infoPath))
        {
            return false;
        }
        try
        {
            foreach (string line in File.ReadAllLines(infoPath, Encoding.UTF8))
            {
                if (line.StartsWith("Backup type:", StringComparison.OrdinalIgnoreCase) &&
                    line.Substring("Backup type:".Length).Trim().Equals("pwa", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch
        {
        }
        return false;
    }

    private static bool IsExeBackupFolder(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return false;
        string infoPath = Path.Combine(folder, "backup-info.txt");
        if (!File.Exists(infoPath)) return false;
        try
        {
            string text = File.ReadAllText(infoPath, Encoding.UTF8);
            return text.IndexOf("Backup type: pwa", StringComparison.OrdinalIgnoreCase) < 0 &&
                (text.IndexOf("Backup type: exe", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 (text.IndexOf("Resolved EXE:", StringComparison.OrdinalIgnoreCase) >= 0 && text.IndexOf("Backup file:", StringComparison.OrdinalIgnoreCase) >= 0));
        }
        catch
        {
            return false;
        }
    }

    private void InvokeDiagnostics()
    {
        RunWithUi("正在导出诊断信息... / Exporting diagnostics...", "诊断信息已导出 / Diagnostics exported", delegate
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrWhiteSpace(desktop))
            {
                desktop = runtime.TempRoot;
            }
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            string outputPath = Path.Combine(desktop, "AppIconChanger-Diagnostics-" + stamp + ".txt");
            string output = NativeDiagnosticsService.ExportDiagnostics(GetAppPathOrEmpty(), GetImagePathOrEmpty(), logBox.Text, outputPath, GetExperimentalDepthValue());
            AppendLog("[INFO] 诊断信息已导出 / Diagnostics exported: " + output);
            Process.Start("explorer.exe", "/select," + RuntimeContext.QuoteArg(outputPath));
            MessageBox.Show(this, "诊断信息已导出 / Diagnostics exported:\r\n" + outputPath, "App Icon Changer / 应用图标更换器", MessageBoxButtons.OK, MessageBoxIcon.Information);
        });
    }

    private void InvokeIssuePackage()
    {
        RunWithUi("正在导出问题包... / Exporting issue package...", "问题包已导出 / Issue package exported", delegate
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrWhiteSpace(desktop))
            {
                desktop = runtime.TempRoot;
            }
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            string outputPath = Path.Combine(desktop, "AppIconChanger-IssuePackage-" + stamp + ".zip");
            string output = NativeDiagnosticsService.ExportIssuePackage(GetAppPathOrEmpty(), GetImagePathOrEmpty(), logBox.Text, outputPath, GetExperimentalDepthValue());
            AppendLog("[INFO] 问题包已导出 / Issue package exported: " + output);
            Process.Start("explorer.exe", "/select," + RuntimeContext.QuoteArg(outputPath));
            MessageBox.Show(this, "问题包已导出 / Issue package exported:\r\n" + outputPath + "\r\n\r\n不会包含用户图片、EXE 或快捷方式文件本体。\r\nThe package does not copy your image, EXE or shortcut file.", "App Icon Changer / 应用图标更换器", MessageBoxButtons.OK, MessageBoxIcon.Information);
        });
    }

    private void InvokeSelfIcon()
    {
        RunWithUi("正在准备更换本工具图标... / Preparing self icon update...", "已交给 Updater 处理 / Handed to updater", delegate
        {
            RequireImagePath();
            string installDir = runtime.GetInstalledDir();
            if (string.IsNullOrWhiteSpace(installDir))
            {
                throw new InvalidOperationException("无法定位已安装的 AppIconChanger。请先安装 EXE 版，再使用“更换本工具图标”。 / Installed AppIconChanger was not found. Install the EXE version first.");
            }
            string updaterExe = Path.Combine(installDir, "AppIconChanger-Updater.exe");
            if (!File.Exists(updaterExe))
            {
                throw new FileNotFoundException("当前安装版本缺少 AppIconChanger-Updater.exe。 / The installed version is missing AppIconChanger-Updater.exe.", updaterExe);
            }

            DialogResult answer = MessageBox.Show(this, "将关闭当前 AppIconChanger，由独立 Updater 替换本工具的 EXE、卸载器和快捷方式图标，然后重新打开。\r\n\r\nAppIconChanger will close. The updater will replace this tool's EXE, uninstaller and shortcut icons, then relaunch it.\r\n\r\n安装目录 / Install dir:\r\n" + installDir + "\r\n\r\n继续 / Continue?", "更换本工具图标 / Change this tool icon", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (answer != DialogResult.Yes)
            {
                AppendLog("[INFO] 用户取消更换本工具图标。 / User cancelled self icon update.");
                return;
            }

            string arguments =
                "-SelfIcon -ImagePath " + RuntimeContext.QuoteArg(GetImagePath()) +
                " -InstallDir " + RuntimeContext.QuoteArg(installDir) +
                " -AppExePath " + RuntimeContext.QuoteArg(Path.Combine(installDir, "AppIconChanger.exe")) +
                " -WaitForProcessId " + Process.GetCurrentProcess().Id.ToString() +
                " -Relaunch";
            ProcessStartInfo startInfo = new ProcessStartInfo();
            startInfo.FileName = updaterExe;
            startInfo.Arguments = arguments;
            startInfo.WorkingDirectory = installDir;
            startInfo.WindowStyle = ProcessWindowStyle.Hidden;
            Process.Start(startInfo);
            Close();
        });
    }

    private string GetBackupTypeValue()
    {
        if (backupTypeBox == null || backupTypeBox.SelectedIndex <= 0)
        {
            return "all";
        }

        switch (backupTypeBox.SelectedIndex)
        {
            case 1:
                return "exe";
            case 2:
                return "shortcut-only";
            case 3:
                return "pwa";
            case 4:
                return "squirrel";
            case 5:
                return "msix";
            case 6:
                return "runtime";
            default:
                return "all";
        }
    }

    private bool BackupTypeMatches(string backupType, bool hasRuntimeAssets)
    {
        string selected = GetBackupTypeValue();
        if (string.Equals(selected, "all", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (string.Equals(selected, "runtime", StringComparison.OrdinalIgnoreCase))
        {
            return hasRuntimeAssets;
        }

        return string.Equals(selected, backupType, StringComparison.OrdinalIgnoreCase);
    }

    private void AddBackupListItem(string folder, string backupType, bool hasRuntimeAssets, string display)
    {
        if (!BackupTypeMatches(backupType, hasRuntimeAssets))
        {
            return;
        }

        backupList.Items.Add(new BackupListItem(folder, backupType, hasRuntimeAssets, display));
    }

    private void InvokeBackupCleanup(bool previewOnly)
    {
        RunWithUi(previewOnly ? "正在预览备份清理... / Previewing backup cleanup..." : "正在清理旧备份... / Cleaning old backups...", previewOnly ? "备份清理预览完成 / Backup cleanup preview completed" : "旧备份已清理 / Old backups cleaned", delegate
        {
            RequireAppPath();
            AutoDetectTarget(false);
            if (!previewOnly)
            {
                DialogResult answer = MessageBox.Show(this, "将按当前备份类型筛选，默认保留最新 10 个备份，并删除更旧的备份文件夹。\r\n\r\nThis keeps the newest 10 backups for the selected backup type and deletes older backup folders.\r\n\r\n继续？ / Continue?", "确认清理旧备份 / Confirm backup cleanup", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (answer != DialogResult.Yes)
                {
                    AppendLog("[INFO] 用户取消备份清理。 / User cancelled backup cleanup.");
                    return;
                }
            }

            string output = NativeBackupMaintenanceService.Cleanup(GetAppPath(), GetBackupTypeValue(), 10, previewOnly);
            AppendLog(output);
            if (!previewOnly)
            {
                RefreshBackupList();
            }
        });
    }

    private void RefreshBackupList()
    {
        RunWithUi("正在刷新备份列表... / Refreshing backups...", "备份列表已刷新 / Backup list refreshed", delegate
        {
            backupList.Items.Clear();
            string appPath = GetAppPath();
            AutoDetectTarget(false);
            bool isShortcutInput = string.Equals(Path.GetExtension(appPath), ".lnk", StringComparison.OrdinalIgnoreCase);
            bool isPwaTarget = lastDetectionInfo != null &&
                (string.Equals(lastDetectionInfo.AppKind, "chrome-pwa", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(lastDetectionInfo.AppKind, "edge-pwa", StringComparison.OrdinalIgnoreCase));
            if (isShortcutInput && !isPwaTarget && lastDetectionInfo != null && !string.IsNullOrWhiteSpace(lastDetectionInfo.BackupRoot))
            {
                string[] nativeShortcutFolders = NativeShortcutService.ListBackupFolders(lastDetectionInfo.BackupRoot, appPath);
                foreach (string folder in nativeShortcutFolders)
                {
                    AddBackupListItem(folder, "shortcut-only", false, Path.GetFileName(folder) + " | 仅快捷方式 / shortcut-only | " + folder);
                }

                bool shortcutOnlyTarget = string.Equals(lastDetectionInfo.AppKind, "standard-lnk", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(lastDetectionInfo.AppKind, "system-launcher", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(lastDetectionInfo.AppKind, "wsl-ollama", StringComparison.OrdinalIgnoreCase);
                if (shortcutOnlyTarget)
                {
                    if (backupList.Items.Count > 0)
                    {
                        backupList.SelectedIndex = 0;
                    }
                    AppendLog("[INFO] 已刷新快捷方式备份列表 / Shortcut backup list refreshed: " + backupList.Items.Count.ToString());
                    return;
                }
            }

            if (lastDetectionInfo != null &&
                string.Equals(lastDetectionInfo.AppKind, "protected-system-exe", StringComparison.OrdinalIgnoreCase))
            {
                string root = lastDetectionInfo.BackupRoot;
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
                {
                    AppendLog("[INFO] 没有找到可回滚备份。 / No restorable backup was found.");
                    return;
                }

                DirectoryInfo[] systemLauncherFolders = new DirectoryInfo(root).GetDirectories();
                Array.Sort(systemLauncherFolders, delegate(DirectoryInfo a, DirectoryInfo b) { return string.Compare(b.Name, a.Name, StringComparison.OrdinalIgnoreCase); });
                foreach (DirectoryInfo folder in systemLauncherFolders)
                {
                    if (!File.Exists(Path.Combine(folder.FullName, "backup-info.txt")))
                    {
                        continue;
                    }

                    AddBackupListItem(folder.FullName, "shortcut-only", false, folder.Name + " | 仅快捷方式 / shortcut-only | " + folder.FullName);
                }

                if (backupList.Items.Count > 0)
                {
                    backupList.SelectedIndex = 0;
                }
                AppendLog("[INFO] 已刷新备份列表 / Backup list refreshed: " + backupList.Items.Count.ToString());
                return;
            }

            string pwaBackupRoot = ResolveChromePwaBackupRoot(appPath);
            if (!string.IsNullOrWhiteSpace(pwaBackupRoot))
            {
                if (!Directory.Exists(pwaBackupRoot))
                {
                    AppendLog("[INFO] 没有找到可回滚备份。 / No restorable backup was found.");
                    return;
                }

                DirectoryInfo[] pwaFolders = new DirectoryInfo(pwaBackupRoot).GetDirectories();
                Array.Sort(pwaFolders, delegate(DirectoryInfo a, DirectoryInfo b) { return string.Compare(b.Name, a.Name, StringComparison.OrdinalIgnoreCase); });
                foreach (DirectoryInfo folder in pwaFolders)
                {
                    if (!File.Exists(Path.Combine(folder.FullName, "backup-info.txt")))
                    {
                        continue;
                    }

                    AddBackupListItem(folder.FullName, "pwa", true, folder.Name + " | Chrome/PWA 图标源 / icon source | " + folder.FullName);
                }

                if (backupList.Items.Count > 0)
                {
                    backupList.SelectedIndex = 0;
                }
                AppendLog("[INFO] 已刷新备份列表 / Backup list refreshed: " + backupList.Items.Count.ToString());
                return;
            }

            BackupSearchInfo squirrelBackupInfo = ResolveSquirrelBackupInfo(appPath);
            if (squirrelBackupInfo != null)
            {
                if (!Directory.Exists(squirrelBackupInfo.BackupRoot))
                {
                    AppendLog("[INFO] 没有找到可回滚备份。 / No restorable backup was found.");
                    return;
                }

                DirectoryInfo[] squirrelFolders = new DirectoryInfo(squirrelBackupInfo.BackupRoot).GetDirectories();
                Array.Sort(squirrelFolders, delegate(DirectoryInfo a, DirectoryInfo b) { return string.Compare(b.Name, a.Name, StringComparison.OrdinalIgnoreCase); });
                foreach (DirectoryInfo folder in squirrelFolders)
                {
                    string backupExe = Path.Combine(folder.FullName, squirrelBackupInfo.ExeName);
                    if (!File.Exists(backupExe))
                    {
                        continue;
                    }

                    bool hasRuntimeAssets = File.Exists(Path.Combine(folder.FullName, "runtime-assets-info.txt"));
                    string runtimeInfo = hasRuntimeAssets ? "是 / Yes" : "否 / No";
                    AddBackupListItem(folder.FullName, "squirrel", hasRuntimeAssets, folder.Name + " | Squirrel/Update.exe | 运行时资产 / Runtime assets: " + runtimeInfo + " | " + folder.FullName);
                }

                if (backupList.Items.Count > 0)
                {
                    backupList.SelectedIndex = 0;
                }
                AppendLog("[INFO] 已刷新备份列表 / Backup list refreshed: " + backupList.Items.Count.ToString());
                return;
            }

            if (experimentalStoreBox.Checked && appPath.IndexOf("!", StringComparison.OrdinalIgnoreCase) >= 0 && !File.Exists(NormalizePath(appPath)))
            {
                AppendLog("[WARN] MSIX/UWP 当前只诊断，不提供修改或回滚，也不会启动 PowerShell 兼容后端。 / MSIX/UWP is diagnostics-only; modify/restore is unavailable and no PowerShell compatibility backend is started.");
                return;
            }

            string exePath = ResolveAppExecutable(appPath);
            string backupRoot = Path.Combine(Path.GetDirectoryName(exePath), "AppIconChanger_Backups");
            string exeName = Path.GetFileName(exePath);
            if (!Directory.Exists(backupRoot))
            {
                AppendLog("[INFO] 没有找到可回滚备份。 / No restorable backup was found.");
                return;
            }

            DirectoryInfo[] folders = new DirectoryInfo(backupRoot).GetDirectories();
            Array.Sort(folders, delegate(DirectoryInfo a, DirectoryInfo b) { return string.Compare(b.Name, a.Name, StringComparison.OrdinalIgnoreCase); });
            foreach (DirectoryInfo folder in folders)
            {
                string backupExe = Path.Combine(folder.FullName, exeName);
                if (!File.Exists(backupExe))
                {
                    continue;
                }

                bool hasRuntimeAssets = File.Exists(Path.Combine(folder.FullName, "runtime-assets-info.txt"));
                string runtimeInfo = hasRuntimeAssets ? "是 / Yes" : "否 / No";
                AddBackupListItem(folder.FullName, "exe", hasRuntimeAssets, folder.Name + " | EXE | 运行时资产 / Runtime assets: " + runtimeInfo + " | " + folder.FullName);
            }

            if (backupList.Items.Count > 0)
            {
                backupList.SelectedIndex = 0;
            }
            AppendLog("[INFO] 已刷新备份列表 / Backup list refreshed: " + backupList.Items.Count.ToString());
        });
    }

    private sealed class BackupSearchInfo
    {
        public readonly string BackupRoot;
        public readonly string ExeName;

        public BackupSearchInfo(string backupRoot, string exeName)
        {
            BackupRoot = backupRoot;
            ExeName = exeName;
        }
    }

    private static BackupSearchInfo ResolveSquirrelBackupInfo(string shortcutPath)
    {
        string path = NormalizePath(shortcutPath);
        if (string.IsNullOrWhiteSpace(path) || Path.GetExtension(path).ToLowerInvariant() != ".lnk" || !File.Exists(path))
        {
            return null;
        }

        object shell = null;
        object shortcut = null;
        try
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            shell = Activator.CreateInstance(shellType);
            shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path });
            Type shortcutType = shortcut.GetType();
            string target = shortcutType.InvokeMember("TargetPath", BindingFlags.GetProperty, null, shortcut, null) as string;
            string arguments = shortcutType.InvokeMember("Arguments", BindingFlags.GetProperty, null, shortcut, null) as string;
            string workingDirectory = shortcutType.InvokeMember("WorkingDirectory", BindingFlags.GetProperty, null, shortcut, null) as string;
            target = Environment.ExpandEnvironmentVariables(target ?? string.Empty);
            if (!string.Equals(Path.GetFileName(target), "Update.exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(target))
            {
                return null;
            }

            string processExeName = ExtractSquirrelProcessStart(arguments);
            if (string.IsNullOrWhiteSpace(processExeName) || !string.Equals(Path.GetExtension(processExeName), ".exe", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string rootDirectory = Path.GetDirectoryName(target);
            string processExe = ResolveLatestSquirrelProcessExe(rootDirectory, processExeName, workingDirectory);
            if (string.IsNullOrWhiteSpace(processExe))
            {
                return null;
            }

            return new BackupSearchInfo(Path.Combine(rootDirectory, "AppIconChanger_Backups"), Path.GetFileName(processExe));
        }
        catch
        {
            return null;
        }
        finally
        {
            if (shortcut != null && Marshal.IsComObject(shortcut))
            {
                Marshal.FinalReleaseComObject(shortcut);
            }
            if (shell != null && Marshal.IsComObject(shell))
            {
                Marshal.FinalReleaseComObject(shell);
            }
        }
    }

    private static string ExtractSquirrelProcessStart(string arguments)
    {
        return ExtractSwitchValue(arguments, "--processStart");
    }

    private static string ExtractSwitchValue(string arguments, string switchName)
    {
        if (string.IsNullOrWhiteSpace(arguments))
        {
            return null;
        }

        int index = arguments.IndexOf(switchName, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
        {
            return null;
        }

        int position = index + switchName.Length;
        while (position < arguments.Length && char.IsWhiteSpace(arguments[position]))
        {
            position++;
        }
        if (position < arguments.Length && arguments[position] == '=')
        {
            position++;
        }
        while (position < arguments.Length && char.IsWhiteSpace(arguments[position]))
        {
            position++;
        }
        if (position >= arguments.Length)
        {
            return null;
        }

        if (arguments[position] == '"')
        {
            int endQuote = arguments.IndexOf('"', position + 1);
            if (endQuote > position + 1)
            {
                return arguments.Substring(position + 1, endQuote - position - 1);
            }
            return null;
        }

        int end = position;
        while (end < arguments.Length && !char.IsWhiteSpace(arguments[end]))
        {
            end++;
        }
        if (end <= position)
        {
            return null;
        }
        return arguments.Substring(position, end - position);
    }

    private static string ResolveLatestSquirrelProcessExe(string rootDirectory, string processExeName, string workingDirectory)
    {
        if (!string.IsNullOrWhiteSpace(rootDirectory) && Directory.Exists(rootDirectory))
        {
            DirectoryInfo[] appFolders = new DirectoryInfo(rootDirectory).GetDirectories("app-*");
            Array.Sort(appFolders, delegate(DirectoryInfo a, DirectoryInfo b) { return string.Compare(b.Name, a.Name, StringComparison.OrdinalIgnoreCase); });
            foreach (DirectoryInfo folder in appFolders)
            {
                string candidate = Path.Combine(folder.FullName, processExeName);
                if (File.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(workingDirectory))
        {
            string expandedWorkingDirectory = Environment.ExpandEnvironmentVariables(workingDirectory);
            string workingExe = Path.Combine(expandedWorkingDirectory, processExeName);
            if (File.Exists(workingExe))
            {
                return Path.GetFullPath(workingExe);
            }
        }

        if (string.IsNullOrWhiteSpace(rootDirectory) || !Directory.Exists(rootDirectory))
        {
            return null;
        }

        return null;
    }

    private static string ResolveChromePwaBackupRoot(string shortcutPath)
    {
        string path = NormalizePath(shortcutPath);
        if (string.IsNullOrWhiteSpace(path) || Path.GetExtension(path).ToLowerInvariant() != ".lnk" || !File.Exists(path))
        {
            return null;
        }

        object shell = null;
        object shortcut = null;
        try
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            shell = Activator.CreateInstance(shellType);
            shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path });
            Type shortcutType = shortcut.GetType();
            string target = shortcutType.InvokeMember("TargetPath", BindingFlags.GetProperty, null, shortcut, null) as string;
            string arguments = shortcutType.InvokeMember("Arguments", BindingFlags.GetProperty, null, shortcut, null) as string;
            string iconLocation = shortcutType.InvokeMember("IconLocation", BindingFlags.GetProperty, null, shortcut, null) as string;
            target = Environment.ExpandEnvironmentVariables(target ?? string.Empty);
            string targetName = Path.GetFileName(target);
            if (!string.Equals(targetName, "chrome_proxy.exe", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(targetName, "msedge_proxy.exe", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string appId = ExtractChromeAppId(arguments);
            if (string.IsNullOrWhiteSpace(appId))
            {
                return null;
            }

            string iconPath = GetIconPathFromLocation(iconLocation);
            if (string.IsNullOrWhiteSpace(iconPath) || !File.Exists(iconPath))
            {
                return null;
            }

            string webAppDir = Path.GetDirectoryName(iconPath);
            if (!string.Equals(Path.GetFileName(webAppDir), "_crx_" + appId, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return Path.Combine(webAppDir, "AppIconChanger_Backups");
        }
        catch
        {
            return null;
        }
        finally
        {
            if (shortcut != null && Marshal.IsComObject(shortcut))
            {
                Marshal.FinalReleaseComObject(shortcut);
            }
            if (shell != null && Marshal.IsComObject(shell))
            {
                Marshal.FinalReleaseComObject(shell);
            }
        }
    }

    private static string ExtractChromeAppId(string arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments))
        {
            return null;
        }

        int index = arguments.IndexOf("--app-id", StringComparison.OrdinalIgnoreCase);
        if (index < 0)
        {
            return null;
        }

        int position = index + "--app-id".Length;
        while (position < arguments.Length && char.IsWhiteSpace(arguments[position]))
        {
            position++;
        }
        if (position < arguments.Length && arguments[position] == '=')
        {
            position++;
        }
        while (position < arguments.Length && char.IsWhiteSpace(arguments[position]))
        {
            position++;
        }

        if (position >= arguments.Length)
        {
            return null;
        }

        if (arguments[position] == '"')
        {
            int endQuote = arguments.IndexOf('"', position + 1);
            if (endQuote > position + 1)
            {
                return arguments.Substring(position + 1, endQuote - position - 1);
            }
            return null;
        }

        int end = position;
        while (end < arguments.Length && !char.IsWhiteSpace(arguments[end]))
        {
            end++;
        }
        if (end <= position)
        {
            return null;
        }
        return arguments.Substring(position, end - position);
    }

    private static string GetIconPathFromLocation(string iconLocation)
    {
        if (string.IsNullOrWhiteSpace(iconLocation))
        {
            return null;
        }

        string value = iconLocation.Trim();
        int comma = value.LastIndexOf(',');
        if (comma > 0)
        {
            string suffix = value.Substring(comma + 1).Trim();
            int unused;
            if (int.TryParse(suffix, out unused))
            {
                value = value.Substring(0, comma);
            }
        }

        value = value.Trim().Trim('"');
        value = Environment.ExpandEnvironmentVariables(value);
        try
        {
            return Path.GetFullPath(value);
        }
        catch
        {
            return value;
        }
    }

    private void InvokeRollback(bool selected)
    {
        RunWithUi(selected ? "正在回滚所选备份... / Restoring selected backup..." : "正在回滚最近备份... / Restoring latest backup...", selected ? "所选备份已回滚 / Selected backup restored" : "最近备份已回滚 / Latest backup restored", delegate
        {
            RequireAppPath();
            AutoDetectTarget(false);
            DialogResult answer = MessageBox.Show(this, "回滚会先保存当前状态，再按备份类型恢复对应内容。快捷方式备份不会修改目标 EXE。继续？\r\n\r\nRestore saves the current state first, then restores only the content covered by the selected backup type. Shortcut backups never modify the target EXE. Continue?", "确认回滚 / Confirm restore", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (answer != DialogResult.Yes)
            {
                AppendLog("[INFO] 用户取消回滚。 / User cancelled restore.");
                return;
            }

            List<string> args = new List<string>();
            args.Add(GetAppPath());
            args.Add("-NoDialogs");
            args.Add("-Force");
            if (experimentalAssetsBox.Checked)
            {
                args.Add("-ExperimentalAssetScanDepth");
                args.Add(GetExperimentalDepthValue());
            }
            if (experimentalStoreBox.Checked)
            {
                args.Add("-ExperimentalStoreApps");
            }
            string selectedBackupPath = null;
            BackupListItem selectedBackupItem = null;
            if (selected)
            {
                selectedBackupItem = backupList.SelectedItem as BackupListItem;
                if (selectedBackupItem != null)
                {
                    selectedBackupPath = selectedBackupItem.Folder;
                }
                else if (!string.IsNullOrWhiteSpace(rollbackBox.Text))
                {
                    selectedBackupPath = NormalizePath(rollbackBox.Text);
                }
                if (string.IsNullOrWhiteSpace(selectedBackupPath))
                {
                    throw new InvalidOperationException("请先选择一个备份，或填写回滚备份路径。 / Select a backup or enter a backup path first.");
                }
                args.Add("-RestoreBackupPath");
                args.Add(selectedBackupPath);
            }
            else
            {
                args.Add("-RestoreLatest");
            }

            bool nativePwaRestore = string.Equals(Path.GetExtension(GetAppPath()), ".lnk", StringComparison.OrdinalIgnoreCase) &&
                ((selected && ((selectedBackupItem != null && string.Equals(selectedBackupItem.BackupType, "pwa", StringComparison.OrdinalIgnoreCase)) ||
                    IsPwaBackupFolder(selectedBackupPath))) ||
                 (!selected && lastDetectionInfo != null &&
                    (string.Equals(lastDetectionInfo.AppKind, "chrome-pwa", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(lastDetectionInfo.AppKind, "edge-pwa", StringComparison.OrdinalIgnoreCase))));
            if (nativePwaRestore)
            {
                bool pwaElevated = false;
                if (!IsAdmin() && ShortcutLikelyNeedsAdmin(GetAppPath()))
                {
                    DialogResult pwaAdminAnswer = MessageBox.Show(this, "该 PWA 快捷方式位于受保护位置。是否申请一次管理员权限并回滚 PWA 图标源？\r\n\r\nThis PWA shortcut is in a protected location. Request UAC once and restore its icon source?", "需要管理员权限 / Administrator permission required", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (pwaAdminAnswer != DialogResult.Yes)
                    {
                        AppendLog("[INFO] 用户取消管理员权限请求。 / User cancelled administrator permission request.");
                        return;
                    }
                    pwaElevated = true;
                }

                string pwaOutput = pwaElevated
                    ? RunElevatedNativePwaRestore(GetAppPath(), selectedBackupPath, refreshCacheBox.Checked)
                    : NativePwaService.Restore(GetAppPath(), selectedBackupPath, refreshCacheBox.Checked).Output;
                AppendLog(pwaOutput);
                MessageBox.Show(this, "PWA 图标源、MD5 和快捷方式已回滚；浏览器宿主未修改。 / PWA icon source, MD5 and shortcuts restored; browser host unchanged.", "App Icon Changer / 应用图标更换器", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            bool nativeShortcutRestore = string.Equals(Path.GetExtension(GetAppPath()), ".lnk", StringComparison.OrdinalIgnoreCase) &&
                ((selected && ((selectedBackupItem != null && string.Equals(selectedBackupItem.BackupType, "shortcut-only", StringComparison.OrdinalIgnoreCase)) ||
                    IsShortcutOnlyBackupFolder(selectedBackupPath))) ||
                 (!selected && lastDetectionInfo != null &&
                    (string.Equals(lastDetectionInfo.AppKind, "standard-lnk", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(lastDetectionInfo.AppKind, "system-launcher", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(lastDetectionInfo.AppKind, "wsl-ollama", StringComparison.OrdinalIgnoreCase))));
            if (nativeShortcutRestore)
            {
                bool nativeElevated = false;
                if (!IsAdmin() && ShortcutLikelyNeedsAdmin(GetAppPath()))
                {
                    DialogResult nativeAdminAnswer = MessageBox.Show(this, "该快捷方式位于受保护位置。是否申请一次管理员权限并只回滚快捷方式？\r\n\r\nThis shortcut is in a protected location. Request UAC once and restore only the shortcut?", "需要管理员权限 / Administrator permission required", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (nativeAdminAnswer != DialogResult.Yes)
                    {
                        AppendLog("[INFO] 用户取消管理员权限请求。 / User cancelled administrator permission request.");
                        return;
                    }
                    nativeElevated = true;
                }

                string nativeOutput = nativeElevated
                    ? RunElevatedNativeShortcutRestore(GetAppPath(), GetNativeShortcutBackupRoot(GetAppPath()), selectedBackupPath, refreshCacheBox.Checked)
                    : NativeShortcutService.Restore(GetAppPath(), GetNativeShortcutBackupRoot(GetAppPath()), selectedBackupPath, refreshCacheBox.Checked).Output;
                AppendLog(nativeOutput);
                MessageBox.Show(this, "快捷方式回滚完成，目标 EXE 未修改。 / Shortcut restore completed; the target EXE was not modified.", "App Icon Changer / 应用图标更换器", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string nativeExeBackupPath = selected ? selectedBackupPath : null;
            if (!selected)
            {
                try
                {
                    string[] nativeExeBackups = NativeExeIconService.ListBackupFolders(GetAppPath());
                    if (nativeExeBackups.Length > 0) nativeExeBackupPath = nativeExeBackups[0];
                }
                catch
                {
                    nativeExeBackupPath = null;
                }
            }
            if (IsExeBackupFolder(nativeExeBackupPath))
            {
                bool exeElevated = false;
                if (!IsAdmin())
                {
                    DialogResult exeAdminAnswer = MessageBox.Show(this, "EXE 回滚通常需要管理员权限。是否申请一次管理员权限并执行原生回滚？\r\n\r\nEXE restore usually needs administrator permission. Request UAC once and run the native restore?", "需要管理员权限 / Administrator permission required", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (exeAdminAnswer != DialogResult.Yes)
                    {
                        AppendLog("[INFO] 用户取消管理员权限请求。 / User cancelled administrator permission request.");
                        return;
                    }
                    exeElevated = true;
                }
                string nativeExeOutput = exeElevated
                    ? RunElevatedNativeExeRestore(GetAppPath(), nativeExeBackupPath, refreshCacheBox.Checked)
                    : NativeExeIconService.Restore(GetAppPath(), nativeExeBackupPath, refreshCacheBox.Checked).Output;
                AppendLog(nativeExeOutput);
                MessageBox.Show(this, "EXE 原生回滚完成。 / Native EXE restore completed.", "App Icon Changer / 应用图标更换器", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            throw new InvalidOperationException("该备份类型无法由原生核心安全回滚。未启动 PowerShell 兼容后端。 / This backup type cannot be safely restored by Native Core. No PowerShell compatibility backend was started.");
        });
    }

    private void OpenExeFolder()
    {
        try
        {
            AutoDetectTarget(false);
            if (lastDetectionInfo != null &&
                (string.Equals(lastDetectionInfo.AppKind, "system-launcher", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(lastDetectionInfo.AppKind, "wsl-ollama", StringComparison.OrdinalIgnoreCase)))
            {
                Process.Start("explorer.exe", "/select," + RuntimeContext.QuoteArg(GetAppPath()));
                return;
            }

            string exePath = ResolveAppExecutable(GetAppPath());
            Process.Start("explorer.exe", "/select," + RuntimeContext.QuoteArg(exePath));
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    private void OpenIconFolder()
    {
        Directory.CreateDirectory(runtime.IconStore);
        Process.Start("explorer.exe", RuntimeContext.QuoteArg(runtime.IconStore));
    }

    private string GetBasicPlanText()
    {
        RequireAppPath();
        string appPath = GetAppPath();
        if (Path.GetExtension(appPath).ToLowerInvariant() != ".lnk")
        {
            throw new InvalidOperationException("基础方案只支持 .lnk 快捷方式。要处理 EXE，请勾选“同步 EXE 图标资源”。 / Basic mode only supports .lnk shortcuts. To handle EXE icons, enable Sync EXE icon.");
        }

        StringBuilder builder = new StringBuilder();
        builder.AppendLine("AppIconChanger 预检查 / Plan");
        builder.AppendLine("====================");
        builder.AppendLine("Mode: 只改桌面/快捷方式图标 / Shortcut icon only");
        if (lastDetectionInfo != null && !string.IsNullOrWhiteSpace(lastDetectionInfo.AppKind))
        {
            builder.AppendLine("AppKind: " + lastDetectionInfo.AppKind);
            builder.AppendLine("Confidence: " + lastDetectionInfo.Confidence);
            builder.AppendLine("RiskLevel: " + lastDetectionInfo.RiskLevel);
            builder.AppendLine("RecommendedActions: " + (string.IsNullOrWhiteSpace(lastDetectionInfo.RecommendedActions) ? "<none>" : lastDetectionInfo.RecommendedActions));
            builder.AppendLine("DisabledActions: " + (string.IsNullOrWhiteSpace(lastDetectionInfo.DisabledActions) ? "<none>" : lastDetectionInfo.DisabledActions));
            builder.AppendLine("Resolved EXE: " + (string.IsNullOrWhiteSpace(lastDetectionInfo.ResolvedExe) ? "<none>" : lastDetectionInfo.ResolvedExe));
        }
        builder.AppendLine("Shortcut: " + appPath);
        builder.AppendLine("Image: " + (string.IsNullOrWhiteSpace(GetImagePathOrEmpty()) ? "<未选择 / Not selected>" : GetImagePathOrEmpty()));
        builder.AppendLine("Icon store: " + runtime.IconStore);
        builder.AppendLine("Backup root: " + GetNativeShortcutBackupRoot(appPath));
        builder.AppendLine("Needs admin: " + (ShortcutLikelyNeedsAdmin(appPath) ? "likely" : "not obvious"));
        builder.AppendLine("Risk summary:");
        builder.AppendLine("- 只修改快捷方式 IconLocation，不修改软件本体。 / Only changes shortcut IconLocation; app files are not modified.");
        builder.AppendLine("- 修改前保存完整快捷方式；回滚仅恢复 .lnk。 / The complete shortcut is backed up first; restore only replaces the .lnk.");
        builder.AppendLine("- 删除 Icons 数据目录会让快捷方式图标路径失效。 / Deleting the Icons data folder will break the shortcut icon path.");
        return builder.ToString();
    }

    private List<string> NewPatchArgs(bool planOnly, bool requireImage)
    {
        RequireAppPath();
        if (requireImage)
        {
            RequireImagePath();
        }

        List<string> args = new List<string>();
        args.Add(GetAppPath());
        if (!string.IsNullOrWhiteSpace(GetImagePathOrEmpty()))
        {
            args.Add(GetImagePath());
        }
        args.Add("-NoDialogs");
        if (planOnly)
        {
            args.Add("-PlanOnly");
        }
        else
        {
            args.Add("-Force");
        }
        if (patchRuntimeBox.Checked)
        {
            args.Add("-PatchRuntimeAssets");
        }
        if (experimentalAssetsBox.Checked)
        {
            args.Add("-ExperimentalAssetScanDepth");
            args.Add(GetExperimentalDepthValue());
        }
        if (experimentalStoreBox.Checked)
        {
            args.Add("-ExperimentalStoreApps");
        }
        return args;
    }

    private bool UseAdvanced()
    {
        return patchExeBox.Checked || patchRuntimeBox.Checked || experimentalStoreBox.Checked;
    }

    private string GetExperimentalDepthValue()
    {
        if (!experimentalAssetsBox.Checked)
        {
            return "Off";
        }
        if (experimentalDepthBox.SelectedIndex == 2)
        {
            return "Deep";
        }
        if (experimentalDepthBox.SelectedIndex == 1)
        {
            return "Medium";
        }
        return "Shallow";
    }

    private string ResolveAppExecutable(string inputPath)
    {
        string path = NormalizePath(inputPath);
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            throw new FileNotFoundException("请先选择或填写程序 EXE / 快捷方式。 / Select or enter a program EXE or shortcut first.", path);
        }

        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".lnk")
        {
            path = ResolveShortcutTarget(path);
            ext = Path.GetExtension(path).ToLowerInvariant();
        }

        if (ext != ".exe")
        {
            throw new InvalidOperationException("请选择 EXE 或指向 EXE 的快捷方式 / Select an EXE or a shortcut that points to an EXE: " + path);
        }

        string directory = Path.GetDirectoryName(path);
        string baseName = Path.GetFileNameWithoutExtension(path);
        string nested = Path.Combine(directory, "app", baseName + ".exe");
        if (File.Exists(nested))
        {
            return Path.GetFullPath(nested);
        }

        return Path.GetFullPath(path);
    }

    private static string ResolveShortcutTarget(string shortcutPath)
    {
        object shell = null;
        object shortcut = null;
        try
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            shell = Activator.CreateInstance(shellType);
            shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
            string target = shortcut.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, shortcut, null) as string;
            if (string.IsNullOrWhiteSpace(target))
            {
                throw new InvalidOperationException("快捷方式没有目标 / Shortcut has no target: " + shortcutPath);
            }
            return Environment.ExpandEnvironmentVariables(target);
        }
        finally
        {
            if (shortcut != null && Marshal.IsComObject(shortcut))
            {
                Marshal.FinalReleaseComObject(shortcut);
            }
            if (shell != null && Marshal.IsComObject(shell))
            {
                Marshal.FinalReleaseComObject(shell);
            }
        }
    }

    private void RunWithUi(string busyText, string doneText, Action action)
    {
        statusLabel.Text = busyText;
        Cursor oldCursor = Cursor.Current;
        Cursor.Current = Cursors.WaitCursor;
        try
        {
            action();
            statusLabel.Text = doneText;
        }
        catch (Exception ex)
        {
            AppendLog("[ERROR] " + ex.Message);
            statusLabel.Text = "失败 / Failed";
            ShowError(BuildFailureDialogText(busyText, ex));
        }
        finally
        {
            Cursor.Current = oldCursor;
        }
    }

    private string BuildFailureDialogText(string operation, Exception ex)
    {
        StringBuilder builder = new StringBuilder();
        builder.AppendLine("操作失败 / Operation failed");
        builder.AppendLine();
        builder.AppendLine("执行步骤 / Step: " + EmptyToNone(operation));
        builder.AppendLine("失败对象 / Target: " + CompactPathForUi(EmptyToNone(GetAppPathOrEmpty()), 92));
        builder.AppendLine("图片 / Image: " + CompactPathForUi(EmptyToNone(GetImagePathOrEmpty()), 92));
        builder.AppendLine("是否管理员 / Administrator: " + (IsAdmin() ? "yes / 是" : "no / 否"));

        if (lastDetectionInfo != null && !string.IsNullOrWhiteSpace(lastDetectionInfo.AppKind))
        {
            builder.AppendLine("识别类型 / App type: " + MapAppKindLabel(lastDetectionInfo.AppKind) + " (" + lastDetectionInfo.AppKind + ")");
            builder.AppendLine("风险等级 / Risk: " + MapRiskLabel(lastDetectionInfo.RiskLevel));
            builder.AppendLine("推荐方案 / Recommended: " + FormatActionList(lastDetectionInfo.RecommendedActions, false));
            builder.AppendLine("禁用原因 / Disabled: " + FormatActionList(lastDetectionInfo.DisabledActions, true));
        }

        builder.AppendLine();
        builder.AppendLine("失败原因 / Reason:");
        builder.AppendLine(ex == null || string.IsNullOrWhiteSpace(ex.Message) ? "<unknown>" : ex.Message);
        if (ex != null && ex.InnerException != null && !string.IsNullOrWhiteSpace(ex.InnerException.Message))
        {
            builder.AppendLine("Inner: " + ex.InnerException.Message);
        }

        builder.AppendLine();
        builder.AppendLine("建议下一步 / Suggested next steps:");
        foreach (string suggestion in BuildFailureSuggestions(ex == null ? "" : ex.Message))
        {
            builder.AppendLine("- " + suggestion);
        }
        builder.AppendLine("- 可点击“复制完整日志”或“问题包”发送给维护者。 / Use Copy full log or Issue package when reporting this.");

        return TrimForDialog(builder.ToString());
    }

    private static IEnumerable<string> BuildFailureSuggestions(string message)
    {
        List<string> suggestions = new List<string>();
        string text = string.IsNullOrWhiteSpace(message) ? "" : message;

        if (LooksLikeAccessDenied(text))
        {
            suggestions.Add("需要管理员权限或目标位于受保护目录；请关闭目标应用后重试，必要时同意一次 UAC。 / Permission is required or the target is protected; close the app and approve UAC if needed.");
        }
        if (text.IndexOf("being used", StringComparison.OrdinalIgnoreCase) >= 0 ||
            text.IndexOf("另一个程序", StringComparison.OrdinalIgnoreCase) >= 0 ||
            text.IndexOf("被占用", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            suggestions.Add("目标文件可能正在运行或被占用；请先退出目标应用。 / The target may be running or locked; close it first.");
        }
        if (text.IndexOf("No AppIconChanger backup folder", StringComparison.OrdinalIgnoreCase) >= 0 ||
            text.IndexOf("backup folder was found", StringComparison.OrdinalIgnoreCase) >= 0 ||
            text.IndexOf("备份", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            suggestions.Add("没有找到匹配备份；请打开备份管理刷新列表，或选择具体 backup-info.txt / 备份文件夹。 / No matching backup was found; refresh Backup Manager or choose a specific backup folder.");
        }
        if (text.IndexOf("standard Windows group icon resource", StringComparison.OrdinalIgnoreCase) >= 0 ||
            text.IndexOf("group icon", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            suggestions.Add("目标 EXE 没有标准图标资源；建议只改快捷方式，或尝试运行时图标资产。 / The EXE has no standard icon resource; use shortcut-only or runtime assets.");
        }
        if (text.IndexOf("Unsupported image", StringComparison.OrdinalIgnoreCase) >= 0 ||
            text.IndexOf("not a real ICO", StringComparison.OrdinalIgnoreCase) >= 0 ||
            text.IndexOf("不支持", StringComparison.OrdinalIgnoreCase) >= 0 ||
            text.IndexOf("损坏", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            suggestions.Add("请使用真实 PNG/JPG/ICO，不要把图片直接改后缀为 .ico。 / Use a real PNG/JPG/ICO; do not rename an image to .ico.");
        }
        if (text.IndexOf("Cannot find drive", StringComparison.OrdinalIgnoreCase) >= 0 ||
            text.IndexOf("does not exist", StringComparison.OrdinalIgnoreCase) >= 0 ||
            text.IndexOf("找不到", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            suggestions.Add("路径可能不存在或引号不正确；建议重新浏览选择或直接拖入输入框。 / The path may be invalid; browse again or drag it into the input field.");
        }

        if (suggestions.Count == 0)
        {
            suggestions.Add("先点“预检查”确认将修改的对象，再导出诊断或问题包。 / Run Plan first, then export diagnostics or an issue package.");
            suggestions.Add("如果任务栏仍是旧图标，取消固定后重新固定，或重启 Explorer / 重新登录。 / If the taskbar still shows the old icon, unpin/re-pin or restart Explorer/sign out.");
        }

        return suggestions;
    }

    private void AppendLog(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        logBox.AppendText(text.TrimEnd() + "\r\n");
        logBox.SelectionStart = logBox.TextLength;
        logBox.ScrollToCaret();
    }

    private string BuildFullLogText()
    {
        string text = logBox == null ? "" : logBox.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            return "";
        }

        StringBuilder builder = new StringBuilder();
        builder.AppendLine("App Icon Changer GUI Log / 应用图标更换器界面日志");
        builder.AppendLine("ExportedAt: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        builder.AppendLine("ToolVersion: " + GetToolVersionForLog());
        if (lastDetectionInfo != null && !string.IsNullOrWhiteSpace(lastDetectionInfo.AppKind))
        {
            builder.AppendLine("AppKind: " + lastDetectionInfo.AppKind);
            builder.AppendLine("RiskLevel: " + lastDetectionInfo.RiskLevel);
            builder.AppendLine("RecommendedActions: " + (string.IsNullOrWhiteSpace(lastDetectionInfo.RecommendedActions) ? "<none>" : lastDetectionInfo.RecommendedActions));
            builder.AppendLine("DisabledActions: " + (string.IsNullOrWhiteSpace(lastDetectionInfo.DisabledActions) ? "<none>" : lastDetectionInfo.DisabledActions));
        }
        builder.AppendLine();
        builder.Append(text.TrimEnd());
        builder.AppendLine();
        return builder.ToString();
    }

    private void InvokeCopyLog()
    {
        try
        {
            string text = BuildFullLogText();
            if (string.IsNullOrWhiteSpace(text))
            {
                MessageBox.Show(this, "当前没有可复制的日志。 / There is no log to copy yet.", "复制完整日志 / Copy full log", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Clipboard.SetText(text);
            statusLabel.Text = "完整日志已复制 / Full log copied";
            MessageBox.Show(this, "完整日志已复制到剪贴板。 / Full log copied to clipboard.", "复制完整日志 / Copy full log", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            ShowError("复制日志失败 / Failed to copy log:\r\n" + ex.Message);
        }
    }

    private static string GetToolVersionForLog()
    {
        string version = Environment.GetEnvironmentVariable("APPICONCHANGER_TOOL_VERSION");
        return string.IsNullOrWhiteSpace(version) ? "0.3.0-beta-validation" : version;
    }

    private static string EmptyToNone(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? "<none>" : value;
    }

    private string GetAppPath()
    {
        return NormalizePath(appBox.Text);
    }

    private string GetAppPathOrEmpty()
    {
        return string.IsNullOrWhiteSpace(appBox.Text) ? string.Empty : NormalizePath(appBox.Text);
    }

    private string GetImagePath()
    {
        return NormalizePath(imageBox.Text);
    }

    private string GetImagePathOrEmpty()
    {
        return string.IsNullOrWhiteSpace(imageBox.Text) ? string.Empty : NormalizePath(imageBox.Text);
    }

    private void RequireAppPath()
    {
        string path = GetAppPath();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            throw new FileNotFoundException("请先选择快捷方式 / EXE。 / Select a shortcut or EXE first.", path);
        }
    }

    private void RequireImagePath()
    {
        string path = GetImagePath();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            throw new FileNotFoundException("请先选择图片或 ICO。 / Select an image or ICO first.", path);
        }
        if (!IsImageExtension(Path.GetExtension(path).ToLowerInvariant()))
        {
            throw new InvalidOperationException("不支持的图片格式 / Unsupported image format: " + Path.GetExtension(path));
        }
    }

    private static string NormalizePath(string path)
    {
        if (path == null)
        {
            return string.Empty;
        }
        return path.Trim().Trim('"');
    }

    private static bool IsImageExtension(string ext)
    {
        return ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".gif" || ext == ".tif" || ext == ".tiff" || ext == ".ico" || ext == ".webp";
    }

    private static bool IsAdmin()
    {
        WindowsIdentity identity = WindowsIdentity.GetCurrent();
        WindowsPrincipal principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static bool ShortcutLikelyNeedsAdmin(string path)
    {
        string clean = NormalizePath(path);
        string commonDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
        string commonStartMenu = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu);
        return StartsWithRoot(clean, commonDesktop) || StartsWithRoot(clean, commonStartMenu);
    }

    private static bool StartsWithRoot(string path, string root)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(root))
        {
            return false;
        }
        string normalizedRoot = root.TrimEnd('\\') + "\\";
        return path.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static bool LooksLikeAccessDenied(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return false;
        }
        return message.IndexOf("denied", StringComparison.OrdinalIgnoreCase) >= 0 ||
            message.IndexOf("拒绝访问", StringComparison.OrdinalIgnoreCase) >= 0 ||
            message.IndexOf("无法保存", StringComparison.OrdinalIgnoreCase) >= 0 ||
            message.IndexOf("Could not save", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string TrimForDialog(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }
        if (text.Length <= 4000)
        {
            return text;
        }
        return text.Substring(0, 4000) + "\r\n...";
    }

    private void ShowError(string message)
    {
        MessageBox.Show(this, message, "App Icon Changer / 应用图标更换器", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }
}

internal static class DpiAwareness
{
    private enum ProcessDpiAwareness
    {
        ProcessDpiUnaware = 0,
        ProcessSystemDpiAware = 1,
        ProcessPerMonitorDpiAware = 2
    }

    [DllImport("user32.dll")]
    private static extern bool SetProcessDPIAware();

    [DllImport("user32.dll", EntryPoint = "SetProcessDpiAwarenessContext")]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

    [DllImport("shcore.dll")]
    private static extern int SetProcessDpiAwareness(ProcessDpiAwareness awareness);

    public static void Enable()
    {
        if (TrySetDpiAwarenessContext(new IntPtr(-4)))
        {
            return;
        }

        if (TrySetDpiAwarenessContext(new IntPtr(-3)))
        {
            return;
        }

        try
        {
            int hr = SetProcessDpiAwareness(ProcessDpiAwareness.ProcessPerMonitorDpiAware);
            if (hr == 0 || hr == unchecked((int)0x80070005))
            {
                return;
            }
        }
        catch
        {
        }

        try
        {
            SetProcessDPIAware();
        }
        catch
        {
        }
    }

    private static bool TrySetDpiAwarenessContext(IntPtr dpiContext)
    {
        try
        {
            return SetProcessDpiAwarenessContext(dpiContext);
        }
        catch
        {
            return false;
        }
    }
}

internal static class Program
{
    private const string KeyB64 = "__KEY_B64__";
    private static readonly Dictionary<string, Payload> Payloads = new Dictionary<string, Payload>(StringComparer.OrdinalIgnoreCase);

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            DpiAwareness.Enable();
            if (HasArg(args, "--native-core-selftest"))
            {
                NativeShortcutService.SelfTest();
                NativeAppDetectionService.SelfTest();
            NativePwaService.SelfTest();
            NativeExeIconService.SelfTest();
            NativeDiagnosticsService.SelfTest();
            NativeBackupMaintenanceService.SelfTest();
            NativeSelfIconUpdaterService.SelfTest();
                string selfTestOutput = "Native Core self-test passed.";
                WriteNativeCommandResult(GetArgValue(args, "--result"), selfTestOutput);
                Console.WriteLine(selfTestOutput);
                return 0;
            }
            if (HasArg(args, "--native-shortcut-apply"))
            {
                return RunNativeShortcutCommand(args);
            }
            if (HasArg(args, "--native-shortcut-restore"))
            {
                return RunNativeShortcutRestoreCommand(args);
            }
            if (HasArg(args, "--native-pwa-apply"))
            {
                return RunNativePwaApplyCommand(args);
            }
            if (HasArg(args, "--native-pwa-restore"))
            {
                return RunNativePwaRestoreCommand(args);
            }
            if (HasArg(args, "--native-exe-apply"))
            {
                return RunNativeExeApplyCommand(args);
            }
            if (HasArg(args, "--native-exe-restore"))
            {
                return RunNativeExeRestoreCommand(args);
            }
            if (HasArg(args, "--native-detect"))
            {
                return RunNativeDetectionCommand(args);
            }
__PAYLOAD_LINES__
            using (RuntimeContext runtime = RuntimeContext.Create(KeyB64, Payloads))
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (NativeMainForm form = new NativeMainForm(runtime))
                {
                    if (HasArg(args, "-SelfTest"))
                    {
                        if (Directory.GetFiles(runtime.TempRoot, "*.ps1", SearchOption.AllDirectories).Length != 0)
                        {
                            throw new InvalidOperationException("Native GUI startup extracted PowerShell scripts before a compatibility action was requested.");
                        }
                        NativeShortcutService.SelfTest();
                        NativeAppDetectionService.SelfTest();
                        NativePwaService.SelfTest();
                        NativeExeIconService.SelfTest();
                        NativeDiagnosticsService.SelfTest();
                        NativeBackupMaintenanceService.SelfTest();
                        NativeSelfIconUpdaterService.SelfTest();
                        form.AssertSelfTest();
                        Console.WriteLine("Native GUI and Core self-test passed.");
                        return 0;
                    }

                    Application.Run(form);
                }
            }
            return 0;
        }
        catch (Exception ex)
        {
            WriteNativeCommandResult(GetArgValue(args, "--result"), ex.ToString());
            try
            {
                Console.Error.WriteLine(ex.ToString());
            }
            catch
            {
            }
            try
            {
                if (!HasArg(args, "-SelfTest") && !IsNativeCommand(args))
                {
                    MessageBox.Show(ex.ToString(), "App Icon Changer / 应用图标更换器", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            catch
            {
            }
            return 1;
        }
    }

    private static bool HasArg(string[] args, string name)
    {
        foreach (string arg in args ?? new string[0])
        {
            if (string.Equals(arg, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsNativeCommand(string[] args)
    {
        foreach (string arg in args ?? new string[0])
        {
            if (!string.IsNullOrWhiteSpace(arg) && arg.StartsWith("--native-", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static int RunNativeShortcutCommand(string[] args)
    {
        string resultPath = GetArgValue(args, "--result");
        try
        {
            NativeShortcutApplyResult result = NativeShortcutService.Apply(
                GetArgValue(args, "--shortcut"),
                GetArgValue(args, "--image"),
                GetArgValue(args, "--icon-store"),
                !HasArg(args, "--no-refresh"),
                GetArgValue(args, "--backup-root"),
                GetArgValue(args, "--app-kind"),
                GetArgValue(args, "--risk-level"));
            WriteNativeCommandResult(resultPath, result.Output);
            Console.WriteLine(result.Output);
            return 0;
        }
        catch (Exception ex)
        {
            string error = "[ERROR] Native shortcut apply failed: " + ex.Message;
            WriteNativeCommandResult(resultPath, error);
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static int RunNativeShortcutRestoreCommand(string[] args)
    {
        string resultPath = GetArgValue(args, "--result");
        try
        {
            NativeShortcutRestoreResult result = NativeShortcutService.Restore(
                GetArgValue(args, "--shortcut"),
                GetArgValue(args, "--backup-root"),
                GetArgValue(args, "--backup-folder"),
                !HasArg(args, "--no-refresh"));
            WriteNativeCommandResult(resultPath, result.Output);
            Console.WriteLine(result.Output);
            return 0;
        }
        catch (Exception ex)
        {
            string error = "[ERROR] Native shortcut restore failed: " + ex.Message;
            WriteNativeCommandResult(resultPath, error);
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static int RunNativePwaApplyCommand(string[] args)
    {
        string resultPath = GetArgValue(args, "--result");
        try
        {
            NativePwaResult result = NativePwaService.Apply(
                GetArgValue(args, "--shortcut"),
                GetArgValue(args, "--image"),
                GetArgValue(args, "--icon-store"),
                !HasArg(args, "--no-refresh"));
            WriteNativeCommandResult(resultPath, result.Output);
            Console.WriteLine(result.Output);
            return 0;
        }
        catch (Exception ex)
        {
            string error = "[ERROR] Native PWA apply failed: " + ex.Message;
            WriteNativeCommandResult(resultPath, error);
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static int RunNativePwaRestoreCommand(string[] args)
    {
        string resultPath = GetArgValue(args, "--result");
        try
        {
            NativePwaResult result = NativePwaService.Restore(
                GetArgValue(args, "--shortcut"),
                GetArgValue(args, "--backup-folder"),
                !HasArg(args, "--no-refresh"));
            WriteNativeCommandResult(resultPath, result.Output);
            Console.WriteLine(result.Output);
            return 0;
        }
        catch (Exception ex)
        {
            string error = "[ERROR] Native PWA restore failed: " + ex.Message;
            WriteNativeCommandResult(resultPath, error);
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static int RunNativeExeApplyCommand(string[] args)
    {
        string resultPath = GetArgValue(args, "--result");
        try
        {
            NativeExeIconResult result = NativeExeIconService.Apply(
                GetArgValue(args, "--input"),
                GetArgValue(args, "--image"),
                GetArgValue(args, "--icon-store"),
                !HasArg(args, "--no-refresh"),
                HasArg(args, "--patch-runtime"),
                GetArgValue(args, "--scan-depth"));
            WriteNativeCommandResult(resultPath, result.Output);
            Console.WriteLine(result.Output);
            return 0;
        }
        catch (Exception ex)
        {
            string error = "[ERROR] Native EXE apply failed: " + ex.Message;
            WriteNativeCommandResult(resultPath, error);
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static int RunNativeExeRestoreCommand(string[] args)
    {
        string resultPath = GetArgValue(args, "--result");
        try
        {
            NativeExeIconResult result = NativeExeIconService.Restore(
                GetArgValue(args, "--input"),
                GetArgValue(args, "--backup-folder"),
                !HasArg(args, "--no-refresh"));
            WriteNativeCommandResult(resultPath, result.Output);
            Console.WriteLine(result.Output);
            return 0;
        }
        catch (Exception ex)
        {
            string error = "[ERROR] Native EXE restore failed: " + ex.Message;
            WriteNativeCommandResult(resultPath, error);
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static int RunNativeDetectionCommand(string[] args)
    {
        string resultPath = GetArgValue(args, "--result");
        try
        {
            DetectionInfo info;
            string report;
            if (!NativeAppDetectionService.TryDetect(GetArgValue(args, "--input"), GetArgValue(args, "--scan-depth"), out info, out report))
            {
                throw new InvalidOperationException("Native detection could not classify this target.");
            }
            WriteNativeCommandResult(resultPath, report);
            Console.WriteLine(report);
            return 0;
        }
        catch (Exception ex)
        {
            string error = "[ERROR] Native detection failed: " + ex.Message;
            WriteNativeCommandResult(resultPath, error);
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static string GetArgValue(string[] args, string name)
    {
        for (int i = 0; i < (args == null ? 0 : args.Length - 1); i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }
        return null;
    }

    private static void WriteNativeCommandResult(string path, string text)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            File.WriteAllText(path, text ?? string.Empty, new UTF8Encoding(false));
        }
    }
}
'@

    $source = $source.Replace('__KEY_B64__', $KeyB64)
    $source = $source.Replace('__PAYLOAD_LINES__', ($payloadLines -join [Environment]::NewLine))
    $source = $source.Replace('__NATIVE_CORE_SOURCE__', $nativeCoreSource)
    return $source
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
    $OutputRoot = Join-Path $BuildsRoot "AppIconChanger-Exe-$stamp"
}

$OutputRoot = [System.IO.Path]::GetFullPath($OutputRoot)
if (Test-Path -LiteralPath $OutputRoot) {
    throw "Output folder already exists: $OutputRoot"
}

$csc = Resolve-CSharpCompiler
$ProductIconPath = Resolve-ProductIconPath -Path $ProductIconPath
Assert-IcoFile -Path $ProductIconPath
Write-Step "Source: $ScriptRoot"
Write-Step "Output: $OutputRoot"
Write-Step "Compiler: $csc"
Write-Step "Product icon: $ProductIconPath"

New-Item -ItemType Directory -Force -Path $OutputRoot | Out-Null
$buildRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("AppIconChanger-ExeBuild-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $buildRoot | Out-Null

try {
    $key = New-RandomBytes -Length 32
    $keyB64 = [Convert]::ToBase64String($key)
    $payloads = @()
    if ($IncludeLegacyTools) {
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
    }

    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    $nativeGuiPayloads = @()
    foreach ($entry in $Entries) {
        Write-Step "Compiling $($entry.ExeName)"
        if ($entry.ExeName -eq 'AppIconChanger.exe') {
            $sourceText = New-NativeGuiSource -KeyB64 $keyB64 -Payloads $nativeGuiPayloads
        }
        elseif ($entry.ExeName -eq 'AppIconChanger-SelfTest.exe') {
            $sourceText = New-NativeSelfTestSource
        }
        elseif ($entry.ExeName -eq 'AppIconChanger-Updater.exe') {
            $sourceText = New-NativeUpdaterSource
        }
        else {
            $sourceText = New-LauncherSource -EntryScript $entry.EntryScript -IsGuiEntry ([bool]$entry.IsGui) -KeyB64 $keyB64 -Payloads $payloads
        }
        $sourcePath = Join-Path $buildRoot ($entry.ExeName + '.generated.cs')
        [System.IO.File]::WriteAllText($sourcePath, $sourceText, $utf8NoBom)

        $outPath = Join-Path $OutputRoot $entry.ExeName
        $compilerArgs = @(
            '/nologo',
            '/optimize+',
            '/platform:anycpu',
            "/target:$($entry.Target)",
            "/win32icon:$ProductIconPath",
            '/reference:System.Windows.Forms.dll',
            '/reference:System.Drawing.dll',
            '/reference:System.IO.Compression.dll',
            '/reference:System.IO.Compression.FileSystem.dll',
            "/out:$outPath",
            $sourcePath
        )

        $compilerOutput = & $csc @compilerArgs 2>&1
        if ($LASTEXITCODE -ne 0) {
            $compilerOutput | ForEach-Object { Write-Host $_ }
            throw "C# compiler failed for $($entry.ExeName) with exit code $LASTEXITCODE"
        }
    }

    foreach ($fileName in $FilesToCopy) {
        Copy-Item -LiteralPath (Join-Path $ScriptRoot $fileName) -Destination (Join-Path $OutputRoot $fileName) -Force
    }

    $resourceOutputRoot = Join-Path $OutputRoot 'Resources'
    New-Item -ItemType Directory -Force -Path $resourceOutputRoot | Out-Null
    Copy-Item -LiteralPath $ProductIconPath -Destination (Join-Path $resourceOutputRoot 'ProductIcon.ico') -Force
    $fontSourceRoot = Join-Path $ScriptRoot 'Resources\Fonts'
    if (Test-Path -LiteralPath $fontSourceRoot -PathType Container) {
        Copy-Item -LiteralPath $fontSourceRoot -Destination (Join-Path $resourceOutputRoot 'Fonts') -Recurse -Force
    }

    $note = @'
AppIconChanger 实验 EXE 包说明
==============================

这个目录是无 PowerShell 运行时依赖的原生 EXE 发布形态：
- AppIconChanger.exe 是原生 WinForms 图形界面入口。
- AppIconChanger-SelfTest.exe 直接运行 C# Native Core 自检。
- AppIconChanger-Updater.exe 使用原生临时 worker 维护本工具自己的图标。

实现方式：
- 默认构建不嵌入脚本载荷，不创建 PowerShell 子进程。
- 只有构建者显式使用 -IncludeLegacyTools 时，才会附带旧开发者 CLI 兼容包装器。
- Resources\ProductIcon.ico 是产品图标资源，供快捷方式、窗口和自身换图标功能使用。
- Resources\Fonts 内包含界面字体与对应开源授权文件，仅供本工具 UI 运行时加载，不安装到系统字体目录。

重要边界：
- 这仍不是不可破解的 DRM。程序必须在本机解密后运行，专业逆向仍可能还原。
- 该版本主要提升分发体验，并防止普通查看、误改和随手复制源码。
- 主 GUI 的任务栏图标来自 AppIconChanger.exe 自身图标资源；如果 Windows 缓存未刷新，刷新桌面或重开应用。
- KNOWN_LIMITATIONS.md 记录不能保证替换的 Windows / 应用机制。
- PROJECT_GOALS_zh-CN.md 记录完整目标池，目标覆盖审计会读取它。
- 旧冻结分享包不会被此构建脚本修改。

推荐先运行：
AppIconChanger-SelfTest.exe
'@
    [System.IO.File]::WriteAllText((Join-Path $OutputRoot 'EXE_PACKAGE_NOTE_zh-CN.txt'), $note, $utf8NoBom)

    if ($KeepBuildSource) {
        $savedBuildRoot = Join-Path $OutputRoot 'BuildSource'
        Copy-Item -LiteralPath $buildRoot -Destination $savedBuildRoot -Recurse -Force
    }
}
finally {
    if ((Test-Path -LiteralPath $buildRoot) -and -not $KeepBuildSource) {
        Remove-Item -LiteralPath $buildRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}

$zipPath = $null
if (-not $NoZip) {
    $zipPath = "$OutputRoot.zip"
    if (Test-Path -LiteralPath $zipPath) {
        throw "Zip already exists: $zipPath"
    }

    Compress-Archive -Path (Join-Path $OutputRoot '*') -DestinationPath $zipPath -CompressionLevel Optimal
}

Write-Host ''
Write-Host '[OK] EXE package created.'
Write-Host "Folder: $OutputRoot"
if ($zipPath) {
    Write-Host "Zip:    $zipPath"
}
Write-Host ''
if ($IncludeLegacyTools) {
    Write-Host 'Note: native production executables plus explicitly requested legacy developer wrappers were built.'
}
else {
    Write-Host 'Note: native production package built without PowerShell runtime payloads.'
}
