using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("App Icon Changer Native Self Test / 原生自检")]
[assembly: AssemblyDescription("Native Core self-test for App Icon Changer")]
[assembly: AssemblyCompany("AppIconChanger")]
[assembly: AssemblyProduct("App Icon Changer / 应用图标更换器")]
[assembly: AssemblyVersion("0.3.2.0")]
[assembly: AssemblyFileVersion("0.3.2.0")]

internal sealed class NativeSelfTestRecord
{
    public string Name;
    public string Status;
    public double DurationSeconds;
    public string Detail;
}

internal sealed class NativeSelfTestCase
{
    public string Name;
    public Action Action;

    public NativeSelfTestCase(string name, Action action)
    {
        Name = name;
        Action = action;
    }
}

internal sealed class ReleaseManifestArtifact
{
    public string Name;
    public long Bytes;
    public string Sha256;
}

internal static class Program
{
    private const string ToolVersion = "0.3.2-beta-localization-v1";
    private const string ReportSchema = "appiconchanger.native-selftest-report.v1";
    private const string RuntimeBackend = "native-csharp";
    private const string CoreRuntime = "NativeCore";

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RtlOsVersionInfo
    {
        public uint Size;
        public uint Major;
        public uint Minor;
        public uint Build;
        public uint PlatformId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string ServicePack;
        public ushort ServicePackMajor;
        public ushort ServicePackMinor;
        public ushort SuiteMask;
        public byte ProductType;
        public byte Reserved;
    }

    [DllImport("ntdll.dll", CharSet = CharSet.Unicode)]
    private static extern int RtlGetVersion(ref RtlOsVersionInfo versionInfo);

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessBasicInformation
    {
        public IntPtr Reserved1;
        public IntPtr PebBaseAddress;
        public IntPtr Reserved2a;
        public IntPtr Reserved2b;
        public IntPtr UniqueProcessId;
        public IntPtr InheritedFromUniqueProcessId;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(
        IntPtr processHandle,
        int processInformationClass,
        ref ProcessBasicInformation processInformation,
        int processInformationLength,
        out int returnLength);

    [STAThread]
    private static int Main(string[] args)
    {
        NativeLocalizationService.Initialize(args);
        DateTime startedAt = DateTime.Now;
        Stopwatch total = Stopwatch.StartNew();
        List<NativeSelfTestRecord> records = new List<NativeSelfTestRecord>();
        string reportPath = ResolveReportPath(args);
        string installerPath = FindValue(args, "-InstallerPath", "--installer");
        string sourcePackagePath = FindValue(args, "-SourcePackage", "--source-package", "-SourceZip", "--source-zip");
        string releaseManifestPath = FindValue(args, "-ReleaseManifest", "--release-manifest");
        string regressionCasesPath = FindValue(args, "-RegressionCases", "--regression-cases");
        string fieldEvidencePath = FindValue(args, "-FieldEvidencePath", "--field-evidence");
        bool requireFieldEvidence = HasArg(args, "-RequireFieldEvidence") || HasArg(args, "--require-field-evidence");

        try
        {
            int commandExit;
            if (TryRunFieldEvidenceCommand(args, out commandExit))
            {
                return commandExit;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            List<NativeSelfTestCase> tests = new List<NativeSelfTestCase>();
            tests.Add(new NativeSelfTestCase("Shortcut and ICO / 快捷方式与 ICO", NativeShortcutService.SelfTest));
            tests.Add(new NativeSelfTestCase("Distribution safety boundary / 发行模式安全边界", NativeDistributionService.SelfTest));
            tests.Add(new NativeSelfTestCase("Application detection / 应用识别", NativeAppDetectionService.SelfTest));
            tests.Add(new NativeSelfTestCase("Authenticode risk detection / 数字签名风险识别", NativeAuthenticodeService.SelfTest));
            tests.Add(new NativeSelfTestCase("Chrome and Edge PWA / 浏览器 PWA", NativePwaService.SelfTest));
            tests.Add(new NativeSelfTestCase("EXE and runtime assets / EXE 与运行时资产", NativeExeIconService.SelfTest));
            tests.Add(new NativeSelfTestCase("Diagnostics and issue package / 诊断与问题包", NativeDiagnosticsService.SelfTest));
            tests.Add(new NativeSelfTestCase("High-DPI configuration contract / 高 DPI 配置契约", RunDpiRuntimeSelfTest));
            tests.Add(new NativeSelfTestCase("Failure analysis and regression fixture / 失败分析与回归用例", NativeIssueWorkflowService.SelfTest));
            tests.Add(new NativeSelfTestCase("Field evidence report / 现场验收报告", NativeFieldEvidenceService.SelfTest));
            tests.Add(new NativeSelfTestCase("Backup maintenance / 备份维护", NativeBackupMaintenanceService.SelfTest));
            tests.Add(new NativeSelfTestCase("Self icon updater / 自身图标更新", NativeSelfIconUpdaterService.SelfTest));
            tests.Add(new NativeSelfTestCase("Compatibility catalog / 兼容目录", NativeCompatibilityCatalog.SelfTest));
            tests.Add(new NativeSelfTestCase("Managed app profile persistence / 管理档案持久化", NativeManagedAppProfileService.SelfTest));
            tests.Add(new NativeSelfTestCase("Managed app drift detection / 应用更新与图标重置检测", NativeManagedAppDriftService.SelfTest));
            tests.Add(new NativeSelfTestCase("Managed app safe reapply / 已管理应用安全重应用", NativeManagedAppReapplyService.SelfTest));
            tests.Add(new NativeSelfTestCase("Language setting persistence / 语言设置持久化", NativeSettingsService.SelfTest));
            tests.Add(new NativeSelfTestCase("Single-language UI selection / 单语言界面选择", NativeLocalizationService.SelfTest));
            tests.Add(new NativeSelfTestCase("Production package boundary / 生产包边界", RunProductionPackageBoundarySelfTest));

            if (HasArg(args, "-SkipGuiSelfTest") || HasArg(args, "--skip-gui"))
            {
                records.Add(new NativeSelfTestRecord
                {
                    Name = "Native GUI integration and layout / 原生界面与布局",
                    Status = "skipped",
                    DurationSeconds = 0,
                    Detail = "Skipped by command-line option."
                });
                Console.WriteLine("[SKIP] Native GUI integration and layout / 原生界面与布局");
            }
            else
            {
                tests.Add(new NativeSelfTestCase("Native GUI integration and layout / 原生界面与布局", RunGuiSelfTest));
                tests.Add(new NativeSelfTestCase("PowerShell-free native launch / 无 PowerShell 环境启动", RunShellFreeNativeLaunchSelfTest));
            }

            if (!string.IsNullOrWhiteSpace(regressionCasesPath))
            {
                string resolvedRegressionCasesPath = Path.GetFullPath(regressionCasesPath);
                tests.Add(new NativeSelfTestCase(
                    "External regression fixture replay / 外部回归用例重放",
                    delegate { RunRegressionReplay(resolvedRegressionCasesPath); }));
            }

            if (!string.IsNullOrWhiteSpace(installerPath))
            {
                string resolvedInstallerPath = Path.GetFullPath(installerPath);
                tests.Add(new NativeSelfTestCase(
                    "Installer lifecycle / 安装器生命周期",
                    delegate { RunInstallerSelfTest(resolvedInstallerPath); }));
            }

            if (!string.IsNullOrWhiteSpace(sourcePackagePath))
            {
                string resolvedSourcePackagePath = Path.GetFullPath(sourcePackagePath);
                tests.Add(new NativeSelfTestCase(
                    "Source package rebuild / 源码包独立重建",
                    delegate { RunSourcePackageRebuildSelfTest(resolvedSourcePackagePath); }));
            }

            if (!string.IsNullOrWhiteSpace(releaseManifestPath))
            {
                string resolvedReleaseManifestPath = Path.GetFullPath(releaseManifestPath);
                tests.Add(new NativeSelfTestCase(
                    "Release manifest contract / 发布清单契约",
                    delegate { RunReleaseManifestSelfTest(resolvedReleaseManifestPath); }));
            }

            if (requireFieldEvidence || !string.IsNullOrWhiteSpace(fieldEvidencePath))
            {
                string resolvedFieldEvidencePath = string.IsNullOrWhiteSpace(fieldEvidencePath)
                    ? string.Empty
                    : Path.GetFullPath(fieldEvidencePath);
                tests.Add(new NativeSelfTestCase(
                    "Field evidence release gate / 现场证据发布门禁",
                    delegate { RequireFieldEvidenceReady(resolvedFieldEvidencePath); }));
            }

            foreach (NativeSelfTestCase test in tests)
            {
                RunCase(test, records);
            }
        }
        catch (Exception ex)
        {
            records.Add(new NativeSelfTestRecord
            {
                Name = "Self-test runner / 自检运行器",
                Status = "failed",
                DurationSeconds = 0,
                Detail = ex.ToString()
            });
            Console.Error.WriteLine(ex.ToString());
        }

        total.Stop();
        DateTime finishedAt = DateTime.Now;
        int failed = CountStatus(records, "failed");
        string status = failed == 0 ? "passed" : "failed";

        try
        {
            WriteJsonReport(reportPath, status, startedAt, finishedAt, total.Elapsed.TotalSeconds, records, args);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[ERROR] Unable to write self-test report: " + ex.Message);
            return 2;
        }

        Console.WriteLine();
        Console.WriteLine(failed == 0
            ? NativeLocalizationService.Text("[PASS] AppIconChanger 原生生产自检通过。", "[PASS] AppIconChanger native production self-test passed.")
            : NativeLocalizationService.Text("[FAIL] AppIconChanger 原生生产自检失败。", "[FAIL] AppIconChanger native production self-test failed."));
        Console.WriteLine(NativeLocalizationService.Text("[INFO] 报告: ", "[INFO] Report: ") + reportPath);
        return failed == 0 ? 0 : 1;
    }

    private static void RunCase(NativeSelfTestCase test, List<NativeSelfTestRecord> records)
    {
        Stopwatch timer = Stopwatch.StartNew();
        NativeSelfTestRecord record = new NativeSelfTestRecord();
        record.Name = test.Name;
        record.Status = "passed";
        record.Detail = string.Empty;

        string displayName = NativeLocalizationService.LocalizeDisplayText(test.Name);
        Console.WriteLine("[TEST] " + displayName);
        try
        {
            test.Action();
            Console.WriteLine("[PASS] " + displayName);
        }
        catch (Exception ex)
        {
            record.Status = "failed";
            record.Detail = ex.ToString();
            Console.Error.WriteLine("[FAIL] " + displayName);
            Console.Error.WriteLine(ex.Message);
        }
        finally
        {
            timer.Stop();
            record.DurationSeconds = timer.Elapsed.TotalSeconds;
            records.Add(record);
        }
    }

    private static void RunProductionPackageBoundarySelfTest()
    {
        string root = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
        string[] requiredFiles = new string[]
        {
            "AppIconChanger.exe",
            "AppIconChanger.exe.config",
            "AppIconChanger-SelfTest.exe",
            "AppIconChanger-SelfTest.exe.config",
            "AppIconChanger-Updater.exe",
            "AppIconChanger-Updater.exe.config",
            Path.Combine("Resources", "ProductIcon.ico"),
            Path.Combine("Resources", "Fonts", "MaoKenTangYuan.ttf"),
            Path.Combine("Resources", "Fonts", "OFL-MaoKenTangYuan.txt")
        };

        foreach (string relative in requiredFiles)
        {
            string path = Path.Combine(root, relative);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("Production package is missing a required native file.", path);
            }
        }

        string[] forbiddenExtensions = new string[]
        {
            ".ps1", ".psm1", ".psd1", ".cmd", ".bat", ".vbs", ".pdb", ".dll"
        };
        List<string> violations = new List<string>();

        foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
        {
            string relative = GetRelativePath(root, file);
            string extension = Path.GetExtension(file);
            foreach (string forbidden in forbiddenExtensions)
            {
                if (string.Equals(extension, forbidden, StringComparison.OrdinalIgnoreCase))
                {
                    violations.Add(relative);
                    break;
                }
            }
        }

        foreach (string directory in Directory.GetDirectories(root, "*", SearchOption.AllDirectories))
        {
            string name = Path.GetFileName(directory);
            if (string.Equals(name, "bin", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "obj", StringComparison.OrdinalIgnoreCase))
            {
                violations.Add(GetRelativePath(root, directory) + Path.DirectorySeparatorChar);
            }
        }

        if (violations.Count > 0)
        {
            violations.Sort(StringComparer.OrdinalIgnoreCase);
            int take = Math.Min(violations.Count, 20);
            StringBuilder message = new StringBuilder();
            message.AppendLine("Production package contains forbidden script/debug/runtime entries:");
            for (int i = 0; i < take; i++)
            {
                message.AppendLine("- " + violations[i]);
            }
            if (violations.Count > take)
            {
                message.AppendLine("- ... " + (violations.Count - take).ToString(CultureInfo.InvariantCulture) + " more");
            }
            throw new InvalidOperationException(message.ToString());
        }
    }

    private static void RunDpiRuntimeSelfTest()
    {
        NativeDpiService.AssertConfigurationFile();
        NativeDpiService.SelfTest();
    }

    private static string GetRelativePath(string root, string path)
    {
        string fullRoot = Path.GetFullPath(root);
        if (!fullRoot.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal) &&
            !fullRoot.EndsWith(Path.AltDirectorySeparatorChar.ToString(), StringComparison.Ordinal))
        {
            fullRoot += Path.DirectorySeparatorChar;
        }

        string fullPath = Path.GetFullPath(path);
        return fullPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase)
            ? fullPath.Substring(fullRoot.Length)
            : fullPath;
    }

    private static void RunGuiSelfTest()
    {
        string guiPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "AppIconChanger.exe");
        if (!File.Exists(guiPath))
        {
            throw new FileNotFoundException("The sibling native GUI executable was not found.", guiPath);
        }

        RunGuiSelfTestLanguage(guiPath, NativeSettingsService.ChineseLanguage);
        RunGuiSelfTestLanguage(guiPath, NativeSettingsService.EnglishLanguage);
    }

    private static void RunGuiSelfTestLanguage(string guiPath, string language)
    {
        ProcessStartInfo startInfo = new ProcessStartInfo();
        startInfo.FileName = guiPath;
        startInfo.Arguments = "-SelfTest --language=" + language;
        startInfo.UseShellExecute = false;
        startInfo.CreateNoWindow = true;
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;

        using (Process process = Process.Start(startInfo))
        {
            string stdout = process.StandardOutput.ReadToEnd();
            string stderr = process.StandardError.ReadToEnd();
            if (!process.WaitForExit(60000))
            {
                try { process.Kill(); } catch { }
                throw new TimeoutException("Native GUI self-test exceeded 60 seconds for " + language + ".");
            }
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    "Native GUI self-test exited with code " + process.ExitCode + " for " + language + ".\r\n" + stdout + "\r\n" + stderr);
            }
        }
    }

    private static void RunShellFreeNativeLaunchSelfTest()
    {
        string guiPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "AppIconChanger.exe");
        if (!File.Exists(guiPath))
        {
            throw new FileNotFoundException("The sibling native GUI executable was not found.", guiPath);
        }

        ProcessStartInfo startInfo = new ProcessStartInfo();
        startInfo.FileName = guiPath;
        startInfo.Arguments = "-SelfTest";
        startInfo.UseShellExecute = false;
        startInfo.CreateNoWindow = true;
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;

        startInfo.EnvironmentVariables["PATH"] = GetMinimalNonPowerShellPath();
        startInfo.EnvironmentVariables["PSModulePath"] = string.Empty;
        startInfo.EnvironmentVariables["POWERSHELL_DISTRIBUTION_CHANNEL"] = string.Empty;
        startInfo.EnvironmentVariables["APPICONCHANGER_NO_POWERSHELL_SELFTEST"] = "1";

        using (Process process = Process.Start(startInfo))
        {
            if (process == null)
            {
                throw new InvalidOperationException("Unable to start native GUI self-test without PowerShell environment.");
            }
            string forbiddenChildProcess = string.Empty;
            Stopwatch monitor = Stopwatch.StartNew();
            while (!process.HasExited && monitor.ElapsedMilliseconds < 60000)
            {
                forbiddenChildProcess = FindForbiddenShellHostDescendant(process.Id);
                if (!string.IsNullOrWhiteSpace(forbiddenChildProcess))
                {
                    try { process.Kill(); } catch { }
                    throw new InvalidOperationException("Native GUI started a forbidden shell-host child process during self-test: " + forbiddenChildProcess);
                }
                System.Threading.Thread.Sleep(100);
            }
            if (!process.HasExited)
            {
                try { process.Kill(); } catch { }
                throw new TimeoutException("PowerShell-free native GUI self-test exceeded 60 seconds.");
            }
            string stdout = process.StandardOutput.ReadToEnd();
            string stderr = process.StandardError.ReadToEnd();
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    "PowerShell-free native GUI self-test exited with code " + process.ExitCode + ".\r\n" + stdout + "\r\n" + stderr);
            }
            if (stdout.IndexOf("Native GUI and Core self-test passed.", StringComparison.OrdinalIgnoreCase) < 0)
            {
                throw new InvalidOperationException("PowerShell-free native GUI self-test did not report success.\r\n" + stdout + "\r\n" + stderr);
            }
        }
    }

    private static string FindForbiddenShellHostDescendant(int rootProcessId)
    {
        Dictionary<int, int> parentCache = new Dictionary<int, int>();
        Process[] processes;
        try
        {
            processes = Process.GetProcesses();
        }
        catch
        {
            return string.Empty;
        }

        foreach (Process candidate in processes)
        {
            try
            {
                string name = candidate.ProcessName;
                if (!IsForbiddenShellHostName(name)) continue;
                if (IsDescendantProcess(candidate.Id, rootProcessId, parentCache))
                {
                    return name + ".exe pid=" + candidate.Id.ToString(CultureInfo.InvariantCulture);
                }
            }
            catch
            {
            }
            finally
            {
                try { candidate.Dispose(); } catch { }
            }
        }
        return string.Empty;
    }

    private static string FindForbiddenPowerShellDescendant(int rootProcessId)
    {
        return FindForbiddenShellHostDescendant(rootProcessId);
    }

    private static bool IsForbiddenShellHostName(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;
        return string.Equals(processName, "cmd", StringComparison.OrdinalIgnoreCase) ||
            IsForbiddenPowerShellHostName(processName);
    }

    private static bool IsForbiddenPowerShellHostName(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;
        return string.Equals(processName, "powershell", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(processName, "pwsh", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(processName, "powershell_ise", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsDescendantProcess(int candidateProcessId, int rootProcessId, Dictionary<int, int> parentCache)
    {
        int current = candidateProcessId;
        HashSet<int> seen = new HashSet<int>();
        for (int depth = 0; depth < 24; depth++)
        {
            if (current == rootProcessId) return true;
            if (current <= 0 || seen.Contains(current)) return false;
            seen.Add(current);

            int parent;
            if (!parentCache.TryGetValue(current, out parent))
            {
                parent = GetParentProcessId(current);
                parentCache[current] = parent;
            }
            current = parent;
        }
        return false;
    }

    private static int GetParentProcessId(int processId)
    {
        try
        {
            using (Process process = Process.GetProcessById(processId))
            {
                ProcessBasicInformation info = new ProcessBasicInformation();
                int returnLength;
                int status = NtQueryInformationProcess(
                    process.Handle,
                    0,
                    ref info,
                    Marshal.SizeOf(typeof(ProcessBasicInformation)),
                    out returnLength);
                if (status != 0) return 0;
                return unchecked((int)info.InheritedFromUniqueProcessId.ToInt64());
            }
        }
        catch
        {
            return 0;
        }
    }

    private static string GetMinimalNonPowerShellPath()
    {
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        List<string> entries = new List<string>();
        if (!string.IsNullOrWhiteSpace(system)) entries.Add(system);
        if (!string.IsNullOrWhiteSpace(windows)) entries.Add(windows);
        return string.Join(Path.PathSeparator.ToString(), entries.ToArray());
    }

    private static void RunInstallerSelfTest(string installerPath)
    {
        if (!File.Exists(installerPath))
        {
            throw new FileNotFoundException("The native installer was not found.", installerPath);
        }

        string root = Path.Combine(Path.GetTempPath(), "AppIconChanger-NativeInstaller-Test-" + Guid.NewGuid().ToString("N"));
        string installBase = Path.Combine(root, "Install");
        string installDir = Path.Combine(installBase, "AppIconChanger");
        string desktopDir = Path.Combine(root, "Desktop");
        string startMenuDir = Path.Combine(root, "StartMenu");
        string reportDir = Path.Combine(root, "Reports");
        string readOnlySourceDir = Path.Combine(root, "ReadOnly-Zip-Source");
        string readOnlyInstallerPath = Path.Combine(readOnlySourceDir, "AppIconChangerSetup.exe");
        string installedReport = Path.Combine(reportDir, "installed-selftest.json");
        string obsoleteFile = Path.Combine(installDir, "Legacy-Obsolete-Entry.exe");
        string preservedBackupDir = Path.Combine(installDir, "AppIconChanger_Backups");
        string preservedBackupFile = Path.Combine(preservedBackupDir, "preserve-user-backup.txt");
        string settingsRoot = Path.Combine(root, "SettingsRoot");
        string previousSettingsRoot = Environment.GetEnvironmentVariable("APPICONCHANGER_SETTINGS_ROOT");
        string registryBefore = CaptureUninstallRegistryState();
        bool succeeded = false;

        Directory.CreateDirectory(desktopDir);
        Directory.CreateDirectory(startMenuDir);
        Directory.CreateDirectory(reportDir);
        Directory.CreateDirectory(readOnlySourceDir);
        Directory.CreateDirectory(installDir);
        Directory.CreateDirectory(preservedBackupDir);
        File.Copy(installerPath, readOnlyInstallerPath, true);
        File.SetAttributes(readOnlyInstallerPath, File.GetAttributes(readOnlyInstallerPath) | FileAttributes.ReadOnly);
        File.WriteAllText(obsoleteFile, "obsolete installer entry");
        File.WriteAllText(preservedBackupFile, "preserve user backup");
        File.WriteAllLines(Path.Combine(installDir, "AppIconChanger.install-manifest.txt"), new string[] { "Legacy-Obsolete-Entry.exe" });
        Environment.SetEnvironmentVariable("APPICONCHANGER_SETTINGS_ROOT", settingsRoot);

        try
        {
            string installArgumentsBase = "/quiet /testisolated /testuiinstallbridge" +
                " /dir=" + QuoteArgument(installBase) +
                " /desktopdir=" + QuoteArgument(desktopDir) +
                " /startmenudir=" + QuoteArgument(startMenuDir);
            string installArguments = installArgumentsBase + " --language=en-US";
            int installExit = RunProcess(readOnlyInstallerPath, installArguments, 120000);
            if (installExit != 0)
            {
                throw new InvalidOperationException("Native installer exited with code " + installExit + ".");
            }
            AssertPersistedLanguage(NativeSettingsService.EnglishLanguage, "initial English installation");

            AssertRegistryUnchanged(registryBefore, "installation");
            AssertFileExists(Path.Combine(installDir, "AppIconChanger.exe"));
            AssertFileExists(Path.Combine(installDir, "AppIconChanger.exe.config"));
            AssertFileExists(Path.Combine(installDir, "AppIconChanger-SelfTest.exe"));
            AssertFileExists(Path.Combine(installDir, "AppIconChanger-SelfTest.exe.config"));
            AssertFileExists(Path.Combine(installDir, "AppIconChanger-Updater.exe"));
            AssertFileExists(Path.Combine(installDir, "AppIconChanger-Updater.exe.config"));
            string uninstallerPath = Path.Combine(installDir, "Uninstall-AppIconChanger.exe");
            string guiPath = Path.Combine(installDir, "AppIconChanger.exe");
            string guiConfigPath = Path.Combine(installDir, "AppIconChanger.exe.config");
            string installManifestPath = Path.Combine(installDir, "AppIconChanger.install-manifest.txt");
            AssertFileExists(uninstallerPath);
            AssertFileExists(Path.Combine(installDir, "Resources", "ProductIcon.ico"));
            AssertFileNotReadOnly(uninstallerPath, "A read-only installer source propagated its attribute to the installed uninstaller.");
            if (File.Exists(obsoleteFile))
            {
                throw new InvalidOperationException("Overlay installation did not remove an obsolete file from the previous install manifest.");
            }
            AssertFileExists(preservedBackupFile);

            string installManifestText = File.ReadAllText(installManifestPath);
            if (installManifestText.IndexOf("AppIconChanger.exe.config", StringComparison.OrdinalIgnoreCase) < 0 ||
                installManifestText.IndexOf("AppIconChanger-SelfTest.exe.config", StringComparison.OrdinalIgnoreCase) < 0 ||
                installManifestText.IndexOf("AppIconChanger-Updater.exe.config", StringComparison.OrdinalIgnoreCase) < 0)
            {
                throw new InvalidOperationException("Installed manifest does not track all high-DPI configuration files.");
            }

            File.SetAttributes(uninstallerPath, File.GetAttributes(uninstallerPath) | FileAttributes.ReadOnly);
            File.SetAttributes(guiConfigPath, File.GetAttributes(guiConfigPath) | FileAttributes.ReadOnly);
            int readOnlyUpgradeExit = RunProcess(readOnlyInstallerPath, installArgumentsBase, 120000);
            if (readOnlyUpgradeExit != 0)
            {
                throw new InvalidOperationException("Read-only overlay upgrade exited with code " + readOnlyUpgradeExit + ".");
            }
            AssertPersistedLanguage(NativeSettingsService.EnglishLanguage, "upgrade without an explicit language");
            AssertFileNotReadOnly(uninstallerPath, "Overlay upgrade did not normalize the old uninstaller attributes.");
            AssertFileNotReadOnly(guiConfigPath, "Overlay upgrade did not normalize a read-only installed payload file.");
            AssertNoInstallerScratchDirectories(installDir);

            File.WriteAllText(guiConfigPath, "rollback-contract-marker", Encoding.UTF8);
            File.SetAttributes(guiConfigPath, File.GetAttributes(guiConfigPath) | FileAttributes.ReadOnly);
            string guiHashBeforeFailure = ComputeSha256(guiPath);
            string configHashBeforeFailure = ComputeSha256(guiConfigPath);
            string uninstallerHashBeforeFailure = ComputeSha256(uninstallerPath);
            string manifestHashBeforeFailure = ComputeSha256(installManifestPath);
            FileAttributes configAttributesBeforeFailure = File.GetAttributes(guiConfigPath);
            int injectedFailureExit = RunProcess(readOnlyInstallerPath, installArguments + " /testfailafter=6", 120000);
            if (injectedFailureExit == 0)
            {
                throw new InvalidOperationException("Injected installer transaction failure unexpectedly succeeded.");
            }
            if (!string.Equals(ComputeSha256(guiPath), guiHashBeforeFailure, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(ComputeSha256(guiConfigPath), configHashBeforeFailure, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(ComputeSha256(uninstallerPath), uninstallerHashBeforeFailure, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(ComputeSha256(installManifestPath), manifestHashBeforeFailure, StringComparison.OrdinalIgnoreCase) ||
                File.GetAttributes(guiConfigPath) != configAttributesBeforeFailure)
            {
                throw new InvalidOperationException("Installer transaction rollback did not restore the original files and attributes exactly.");
            }
            AssertNoInstallerScratchDirectories(installDir);

            int postRollbackUpgradeExit = RunProcess(readOnlyInstallerPath, installArgumentsBase + " --language=zh-CN", 120000);
            if (postRollbackUpgradeExit != 0)
            {
                throw new InvalidOperationException("Post-rollback repair upgrade exited with code " + postRollbackUpgradeExit + ".");
            }
            AssertPersistedLanguage(NativeSettingsService.ChineseLanguage, "explicit Chinese upgrade");
            AssertFileNotReadOnly(guiConfigPath, "Post-rollback repair did not normalize the restored configuration file.");
            AssertNoInstallerScratchDirectories(installDir);

            if (Directory.GetFiles(installDir, "*.ps1", SearchOption.AllDirectories).Length != 0)
            {
                throw new InvalidOperationException("Isolated installation unexpectedly contains PowerShell scripts.");
            }

            string desktopShortcut = Path.Combine(desktopDir, "App Icon Changer.lnk");
            string startMenuFolder = Path.Combine(startMenuDir, "App Icon Changer");
            string uninstallShortcut = Path.Combine(startMenuFolder, "卸载 App Icon Changer.lnk");
            AssertFileExists(desktopShortcut);
            AssertFileExists(uninstallShortcut);
            if (File.Exists(Path.Combine(startMenuFolder, "Uninstall App Icon Changer.lnk")) ||
                File.Exists(Path.Combine(startMenuFolder, "Run Self Test.lnk")))
            {
                throw new InvalidOperationException("Language-switch upgrade left stale English Start menu shortcuts.");
            }
            if (Directory.GetFiles(startMenuDir, "*.lnk", SearchOption.AllDirectories).Length != 3)
            {
                throw new InvalidOperationException("Isolated installation did not create exactly three Start menu shortcuts.");
            }

            string desktopTarget = ReadShortcutString(desktopShortcut, "TargetPath");
            string desktopIcon = NativeShortcutService.ReadShortcutIconLocationValue(desktopShortcut);
            if (!string.Equals(Path.GetFullPath(desktopTarget), Path.GetFullPath(guiPath), StringComparison.OrdinalIgnoreCase) ||
                desktopIcon.IndexOf(guiPath, StringComparison.OrdinalIgnoreCase) < 0)
            {
                throw new InvalidOperationException("Installed desktop shortcut target or icon location is incorrect.");
            }

            string uninstallArguments = ReadShortcutString(uninstallShortcut, "Arguments");
            if (uninstallArguments.IndexOf("/testisolated", StringComparison.OrdinalIgnoreCase) < 0 ||
                uninstallArguments.IndexOf(installDir, StringComparison.OrdinalIgnoreCase) < 0)
            {
                throw new InvalidOperationException("Isolated uninstall shortcut does not preserve safe test parameters.");
            }

            string selfTestPath = Path.Combine(installDir, "AppIconChanger-SelfTest.exe");
            int selfTestExit = RunProcess(selfTestPath, "-ReportPath " + QuoteArgument(installedReport), 180000);
            if (selfTestExit != 0 || !File.Exists(installedReport))
            {
                throw new InvalidOperationException("Installed native self-test failed with code " + selfTestExit + ".");
            }

            string installedReportText = File.ReadAllText(installedReport);
            if (!ReportHasTopLevelBoolean(installedReportText, "PowerShellRequired", false) ||
                installedReportText.IndexOf("\"RuntimeBackend\": \"native-csharp\"", StringComparison.Ordinal) < 0 ||
                installedReportText.IndexOf("\"CoreRuntime\": \"NativeCore\"", StringComparison.Ordinal) < 0 ||
                installedReportText.IndexOf("\"PowerShellBackendAllowed\": false", StringComparison.Ordinal) < 0 ||
                installedReportText.IndexOf("\"PowerShellChildProcessGuardPassed\": true", StringComparison.Ordinal) < 0 ||
                installedReportText.IndexOf("\"ShellHostChildProcessGuardPassed\": true", StringComparison.Ordinal) < 0 ||
                !ReportHasPassedRecord(installedReportText, "PowerShell-free native launch"))
            {
                throw new InvalidOperationException("Installed self-test report did not confirm the Native Core backend, shell-host-free launch and child-process guard tests passed.");
            }

            Directory.Delete(preservedBackupDir, true);
            string uninstallProcessArguments = "/uninstall /quiet /testisolated" +
                " /dir=" + QuoteArgument(installDir) +
                " /desktopdir=" + QuoteArgument(desktopDir) +
                " /startmenudir=" + QuoteArgument(startMenuDir);
            int uninstallExit = RunProcess(uninstallerPath, uninstallProcessArguments, 120000);
            if (uninstallExit != 0)
            {
                throw new InvalidOperationException("Native uninstaller exited with code " + uninstallExit + ".");
            }

            WaitForDirectoryRemoval(installDir, 15000);
            AssertRegistryUnchanged(registryBefore, "uninstallation");
            if (Directory.Exists(installDir) || File.Exists(desktopShortcut) || Directory.GetFiles(startMenuDir, "*.lnk", SearchOption.AllDirectories).Length != 0)
            {
                throw new InvalidOperationException("Isolated uninstall left installed files or shortcuts behind.");
            }
            if (!File.Exists(installedReport))
            {
                throw new InvalidOperationException("Isolated uninstall removed the external self-test report.");
            }

            succeeded = true;
        }
        finally
        {
            if (!succeeded)
            {
                TryRunEmergencyUninstall(installDir, desktopDir, startMenuDir);
            }
            Environment.SetEnvironmentVariable("APPICONCHANGER_SETTINGS_ROOT", previousSettingsRoot);
            SafeDeleteTestRoot(root);
        }
    }

    private static void AssertPersistedLanguage(string expected, string stage)
    {
        string actual;
        if (!NativeSettingsService.TryReadLanguage(out actual) ||
            !string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Installer language setting was not preserved during " + stage + ". Expected " + expected + ", actual " + (actual ?? "<none>") + ".");
        }
    }

    private static void RunSourcePackageRebuildSelfTest(string sourcePackagePath)
    {
        if (!File.Exists(sourcePackagePath))
        {
            throw new FileNotFoundException("The source package ZIP was not found.", sourcePackagePath);
        }

        string msbuild = FindMsBuild();
        string root = Path.Combine(Path.GetTempPath(), "AppIconChanger-SourceRebuild-Test-" + Guid.NewGuid().ToString("N"));
        string sourceRoot = Path.Combine(root, "Source");
        string outputRoot = Path.Combine(root, "Output");
        try
        {
            Directory.CreateDirectory(sourceRoot);
            Directory.CreateDirectory(outputRoot);
            ZipFile.ExtractToDirectory(sourcePackagePath, sourceRoot);

            string project = Path.Combine(sourceRoot, "AppIconChanger.Native.proj");
            AssertFileExists(project);
            AssertFileExists(Path.Combine(sourceRoot, "NativeGui", "Program.cs"));
            AssertFileExists(Path.Combine(sourceRoot, "NativeSelfTest", "Program.cs"));
            AssertFileExists(Path.Combine(sourceRoot, "NativeBuildTools", "Program.cs"));
            string sourceRegressionCases = Path.Combine(sourceRoot, "RegressionCases");
            AssertFileExists(Path.Combine(sourceRegressionCases, "README.md"));
            AssertFileExists(Path.Combine(sourceRegressionCases, "standard-lnk-cache-stale", "case.json"));
            AssertFileExists(Path.Combine(sourceRegressionCases, "standard-exe-no-group-icon", "case.json"));
            AssertFileExists(Path.Combine(sourceRegressionCases, "flutter-runtime-file-in-use", "case.json"));
            AssertFileExists(Path.Combine(sourceRegressionCases, "squirrel-update-cache", "case.json"));
            AssertFileExists(Path.Combine(sourceRegressionCases, "chrome-pwa-cache", "case.json"));
            AssertFileExists(Path.Combine(sourceRegressionCases, "edge-pwa-path-missing", "case.json"));
            AssertFileExists(Path.Combine(sourceRegressionCases, "msix-uwp-diagnostics-only", "case.json"));
            AssertFileExists(Path.Combine(sourceRegressionCases, "unsupported-invalid-image", "case.json"));
            AssertFileExists(Path.Combine(sourceRegressionCases, "system-launcher-access-cache", "case.json"));
            RunRegressionReplay(sourceRegressionCases);

            string arguments =
                QuoteArgument(project) +
                " /nologo /m /t:Package /p:Configuration=Release /p:OutputRoot=" + QuoteArgument(outputRoot);
            int buildExit = RunProcess(msbuild, arguments, 180000);
            if (buildExit != 0)
            {
                throw new InvalidOperationException("Source package rebuild failed with MSBuild exit code " + buildExit + ".");
            }

            AssertFileExists(Path.Combine(outputRoot, "AppIconChanger.exe"));
            AssertFileExists(Path.Combine(outputRoot, "AppIconChanger-SelfTest.exe"));
            AssertFileExists(Path.Combine(outputRoot, "AppIconChanger-Updater.exe"));
            AssertFileExists(Path.Combine(outputRoot, "Resources", "ProductIcon.ico"));
            AssertNoForbiddenProductionEntries(outputRoot);
        }
        finally
        {
            SafeDeleteSourceRebuildRoot(root);
        }
    }

    private static void RunReleaseManifestSelfTest(string manifestPath)
    {
        if (!File.Exists(manifestPath))
        {
            throw new FileNotFoundException("The release manifest JSON was not found.", manifestPath);
        }

        string manifestFullPath = Path.GetFullPath(manifestPath);
        string manifestDirectory = Path.GetDirectoryName(manifestFullPath);
        string text = File.ReadAllText(manifestFullPath, Encoding.UTF8);
        ValidateReleaseManifestContract(text);

        List<ReleaseManifestArtifact> artifacts = ParseReleaseManifestArtifacts(text);
        if (artifacts.Count != 3)
        {
            throw new InvalidDataException("Release manifest must list exactly three artifacts: EXE, installer and source ZIP. Actual: " + artifacts.Count.ToString(CultureInfo.InvariantCulture));
        }

        bool hasExe = false;
        bool hasInstaller = false;
        bool hasSource = false;
        foreach (ReleaseManifestArtifact artifact in artifacts)
        {
            if (artifact.Name.StartsWith("AppIconChanger-Exe-", StringComparison.OrdinalIgnoreCase)) hasExe = true;
            if (artifact.Name.StartsWith("AppIconChanger-Installer-", StringComparison.OrdinalIgnoreCase)) hasInstaller = true;
            if (artifact.Name.StartsWith("AppIconChanger-Source-", StringComparison.OrdinalIgnoreCase)) hasSource = true;

            string artifactPath = Path.Combine(manifestDirectory, artifact.Name);
            if (!File.Exists(artifactPath))
            {
                throw new FileNotFoundException("Release manifest artifact is missing beside the manifest.", artifactPath);
            }

            FileInfo file = new FileInfo(artifactPath);
            if (file.Length != artifact.Bytes)
            {
                throw new InvalidDataException("Release manifest byte count is stale for " + artifact.Name + ". Expected " + artifact.Bytes.ToString(CultureInfo.InvariantCulture) + ", actual " + file.Length.ToString(CultureInfo.InvariantCulture) + ".");
            }

            string actualSha256 = ComputeSha256(file.FullName);
            if (!string.Equals(actualSha256, artifact.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Release manifest SHA256 is stale for " + artifact.Name + ".");
            }
        }

        if (!hasExe || !hasInstaller || !hasSource)
        {
            throw new InvalidDataException("Release manifest artifacts must include EXE, installer and source ZIP entries.");
        }
    }

    private static void ValidateReleaseManifestContract(string text)
    {
        AssertContains(text, "\"SchemaVersion\": \"appiconchanger.release-manifest.v1\"", "Release manifest schema is missing or unsupported.");
        AssertContains(text, "\"RuntimeBackend\": \"native-csharp\"", "Release manifest does not declare the native C# runtime backend.");
        AssertContains(text, "\"CoreRuntime\": \"NativeCore\"", "Release manifest does not declare NativeCore.");
        AssertContains(text, "\"PowerShellBackendAllowed\": false", "Release manifest must disallow the PowerShell backend.");
        AssertContains(text, "\"PowerShellRequired\": false", "Release manifest must declare PowerShellRequired=false.");
        AssertContains(text, "\"Authenticode\": {", "Release manifest is missing the Authenticode policy.");
        AssertContains(text, "\"RequiredForPublicRelease\": true", "Authenticode must be required for public release.");
        AssertContains(text, "\"AppliedDuringBuild\":", "Release manifest must record whether Authenticode was applied during this build.");
        AssertContains(text, "\"DigestAlgorithm\": \"SHA256\"", "Authenticode digest algorithm must be SHA256.");
        AssertContains(text, "\"TimestampProtocol\": \"RFC3161\"", "Authenticode timestamp protocol must be RFC3161.");
        AssertContains(text, "\"VerificationPolicy\": \"signtool verify /pa /all /v\"", "Release manifest is missing the Authenticode verification policy.");
        AssertContains(text, "\"RuntimeBoundary\": {", "Release manifest is missing RuntimeBoundary.");
        AssertContains(text, "\"ProductionPackageScriptEntriesAllowed\": false", "RuntimeBoundary must disallow production script entries.");
        AssertContains(text, "\"ShellHostChildProcessesAllowed\": false", "RuntimeBoundary must disallow shell host child processes.");
        AssertContains(text, "\"ForbiddenBackendHosts\": [", "RuntimeBoundary is missing ForbiddenBackendHosts.");
        AssertContains(text, "\"cmd.exe\"", "ForbiddenBackendHosts must include cmd.exe.");
        AssertContains(text, "\"powershell.exe\"", "ForbiddenBackendHosts must include powershell.exe.");
        AssertContains(text, "\"pwsh.exe\"", "ForbiddenBackendHosts must include pwsh.exe.");
        AssertContains(text, "\"powershell_ise.exe\"", "ForbiddenBackendHosts must include powershell_ise.exe.");
        AssertContains(text, "\"AllowedProductionChildProcessPurposes\": [", "RuntimeBoundary is missing allowed child process purposes.");
        AssertContains(text, "\"native-uac-self-elevation\"", "Allowed child process purposes must include native UAC self-elevation.");
        AssertContains(text, "\"native-self-icon-updater\"", "Allowed child process purposes must include native self-icon updater.");
        AssertContains(text, "\"native-self-icon-worker\"", "Allowed child process purposes must include native self-icon worker.");
        AssertContains(text, "\"native-self-relaunch\"", "Allowed child process purposes must include native self relaunch.");
        AssertContains(text, "\"native-uninstall-cleanup\"", "Allowed child process purposes must include native uninstall cleanup.");
        AssertContains(text, "\"explorer-select-output\"", "Allowed child process purposes must include Explorer output selection.");
        AssertContains(text, "\"ie4uinit-icon-cache-refresh\"", "Allowed child process purposes must include ie4uinit cache refresh.");
        AssertContains(text, "\"AllowedProductionChildProcessExecutables\": [", "RuntimeBoundary is missing allowed child process executable patterns.");
        AssertContains(text, "\"AppIconChanger.exe\"", "Allowed child process executables must include native self-elevation.");
        AssertContains(text, "\"AppIconChanger-Updater.exe\"", "Allowed child process executables must include the native updater.");
        AssertContains(text, "\"AppIconChanger-Updater-Worker.exe\"", "Allowed child process executables must include the native updater worker.");
        AssertContains(text, "\"AppIconChanger-UninstallCleanup-*.exe\"", "Allowed child process executables must include native uninstall cleanup.");
        AssertContains(text, "\"explorer.exe\"", "Allowed child process executables must include Explorer output selection.");
        AssertContains(text, "\"ie4uinit.exe\"", "Allowed child process executables must include ie4uinit cache refresh.");
        AssertContains(text, "\"AllowedProductionChildProcessLedger\": [", "RuntimeBoundary is missing the allowed child process ledger.");
        AssertContains(text, "\"ShellHost\": false", "Allowed child process ledger must explicitly reject shell-host purposes.");
        AssertContains(text, "\"production-child-process-ledger\"", "RuntimeBoundary evidence must include the child process ledger.");
        AssertContains(text, "\"NativeRuntimeBoundaryVerified\": true", "Release manifest must record native runtime boundary verification.");
        AssertContains(text, "\"ReleaseZipBoundaryVerified\": true", "Release manifest must record release ZIP boundary verification.");
        AssertContains(text, "\"ProductionPackageBoundaryVerified\": true", "Release manifest must record production package boundary verification.");
        AssertContains(text, "\"ManagedAppUpdatePolicy\": {", "Release manifest is missing the managed-app update policy.");
        AssertContains(text, "\"BackgroundWatcher\": false", "Managed-app policy must prohibit a background watcher.");
        AssertContains(text, "\"SilentReapply\": false", "Managed-app policy must prohibit silent reapply.");
        AssertContains(text, "\"BackupBeforeReapply\": true", "Managed-app policy must require a backup before reapply.");
        AssertContains(text, "\"ProtectedTargetsDiagnosticsOnly\": true", "Managed-app policy must keep protected targets diagnostics-only.");
        AssertContains(text, "\"FieldEvidenceRequirements\": {", "Release manifest is missing field evidence requirements.");
        AssertContains(text, "\"StrongEvidenceReferenceRequired\": true", "Field evidence requirements must require strong evidence references.");
        AssertContains(text, "\"RequiredOsFamilies\": [", "Field evidence requirements are missing OS families.");
        AssertContains(text, "\"windows-10\"", "Field evidence requirements must include Windows 10.");
        AssertContains(text, "\"windows-11\"", "Field evidence requirements must include Windows 11.");
        AssertContains(text, "\"RequiredApplicationCategories\": [", "Field evidence requirements are missing application categories.");
        AssertContains(text, "\"standard-software\"", "Field evidence requirements must include standard software.");
        AssertContains(text, "\"flutter\"", "Field evidence requirements must include Flutter.");
        AssertContains(text, "\"electron-squirrel\"", "Field evidence requirements must include Electron/Squirrel.");
        AssertContains(text, "\"browser-pwa\"", "Field evidence requirements must include browser PWA.");
        AssertContains(text, "\"wsl-system-launcher\"", "Field evidence requirements must include WSL/system launcher.");
        AssertContains(text, "\"program-files\"", "Field evidence requirements must include Program Files software.");
        AssertContains(text, "\"RequiredDpiScales\": [", "Field evidence requirements are missing DPI scales.");
        AssertContains(text, "100", "Field evidence requirements must include 100 DPI.");
        AssertContains(text, "125", "Field evidence requirements must include 125 DPI.");
        AssertContains(text, "150", "Field evidence requirements must include 150 DPI.");
        AssertContains(text, "200", "Field evidence requirements must include 200 DPI.");
        AssertContains(text, "\"RequiredPrivilegeModes\": [", "Field evidence requirements are missing privilege modes.");
        AssertContains(text, "\"standard-user\"", "Field evidence requirements must include standard user mode.");
        AssertContains(text, "\"administrator\"", "Field evidence requirements must include administrator mode.");
        AssertContains(text, "\"RequiredSecurityPrompts\": [", "Field evidence requirements are missing security prompts.");
        AssertContains(text, "\"smartscreen-defender\"", "Field evidence requirements must include SmartScreen / Defender.");
        AssertContains(text, "\"uac-cancel\"", "Field evidence requirements must include UAC cancel.");
        AssertContains(text, "\"AcceptedEvidenceReferenceFormats\": [", "Field evidence requirements are missing accepted evidence reference formats.");
        AssertContains(text, "\"selftest-sha256=<64 hex>\"", "Accepted evidence references must include selftest SHA256.");
        AssertContains(text, "\"screenshot-sha256=<64 hex>\"", "Accepted evidence references must include screenshot SHA256.");
        AssertContains(text, "\"diagnostics-sha256=<64 hex>\"", "Accepted evidence references must include diagnostics SHA256.");
        AssertContains(text, "\"issuepackage-sha256=<64 hex>\"", "Accepted evidence references must include issue package SHA256.");
        AssertContains(text, "\"https://...\"", "Accepted evidence references must include HTTPS evidence links.");
        AssertContains(text, "\"ReleaseReady\": false", "A raw release manifest must remain ReleaseReady=false until self-test and field evidence pass.");
        AssertContains(text, "\"ReadyToPublish\": false", "A raw release manifest must remain ReadyToPublish=false until self-test and field evidence pass.");
        AssertContains(text, "\"MissingEvidence\": [", "Release manifest is missing MissingEvidence.");
        AssertContains(text, "\"external-field-evidence-not-provided\"", "Release manifest must explicitly require external field evidence.");
        AssertContains(text, "\"field-evidence-os-windows-10\"", "Release manifest must require Windows 10 field evidence.");
        AssertContains(text, "\"field-evidence-os-windows-11\"", "Release manifest must require Windows 11 field evidence.");
        AssertContains(text, "\"field-evidence-application-categories\"", "Release manifest must require application-category field evidence.");
        AssertContains(text, "\"field-evidence-dpi-100-125-150-200\"", "Release manifest must require DPI field evidence.");
        AssertContains(text, "\"field-evidence-privilege-standard-user-administrator\"", "Release manifest must require privilege-mode field evidence.");
        AssertContains(text, "\"field-evidence-security-smartscreen-defender-uac-cancel\"", "Release manifest must require security-prompt field evidence.");
    }

    private static List<ReleaseManifestArtifact> ParseReleaseManifestArtifacts(string text)
    {
        List<ReleaseManifestArtifact> artifacts = new List<ReleaseManifestArtifact>();
        Regex artifactRegex = new Regex(
            "\\{\\s*\"Name\"\\s*:\\s*\"(?<name>(?:\\\\.|[^\"\\\\])*)\"\\s*,\\s*\"Bytes\"\\s*:\\s*(?<bytes>\\d+)\\s*,\\s*\"Sha256\"\\s*:\\s*\"(?<sha>[A-Fa-f0-9]{64})\"\\s*\\}",
            RegexOptions.CultureInvariant | RegexOptions.Singleline);
        foreach (Match match in artifactRegex.Matches(text ?? string.Empty))
        {
            long bytes;
            if (!long.TryParse(match.Groups["bytes"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out bytes))
            {
                throw new InvalidDataException("Release manifest contains an invalid artifact byte count.");
            }
            artifacts.Add(new ReleaseManifestArtifact
            {
                Name = UnescapeJson(match.Groups["name"].Value),
                Bytes = bytes,
                Sha256 = match.Groups["sha"].Value
            });
        }
        return artifacts;
    }

    private static void AssertContains(string text, string expected, string message)
    {
        if (text == null || text.IndexOf(expected, StringComparison.OrdinalIgnoreCase) < 0)
        {
            throw new InvalidDataException(message + " Missing token: " + expected);
        }
    }

    private static string ComputeSha256(string path)
    {
        using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (SHA256 sha = SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(stream);
            StringBuilder text = new StringBuilder(hash.Length * 2);
            foreach (byte value in hash) text.Append(value.ToString("X2"));
            return text.ToString();
        }
    }

    private static string UnescapeJson(string value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        StringBuilder result = new StringBuilder();
        for (int i = 0; i < value.Length; i++)
        {
            char current = value[i];
            if (current != '\\' || i + 1 >= value.Length)
            {
                result.Append(current);
                continue;
            }
            char escaped = value[++i];
            switch (escaped)
            {
                case '\\': result.Append('\\'); break;
                case '"': result.Append('"'); break;
                case '/': result.Append('/'); break;
                case 'b': result.Append('\b'); break;
                case 'f': result.Append('\f'); break;
                case 'n': result.Append('\n'); break;
                case 'r': result.Append('\r'); break;
                case 't': result.Append('\t'); break;
                default:
                    result.Append(escaped);
                    break;
            }
        }
        return result.ToString();
    }

    private static string FindMsBuild()
    {
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string[] candidates = new string[]
        {
            Path.Combine(windows, "Microsoft.NET", "Framework64", "v4.0.30319", "MSBuild.exe"),
            Path.Combine(windows, "Microsoft.NET", "Framework", "v4.0.30319", "MSBuild.exe")
        };
        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException(".NET Framework MSBuild was not found.");
    }

    private static void AssertNoForbiddenProductionEntries(string root)
    {
        string[] forbiddenExtensions = new string[]
        {
            ".ps1", ".psm1", ".psd1", ".cmd", ".bat", ".vbs", ".pdb", ".dll"
        };
        foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
        {
            string extension = Path.GetExtension(file);
            foreach (string forbidden in forbiddenExtensions)
            {
                if (string.Equals(extension, forbidden, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("Rebuilt source package output contains a forbidden production file: " + GetRelativePath(root, file));
                }
            }
        }
    }

    private static int RunProcess(string executablePath, string arguments, int timeoutMilliseconds)
    {
        ProcessStartInfo startInfo = new ProcessStartInfo();
        startInfo.FileName = executablePath;
        startInfo.Arguments = arguments ?? string.Empty;
        startInfo.UseShellExecute = false;
        startInfo.CreateNoWindow = true;
        using (Process process = Process.Start(startInfo))
        {
            if (process == null)
            {
                throw new InvalidOperationException("Unable to start process: " + executablePath);
            }
            if (!process.WaitForExit(timeoutMilliseconds))
            {
                try { process.Kill(); } catch { }
                throw new TimeoutException("Process exceeded timeout: " + executablePath);
            }
            return process.ExitCode;
        }
    }

    private static void AssertFileExists(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Expected installer output was not found.", path);
        }
    }

    private static void AssertFileNotReadOnly(string path, string message)
    {
        AssertFileExists(path);
        if ((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
        {
            throw new InvalidOperationException(message + " Path: " + path);
        }
    }

    private static void AssertNoInstallerScratchDirectories(string installDir)
    {
        foreach (string directory in Directory.GetDirectories(installDir, ".appiconchanger-*", SearchOption.TopDirectoryOnly))
        {
            string name = Path.GetFileName(directory);
            if (name.StartsWith(".appiconchanger-stage-", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith(".appiconchanger-backup-", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Installer left a transaction scratch directory after completion: " + directory);
            }
        }
    }

    private static string ReadShortcutString(string shortcutPath, string propertyName)
    {
        NativeShellLinkData data = NativeShellLinkService.Read(shortcutPath);
        if (string.Equals(propertyName, "TargetPath", StringComparison.OrdinalIgnoreCase))
        {
            return data.TargetPath;
        }
        if (string.Equals(propertyName, "Arguments", StringComparison.OrdinalIgnoreCase))
        {
            return data.Arguments;
        }
        if (string.Equals(propertyName, "WorkingDirectory", StringComparison.OrdinalIgnoreCase)) return data.WorkingDirectory;
        if (string.Equals(propertyName, "IconLocation", StringComparison.OrdinalIgnoreCase)) return data.IconLocation;
        if (string.Equals(propertyName, "Description", StringComparison.OrdinalIgnoreCase)) return data.Description;
        throw new ArgumentException("Unsupported shortcut property: " + propertyName, "propertyName");
    }

    private static string CaptureUninstallRegistryState()
    {
        const string path = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AppIconChanger";
        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(path, false))
        {
            if (key == null) return "<missing>";
            string[] names = key.GetValueNames();
            Array.Sort(names, StringComparer.OrdinalIgnoreCase);
            StringBuilder state = new StringBuilder();
            foreach (string name in names)
            {
                object value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                state.Append(name).Append("|").Append(key.GetValueKind(name)).Append("|").Append(RegistryValueToString(value)).AppendLine();
            }
            return state.ToString();
        }
    }

    private static string RegistryValueToString(object value)
    {
        if (value == null) return "<null>";
        string[] strings = value as string[];
        if (strings != null) return string.Join("\u001f", strings);
        byte[] bytes = value as byte[];
        if (bytes != null) return BitConverter.ToString(bytes);
        return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static void AssertRegistryUnchanged(string expected, string operation)
    {
        string actual = CaptureUninstallRegistryState();
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Isolated installer changed the real uninstall registry during " + operation + ".");
        }
    }

    private static void WaitForDirectoryRemoval(string path, int timeoutMilliseconds)
    {
        Stopwatch timer = Stopwatch.StartNew();
        while (Directory.Exists(path) && timer.ElapsedMilliseconds < timeoutMilliseconds)
        {
            System.Threading.Thread.Sleep(200);
        }
    }

    private static void TryRunEmergencyUninstall(string installDir, string desktopDir, string startMenuDir)
    {
        try
        {
            string uninstaller = Path.Combine(installDir, "Uninstall-AppIconChanger.exe");
            if (!File.Exists(uninstaller)) return;
            string arguments = "/uninstall /quiet /testisolated" +
                " /dir=" + QuoteArgument(installDir) +
                " /desktopdir=" + QuoteArgument(desktopDir) +
                " /startmenudir=" + QuoteArgument(startMenuDir);
            RunProcess(uninstaller, arguments, 60000);
            WaitForDirectoryRemoval(installDir, 10000);
        }
        catch
        {
        }
    }

    private static void SafeDeleteTestRoot(string root)
    {
        try
        {
            string temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(temp, StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(root).IndexOf("AppIconChanger-NativeInstaller-Test-", StringComparison.Ordinal) != 0)
            {
                throw new InvalidOperationException("Refused to clean an unsafe installer self-test path: " + root);
            }
            if (Directory.Exists(root))
            {
                ClearReadOnlyAttributesUnder(root);
                Directory.Delete(root, true);
            }
        }
        catch
        {
        }
    }

    private static void ClearReadOnlyAttributesUnder(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return;
        foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
        {
            try
            {
                FileAttributes attributes = File.GetAttributes(file);
                File.SetAttributes(file, attributes & ~(FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System));
            }
            catch
            {
            }
        }
    }

    private static void SafeDeleteSourceRebuildRoot(string root)
    {
        try
        {
            string temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(temp, StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(root).IndexOf("AppIconChanger-SourceRebuild-Test-", StringComparison.Ordinal) != 0)
            {
                throw new InvalidOperationException("Refused to clean an unsafe source rebuild self-test path: " + root);
            }
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
        catch
        {
        }
    }

    private static bool ReportHasPassedRecord(string reportText, string recordNamePrefix)
    {
        if (string.IsNullOrWhiteSpace(reportText) || string.IsNullOrWhiteSpace(recordNamePrefix))
        {
            return false;
        }

        string nameNeedle = "\"Name\": \"" + EscapeJson(recordNamePrefix);
        int nameIndex = reportText.IndexOf(nameNeedle, StringComparison.OrdinalIgnoreCase);
        if (nameIndex < 0)
        {
            return false;
        }

        int nextRecordIndex = reportText.IndexOf("\r\n    {", nameIndex + 1, StringComparison.Ordinal);
        int searchEnd = nextRecordIndex > nameIndex ? nextRecordIndex : Math.Min(reportText.Length, nameIndex + 1200);
        string recordSlice = reportText.Substring(nameIndex, searchEnd - nameIndex);
        return recordSlice.IndexOf("\"Status\": \"passed\"", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool ReportHasTopLevelBoolean(string reportText, string propertyName, bool expectedValue)
    {
        if (string.IsNullOrWhiteSpace(reportText) || string.IsNullOrWhiteSpace(propertyName))
        {
            return false;
        }

        int environmentIndex = reportText.IndexOf("\"Environment\": {", StringComparison.Ordinal);
        int searchEnd = environmentIndex > 0 ? environmentIndex : Math.Min(reportText.Length, 2000);
        string topLevelSlice = reportText.Substring(0, searchEnd);
        string expected = "\"" + EscapeJson(propertyName) + "\": " + (expectedValue ? "true" : "false");
        return topLevelSlice.IndexOf(expected, StringComparison.Ordinal) >= 0;
    }

    private static string ResolveReportPath(string[] args)
    {
        string requested = FindValue(args, "--result", "-ReportPath", "--report");
        if (!string.IsNullOrWhiteSpace(requested))
        {
            return Path.GetFullPath(requested);
        }

        string root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AppIconChanger",
            "Diagnostics");
        return Path.Combine(root, "AppIconChanger-Native-SelfTest-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json");
    }

    private static void RunRegressionReplay(string inputPath)
    {
        NativeRegressionReplaySummary summary = NativeIssueWorkflowService.ReplayRegressionCases(inputPath);
        Console.WriteLine("[INFO] Regression replay / 回归重放: total=" + summary.Total + ", passed=" + summary.Passed + ", failed=" + summary.Failed);
        if (summary.Failed == 0) return;
        StringBuilder detail = new StringBuilder();
        detail.Append("Regression replay failed: ").Append(summary.Failed).Append(" of ").Append(summary.Total).Append('.');
        foreach (string failure in summary.Failures) detail.AppendLine().Append("- ").Append(failure);
        throw new InvalidOperationException(detail.ToString());
    }

    private static string FindValue(string[] args, params string[] names)
    {
        if (args == null) return string.Empty;
        for (int i = 0; i < args.Length - 1; i++)
        {
            foreach (string name in names)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    return args[i + 1];
                }
            }
        }
        return string.Empty;
    }

    private static void RequireFieldEvidenceReady(string path)
    {
        string reason;
        if (!NativeFieldEvidenceService.TryValidateReleaseEvidence(path, out reason))
        {
            throw new InvalidDataException("Field evidence is not release-ready: " + reason);
        }
    }

    private static bool TryGetFieldEvidenceReady(string path, out string reason)
    {
        return NativeFieldEvidenceService.TryValidateReleaseEvidence(path, out reason);
    }

    private static bool TryGetAuthenticodeReleaseReady(string manifestPath, string installerPath, out string reason)
    {
        reason = string.Empty;
        if (string.IsNullOrWhiteSpace(manifestPath) || !File.Exists(manifestPath))
        {
            reason = "release manifest not provided";
            return false;
        }

        string manifestText = File.ReadAllText(Path.GetFullPath(manifestPath), Encoding.UTF8);
        if (manifestText.IndexOf("\"AppliedDuringBuild\": true", StringComparison.Ordinal) < 0)
        {
            reason = "release manifest records Authenticode as not applied";
            return false;
        }
        if (string.IsNullOrWhiteSpace(installerPath) || !File.Exists(installerPath))
        {
            reason = "signed installer was not provided for verification";
            return false;
        }

        string packageDirectory = Path.GetDirectoryName(Application.ExecutablePath);
        string[] targets = new string[]
        {
            Path.Combine(packageDirectory, "AppIconChanger.exe"),
            Path.Combine(packageDirectory, "AppIconChanger-SelfTest.exe"),
            Path.Combine(packageDirectory, "AppIconChanger-Updater.exe"),
            Path.GetFullPath(installerPath)
        };
        string expectedThumbprint = string.Empty;
        foreach (string target in targets)
        {
            if (!File.Exists(target))
            {
                reason = "signed release target is missing: " + Path.GetFileName(target);
                return false;
            }
            NativeAuthenticodeInfo signature = NativeAuthenticodeService.Probe(target);
            if (!signature.HasEmbeddedSignature || !string.Equals(signature.Status, "valid", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(signature.Thumbprint))
            {
                reason = Path.GetFileName(target) + " signature is " + (string.IsNullOrWhiteSpace(signature.Status) ? "unknown" : signature.Status);
                return false;
            }
            if (string.IsNullOrWhiteSpace(expectedThumbprint))
            {
                expectedThumbprint = signature.Thumbprint;
            }
            else if (!string.Equals(expectedThumbprint, signature.Thumbprint, StringComparison.OrdinalIgnoreCase))
            {
                reason = "production binaries are not signed by the same certificate";
                return false;
            }
        }
        reason = "four production executables have valid matching Authenticode signatures";
        return true;
    }

    private static bool TryRunFieldEvidenceCommand(string[] args, out int exitCode)
    {
        exitCode = 0;
        string mergeInput = FindValue(args, "-MergeFieldEvidence", "--merge-field-evidence");
        string validateInput = FindValue(args, "-ValidateFieldEvidence", "--validate-field-evidence");
        string attachInput = FindValue(args, "-AttachFieldEvidence", "--attach-field-evidence");
        if (string.IsNullOrWhiteSpace(mergeInput) && string.IsNullOrWhiteSpace(validateInput) && string.IsNullOrWhiteSpace(attachInput))
        {
            return false;
        }

        try
        {
            if (!string.IsNullOrWhiteSpace(attachInput))
            {
                string section = FindValue(args, "-EvidenceSection", "--evidence-section");
                string item = FindValue(args, "-EvidenceId", "--evidence-id");
                string artifact = FindValue(args, "-EvidenceArtifact", "--evidence-artifact");
                string output = FindValue(args, "-OutputFieldEvidence", "--output-field-evidence");
                string attachedPath = NativeFieldEvidenceService.AttachEvidence(attachInput, section, item, artifact, output);
                string reason;
                bool ready = NativeFieldEvidenceService.TryValidateReleaseEvidence(attachedPath, out reason);
                Console.WriteLine("[OK] Attached field evidence / 已附加现场证据: " + attachedPath);
                Console.WriteLine("[INFO] Release-ready / 发布就绪: " + ready.ToString(CultureInfo.InvariantCulture).ToLowerInvariant() + " (" + reason + ")");
                exitCode = 0;
                return true;
            }

            if (!string.IsNullOrWhiteSpace(mergeInput))
            {
                string output = FindValue(args, "-OutputFieldEvidence", "--output-field-evidence");
                if (string.IsNullOrWhiteSpace(output))
                {
                    output = Path.Combine(Environment.CurrentDirectory, "AppIconChanger-FieldEvidence-Merged.json");
                }
                string mergedPath = NativeFieldEvidenceService.Merge(mergeInput, output);
                string reason;
                bool ready = NativeFieldEvidenceService.TryValidateReleaseEvidence(mergedPath, out reason);
                Console.WriteLine("[OK] Merged field evidence / 已合并现场证据: " + mergedPath);
                Console.WriteLine("[INFO] Release-ready / 发布就绪: " + ready.ToString(CultureInfo.InvariantCulture).ToLowerInvariant() + " (" + reason + ")");
                exitCode = ready ? 0 : 1;
                return true;
            }

            string validationReason;
            bool validationReady = NativeFieldEvidenceService.TryValidateReleaseEvidence(validateInput, out validationReason);
            Console.WriteLine("[INFO] Field evidence / 现场证据: " + Path.GetFullPath(validateInput));
            Console.WriteLine("[INFO] Release-ready / 发布就绪: " + validationReady.ToString(CultureInfo.InvariantCulture).ToLowerInvariant() + " (" + validationReason + ")");
            exitCode = validationReady ? 0 : 1;
            return true;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[ERROR] Field evidence command failed / 现场证据命令失败: " + ex.Message);
            exitCode = 2;
            return true;
        }
    }

    private static bool HasArg(string[] args, string name)
    {
        if (args == null) return false;
        foreach (string arg in args)
        {
            if (string.Equals(arg, name, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static int CountStatus(List<NativeSelfTestRecord> records, string status)
    {
        int count = 0;
        foreach (NativeSelfTestRecord record in records)
        {
            if (string.Equals(record.Status, status, StringComparison.OrdinalIgnoreCase)) count++;
        }
        return count;
    }

    private static bool HasPassedRecord(List<NativeSelfTestRecord> records, string namePrefix)
    {
        foreach (NativeSelfTestRecord record in records)
        {
            if (record.Name.StartsWith(namePrefix, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(record.Status, "passed", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsAdministrator()
    {
        try
        {
            WindowsIdentity identity = WindowsIdentity.GetCurrent();
            WindowsPrincipal principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static string GetAccurateWindowsVersion()
    {
        try
        {
            RtlOsVersionInfo info = new RtlOsVersionInfo();
            info.Size = (uint)Marshal.SizeOf(typeof(RtlOsVersionInfo));
            if (RtlGetVersion(ref info) == 0)
            {
                string family = info.Major == 10 && info.Build >= 22000
                    ? "Windows 11"
                    : (info.Major == 10 ? "Windows 10" : "Windows");
                return family + " (" + info.Major + "." + info.Minor + "." + info.Build + ")";
            }
        }
        catch
        {
        }
        return Environment.OSVersion.VersionString;
    }

    private static string BuildReproCommand(string reportPath, string[] args)
    {
        StringBuilder command = new StringBuilder();
        command.Append(QuoteArgument(Application.ExecutablePath));
        if (HasArg(args, "-SkipGuiSelfTest") || HasArg(args, "--skip-gui"))
        {
            command.Append(" -SkipGuiSelfTest");
        }
        string installerPath = FindValue(args, "-InstallerPath", "--installer");
        if (!string.IsNullOrWhiteSpace(installerPath))
        {
            command.Append(" -InstallerPath ");
            command.Append(QuoteArgument(Path.GetFullPath(installerPath)));
        }
        string sourcePackagePath = FindValue(args, "-SourcePackage", "--source-package", "-SourceZip", "--source-zip");
        if (!string.IsNullOrWhiteSpace(sourcePackagePath))
        {
            command.Append(" -SourcePackage ");
            command.Append(QuoteArgument(Path.GetFullPath(sourcePackagePath)));
        }
        string releaseManifestPath = FindValue(args, "-ReleaseManifest", "--release-manifest");
        if (!string.IsNullOrWhiteSpace(releaseManifestPath))
        {
            command.Append(" -ReleaseManifest ");
            command.Append(QuoteArgument(Path.GetFullPath(releaseManifestPath)));
        }
        string regressionCasesPath = FindValue(args, "-RegressionCases", "--regression-cases");
        if (!string.IsNullOrWhiteSpace(regressionCasesPath))
        {
            command.Append(" -RegressionCases ");
            command.Append(QuoteArgument(Path.GetFullPath(regressionCasesPath)));
        }
        string fieldEvidencePath = FindValue(args, "-FieldEvidencePath", "--field-evidence");
        if (!string.IsNullOrWhiteSpace(fieldEvidencePath))
        {
            command.Append(" -FieldEvidencePath ");
            command.Append(QuoteArgument(Path.GetFullPath(fieldEvidencePath)));
        }
        if (HasArg(args, "-RequireFieldEvidence") || HasArg(args, "--require-field-evidence"))
        {
            command.Append(" -RequireFieldEvidence");
        }
        command.Append(" -ReportPath ");
        command.Append(QuoteArgument(reportPath));
        return command.ToString();
    }

    private static string QuoteArgument(string value)
    {
        return "\"" + (value ?? string.Empty).Replace("\"", "\\\"") + "\"";
    }

    private static void WriteJsonReport(
        string path,
        string status,
        DateTime startedAt,
        DateTime finishedAt,
        double durationSeconds,
        List<NativeSelfTestRecord> records,
        string[] args)
    {
        string parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(parent)) Directory.CreateDirectory(parent);

        int passed = CountStatus(records, "passed");
        int skipped = CountStatus(records, "skipped");
        int failed = CountStatus(records, "failed");
        bool machineReady = failed == 0;
        bool guiSelfTestSkipped = HasArg(args, "-SkipGuiSelfTest") || HasArg(args, "--skip-gui");
        bool shellHostChildProcessGuardPassed = !guiSelfTestSkipped &&
            HasPassedRecord(records, "PowerShell-free native launch");
        bool powerShellChildProcessGuardPassed = shellHostChildProcessGuardPassed;
        bool installerValidated = !string.IsNullOrWhiteSpace(FindValue(args, "-InstallerPath", "--installer")) &&
            HasPassedRecord(records, "Installer lifecycle");
        bool sourcePackageValidated = !string.IsNullOrWhiteSpace(FindValue(args, "-SourcePackage", "--source-package", "-SourceZip", "--source-zip")) &&
            HasPassedRecord(records, "Source package rebuild");
        bool releaseManifestValidated = !string.IsNullOrWhiteSpace(FindValue(args, "-ReleaseManifest", "--release-manifest")) &&
            HasPassedRecord(records, "Release manifest contract");
        bool regressionValidated = !string.IsNullOrWhiteSpace(FindValue(args, "-RegressionCases", "--regression-cases")) &&
            HasPassedRecord(records, "External regression fixture replay");
        string fieldEvidenceReason;
        bool fieldEvidenceReady = TryGetFieldEvidenceReady(FindValue(args, "-FieldEvidencePath", "--field-evidence"), out fieldEvidenceReason);
        string authenticodeReason;
        bool authenticodeValidated = TryGetAuthenticodeReleaseReady(
            FindValue(args, "-ReleaseManifest", "--release-manifest"),
            FindValue(args, "-InstallerPath", "--installer"),
            out authenticodeReason);
        bool readyToPublish = machineReady && shellHostChildProcessGuardPassed && installerValidated && sourcePackageValidated && releaseManifestValidated && regressionValidated && fieldEvidenceReady && authenticodeValidated;
        List<string> missingEvidence = new List<string>();
        List<string> nextActions = new List<string>();
        if (!machineReady)
        {
            missingEvidence.Add("machine-selftest");
            nextActions.Add("修复失败的原生自测并重新运行。 / Fix failed native self-tests and run them again.");
        }
        if (!shellHostChildProcessGuardPassed)
        {
            missingEvidence.Add(guiSelfTestSkipped
                ? "shell-host-child-process-guard-skipped"
                : "shell-host-child-process-guard-not-passed");
            nextActions.Add("运行完整原生自检，确认主 GUI/Core 不启动 PowerShell 或 cmd 后台。 / Run the full native self-test and confirm the main GUI/Core does not start a PowerShell or cmd backend.");
        }
        if (!installerValidated)
        {
            missingEvidence.Add("installer-lifecycle");
            nextActions.Add("使用 -InstallerPath 验证隔离安装、自检和卸载。 / Use -InstallerPath to validate isolated install, self-test and uninstall.");
        }
        if (!sourcePackageValidated)
        {
            missingEvidence.Add("source-package-rebuild");
            nextActions.Add("使用 -SourcePackage 验证源码包可在临时目录独立重建原生 EXE 包。 / Use -SourcePackage to validate that the source package rebuilds the native EXE package in a temporary directory.");
        }
        if (!releaseManifestValidated)
        {
            missingEvidence.Add("release-manifest-contract");
            nextActions.Add("使用 -ReleaseManifest 验证发布清单契约、三个 ZIP 的字节数和 SHA256。 / Use -ReleaseManifest to validate the release manifest contract, byte counts and SHA256 hashes for the three ZIP artifacts.");
        }
        if (!regressionValidated)
        {
            missingEvidence.Add("external-regression-cases");
            nextActions.Add("使用 -RegressionCases 重放持久化回归用例。 / Use -RegressionCases to replay stored regression cases.");
        }
        if (!fieldEvidenceReady)
        {
            missingEvidence.Add(string.IsNullOrWhiteSpace(FindValue(args, "-FieldEvidencePath", "--field-evidence"))
                ? "field-evidence-not-provided"
                : "field-evidence-incomplete");
            nextActions.Add("补齐 Windows 10/11、六类真实应用、100/125/150/200 DPI、普通/管理员权限和 SmartScreen/UAC 安全提示现场证据。 / Complete Windows 10/11, six real app categories, 100/125/150/200 DPI, standard/admin privilege and SmartScreen/UAC field evidence.");
        }
        if (!authenticodeValidated)
        {
            missingEvidence.Add("authenticode-signature");
            nextActions.Add("使用传统 OV/EV 证书运行 Build-Release-Signed.cmd，或运行手动 Artifact Signing 工作流，并验证三个程序 EXE 与安装器均由同一受信任证书有效签名。 / Run Build-Release-Signed.cmd with an OV/EV certificate or the manual Artifact Signing workflow, then verify that the three program EXEs and installer have valid signatures from the same trusted publisher.");
        }
        StringBuilder json = new StringBuilder();
        json.AppendLine("{");
        AppendProperty(json, "ReportSchemaVersion", ReportSchema, true, 1);
        AppendProperty(json, "ToolVersion", ToolVersion, true, 1);
        AppendProperty(json, "RuntimeBackend", RuntimeBackend, true, 1);
        AppendProperty(json, "CoreRuntime", CoreRuntime, true, 1);
        AppendBooleanProperty(json, "PowerShellBackendAllowed", false, true, 1);
        AppendBooleanProperty(json, "PowerShellRequired", false, true, 1);
        AppendProperty(json, "Status", status, true, 1);
        AppendProperty(json, "StartedAt", startedAt.ToString("o"), true, 1);
        AppendProperty(json, "FinishedAt", finishedAt.ToString("o"), true, 1);
        AppendNumberProperty(json, "DurationSeconds", durationSeconds, true, 1);
        json.AppendLine("  \"Environment\": {");
        AppendProperty(json, "OSVersion", GetAccurateWindowsVersion(), true, 2);
        AppendProperty(json, "ClrVersion", Environment.Version.ToString(), true, 2);
        AppendBooleanProperty(json, "Is64BitOperatingSystem", Environment.Is64BitOperatingSystem, true, 2);
        AppendBooleanProperty(json, "Is64BitProcess", Environment.Is64BitProcess, true, 2);
        AppendBooleanProperty(json, "IsAdministrator", IsAdministrator(), true, 2);
        AppendProperty(json, "UILanguage", NativeLocalizationService.CurrentLanguageCode, true, 2);
        AppendProperty(json, "UILanguageSource", NativeLocalizationService.HasExplicitLanguageArgument ? "command-line" : (NativeSettingsService.HasLanguageSetting() ? "settings.json" : "Windows display language"), true, 2);
        AppendProperty(json, "UISettingsPath", NativeSettingsService.SettingsPath, true, 2);
        AppendBooleanProperty(json, "PowerShellRequired", false, true, 2);
        AppendProperty(json, "ProcessPath", Application.ExecutablePath, false, 2);
        json.AppendLine("  },");
        AppendProperty(json, "ReportPath", path, true, 1);
        AppendProperty(json, "ReproCommand", BuildReproCommand(path, args), true, 1);
        AppendBooleanProperty(json, "MachineReady", machineReady, true, 1);
        AppendBooleanProperty(json, "PowerShellChildProcessGuardPassed", powerShellChildProcessGuardPassed, true, 1);
        AppendBooleanProperty(json, "ShellHostChildProcessGuardPassed", shellHostChildProcessGuardPassed, true, 1);
        AppendBooleanProperty(json, "InstallerValidated", installerValidated, true, 1);
        AppendBooleanProperty(json, "SourcePackageValidated", sourcePackageValidated, true, 1);
        AppendBooleanProperty(json, "ReleaseManifestValidated", releaseManifestValidated, true, 1);
        AppendBooleanProperty(json, "RegressionCasesValidated", regressionValidated, true, 1);
        AppendBooleanProperty(json, "AuthenticodeValidated", authenticodeValidated, true, 1);
        AppendProperty(json, "AuthenticodeStatus", authenticodeReason, true, 1);
        AppendBooleanProperty(json, "FieldEvidenceReady", fieldEvidenceReady, true, 1);
        AppendProperty(json, "FieldEvidenceStatus", fieldEvidenceReason, true, 1);
        NativeFieldEvidenceService.AppendMissingEvidenceDetailsJson(json, "FieldEvidenceMissingDetails", FindValue(args, "-FieldEvidencePath", "--field-evidence"), true, 1);
        AppendBooleanProperty(json, "ReleaseReady", readyToPublish, true, 1);
        AppendBooleanProperty(json, "ReadyToPublish", readyToPublish, true, 1);
        AppendStringArray(json, "MissingEvidence", missingEvidence, true, 1);
        AppendStringArray(json, "NextActions", nextActions, true, 1);
        json.AppendLine("  \"Counts\": {");
        AppendIntegerProperty(json, "Passed", passed, true, 2);
        AppendIntegerProperty(json, "Skipped", skipped, true, 2);
        AppendIntegerProperty(json, "Failed", failed, true, 2);
        AppendIntegerProperty(json, "Total", records.Count, false, 2);
        json.AppendLine("  },");
        json.AppendLine("  \"Records\": [");
        for (int i = 0; i < records.Count; i++)
        {
            NativeSelfTestRecord record = records[i];
            json.AppendLine("    {");
            AppendProperty(json, "Name", record.Name, true, 3);
            AppendProperty(json, "Status", record.Status, true, 3);
            AppendNumberProperty(json, "DurationSeconds", record.DurationSeconds, true, 3);
            AppendProperty(json, "Detail", record.Detail ?? string.Empty, false, 3);
            json.Append("    }");
            json.AppendLine(i + 1 < records.Count ? "," : string.Empty);
        }
        json.AppendLine("  ]");
        json.AppendLine("}");
        File.WriteAllText(path, json.ToString(), new UTF8Encoding(false));
    }

    private static void AppendProperty(StringBuilder json, string name, string value, bool comma, int indent)
    {
        json.Append(new string(' ', indent * 2));
        json.Append('"').Append(EscapeJson(name)).Append("\": \"").Append(EscapeJson(value)).Append('"');
        if (comma) json.Append(',');
        json.AppendLine();
    }

    private static void AppendBooleanProperty(StringBuilder json, string name, bool value, bool comma, int indent)
    {
        json.Append(new string(' ', indent * 2));
        json.Append('"').Append(EscapeJson(name)).Append("\": ").Append(value ? "true" : "false");
        if (comma) json.Append(',');
        json.AppendLine();
    }

    private static void AppendStringArray(StringBuilder json, string name, List<string> values, bool comma, int indent)
    {
        json.Append(new string(' ', indent * 2));
        json.Append('"').Append(EscapeJson(name)).Append('"').Append(": [");
        for (int i = 0; i < values.Count; i++)
        {
            if (i > 0) json.Append(", ");
            json.Append('"').Append(EscapeJson(values[i])).Append('"');
        }
        json.Append(']');
        if (comma) json.Append(',');
        json.AppendLine();
    }

    private static void AppendIntegerProperty(StringBuilder json, string name, int value, bool comma, int indent)
    {
        json.Append(new string(' ', indent * 2));
        json.Append('"').Append(EscapeJson(name)).Append("\": ").Append(value.ToString(CultureInfo.InvariantCulture));
        if (comma) json.Append(',');
        json.AppendLine();
    }

    private static void AppendNumberProperty(StringBuilder json, string name, double value, bool comma, int indent)
    {
        json.Append(new string(' ', indent * 2));
        json.Append('"').Append(EscapeJson(name)).Append("\": ").Append(value.ToString("0.000", CultureInfo.InvariantCulture));
        if (comma) json.Append(',');
        json.AppendLine();
    }

    private static string EscapeJson(string value)
    {
        if (value == null) return string.Empty;
        StringBuilder escaped = new StringBuilder();
        foreach (char c in value)
        {
            switch (c)
            {
                case '\\': escaped.Append("\\\\"); break;
                case '"': escaped.Append("\\\""); break;
                case '\r': escaped.Append("\\r"); break;
                case '\n': escaped.Append("\\n"); break;
                case '\t': escaped.Append("\\t"); break;
                default:
                    if (c < 32) escaped.Append("\\u").Append(((int)c).ToString("x4"));
                    else escaped.Append(c);
                    break;
            }
        }
        return escaped.ToString();
    }
}
