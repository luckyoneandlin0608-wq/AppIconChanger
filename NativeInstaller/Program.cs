using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;

[assembly: AssemblyTitle("App Icon Changer Setup / 应用图标更换器安装程序")]
[assembly: AssemblyDescription("Native per-user installer for App Icon Changer")]
[assembly: AssemblyCompany("AppIconChanger")]
[assembly: AssemblyProduct("App Icon Changer / 应用图标更换器")]
[assembly: AssemblyVersion("0.3.2.0")]
[assembly: AssemblyFileVersion("0.3.2.0")]

internal static class Program
{
    private const string AppName = "AppIconChanger";
    private const string Version = "0.3.2-beta-localization-v1";
    private static string DisplayName { get { return NativeLocalizationService.ProductName; } }
    private const string UninstallKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AppIconChanger";
    private const string ProductFolderName = "AppIconChanger";
    private const string InstallManifestFile = "AppIconChanger.install-manifest.txt";
    private const string InstallStagePrefix = ".appiconchanger-stage-";
    private const string InstallBackupPrefix = ".appiconchanger-backup-";
    private const int MoveFileDelayUntilReboot = 0x00000004;
    private static Options activeOptions;

    private sealed class InstallerFileOperationException : IOException
    {
        public readonly string FailureId;
        public readonly string TargetPath;
        public readonly string RecoveryPath;

        public InstallerFileOperationException(string failureId, string targetPath, string recoveryPath, string message, Exception innerException)
            : base(message, innerException)
        {
            FailureId = failureId ?? "installer-file-operation";
            TargetPath = targetPath ?? string.Empty;
            RecoveryPath = recoveryPath ?? string.Empty;
        }
    }

    private sealed class InstallTransactionItem
    {
        public string RelativePath;
        public string StagedPath;
        public string TargetPath;
        public string BackupPath;
        public bool HadOriginal;
        public bool OriginalMoved;
        public bool NewMoved;
        public FileAttributes OriginalAttributes;
    }

    private sealed class InstallFileTransaction
    {
        public string StageRoot;
        public string BackupRoot;
        public readonly List<InstallTransactionItem> Items = new List<InstallTransactionItem>();
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool MoveFileEx(string existingFileName, string newFileName, int flags);

    [STAThread]
    private static int Main(string[] args)
    {
        NativeLocalizationService.Initialize(args);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        try
        {
            Options options = Options.Parse(args);
            activeOptions = options;
            if (options.CleanupInstall)
            {
                CleanupInstallDirectory(options);
                return 0;
            }
            ValidateIsolatedTestOptions(options);
            if (options.Uninstall)
            {
                Uninstall(options.Quiet);
                return 0;
            }

            if (!options.Quiet)
            {
                if (!NativeLocalizationService.PromptAndSaveLanguage(null, true)) return 1;
            }

            if (options.Quiet)
            {
                if (options.TestUiInstallBridge)
                {
                    InstallForm.AssertDpiLayout();
                    InstallForm.InstallFromUi(options.InstallDir, !options.NoDesktop, !options.NoStartMenu, true, options.DesktopDir, options.StartMenuDir);
                }
                else
                {
                    Install(options.InstallDir, !options.NoDesktop, !options.NoStartMenu, true, options.DesktopDir, options.StartMenuDir);
                }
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
            try
            {
                Console.Error.WriteLine(ex.ToString());
            }
            catch
            {
            }
            string target = activeOptions == null ? string.Empty : activeOptions.InstallDir;
            bool quiet = activeOptions != null && activeOptions.Quiet;
            ReportError(BuildFailureDialogText("安装或卸载 / Install or uninstall", target, ex), quiet);
            return 1;
        }
    }

    private static void ExtractEmbeddedPayload(string destinationPath)
    {
        const string resourceName = "AppIconChanger.Payload.zip";
        using (Stream input = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
        {
            if (input == null)
            {
                throw new InvalidOperationException("安装器载荷资源缺失。 / Installer payload resource is missing: " + resourceName);
            }

            using (FileStream output = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                input.CopyTo(output);
            }
        }
    }
    internal static void Install(string installDir, bool createDesktopShortcut, bool createStartMenuShortcuts, bool quiet, string desktopDir, string startMenuDir)
    {
        installDir = NormalizeInstallDir(installDir);
        if (activeOptions == null || !activeOptions.IsolatedTest ||
            !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("APPICONCHANGER_SETTINGS_ROOT")))
        {
            NativeSettingsService.SaveLanguage(NativeLocalizationService.CurrentLanguageCode);
        }

        string tempRoot = Path.Combine(Path.GetTempPath(), "AppIconChanger-Setup-" + Guid.NewGuid().ToString("N"));
        string transactionId = Guid.NewGuid().ToString("N");
        string stageRoot = Path.Combine(installDir, InstallStagePrefix + transactionId);
        string backupRoot = Path.Combine(installDir, InstallBackupPrefix + transactionId);
        InstallFileTransaction transaction = null;
        Directory.CreateDirectory(tempRoot);

        try
        {
            string zipPath = Path.Combine(tempRoot, "payload.zip");
            ExtractEmbeddedPayload(zipPath);

            string extractRoot = Path.Combine(tempRoot, "payload");
            Directory.CreateDirectory(extractRoot);
            ZipFile.ExtractToDirectory(zipPath, extractRoot);

            Directory.CreateDirectory(installDir);
            List<string> manifest = new List<string>();
            Directory.CreateDirectory(stageRoot);
            CopyDirectory(extractRoot, stageRoot, stageRoot, manifest);

            string thisExe = Process.GetCurrentProcess().MainModule.FileName;
            string stagedUninstallExePath = Path.Combine(stageRoot, "Uninstall-AppIconChanger.exe");
            CopyFileNormalized(thisExe, stagedUninstallExePath);
            AddManifestEntry(stageRoot, stagedUninstallExePath, manifest);
            WriteInstallManifest(stageRoot, manifest);

            transaction = ApplyStagedInstall(stageRoot, backupRoot, installDir, manifest);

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
                        NativeLocalizationService.Text("更换 Windows 应用图标", "Change Windows application icons"));
                }
            }

            if (createStartMenuShortcuts)
            {
                string startMenu = !string.IsNullOrWhiteSpace(startMenuDir)
                    ? Path.GetFullPath(startMenuDir)
                    : Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                if (!string.IsNullOrWhiteSpace(startMenu))
                {
                    // A language change during upgrade must replace, not duplicate,
                    // the localized self-test and uninstall shortcut names.
                    DeleteStartMenuShortcuts(startMenu);
                    string folder = Path.Combine(startMenu, "App Icon Changer");
                    Directory.CreateDirectory(folder);
                    CreateShortcut(Path.Combine(folder, "App Icon Changer.lnk"), Path.Combine(installDir, "AppIconChanger.exe"), installDir, NativeLocalizationService.Text("更换 Windows 应用图标", "Change Windows application icons"));
                    CreateShortcut(Path.Combine(folder, NativeLocalizationService.Text("运行自检.lnk", "Run Self Test.lnk")), Path.Combine(installDir, "AppIconChanger-SelfTest.exe"), installDir, NativeLocalizationService.Text("运行 App Icon Changer 自检", "Run the App Icon Changer self-test"));
                    string uninstallArguments = "/uninstall";
                    if (activeOptions != null && activeOptions.IsolatedTest)
                    {
                        uninstallArguments = BuildIsolatedUninstallArguments(installDir, desktopDir, startMenuDir);
                    }
                    CreateShortcut(Path.Combine(folder, NativeLocalizationService.Text("卸载 App Icon Changer.lnk", "Uninstall App Icon Changer.lnk")), Path.Combine(installDir, "Uninstall-AppIconChanger.exe"), installDir, NativeLocalizationService.Text("卸载 App Icon Changer", "Uninstall App Icon Changer"), uninstallArguments);
                }
            }

            if (activeOptions == null || !activeOptions.IsolatedTest)
            {
                WriteUninstallRegistry(installDir);
            }
            RefreshShellIconCache();
            CommitInstallTransaction(transaction);
            transaction = null;

            if (!quiet)
            {
                MessageBox.Show(NativeLocalizationService.Text("应用图标更换器已安装完成。\r\n\r\n安装位置：\r\n", "App Icon Changer was installed successfully.\r\n\r\nInstall location:\r\n") + installDir, DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        catch (Exception ex)
        {
            if (transaction != null)
            {
                Exception rollbackError = RollbackInstallTransaction(transaction);
                transaction = null;
                if (rollbackError != null)
                {
                    throw new InstallerFileOperationException(
                        "transaction-rollback-failed",
                        installDir,
                        backupRoot,
                        "安装失败，而且自动回滚未能完整恢复。恢复备份已保留。 / Installation failed and automatic rollback could not fully restore the previous files. The recovery backup was preserved: " + backupRoot,
                        new AggregateException(ex, rollbackError));
                }
            }
            throw;
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
            TryDeleteDirectory(stageRoot);
        }
    }

    private static void Uninstall(bool quiet)
    {
        string installDir = activeOptions != null && activeOptions.IsolatedTest
            ? activeOptions.InstallDir
            : GetInstalledDir();
        if (string.IsNullOrWhiteSpace(installDir))
        {
            installDir = GetDefaultInstallDir();
        }

        if (!quiet)
        {
            DialogResult result = MessageBox.Show(NativeLocalizationService.Text("确定要卸载应用图标更换器吗？", "Uninstall App Icon Changer?"), DisplayName, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (result != DialogResult.Yes)
            {
                return;
            }
        }

        string desktop = activeOptions != null && activeOptions.IsolatedTest
            ? activeOptions.DesktopDir
            : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        DeleteShortcut(Path.Combine(desktop, "App Icon Changer.lnk"));
        DeleteStartMenuShortcuts(activeOptions != null && activeOptions.IsolatedTest ? activeOptions.StartMenuDir : null);

        if (activeOptions == null || !activeOptions.IsolatedTest)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(UninstallKeyPath, true))
            {
                if (key != null)
                {
                    Registry.CurrentUser.DeleteSubKeyTree(UninstallKeyPath, false);
                }
            }
        }

        SafeRemoveInstalledFiles(installDir);
        StartDelayedRemove(installDir);
        RefreshShellIconCache();

        if (!quiet)
        {
            MessageBox.Show(NativeLocalizationService.Text("应用图标更换器已卸载。", "App Icon Changer was uninstalled successfully."), DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Information);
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
            CopyFileNormalized(file, target);
            AddManifestEntry(installRoot, target, manifest);
        }

        foreach (string dir in Directory.GetDirectories(sourceDir))
        {
            CopyDirectory(dir, Path.Combine(destinationDir, Path.GetFileName(dir)), installRoot, manifest);
        }
    }

    private static void CopyFileNormalized(string sourcePath, string targetPath)
    {
        string parent = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrWhiteSpace(parent))
        {
            Directory.CreateDirectory(parent);
        }
        File.Copy(sourcePath, targetPath, true);
        NormalizeInstalledFileAttributes(targetPath);
    }

    // Stage and backup live under the install directory so every rename stays on the same volume.
    private static InstallFileTransaction ApplyStagedInstall(string stageRoot, string backupRoot, string installDir, List<string> manifest)
    {
        InstallFileTransaction transaction = new InstallFileTransaction();
        transaction.StageRoot = stageRoot;
        transaction.BackupRoot = backupRoot;

        List<string> incomingPaths = new List<string>(manifest ?? new List<string>());
        if (!incomingPaths.Contains(InstallManifestFile))
        {
            incomingPaths.Add(InstallManifestFile);
        }
        incomingPaths.Sort(StringComparer.OrdinalIgnoreCase);

        HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string relative in incomingPaths)
        {
            AddTransactionItem(transaction, stageRoot, installDir, backupRoot, relative, true, seen);
        }
        foreach (string relative in GetObsoleteManifestEntries(installDir, incomingPaths))
        {
            AddTransactionItem(transaction, stageRoot, installDir, backupRoot, relative, false, seen);
        }

        foreach (InstallTransactionItem item in transaction.Items)
        {
            EnsureTargetReplaceable(item.TargetPath, backupRoot);
        }

        string currentTarget = installDir;
        int completedSwitches = 0;
        try
        {
            foreach (InstallTransactionItem item in transaction.Items)
            {
                currentTarget = item.TargetPath;
                item.HadOriginal = File.Exists(item.TargetPath);
                if (item.HadOriginal)
                {
                    item.OriginalAttributes = File.GetAttributes(item.TargetPath);
                    ClearBlockingFileAttributes(item.TargetPath);
                    string backupParent = Path.GetDirectoryName(item.BackupPath);
                    if (!string.IsNullOrWhiteSpace(backupParent)) Directory.CreateDirectory(backupParent);
                    File.Move(item.TargetPath, item.BackupPath);
                    item.OriginalMoved = true;
                }

                if (!string.IsNullOrWhiteSpace(item.StagedPath))
                {
                    string targetParent = Path.GetDirectoryName(item.TargetPath);
                    if (!string.IsNullOrWhiteSpace(targetParent)) Directory.CreateDirectory(targetParent);
                    File.Move(item.StagedPath, item.TargetPath);
                    item.NewMoved = true;
                    NormalizeInstalledFileAttributes(item.TargetPath);
                }
                completedSwitches++;
                if (activeOptions != null &&
                    activeOptions.IsolatedTest &&
                    activeOptions.TestFailAfterFileSwitches > 0 &&
                    completedSwitches >= activeOptions.TestFailAfterFileSwitches)
                {
                    throw new IOException("Injected isolated installer transaction failure after " + completedSwitches.ToString() + " file switches.");
                }
            }
            return transaction;
        }
        catch (Exception ex)
        {
            Exception rollbackError = RollbackInstallTransaction(transaction);
            if (rollbackError != null)
            {
                throw new InstallerFileOperationException(
                    "transaction-rollback-failed",
                    currentTarget,
                    backupRoot,
                    "安装文件切换失败，而且自动回滚不完整。恢复备份已保留。 / Installer file switching failed and automatic rollback was incomplete. The recovery backup was preserved: " + backupRoot,
                    new AggregateException(ex, rollbackError));
            }
            InstallerFileOperationException installerError = ex as InstallerFileOperationException;
            if (installerError != null) throw installerError;
            throw new InstallerFileOperationException(
                "install-file-transaction-failed",
                currentTarget,
                string.Empty,
                "安装文件事务失败，旧文件已恢复。 / The installer file transaction failed and the previous files were restored. Target: " + currentTarget + ". " + ex.Message,
                ex);
        }
    }

    private static void AddTransactionItem(InstallFileTransaction transaction, string stageRoot, string installDir, string backupRoot, string relative, bool hasStagedFile, HashSet<string> seen)
    {
        if (string.IsNullOrWhiteSpace(relative) || !seen.Add(relative)) return;
        string target = SafeCombineUnderRoot(installDir, relative);
        string backup = SafeCombineUnderRoot(backupRoot, relative);
        string staged = hasStagedFile ? SafeCombineUnderRoot(stageRoot, relative) : null;
        if (target == null || backup == null || (hasStagedFile && (staged == null || !File.Exists(staged))))
        {
            throw new InvalidDataException("Unsafe or missing staged installer file: " + relative);
        }
        transaction.Items.Add(new InstallTransactionItem
        {
            RelativePath = relative,
            StagedPath = staged,
            TargetPath = target,
            BackupPath = backup
        });
    }

    private static List<string> GetObsoleteManifestEntries(string installDir, List<string> incomingPaths)
    {
        List<string> obsolete = new List<string>();
        string manifestPath = Path.Combine(installDir, InstallManifestFile);
        if (!File.Exists(manifestPath)) return obsolete;
        HashSet<string> incoming = new HashSet<string>(incomingPaths ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
        foreach (string rawLine in File.ReadAllLines(manifestPath))
        {
            string relative = (rawLine ?? string.Empty).Trim();
            if (relative.Length == 0 || incoming.Contains(relative)) continue;
            if (SafeCombineUnderRoot(installDir, relative) != null && !obsolete.Contains(relative))
            {
                obsolete.Add(relative);
            }
        }
        obsolete.Sort(StringComparer.OrdinalIgnoreCase);
        return obsolete;
    }

    private static void EnsureTargetReplaceable(string targetPath, string recoveryPath)
    {
        if (!File.Exists(targetPath)) return;
        FileAttributes originalAttributes = File.GetAttributes(targetPath);
        Exception failure = null;
        try
        {
            ClearBlockingFileAttributes(targetPath);
            using (FileStream stream = new FileStream(targetPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
            }
        }
        catch (Exception ex)
        {
            failure = ex;
        }
        finally
        {
            TrySetFileAttributes(targetPath, originalAttributes);
        }
        if (failure != null)
        {
            throw new InstallerFileOperationException(
                "target-not-replaceable",
                targetPath,
                recoveryPath,
                "目标文件无法安全替换。只读属性已自动处理；文件可能正在运行、被安全软件锁定或当前账户没有写入权限。 / The target file cannot be safely replaced. Read-only attributes were handled automatically; the file may be running, locked by security software, or not writable by the current account: " + targetPath,
                failure);
        }
    }

    private static void CommitInstallTransaction(InstallFileTransaction transaction)
    {
        if (transaction == null) return;
        foreach (InstallTransactionItem item in transaction.Items)
        {
            if (item.NewMoved && File.Exists(item.TargetPath)) NormalizeInstalledFileAttributes(item.TargetPath);
        }
        TryDeleteDirectory(transaction.BackupRoot);
        TryDeleteDirectory(transaction.StageRoot);
    }

    private static Exception RollbackInstallTransaction(InstallFileTransaction transaction)
    {
        if (transaction == null) return null;
        Exception firstError = null;
        for (int index = transaction.Items.Count - 1; index >= 0; index--)
        {
            InstallTransactionItem item = transaction.Items[index];
            try
            {
                if (item.NewMoved && File.Exists(item.TargetPath))
                {
                    ClearBlockingFileAttributes(item.TargetPath);
                    File.Delete(item.TargetPath);
                }
                if (item.OriginalMoved && File.Exists(item.BackupPath))
                {
                    string parent = Path.GetDirectoryName(item.TargetPath);
                    if (!string.IsNullOrWhiteSpace(parent)) Directory.CreateDirectory(parent);
                    if (File.Exists(item.TargetPath))
                    {
                        ClearBlockingFileAttributes(item.TargetPath);
                        File.Delete(item.TargetPath);
                    }
                    File.Move(item.BackupPath, item.TargetPath);
                    File.SetAttributes(item.TargetPath, item.OriginalAttributes);
                }
                else if (item.HadOriginal && File.Exists(item.TargetPath))
                {
                    File.SetAttributes(item.TargetPath, item.OriginalAttributes);
                }
            }
            catch (Exception ex)
            {
                if (firstError == null) firstError = ex;
            }
        }
        TryDeleteDirectory(transaction.StageRoot);
        if (firstError == null) TryDeleteDirectory(transaction.BackupRoot);
        return firstError;
    }

    private static void ClearBlockingFileAttributes(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
        FileAttributes attributes = File.GetAttributes(path);
        FileAttributes normalized = attributes & ~(FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System);
        File.SetAttributes(path, normalized == 0 ? FileAttributes.Normal : normalized);
    }

    private static void NormalizeInstalledFileAttributes(string path)
    {
        ClearBlockingFileAttributes(path);
    }

    private static void TrySetFileAttributes(string path, FileAttributes attributes)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path)) File.SetAttributes(path, attributes);
        }
        catch
        {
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
        string manifestPath = Path.Combine(installDir, InstallManifestFile);
        File.WriteAllLines(manifestPath, manifest.ToArray(), Encoding.UTF8);
        NormalizeInstalledFileAttributes(manifestPath);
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

    private static void DeleteStartMenuShortcuts(string overrideStartMenu)
    {
        string startMenu = !string.IsNullOrWhiteSpace(overrideStartMenu)
            ? Path.GetFullPath(overrideStartMenu)
            : Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        if (string.IsNullOrWhiteSpace(startMenu))
        {
            return;
        }

        string folder = Path.Combine(startMenu, "App Icon Changer");
        DeleteShortcut(Path.Combine(folder, "App Icon Changer.lnk"));
        DeleteShortcut(Path.Combine(folder, "Run Self Test.lnk"));
        DeleteShortcut(Path.Combine(folder, "运行自检.lnk"));
        DeleteShortcut(Path.Combine(folder, "Uninstall App Icon Changer.lnk"));
        DeleteShortcut(Path.Combine(folder, "卸载 App Icon Changer.lnk"));
        TryDeleteEmptyDirectory(folder);
    }

    private static void ValidateIsolatedTestOptions(Options options)
    {
        if (options == null)
        {
            return;
        }

        if (options.TestUiInstallBridge && !options.IsolatedTest)
        {
            throw new InvalidOperationException("/testuiinstallbridge requires /testisolated.");
        }

        if (options.TestFailAfterFileSwitches > 0 && !options.IsolatedTest)
        {
            throw new InvalidOperationException("/testfailafter requires /testisolated.");
        }

        if (!options.IsolatedTest)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(options.InstallDir) ||
            string.IsNullOrWhiteSpace(options.DesktopDir) ||
            string.IsNullOrWhiteSpace(options.StartMenuDir))
        {
            throw new InvalidOperationException("/testisolated requires explicit /dir=, /desktopdir= and /startmenudir= paths.");
        }
    }

    private static string BuildIsolatedUninstallArguments(string installDir, string desktopDir, string startMenuDir)
    {
        return "/uninstall /testisolated /dir=" + QuoteArg(installDir) +
            " /desktopdir=" + QuoteArg(desktopDir) +
            " /startmenudir=" + QuoteArg(startMenuDir);
    }

    private static void StartDelayedRemove(string installDir)
    {
        if (!IsSafeInstallDir(installDir))
        {
            return;
        }

        string cleanupRoot = Path.GetTempPath();
        string cleanupExe = Path.Combine(cleanupRoot, "AppIconChanger-UninstallCleanup-" + Guid.NewGuid().ToString("N") + ".exe");
        File.Copy(Process.GetCurrentProcess().MainModule.FileName, cleanupExe, true);

        string arguments =
            "/cleanupinstall" +
            " /dir=" + QuoteArg(installDir) +
            " /waitpid=" + Process.GetCurrentProcess().Id.ToString() +
            " /quiet";
        ProcessStartInfo startInfo = new ProcessStartInfo();
        startInfo.FileName = cleanupExe;
        startInfo.Arguments = arguments;
        startInfo.WorkingDirectory = cleanupRoot;
        startInfo.UseShellExecute = false;
        startInfo.CreateNoWindow = true;
        startInfo.WindowStyle = ProcessWindowStyle.Hidden;
        Process.Start(startInfo);
    }

    private static void CleanupInstallDirectory(Options options)
    {
        string installDir = NormalizeInstallDir(options.InstallDir);
        if (!IsSafeInstallDir(installDir))
        {
            throw new InvalidOperationException("Unsafe cleanup directory refused: " + installDir);
        }

        WaitForExit(options.WaitProcessId, "Uninstall-AppIconChanger.exe");
        DateTime deadline = DateTime.UtcNow.AddSeconds(30);
        Exception lastError = null;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                if (Directory.Exists(installDir))
                {
                    Directory.Delete(installDir, true);
                }
                TryScheduleSelfDeleteOnReboot();
                return;
            }
            catch (IOException ex)
            {
                lastError = ex;
            }
            catch (UnauthorizedAccessException ex)
            {
                lastError = ex;
            }
            System.Threading.Thread.Sleep(300);
        }
        if (lastError != null) throw lastError;
    }

    private static void WaitForExit(int processId, string name)
    {
        if (processId <= 0 || processId == Process.GetCurrentProcess().Id)
        {
            return;
        }

        DateTime deadline = DateTime.UtcNow.AddSeconds(45);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                using (Process process = Process.GetProcessById(processId))
                {
                    if (process.HasExited) return;
                }
            }
            catch (ArgumentException)
            {
                return;
            }
            System.Threading.Thread.Sleep(200);
        }
        throw new TimeoutException(name + " is still running. Close it and try again.");
    }

    private static void TryScheduleSelfDeleteOnReboot()
    {
        try
        {
            string self = Process.GetCurrentProcess().MainModule.FileName;
            if (string.IsNullOrWhiteSpace(self)) return;
            string name = Path.GetFileName(self);
            if (!name.StartsWith("AppIconChanger-UninstallCleanup-", StringComparison.OrdinalIgnoreCase)) return;
            try { File.Delete(self); } catch { }
            if (File.Exists(self))
            {
                MoveFileEx(self, null, MoveFileDelayUntilReboot);
            }
        }
        catch
        {
        }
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
                ClearBlockingFileAttributes(path);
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
                NormalizeDirectoryTreeForDeletion(path);
                Directory.Delete(path, true);
                return;
            }
            catch
            {
                System.Threading.Thread.Sleep(150);
            }
        }
    }

    private static void NormalizeDirectoryTreeForDeletion(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return;
        foreach (string file in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
        {
            ClearBlockingFileAttributes(file);
        }
        foreach (string directory in Directory.GetDirectories(path, "*", SearchOption.AllDirectories))
        {
            try
            {
                FileAttributes attributes = File.GetAttributes(directory);
                FileAttributes normalized = attributes & ~(FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System);
                File.SetAttributes(directory, normalized == 0 ? FileAttributes.Directory : normalized);
            }
            catch
            {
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

    internal static string BuildFailureDialogText(string operation, string target, Exception ex)
    {
        bool isAdmin = false;
        try
        {
            WindowsIdentity identity = WindowsIdentity.GetCurrent();
            WindowsPrincipal principal = new WindowsPrincipal(identity);
            isAdmin = principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
        }

        if (string.IsNullOrWhiteSpace(target))
        {
            target = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs",
                ProductFolderName);
        }
        InstallerFileOperationException fileError = FindInstallerFileOperationException(ex);
        if (fileError != null && !string.IsNullOrWhiteSpace(fileError.TargetPath))
        {
            target = fileError.TargetPath;
        }
        string failureId = fileError == null ? "installer-operation-failed" : fileError.FailureId;
        string reason = ex == null || string.IsNullOrWhiteSpace(ex.Message)
            ? NativeLocalizationService.Text("未知安装错误。", "Unknown installer error.")
            : ex.Message;
        StringBuilder message = new StringBuilder();
        message.AppendLine(NativeLocalizationService.Text("安装程序操作失败", "Installer operation failed"));
        message.AppendLine("==========================================");
        message.AppendLine(NativeLocalizationService.Text("失败分类：", "Failure ID: ") + failureId);
        message.AppendLine(NativeLocalizationService.Text("执行步骤：", "Step: ") + NativeLocalizationService.LocalizeDisplayText(operation));
        message.AppendLine(NativeLocalizationService.Text("失败对象：", "Target: ") + target);
        message.AppendLine(NativeLocalizationService.Text("是否管理员：", "Administrator: ") + (isAdmin ? NativeLocalizationService.Text("是", "Yes") : NativeLocalizationService.Text("否", "No")));
        message.AppendLine(NativeLocalizationService.Text("失败原因：", "Reason:"));
        message.AppendLine(NativeLocalizationService.LocalizeDisplayText(reason));
        message.AppendLine();
        message.AppendLine(NativeLocalizationService.Text("建议下一步：", "Suggested next steps:"));
        if (string.Equals(failureId, "target-not-replaceable", StringComparison.OrdinalIgnoreCase))
        {
            message.AppendLine(NativeLocalizationService.Text("1. 关闭失败对象对应的程序后重试。只读属性已由安装器自动处理。", "1. Close the process that owns the failed target and retry. Read-only attributes are handled automatically."));
            message.AppendLine(NativeLocalizationService.Text("2. 若程序已关闭，请检查安全软件是否正在扫描或锁定该文件。", "2. If the app is closed, check whether security software is scanning or locking the file."));
            message.AppendLine(NativeLocalizationService.Text("3. 当前用户安装通常不需要管理员权限；不要仅为此错误反复申请 UAC。", "3. A per-user install normally does not require elevation; do not repeatedly request UAC only for this error."));
        }
        else if (string.Equals(failureId, "install-file-transaction-failed", StringComparison.OrdinalIgnoreCase))
        {
            message.AppendLine(NativeLocalizationService.Text("1. 安装器已恢复原有文件，可在关闭相关程序后安全重试。", "1. The previous files were restored; retry safely after closing related processes."));
            message.AppendLine(NativeLocalizationService.Text("2. 可直接从 ZIP 启动；若安全软件持续拦截，先完整解压到普通文件夹再运行。", "2. Direct ZIP launch is supported; if security software keeps blocking it, extract the ZIP fully and run it from a normal folder."));
            message.AppendLine(NativeLocalizationService.Text("3. 若持续失败，请保留自测报告和此 Failure ID。", "3. Keep the self-test report and this Failure ID if the failure continues."));
        }
        else if (string.Equals(failureId, "transaction-rollback-failed", StringComparison.OrdinalIgnoreCase))
        {
            message.AppendLine(NativeLocalizationService.Text("1. 不要连续重试或手动删除安装目录。", "1. Do not retry repeatedly or manually delete the install directory."));
            if (fileError != null && !string.IsNullOrWhiteSpace(fileError.RecoveryPath))
            {
                message.AppendLine(NativeLocalizationService.Text("2. 恢复备份：", "2. Recovery backup: ") + fileError.RecoveryPath);
            }
            else
            {
                message.AppendLine(NativeLocalizationService.Text("2. 保留当前安装目录，供诊断和手动恢复。", "2. Preserve the current install directory for diagnostics and manual recovery."));
            }
            message.AppendLine(NativeLocalizationService.Text("3. 导出问题包并附上此 Failure ID。", "3. Export an issue package and include this Failure ID."));
        }
        else
        {
            message.AppendLine(NativeLocalizationService.Text("1. 关闭正在运行的 AppIconChanger 后重试。", "1. Close any running AppIconChanger process and try again."));
            message.AppendLine(NativeLocalizationService.Text("2. 确认安装目录可写且未被安全软件锁定。", "2. Confirm that the install folder is writable and not locked."));
            message.AppendLine(NativeLocalizationService.Text("3. 若持续失败，请保留自测报告。", "3. Keep the self-test report if the failure continues."));
        }
        return message.ToString().TrimEnd();
    }

    private static InstallerFileOperationException FindInstallerFileOperationException(Exception ex)
    {
        if (ex == null) return null;
        InstallerFileOperationException direct = ex as InstallerFileOperationException;
        if (direct != null) return direct;
        AggregateException aggregate = ex as AggregateException;
        if (aggregate != null)
        {
            foreach (Exception inner in aggregate.InnerExceptions)
            {
                InstallerFileOperationException found = FindInstallerFileOperationException(inner);
                if (found != null) return found;
            }
        }
        return FindInstallerFileOperationException(ex.InnerException);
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
    public bool IsolatedTest;
    public bool TestUiInstallBridge;
    public bool CleanupInstall;
    public string InstallDir;
    public string DesktopDir;
    public string StartMenuDir;
    public int WaitProcessId;
    public int TestFailAfterFileSwitches;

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
            else if (arg.Equals("/testisolated", StringComparison.OrdinalIgnoreCase))
            {
                options.IsolatedTest = true;
            }
            else if (arg.Equals("/testuiinstallbridge", StringComparison.OrdinalIgnoreCase))
            {
                options.TestUiInstallBridge = true;
            }
            else if (arg.Equals("/cleanupinstall", StringComparison.OrdinalIgnoreCase))
            {
                options.CleanupInstall = true;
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
            else if (arg.StartsWith("/waitpid=", StringComparison.OrdinalIgnoreCase))
            {
                int processId;
                if (!int.TryParse(arg.Substring(9).Trim('"'), out processId) || processId < 0)
                {
                    throw new ArgumentException("Invalid /waitpid value.");
                }
                options.WaitProcessId = processId;
            }
            else if (arg.StartsWith("/testfailafter=", StringComparison.OrdinalIgnoreCase))
            {
                int switchCount;
                if (!int.TryParse(arg.Substring(15).Trim('"'), out switchCount) || switchCount <= 0)
                {
                    throw new ArgumentException("Invalid /testfailafter value.");
                }
                options.TestFailAfterFileSwitches = switchCount;
            }
        }

        return options;
    }
}

internal sealed class InstallForm : Form
{
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private readonly TextBox installDirBox;
    private readonly CheckBox desktopBox;
    private readonly CheckBox startMenuBox;
    private readonly Button installButton;
    private readonly Button cancelButton;
    private readonly Button browseButton;
    private readonly TableLayoutPanel rootLayout;
    private readonly Panel viewport;
    private readonly Label summaryLabel;

    public int ExitCode { get; private set; }

    public InstallForm(string installDir, bool createDesktop, bool createStartMenu)
    {
        AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new System.Drawing.Font("Microsoft YaHei UI", 9F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point);
        Text = NativeLocalizationService.Text("应用图标更换器安装程序", "App Icon Changer Setup");
        ClientSize = new System.Drawing.Size(720, 360);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = System.Drawing.Color.White;

        viewport = new Panel();
        viewport.Dock = DockStyle.Fill;
        viewport.AutoScroll = true;
        viewport.BackColor = BackColor;
        Controls.Add(viewport);

        rootLayout = new TableLayoutPanel();
        rootLayout.AutoSize = true;
        rootLayout.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        rootLayout.ColumnCount = 2;
        rootLayout.RowCount = 8;
        rootLayout.Padding = new Padding(20);
        rootLayout.Margin = Padding.Empty;
        rootLayout.BackColor = BackColor;
        rootLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        rootLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 132F));
        for (int row = 0; row < 7; row++) rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        viewport.Controls.Add(rootLayout);
        viewport.ClientSizeChanged += delegate { UpdateResponsiveLayoutWidth(); };

        Label title = new Label();
        title.Text = NativeLocalizationService.Text("安装 App Icon Changer", "Install App Icon Changer");
        title.AutoSize = true;
        title.Dock = DockStyle.Fill;
        title.Margin = new Padding(0, 0, 0, 10);
        title.Font = new System.Drawing.Font(Font.FontFamily, 14, System.Drawing.FontStyle.Bold);
        rootLayout.Controls.Add(title, 0, 0);
        rootLayout.SetColumnSpan(title, 2);

        summaryLabel = new Label();
        summaryLabel.Text = NativeLocalizationService.Text(
            "实验安装包：当前用户安装，不需要管理员权限。会创建开始菜单和桌面快捷方式，并写入当前用户卸载项。",
            "Experimental installer: installs for the current user without administrator rights, creates Start Menu and desktop shortcuts, and writes the current-user uninstall entry.");
        summaryLabel.AutoSize = true;
        summaryLabel.Dock = DockStyle.Fill;
        summaryLabel.Margin = new Padding(0, 0, 0, 18);
        rootLayout.Controls.Add(summaryLabel, 0, 1);
        rootLayout.SetColumnSpan(summaryLabel, 2);

        Label pathLabel = new Label();
        pathLabel.Text = NativeLocalizationService.Text("安装位置：", "Install location:");
        pathLabel.AutoSize = true;
        pathLabel.Dock = DockStyle.Fill;
        pathLabel.Margin = new Padding(0, 0, 0, 6);
        rootLayout.Controls.Add(pathLabel, 0, 2);
        rootLayout.SetColumnSpan(pathLabel, 2);

        installDirBox = new TextBox();
        installDirBox.Dock = DockStyle.Fill;
        installDirBox.Margin = new Padding(0, 0, 12, 14);
        installDirBox.Text = string.IsNullOrWhiteSpace(installDir) ? GetDefaultInstallDirForForm() : installDir;
        rootLayout.Controls.Add(installDirBox, 0, 3);

        browseButton = new Button();
        browseButton.Text = NativeLocalizationService.Text("浏览", "Browse");
        browseButton.AutoSize = true;
        browseButton.Dock = DockStyle.Top;
        browseButton.Margin = new Padding(0, 0, 0, 14);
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
        rootLayout.Controls.Add(browseButton, 1, 3);

        desktopBox = new CheckBox();
        desktopBox.Text = NativeLocalizationService.Text("创建桌面快捷方式", "Create desktop shortcut");
        desktopBox.AutoSize = true;
        desktopBox.Dock = DockStyle.Fill;
        desktopBox.Margin = new Padding(0, 0, 0, 8);
        desktopBox.Checked = createDesktop;
        rootLayout.Controls.Add(desktopBox, 0, 4);
        rootLayout.SetColumnSpan(desktopBox, 2);

        startMenuBox = new CheckBox();
        startMenuBox.Text = NativeLocalizationService.Text("创建开始菜单文件夹", "Create Start Menu folder");
        startMenuBox.AutoSize = true;
        startMenuBox.Dock = DockStyle.Fill;
        startMenuBox.Margin = new Padding(0, 0, 0, 18);
        startMenuBox.Checked = createStartMenu;
        rootLayout.Controls.Add(startMenuBox, 0, 5);
        rootLayout.SetColumnSpan(startMenuBox, 2);

        Panel spacer = new Panel();
        spacer.Height = 12;
        spacer.Margin = Padding.Empty;
        rootLayout.Controls.Add(spacer, 0, 6);
        rootLayout.SetColumnSpan(spacer, 2);

        FlowLayoutPanel actionPanel = new FlowLayoutPanel();
        actionPanel.AutoSize = true;
        actionPanel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        actionPanel.Dock = DockStyle.Fill;
        actionPanel.FlowDirection = FlowDirection.RightToLeft;
        actionPanel.WrapContents = false;
        actionPanel.Margin = Padding.Empty;

        installButton = new Button();
        installButton.Text = NativeLocalizationService.Text("安装", "Install");
        installButton.AutoSize = true;
        installButton.MinimumSize = new System.Drawing.Size(110, 34);
        installButton.Margin = new Padding(10, 0, 0, 0);
        installButton.Click += delegate
        {
            try
            {
                installButton.Enabled = false;
                cancelButton.Enabled = false;
                ProgramStatus(NativeLocalizationService.Text("正在安装...", "Installing..."));
                InstallFromUi(installDirBox.Text, desktopBox.Checked, startMenuBox.Checked, false, null, null);
                ExitCode = 0;
                Close();
            }
            catch (Exception ex)
            {
                installButton.Enabled = true;
                cancelButton.Enabled = true;
                try
                {
                    Console.Error.WriteLine(ex.ToString());
                }
                catch
                {
                }
                MessageBox.Show(
                    this,
                    Program.BuildFailureDialogText(NativeLocalizationService.Text("安装", "Install"), installDirBox.Text, ex),
                    NativeLocalizationService.ProductName,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                ExitCode = 1;
            }
        };

        cancelButton = new Button();
        cancelButton.Text = NativeLocalizationService.Text("取消", "Cancel");
        cancelButton.AutoSize = true;
        cancelButton.MinimumSize = new System.Drawing.Size(110, 34);
        cancelButton.Margin = Padding.Empty;
        cancelButton.Click += delegate
        {
            ExitCode = 1;
            Close();
        };
        actionPanel.Controls.Add(cancelButton);
        actionPanel.Controls.Add(installButton);
        rootLayout.Controls.Add(actionPanel, 0, 7);
        rootLayout.SetColumnSpan(actionPanel, 2);

        Shown += delegate
        {
            ApplyInitialDpiSize();
            FitToWorkingArea();
            UpdateResponsiveLayoutWidth();
        };
        UpdateResponsiveLayoutWidth();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        SuspendLayout();
        viewport.SuspendLayout();
        rootLayout.SuspendLayout();
        try
        {
            base.OnDpiChanged(e);
            if (!e.SuggestedRectangle.IsEmpty) Bounds = ConstrainToWorkingArea(e.SuggestedRectangle);
            FitToWorkingArea();
            UpdateResponsiveLayoutWidth();
        }
        finally
        {
            rootLayout.ResumeLayout(true);
            viewport.ResumeLayout(true);
            ResumeLayout(true);
            Invalidate(true);
        }
    }

    private void FitToWorkingArea()
    {
        System.Drawing.Rectangle working = Screen.FromControl(this).WorkingArea;
        int maxWidth = Math.Max(480, (int)Math.Floor(working.Width * 0.9D));
        int maxHeight = Math.Max(320, (int)Math.Floor(working.Height * 0.9D));
        Size = new System.Drawing.Size(Math.Min(Width, maxWidth), Math.Min(Height, maxHeight));
        MinimumSize = new System.Drawing.Size(Math.Min(ScaleLogical(640), maxWidth), Math.Min(ScaleLogical(340), maxHeight));
    }

    private void ApplyInitialDpiSize()
    {
        ClientSize = new System.Drawing.Size(ScaleLogical(720), ScaleLogical(360));
    }

    private System.Drawing.Rectangle ConstrainToWorkingArea(System.Drawing.Rectangle suggested)
    {
        System.Drawing.Rectangle working = Screen.FromRectangle(suggested).WorkingArea;
        int maxWidth = Math.Max(480, (int)Math.Floor(working.Width * 0.9D));
        int maxHeight = Math.Max(320, (int)Math.Floor(working.Height * 0.9D));
        int width = Math.Min(suggested.Width, maxWidth);
        int height = Math.Min(suggested.Height, maxHeight);
        int left = Math.Max(working.Left, Math.Min(suggested.Left, working.Right - width));
        int top = Math.Max(working.Top, Math.Min(suggested.Top, working.Bottom - height));
        return new System.Drawing.Rectangle(left, top, width, height);
    }

    private void UpdateResponsiveLayoutWidth()
    {
        int width = Math.Max(ScaleLogical(480), viewport.ClientSize.Width - SystemInformation.VerticalScrollBarWidth);
        rootLayout.ColumnStyles[1].Width = Math.Max(ScaleLogical(132), browseButton.PreferredSize.Width);
        rootLayout.Width = width;
        rootLayout.Location = System.Drawing.Point.Empty;
        summaryLabel.MaximumSize = new System.Drawing.Size(Math.Max(ScaleLogical(240), width - rootLayout.Padding.Horizontal), 0);
        rootLayout.PerformLayout();
    }

    private int ScaleLogical(int value)
    {
        int dpi = 96;
        if (IsHandleCreated)
        {
            try
            {
                uint nativeDpi = GetDpiForWindow(Handle);
                if (nativeDpi > 0) dpi = (int)nativeDpi;
            }
            catch
            {
                dpi = DeviceDpi;
            }
        }
        return Math.Max(1, (int)Math.Round(value * dpi / 96D));
    }

    internal static void AssertDpiLayout()
    {
        float[] scales = new float[] { 1F, 1.25F, 1.5F, 2F };
        foreach (float scale in scales)
        {
            using (InstallForm form = new InstallForm(GetDefaultInstallDirForForm(), true, true))
            {
                form.ShowInTaskbar = false;
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new System.Drawing.Point(-32000, -32000);
                form.ClientSize = new System.Drawing.Size(720, 360);
                if (scale != 1F) form.Scale(new System.Drawing.SizeF(scale, scale));
                form.CreateControl();
                form.UpdateResponsiveLayoutWidth();
                form.PerformLayout();
                if (form.installDirBox.Width < Math.Max(120, (int)Math.Round(240F * scale)) ||
                    form.browseButton.PreferredSize.Width > form.browseButton.Width ||
                    form.installButton.PreferredSize.Height > form.installButton.Height ||
                    form.cancelButton.PreferredSize.Height > form.cancelButton.Height ||
                    form.rootLayout.PreferredSize.Height <= 0)
                {
                    throw new InvalidOperationException("Installer high-DPI layout self-test failed at " + ((int)Math.Round(scale * 100F)).ToString() + "%.");
                }
            }
        }
    }

    private static string GetDefaultInstallDirForForm()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Programs", "AppIconChanger");
    }

    internal static void InstallFromUi(string installDir, bool desktop, bool startMenu, bool quiet, string desktopDir, string startMenuDir)
    {
        Program.Install(installDir, desktop, startMenu, quiet, desktopDir, startMenuDir);
    }

    private void ProgramStatus(string text)
    {
        Text = text;
        Refresh();
    }
}
