param(
    [string]$PackageRoot,
    [string]$OutputRoot,
    [string]$ProductIconPath,
    [switch]$NoZip,
    [switch]$KeepBuildSource
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$ScriptRoot = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$Desktop = [Environment]::GetFolderPath('Desktop')
if ([string]::IsNullOrWhiteSpace($Desktop)) {
    $Desktop = $ScriptRoot
}

$ToolVersion = '0.3.0-beta-validation'
$InstallerVersion = '0.3.0.0'
$BuildsRoot = Join-Path $ScriptRoot 'Builds'
New-Item -ItemType Directory -Force -Path $BuildsRoot | Out-Null

if ([string]::IsNullOrWhiteSpace($PackageRoot)) {
    $nativePackage = Join-Path $BuildsRoot 'AppIconChanger-Native'
    $latestExePackage = if (Test-Path -LiteralPath $nativePackage -PathType Container) {
        Get-Item -LiteralPath $nativePackage
    }
    else {
        Get-ChildItem -LiteralPath $BuildsRoot -Directory -Filter 'AppIconChanger-Exe-*' -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTime -Descending |
            Select-Object -First 1
    }
    if (-not $latestExePackage) {
        $latestExePackage = Get-ChildItem -LiteralPath $Desktop -Directory -Filter 'AppIconChanger-Exe-*' -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTime -Descending |
            Select-Object -First 1
    }
    if ($latestExePackage) {
        $PackageRoot = $latestExePackage.FullName
    }
    else {
        throw 'No AppIconChanger package was found. Run Build-Native.cmd first or pass -PackageRoot explicitly.'
    }
}

if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $OutputRoot = Join-Path $BuildsRoot "AppIconChanger-Installer-$stamp"
}

$PackageRoot = [System.IO.Path]::GetFullPath($PackageRoot)
$OutputRoot = [System.IO.Path]::GetFullPath($OutputRoot)

$RequiredPackageFiles = @(
    'AppIconChanger.exe',
    'AppIconChanger-SelfTest.exe',
    'AppIconChanger-Updater.exe',
    'Resources\ProductIcon.ico',
    'README_zh-CN.md',
    'VALIDATION_zh-CN.md',
    'KNOWN_LIMITATIONS.md',
    'PROJECT_GOALS_zh-CN.md'
)

function Write-Step {
    param([string]$Message)
    Write-Host "[BUILD] $Message"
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

function New-InstallerSource {
    param(
        [string[]]$PayloadChunks
    )

    $chunkLines = New-Object System.Collections.Generic.List[string]
    foreach ($chunk in $PayloadChunks) {
        $chunkLines.Add('        "' + $chunk + '",')
    }

    $source = @'
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

[assembly: AssemblyTitle("App Icon Changer Setup / 应用图标更换器安装程序")]
[assembly: AssemblyDescription("Experimental per-user installer for App Icon Changer")]
[assembly: AssemblyCompany("AppIconChanger")]
[assembly: AssemblyProduct("App Icon Changer / 应用图标更换器")]
[assembly: AssemblyVersion("__INSTALLER_VERSION__")]
[assembly: AssemblyFileVersion("__INSTALLER_VERSION__")]

internal static class Program
{
    private const string AppName = "AppIconChanger";
    private const string DisplayName = "App Icon Changer / 应用图标更换器";
    private const string Version = "__TOOL_VERSION__";
    private const string UninstallKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AppIconChanger";
    private const string ProductFolderName = "AppIconChanger";
    private const string InstallManifestFile = "AppIconChanger.install-manifest.txt";

    private static readonly string[] PayloadChunks = new string[]
    {
__PAYLOAD_CHUNKS__
    };

    [STAThread]
    private static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        try
        {
            Options options = Options.Parse(args);
            if (options.Uninstall)
            {
                Uninstall(options.Quiet);
                return 0;
            }

            if (options.Quiet)
            {
                Install(options.InstallDir, !options.NoDesktop, !options.NoStartMenu, true, options.DesktopDir, options.StartMenuDir);
                return 0;
            }

            using (InstallForm form = new InstallForm(options.InstallDir, !options.NoDesktop, !options.NoStartMenu))
            {
                Application.Run(form);
                return form.ExitCode;
            }
        }
        catch (Exception ex)
        {
            ReportError(ex.ToString(), false);
            return 1;
        }
    }

    private static void Install(string installDir, bool createDesktopShortcut, bool createStartMenuShortcuts, bool quiet, string desktopDir, string startMenuDir)
    {
        installDir = NormalizeInstallDir(installDir);

        string tempRoot = Path.Combine(Path.GetTempPath(), "AppIconChanger-Setup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);

        try
        {
            string zipPath = Path.Combine(tempRoot, "payload.zip");
            File.WriteAllBytes(zipPath, Convert.FromBase64String(string.Concat(PayloadChunks)));

            string extractRoot = Path.Combine(tempRoot, "payload");
            Directory.CreateDirectory(extractRoot);
            ZipFile.ExtractToDirectory(zipPath, extractRoot);

            Directory.CreateDirectory(installDir);
            List<string> manifest = new List<string>();
            CopyDirectory(extractRoot, installDir, installDir, manifest);

            string thisExe = Process.GetCurrentProcess().MainModule.FileName;
            string uninstallExePath = Path.Combine(installDir, "Uninstall-AppIconChanger.exe");
            File.Copy(thisExe, uninstallExePath, true);
            AddManifestEntry(installDir, uninstallExePath, manifest);
            WriteInstallManifest(installDir, manifest);

            if (createDesktopShortcut)
            {
                string desktop = !string.IsNullOrWhiteSpace(desktopDir)
                    ? Path.GetFullPath(desktopDir)
                    : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (!string.IsNullOrWhiteSpace(desktop))
                {
                    CreateShortcut(
                        Path.Combine(desktop, "App Icon Changer.lnk"),
                        Path.Combine(installDir, "AppIconChanger.exe"),
                        installDir,
                        "更换 Windows 应用图标");
                }
            }

            if (createStartMenuShortcuts)
            {
                string startMenu = !string.IsNullOrWhiteSpace(startMenuDir)
                    ? Path.GetFullPath(startMenuDir)
                    : Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                if (!string.IsNullOrWhiteSpace(startMenu))
                {
                    string folder = Path.Combine(startMenu, "App Icon Changer");
                    Directory.CreateDirectory(folder);
                    CreateShortcut(Path.Combine(folder, "App Icon Changer.lnk"), Path.Combine(installDir, "AppIconChanger.exe"), installDir, "更换 Windows 应用图标");
                    CreateShortcut(Path.Combine(folder, "Run Self Test.lnk"), Path.Combine(installDir, "AppIconChanger-SelfTest.exe"), installDir, "运行 App Icon Changer 自检");
                    CreateShortcut(Path.Combine(folder, "Uninstall App Icon Changer.lnk"), Path.Combine(installDir, "Uninstall-AppIconChanger.exe"), installDir, "卸载 App Icon Changer", "/uninstall");
                }
            }

            WriteUninstallRegistry(installDir);
            RefreshShellIconCache();

            if (!quiet)
            {
                MessageBox.Show("App Icon Changer / 应用图标更换器 已安装完成。\r\n\r\nInstalled successfully.\r\n\r\n安装位置 / Install location:\r\n" + installDir, DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    private static void Uninstall(bool quiet)
    {
        string installDir = GetInstalledDir();
        if (string.IsNullOrWhiteSpace(installDir))
        {
            installDir = GetDefaultInstallDir();
        }

        if (!quiet)
        {
            DialogResult result = MessageBox.Show("确定要卸载 App Icon Changer / 应用图标更换器 吗？\r\n\r\nUninstall App Icon Changer?", DisplayName, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (result != DialogResult.Yes)
            {
                return;
            }
        }

        DeleteShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "App Icon Changer.lnk"));
        DeleteStartMenuShortcuts();

        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(UninstallKeyPath, true))
        {
            if (key != null)
            {
                Registry.CurrentUser.DeleteSubKeyTree(UninstallKeyPath, false);
            }
        }

        SafeRemoveInstalledFiles(installDir);
        StartDelayedRemove(installDir);
        RefreshShellIconCache();

        if (!quiet)
        {
            MessageBox.Show("App Icon Changer / 应用图标更换器 已卸载。\r\n\r\nUninstalled successfully.", DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private static string GetDefaultInstallDir()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        return Path.Combine(localAppData, "Programs", "AppIconChanger");
    }

    private static string NormalizeInstallDir(string installDir)
    {
        if (string.IsNullOrWhiteSpace(installDir))
        {
            installDir = GetDefaultInstallDir();
        }

        string expanded = Environment.ExpandEnvironmentVariables(installDir.Trim().Trim('"'));
        string full = Path.GetFullPath(expanded);
        string trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string leaf = Path.GetFileName(trimmed);
        if (!leaf.Equals(ProductFolderName, StringComparison.OrdinalIgnoreCase))
        {
            full = Path.Combine(full, ProductFolderName);
        }

        return Path.GetFullPath(full);
    }

    private static string GetInstalledDir()
    {
        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(UninstallKeyPath, false))
        {
            if (key == null)
            {
                return null;
            }

            return key.GetValue("InstallLocation") as string;
        }
    }

    private static void WriteUninstallRegistry(string installDir)
    {
        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(UninstallKeyPath))
        {
            key.SetValue("DisplayName", DisplayName, RegistryValueKind.String);
            key.SetValue("DisplayVersion", Version, RegistryValueKind.String);
            key.SetValue("Publisher", "AppIconChanger", RegistryValueKind.String);
            key.SetValue("InstallLocation", installDir, RegistryValueKind.String);
            key.SetValue("DisplayIcon", Path.Combine(installDir, "AppIconChanger.exe"), RegistryValueKind.String);
            key.SetValue("UninstallString", QuoteArg(Path.Combine(installDir, "Uninstall-AppIconChanger.exe")) + " /uninstall", RegistryValueKind.String);
            key.SetValue("QuietUninstallString", QuoteArg(Path.Combine(installDir, "Uninstall-AppIconChanger.exe")) + " /uninstall /quiet", RegistryValueKind.String);
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            key.SetValue("EstimatedSize", 2048, RegistryValueKind.DWord);
        }
    }

    private static void CopyDirectory(string sourceDir, string destinationDir, string installRoot, List<string> manifest)
    {
        Directory.CreateDirectory(destinationDir);

        foreach (string file in Directory.GetFiles(sourceDir))
        {
            string target = Path.Combine(destinationDir, Path.GetFileName(file));
            File.Copy(file, target, true);
            AddManifestEntry(installRoot, target, manifest);
        }

        foreach (string dir in Directory.GetDirectories(sourceDir))
        {
            CopyDirectory(dir, Path.Combine(destinationDir, Path.GetFileName(dir)), installRoot, manifest);
        }
    }

    private static void AddManifestEntry(string installRoot, string filePath, List<string> manifest)
    {
        string relative = GetRelativePath(installRoot, filePath);
        if (!string.IsNullOrWhiteSpace(relative) && !manifest.Contains(relative))
        {
            manifest.Add(relative);
        }
    }

    private static void WriteInstallManifest(string installDir, List<string> manifest)
    {
        manifest.Sort(StringComparer.OrdinalIgnoreCase);
        File.WriteAllLines(Path.Combine(installDir, InstallManifestFile), manifest.ToArray(), Encoding.UTF8);
    }

    private static string GetRelativePath(string rootPath, string filePath)
    {
        string root = Path.GetFullPath(rootPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string full = Path.GetFullPath(filePath);
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return full.Substring(root.Length);
    }

    private static void CreateShortcut(string shortcutPath, string targetPath, string workingDirectory, string description)
    {
        CreateShortcut(shortcutPath, targetPath, workingDirectory, description, "");
    }

    private static void CreateShortcut(string shortcutPath, string targetPath, string workingDirectory, string description, string arguments)
    {
        object shell = null;
        object shortcut = null;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(shortcutPath));
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            shell = Activator.CreateInstance(shellType);
            shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
            Type shortcutType = shortcut.GetType();
            shortcutType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
            shortcutType.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, new object[] { arguments ?? "" });
            shortcutType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { workingDirectory });
            shortcutType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { description });
            shortcutType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath + ",0" });
            shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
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

    private static void DeleteShortcut(string shortcutPath)
    {
        try
        {
            if (File.Exists(shortcutPath))
            {
                File.Delete(shortcutPath);
            }
        }
        catch
        {
        }
    }

    private static void DeleteStartMenuShortcuts()
    {
        string startMenu = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        if (string.IsNullOrWhiteSpace(startMenu))
        {
            return;
        }

        string folder = Path.Combine(startMenu, "App Icon Changer");
        DeleteShortcut(Path.Combine(folder, "App Icon Changer.lnk"));
        DeleteShortcut(Path.Combine(folder, "Run Self Test.lnk"));
        DeleteShortcut(Path.Combine(folder, "Uninstall App Icon Changer.lnk"));
        TryDeleteEmptyDirectory(folder);
    }

    private static void StartDelayedRemove(string installDir)
    {
        if (!IsSafeInstallDir(installDir))
        {
            return;
        }

        string uninstallExe = Path.Combine(installDir, "Uninstall-AppIconChanger.exe");
        string manifestPath = Path.Combine(installDir, InstallManifestFile);
        string resourcesDir = Path.Combine(installDir, "Resources");
        string command =
            "/c timeout /t 2 /nobreak >nul" +
            " & del /f /q " + QuoteArgForCmd(uninstallExe) + " 2>nul" +
            " & del /f /q " + QuoteArgForCmd(manifestPath) + " 2>nul" +
            " & rmdir " + QuoteArgForCmd(resourcesDir) + " 2>nul" +
            " & rmdir " + QuoteArgForCmd(installDir) + " 2>nul";
        ProcessStartInfo startInfo = new ProcessStartInfo();
        startInfo.FileName = "cmd.exe";
        startInfo.Arguments = command;
        startInfo.WorkingDirectory = Path.GetDirectoryName(installDir);
        startInfo.UseShellExecute = true;
        startInfo.WindowStyle = ProcessWindowStyle.Hidden;
        Process.Start(startInfo);
    }

    private static bool IsSafeInstallDir(string installDir)
    {
        if (string.IsNullOrWhiteSpace(installDir) || !Directory.Exists(installDir))
        {
            return false;
        }

        string full = Path.GetFullPath(installDir);
        string root = Path.GetPathRoot(full);
        if (string.Equals(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string leaf = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return leaf.Equals(ProductFolderName, StringComparison.OrdinalIgnoreCase);
    }

    private static void SafeRemoveInstalledFiles(string installDir)
    {
        if (!IsSafeInstallDir(installDir))
        {
            throw new InvalidOperationException("Unsafe install directory refused: " + installDir);
        }

        string manifestPath = Path.Combine(installDir, InstallManifestFile);
        if (File.Exists(manifestPath))
        {
            foreach (string rawLine in File.ReadAllLines(manifestPath))
            {
                string relative = (rawLine ?? "").Trim();
                if (relative.Length == 0)
                {
                    continue;
                }

                string target = SafeCombineUnderRoot(installDir, relative);
                if (target != null && File.Exists(target))
                {
                    TryDeleteFile(target);
                }
            }
        }
        else
        {
            foreach (string name in new string[] {
                "AppIconChanger.exe",
                "AppIconChanger-SelfTest.exe",
                "AppIconChanger-Diagnostics.exe",
                "AppIconChanger-Updater.exe",
                "Change-App-Icon.exe",
                "Patch-Exe-Icon.exe",
                "AppIconChanger-IssuePackage.exe",
                "Resolve-AppIconChangerFailure.exe",
                "New-AppIconChangerRegressionCase.exe",
                "Test-AppIconChangerRegressionCases.exe",
                "New-AppIconChangerFieldTestReport.exe",
                "Test-AppIconChangerFieldEvidence.exe",
                "Merge-AppIconChangerFieldReports.exe",
                "Test-AppIconChangerReleaseReadiness.exe",
                "Test-AppIconChangerGoalCoverage.exe",
                "README_zh-CN.md",
                "VALIDATION_zh-CN.md",
                "KNOWN_LIMITATIONS.md",
                "PROJECT_GOALS_zh-CN.md",
                "EXE_PACKAGE_NOTE_zh-CN.txt"
            })
            {
                TryDeleteFile(Path.Combine(installDir, name));
            }
        }

        TryDeleteFile(manifestPath);
        TryDeleteEmptyDirectoriesUnder(installDir);
    }

    private static string SafeCombineUnderRoot(string rootPath, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
        {
            return null;
        }

        string root = Path.GetFullPath(rootPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string full = Path.GetFullPath(Path.Combine(rootPath, relativePath));
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return full;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }

    private static void TryDeleteEmptyDirectoriesUnder(string rootPath)
    {
        if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
        {
            return;
        }

        string[] directories = Directory.GetDirectories(rootPath, "*", SearchOption.AllDirectories);
        Array.Sort(directories, delegate(string a, string b) { return b.Length.CompareTo(a.Length); });
        foreach (string dir in directories)
        {
            TryDeleteEmptyDirectory(dir);
        }
        TryDeleteEmptyDirectory(Path.Combine(rootPath, "Resources"));
        TryDeleteEmptyDirectory(rootPath);
    }

    private static void TryDeleteEmptyDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return;
        }

        try
        {
            Directory.Delete(path, false);
        }
        catch
        {
        }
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

    private static string QuoteArgForCmd(string value)
    {
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static void ReportError(string message, bool quiet)
    {
        try
        {
            Console.Error.WriteLine(message);
        }
        catch
        {
        }

        if (!quiet)
        {
            try
            {
                MessageBox.Show(message, DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch
            {
            }
        }
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    private static void RefreshShellIconCache()
    {
        try
        {
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        }
        catch
        {
        }
    }
}

internal sealed class Options
{
    public bool Quiet;
    public bool Uninstall;
    public bool NoDesktop;
    public bool NoStartMenu;
    public string InstallDir;
    public string DesktopDir;
    public string StartMenuDir;

    public static Options Parse(string[] args)
    {
        Options options = new Options();
        options.InstallDir = null;

        foreach (string raw in args ?? new string[0])
        {
            string arg = raw ?? "";
            if (arg.Equals("/quiet", StringComparison.OrdinalIgnoreCase) || arg.Equals("/silent", StringComparison.OrdinalIgnoreCase))
            {
                options.Quiet = true;
            }
            else if (arg.Equals("/uninstall", StringComparison.OrdinalIgnoreCase))
            {
                options.Uninstall = true;
            }
            else if (arg.Equals("/nodesktop", StringComparison.OrdinalIgnoreCase))
            {
                options.NoDesktop = true;
            }
            else if (arg.Equals("/nostartmenu", StringComparison.OrdinalIgnoreCase))
            {
                options.NoStartMenu = true;
            }
            else if (arg.StartsWith("/dir=", StringComparison.OrdinalIgnoreCase))
            {
                options.InstallDir = arg.Substring(5).Trim('"');
            }
            else if (arg.StartsWith("/desktopdir=", StringComparison.OrdinalIgnoreCase))
            {
                options.DesktopDir = arg.Substring(12).Trim('"');
            }
            else if (arg.StartsWith("/startmenudir=", StringComparison.OrdinalIgnoreCase))
            {
                options.StartMenuDir = arg.Substring(14).Trim('"');
            }
        }

        return options;
    }
}

internal sealed class InstallForm : Form
{
    private readonly TextBox installDirBox;
    private readonly CheckBox desktopBox;
    private readonly CheckBox startMenuBox;
    private readonly Button installButton;
    private readonly Button cancelButton;

    public int ExitCode { get; private set; }

    public InstallForm(string installDir, bool createDesktop, bool createStartMenu)
    {
        Text = "App Icon Changer Setup / 应用图标更换器安装程序";
        Width = 760;
        Height = 360;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;

        Label title = new Label();
        title.Text = "安装 App Icon Changer / Install App Icon Changer";
        title.Left = 18;
        title.Top = 18;
        title.Width = 700;
        title.Height = 32;
        title.Font = new System.Drawing.Font(Font.FontFamily, 14, System.Drawing.FontStyle.Bold);
        Controls.Add(title);

        Label summary = new Label();
        summary.Text = "实验安装包：当前用户安装，不需要管理员权限。会创建开始菜单/桌面快捷方式，并写入当前用户卸载项。\r\nExperimental installer: installs for the current user, creates shortcuts, and writes the current-user uninstall entry.";
        summary.Left = 18;
        summary.Top = 55;
        summary.Width = 700;
        summary.Height = 64;
        Controls.Add(summary);

        Label pathLabel = new Label();
        pathLabel.Text = "安装位置 / Install location:";
        pathLabel.Left = 18;
        pathLabel.Top = 130;
        pathLabel.Width = 240;
        Controls.Add(pathLabel);

        installDirBox = new TextBox();
        installDirBox.Left = 18;
        installDirBox.Top = 154;
        installDirBox.Width = 570;
        installDirBox.Text = string.IsNullOrWhiteSpace(installDir) ? GetDefaultInstallDirForForm() : installDir;
        Controls.Add(installDirBox);

        Button browseButton = new Button();
        browseButton.Text = "浏览 / Browse";
        browseButton.Left = 600;
        browseButton.Top = 152;
        browseButton.Width = 125;
        browseButton.Click += delegate
        {
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.SelectedPath = installDirBox.Text;
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    installDirBox.Text = dialog.SelectedPath;
                }
            }
        };
        Controls.Add(browseButton);

        desktopBox = new CheckBox();
        desktopBox.Text = "创建桌面快捷方式 / Create desktop shortcut";
        desktopBox.Left = 18;
        desktopBox.Top = 196;
        desktopBox.Width = 360;
        desktopBox.Checked = createDesktop;
        Controls.Add(desktopBox);

        startMenuBox = new CheckBox();
        startMenuBox.Text = "创建开始菜单文件夹 / Create Start Menu folder";
        startMenuBox.Left = 18;
        startMenuBox.Top = 224;
        startMenuBox.Width = 390;
        startMenuBox.Checked = createStartMenu;
        Controls.Add(startMenuBox);

        installButton = new Button();
        installButton.Text = "安装 / Install";
        installButton.Left = 500;
        installButton.Top = 270;
        installButton.Width = 110;
        installButton.Click += delegate
        {
            try
            {
                installButton.Enabled = false;
                cancelButton.Enabled = false;
                ProgramStatus("正在安装... / Installing...");
                ProgramInstall(installDirBox.Text, desktopBox.Checked, startMenuBox.Checked);
                ExitCode = 0;
                Close();
            }
            catch (Exception ex)
            {
                installButton.Enabled = true;
                cancelButton.Enabled = true;
                MessageBox.Show(this, ex.ToString(), "App Icon Changer / 应用图标更换器", MessageBoxButtons.OK, MessageBoxIcon.Error);
                ExitCode = 1;
            }
        };
        Controls.Add(installButton);

        cancelButton = new Button();
        cancelButton.Text = "取消 / Cancel";
        cancelButton.Left = 620;
        cancelButton.Top = 270;
        cancelButton.Width = 110;
        cancelButton.Click += delegate
        {
            ExitCode = 1;
            Close();
        };
        Controls.Add(cancelButton);
    }

    private static string GetDefaultInstallDirForForm()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Programs", "AppIconChanger");
    }

    private static void ProgramInstall(string installDir, bool desktop, bool startMenu)
    {
        MethodInfo method = typeof(Program).GetMethod("Install", BindingFlags.NonPublic | BindingFlags.Static);
        method.Invoke(null, new object[] { installDir, desktop, startMenu, false });
    }

    private void ProgramStatus(string text)
    {
        Text = text;
        Refresh();
    }
}
'@

    $source = $source.Replace('__INSTALLER_VERSION__', $InstallerVersion)
    $source = $source.Replace('__TOOL_VERSION__', $ToolVersion)
    $source = $source.Replace('__PAYLOAD_CHUNKS__', ($chunkLines -join [Environment]::NewLine))
    return $source
}

if (-not (Test-Path -LiteralPath $PackageRoot -PathType Container)) {
    throw "Package root does not exist: $PackageRoot"
}

foreach ($fileName in $RequiredPackageFiles) {
    $path = Join-Path $PackageRoot $fileName
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Missing package file: $path"
    }
}

function Assert-NativeProductionPackageRoot {
    param([string]$Path)

    $forbiddenExtensions = @(
        '.ps1', '.psm1', '.psd1', '.cmd', '.bat', '.vbs', '.pdb', '.dll'
    )
    $violations = New-Object System.Collections.Generic.List[string]
    foreach ($file in Get-ChildItem -LiteralPath $Path -Recurse -File) {
        if ($forbiddenExtensions -contains $file.Extension.ToLowerInvariant()) {
            $violations.Add($file.FullName.Substring($Path.Length).TrimStart('\', '/')) | Out-Null
        }
    }

    foreach ($directory in Get-ChildItem -LiteralPath $Path -Recurse -Directory) {
        if ($directory.Name -ieq 'bin' -or $directory.Name -ieq 'obj') {
            $violations.Add(($directory.FullName.Substring($Path.Length).TrimStart('\', '/')) + '\') | Out-Null
        }
    }

    if ($violations.Count -gt 0) {
        $sample = @($violations.ToArray() | Sort-Object | Select-Object -First 20)
        $message = New-Object System.Collections.Generic.List[string]
        $message.Add('Package root is not a native production package. Refusing to build an installer that would carry script/debug/runtime leftovers.') | Out-Null
        foreach ($item in $sample) {
            $message.Add("- $item") | Out-Null
        }
        if ($violations.Count -gt $sample.Count) {
            $message.Add("- ... $($violations.Count - $sample.Count) more") | Out-Null
        }
        throw ($message -join [Environment]::NewLine)
    }
}

Assert-NativeProductionPackageRoot -Path $PackageRoot

if (Test-Path -LiteralPath $OutputRoot) {
    throw "Output folder already exists: $OutputRoot"
}

$csc = Resolve-CSharpCompiler
$ProductIconPath = Resolve-ProductIconPath -Path $ProductIconPath
Assert-IcoFile -Path $ProductIconPath
$buildRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("AppIconChanger-InstallerBuild-" + [Guid]::NewGuid().ToString('N'))

Write-Step "Package root: $PackageRoot"
Write-Step "Output: $OutputRoot"
Write-Step "Compiler: $csc"
Write-Step "Product icon: $ProductIconPath"

New-Item -ItemType Directory -Force -Path $OutputRoot | Out-Null
New-Item -ItemType Directory -Force -Path $buildRoot | Out-Null

try {
    $payloadZip = Join-Path $buildRoot 'payload.zip'
    Compress-Archive -Path (Join-Path $PackageRoot '*') -DestinationPath $payloadZip -CompressionLevel Optimal
    $payloadB64 = [Convert]::ToBase64String([System.IO.File]::ReadAllBytes($payloadZip))
    $chunks = New-Object System.Collections.Generic.List[string]
    for ($offset = 0; $offset -lt $payloadB64.Length; $offset += 7600) {
        $length = [Math]::Min(7600, $payloadB64.Length - $offset)
        $chunks.Add($payloadB64.Substring($offset, $length))
    }

    $sourcePath = Join-Path $buildRoot 'AppIconChangerSetup.generated.cs'
    $installerSource = New-InstallerSource -PayloadChunks $chunks
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($sourcePath, $installerSource, $utf8NoBom)

    $setupPath = Join-Path $OutputRoot 'AppIconChangerSetup.exe'
    $compilerArgs = @(
        '/nologo',
        '/optimize+',
        '/platform:anycpu',
        '/target:winexe',
        "/win32icon:$ProductIconPath",
        '/reference:System.Windows.Forms.dll',
        '/reference:System.Drawing.dll',
        '/reference:System.IO.Compression.dll',
        '/reference:System.IO.Compression.FileSystem.dll',
        "/out:$setupPath",
        $sourcePath
    )

    $compilerOutput = & $csc @compilerArgs 2>&1
    if ($LASTEXITCODE -ne 0) {
        $compilerOutput | ForEach-Object { Write-Host $_ }
        throw "C# compiler failed with exit code $LASTEXITCODE"
    }

    $note = @'
AppIconChanger 实验安装包说明
============================

入口：
- AppIconChangerSetup.exe

默认安装位置：
%LOCALAPPDATA%\Programs\AppIconChanger

安装后会创建：
- 桌面快捷方式：App Icon Changer
- 开始菜单文件夹：App Icon Changer
- 当前用户卸载项：App Icon Changer
- 安装目录内的 AppIconChanger.exe 原生 GUI 主程序
- 安装目录内的 AppIconChanger-SelfTest.exe 原生自检入口
- 安装目录内的 AppIconChanger-Updater.exe 用于维护本工具自己的图标
- 安装目录内的 KNOWN_LIMITATIONS.md 记录不能保证替换的机制
- 安装目录内的 PROJECT_GOALS_zh-CN.md 记录完整目标池

命令行：
- 静默安装：AppIconChangerSetup.exe /quiet
- 指定目录：AppIconChangerSetup.exe /quiet /dir="D:\Tools\AppIconChanger"
- 不创建桌面快捷方式：AppIconChangerSetup.exe /quiet /nodesktop
- 测试用桌面快捷方式目录：AppIconChangerSetup.exe /quiet /desktopdir="%TEMP%\DesktopLinks"
- 测试用开始菜单目录：AppIconChangerSetup.exe /quiet /startmenudir="%TEMP%\StartMenuLinks"
- 静默卸载：已安装目录\Uninstall-AppIconChanger.exe /uninstall /quiet

边界：
- 这是实验安装器，不是签名发布版。
- 当前用户安装通常不需要管理员权限。
- 不替换旧冻结包，也不修改源码目录。
'@
    [System.IO.File]::WriteAllText((Join-Path $OutputRoot 'INSTALLER_NOTE_zh-CN.txt'), $note, $utf8NoBom)

    if ($KeepBuildSource) {
        Copy-Item -LiteralPath $buildRoot -Destination (Join-Path $OutputRoot 'BuildSource') -Recurse -Force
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
Write-Host '[OK] Installer package created.'
Write-Host "Folder: $OutputRoot"
Write-Host "Setup:  $(Join-Path $OutputRoot 'AppIconChangerSetup.exe')"
if ($zipPath) {
    Write-Host "Zip:    $zipPath"
}
