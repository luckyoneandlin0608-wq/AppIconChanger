internal sealed class NativeSelfIconUpdaterOptions
{
    public bool SelfIcon;
    public bool Worker;
    public bool Relaunch;
    public bool Quiet;
    public bool SelfTest;
    public bool SkipShortcuts;
    public bool CleanupTempFolder;
    public string ImagePath = string.Empty;
    public string InstallDir = string.Empty;
    public string AppExePath = string.Empty;
    public string CleanupPath = string.Empty;
    public string ResultPath = string.Empty;
    public int WaitForProcessId;
    public int WaitForUpdaterProcessId;
}

internal static class NativeSelfIconUpdaterService
{
    private static readonly string[] TargetNames = new string[]
    {
        "AppIconChanger.exe",
        "AppIconChanger-SelfTest.exe",
        "AppIconChanger-Diagnostics.exe",
        "Change-App-Icon.exe",
        "Patch-Exe-Icon.exe",
        "AppIconChanger-Updater.exe",
        "Uninstall-AppIconChanger.exe"
    };

    internal static int Run(string[] args)
    {
        NativeSelfIconUpdaterOptions options = Parse(args);
        if (options.SelfTest)
        {
            SelfTest();
            WriteResult(options.ResultPath, "Native self-icon updater self-test passed.");
            System.Console.WriteLine("Native self-icon updater self-test passed.");
            return 0;
        }
        if (options.CleanupTempFolder)
        {
            CleanupTempFolder(options);
            return 0;
        }
        if (!options.SelfIcon)
        {
            throw new System.ArgumentException("Updater only supports -SelfIcon.");
        }
        if (!options.Worker)
        {
            StartWorker(options);
            return 0;
        }

        string backup = Apply(options, true);
        if (!options.Quiet)
        {
            System.Windows.Forms.MessageBox.Show(
                "本工具图标已更新。\r\n\r\nThis tool icon has been updated.\r\n\r\n备份位置 / Backup folder:\r\n" + backup +
                "\r\n\r\n如果仍显示旧图标，请刷新桌面或重新登录。\r\nIf the old icon remains, refresh the desktop or sign in again.",
                "App Icon Changer / 应用图标更换器",
                System.Windows.Forms.MessageBoxButtons.OK,
                System.Windows.Forms.MessageBoxIcon.Information);
        }
        ScheduleWorkerCleanup(options);
        return 0;
    }

    private static NativeSelfIconUpdaterOptions Parse(string[] args)
    {
        NativeSelfIconUpdaterOptions options = new NativeSelfIconUpdaterOptions();
        for (int i = 0; i < (args == null ? 0 : args.Length); i++)
        {
            string arg = args[i] ?? string.Empty;
            if (EqualsArg(arg, "-SelfIcon")) options.SelfIcon = true;
            else if (EqualsArg(arg, "-Worker")) options.Worker = true;
            else if (EqualsArg(arg, "-Relaunch")) options.Relaunch = true;
            else if (EqualsArg(arg, "-Quiet")) options.Quiet = true;
            else if (EqualsArg(arg, "--selftest") || EqualsArg(arg, "-SelfTest")) options.SelfTest = true;
            else if (EqualsArg(arg, "--skip-shortcuts")) options.SkipShortcuts = true;
            else if (EqualsArg(arg, "-CleanupTempFolder"))
            {
                options.CleanupTempFolder = true;
                options.CleanupPath = NextValue(args, ref i, arg);
            }
            else if (EqualsArg(arg, "-ImagePath")) options.ImagePath = NextValue(args, ref i, arg);
            else if (EqualsArg(arg, "-InstallDir")) options.InstallDir = NextValue(args, ref i, arg);
            else if (EqualsArg(arg, "-AppExePath")) options.AppExePath = NextValue(args, ref i, arg);
            else if (EqualsArg(arg, "--result")) options.ResultPath = NextValue(args, ref i, arg);
            else if (EqualsArg(arg, "-WaitForProcessId")) options.WaitForProcessId = ParseProcessId(NextValue(args, ref i, arg), arg);
            else if (EqualsArg(arg, "-WaitForUpdaterProcessId")) options.WaitForUpdaterProcessId = ParseProcessId(NextValue(args, ref i, arg), arg);
        }
        return options;
    }

    private static void StartWorker(NativeSelfIconUpdaterOptions options)
    {
        string installDir = ResolveInstallDirectory(options);
        string[] targets = GetTargets(installDir);
        if (targets.Length == 0)
        {
            throw new System.IO.FileNotFoundException("No AppIconChanger executable targets were found.", installDir);
        }
        EnsureTargetsAreUnsigned(targets);

        string currentExe = System.Windows.Forms.Application.ExecutablePath;
        string tempRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AppIconChanger-SelfIconUpdater-" + System.Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(tempRoot);
        string workerExe = System.IO.Path.Combine(tempRoot, "AppIconChanger-Updater-Worker.exe");
        System.IO.File.Copy(currentExe, workerExe, true);

        System.Collections.Generic.List<string> workerArgs = new System.Collections.Generic.List<string>();
        workerArgs.Add("-SelfIcon");
        workerArgs.Add("-Worker");
        workerArgs.Add("-ImagePath");
        workerArgs.Add(RequireImage(options.ImagePath));
        workerArgs.Add("-InstallDir");
        workerArgs.Add(installDir);
        if (options.WaitForProcessId > 0)
        {
            workerArgs.Add("-WaitForProcessId");
            workerArgs.Add(options.WaitForProcessId.ToString());
        }
        workerArgs.Add("-WaitForUpdaterProcessId");
        workerArgs.Add(System.Diagnostics.Process.GetCurrentProcess().Id.ToString());
        if (options.Relaunch) workerArgs.Add("-Relaunch");
        if (options.Quiet) workerArgs.Add("-Quiet");
        if (options.SkipShortcuts) workerArgs.Add("--skip-shortcuts");

        System.Diagnostics.ProcessStartInfo start = new System.Diagnostics.ProcessStartInfo();
        start.FileName = workerExe;
        start.Arguments = JoinArguments(workerArgs.ToArray());
        start.WorkingDirectory = tempRoot;
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        start.WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden;
        System.Diagnostics.Process process = System.Diagnostics.Process.Start(start);
        if (process == null)
        {
            throw new System.InvalidOperationException("Could not start native updater worker.");
        }
        process.Dispose();
    }

    private static string Apply(NativeSelfIconUpdaterOptions options, bool repairShortcuts)
    {
        string image = RequireImage(options.ImagePath);
        string installDir = ResolveInstallDirectory(options);
        WaitForExit(options.WaitForProcessId, "AppIconChanger.exe");
        WaitForExit(options.WaitForUpdaterProcessId, "AppIconChanger-Updater.exe");

        string[] targets = GetTargets(installDir);
        if (targets.Length == 0)
        {
            throw new System.IO.FileNotFoundException("No AppIconChanger executable targets were found.", installDir);
        }
        EnsureTargetsAreUnsigned(targets);

        string backup = CreateBackup(installDir, targets, image);
        string resources = System.IO.Path.Combine(installDir, "Resources");
        System.IO.Directory.CreateDirectory(resources);
        string productIcon = System.IO.Path.Combine(resources, "ProductIcon.ico");
        string stagedIcon = System.IO.Path.Combine(resources, "ProductIcon-" + System.DateTime.Now.ToString("yyyyMMdd-HHmmssfff") + ".ico");
        NativeShortcutService.CreateIconFile(image, stagedIcon);

        try
        {
            foreach (string target in targets)
            {
                NativeExeIconService.PatchExecutableResource(target, stagedIcon);
            }
            System.IO.File.Copy(stagedIcon, productIcon, true);
            if (repairShortcuts && !options.SkipShortcuts) RepairShortcuts(installDir);
            NativeShortcutService.RefreshIconCache();
        }
        catch
        {
            RestoreBackup(backup, installDir, targets);
            throw;
        }

        if (options.Relaunch)
        {
            string appExe = System.IO.Path.Combine(installDir, "AppIconChanger.exe");
            System.Diagnostics.ProcessStartInfo start = new System.Diagnostics.ProcessStartInfo();
            start.FileName = appExe;
            start.WorkingDirectory = installDir;
            start.UseShellExecute = true;
            System.Diagnostics.Process process = System.Diagnostics.Process.Start(start);
            if (process != null) process.Dispose();
        }
        return backup;
    }

    private static void EnsureTargetsAreUnsigned(string[] targets)
    {
        foreach (string target in targets ?? new string[0])
        {
            NativeAuthenticodeInfo signature = NativeAuthenticodeService.Probe(target);
            if (signature.HasEmbeddedSignature || NativeAuthenticodeService.IsSignedStatus(signature.Status))
            {
                throw new System.InvalidOperationException(
                    "已签名的 AppIconChanger 程序不能修改自身 EXE 图标，否则 Authenticode 签名会失效。请只修改快捷方式图标，或在签名前确定产品图标。 / " +
                    "Signed AppIconChanger binaries cannot patch their own EXE icons because that would invalidate Authenticode. Change only the shortcut icon, or choose the product icon before signing.\r\n\r\nTarget: " + target);
            }
        }
    }

    internal static void WriteFailureLog(string[] args, string error)
    {
        try
        {
            NativeSelfIconUpdaterOptions options = Parse(args);
            string installDir = ResolveInstallDirectory(options);
            string path = System.IO.Path.Combine(installDir, "AppIconChanger-SelfIconUpdate-error.log");
            System.IO.File.WriteAllText(
                path,
                "AppIconChanger native self-icon update failed\r\n" +
                "Created: " + System.DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\r\n" +
                "Backend: native-csharp\r\n\r\n" + (error ?? string.Empty),
                new System.Text.UTF8Encoding(false));
        }
        catch
        {
        }
    }

    private static string ResolveInstallDirectory(NativeSelfIconUpdaterOptions options)
    {
        string candidate = options.InstallDir;
        if (string.IsNullOrWhiteSpace(candidate) && !string.IsNullOrWhiteSpace(options.AppExePath))
        {
            candidate = System.IO.Path.GetDirectoryName(options.AppExePath);
        }
        if (string.IsNullOrWhiteSpace(candidate))
        {
            using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\AppIconChanger", false))
            {
                if (key != null) candidate = key.GetValue("InstallLocation") as string;
            }
        }
        if (string.IsNullOrWhiteSpace(candidate))
        {
            candidate = System.IO.Path.GetDirectoryName(System.Windows.Forms.Application.ExecutablePath);
        }

        string resolved = System.IO.Path.GetFullPath((candidate ?? string.Empty).Trim().Trim('"'));
        if (!System.IO.Directory.Exists(resolved) || !System.IO.File.Exists(System.IO.Path.Combine(resolved, "AppIconChanger.exe")))
        {
            throw new System.IO.DirectoryNotFoundException("Invalid AppIconChanger install directory: " + resolved);
        }
        if (!string.Equals(new System.IO.DirectoryInfo(resolved).Name, "AppIconChanger", System.StringComparison.OrdinalIgnoreCase))
        {
            throw new System.InvalidOperationException("Refusing to modify a directory not named AppIconChanger: " + resolved);
        }
        return resolved;
    }

    private static string RequireImage(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new System.ArgumentException("Choose an image or ICO first.");
        }
        string resolved = System.IO.Path.GetFullPath(path.Trim().Trim('"'));
        if (!System.IO.File.Exists(resolved))
        {
            throw new System.IO.FileNotFoundException("Source image does not exist.", resolved);
        }
        return resolved;
    }

    private static string[] GetTargets(string installDir)
    {
        System.Collections.Generic.List<string> result = new System.Collections.Generic.List<string>();
        foreach (string name in TargetNames)
        {
            string path = System.IO.Path.Combine(installDir, name);
            if (System.IO.File.Exists(path)) result.Add(path);
        }
        return result.ToArray();
    }

    private static string CreateBackup(string installDir, string[] targets, string image)
    {
        string root = System.IO.Path.Combine(installDir, "AppIconChanger_SelfIconBackups");
        string folder = System.IO.Path.Combine(root, System.DateTime.Now.ToString("yyyyMMdd-HHmmssfff") + "-" + System.Guid.NewGuid().ToString("N").Substring(0, 8));
        System.IO.Directory.CreateDirectory(folder);
        foreach (string target in targets)
        {
            System.IO.File.Copy(target, System.IO.Path.Combine(folder, System.IO.Path.GetFileName(target)), true);
        }
        System.Text.StringBuilder info = new System.Text.StringBuilder();
        info.AppendLine("AppIconChanger native self icon backup");
        info.AppendLine("Created: " + System.DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        info.AppendLine("Install dir: " + installDir);
        info.AppendLine("Source image: " + image);
        info.AppendLine("Backend: native-csharp");
        info.AppendLine("Targets:");
        foreach (string target in targets) info.AppendLine("- " + target);
        System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "backup-info.txt"), info.ToString(), new System.Text.UTF8Encoding(false));
        return folder;
    }

    private static void RestoreBackup(string backup, string installDir, string[] targets)
    {
        foreach (string target in targets)
        {
            string source = System.IO.Path.Combine(backup, System.IO.Path.GetFileName(target));
            if (System.IO.File.Exists(source))
            {
                System.IO.File.Copy(source, System.IO.Path.Combine(installDir, System.IO.Path.GetFileName(target)), true);
            }
        }
    }

    private static void RepairShortcuts(string installDir)
    {
        string appExe = System.IO.Path.Combine(installDir, "AppIconChanger.exe");
        string desktop = System.Environment.GetFolderPath(System.Environment.SpecialFolder.DesktopDirectory);
        if (!string.IsNullOrWhiteSpace(desktop))
        {
            CreateShortcut(System.IO.Path.Combine(desktop, "App Icon Changer.lnk"), appExe, installDir, "更换 Windows 应用图标", string.Empty);
        }

        string programs = System.Environment.GetFolderPath(System.Environment.SpecialFolder.Programs);
        if (string.IsNullOrWhiteSpace(programs)) return;
        string folder = System.IO.Path.Combine(programs, "App Icon Changer");
        CreateShortcut(System.IO.Path.Combine(folder, "App Icon Changer.lnk"), appExe, installDir, "更换 Windows 应用图标", string.Empty);
        string selfTest = System.IO.Path.Combine(installDir, "AppIconChanger-SelfTest.exe");
        if (System.IO.File.Exists(selfTest))
        {
            CreateShortcut(System.IO.Path.Combine(folder, "Run Self Test.lnk"), selfTest, installDir, "运行 App Icon Changer 自检", string.Empty);
        }
        string uninstall = System.IO.Path.Combine(installDir, "Uninstall-AppIconChanger.exe");
        if (System.IO.File.Exists(uninstall))
        {
            CreateShortcut(System.IO.Path.Combine(folder, "Uninstall App Icon Changer.lnk"), uninstall, installDir, "卸载 App Icon Changer", "/uninstall");
        }
    }

    private static void CreateShortcut(string shortcutPath, string targetPath, string workingDirectory, string description, string arguments)
    {
        string parent = System.IO.Path.GetDirectoryName(shortcutPath);
        if (!string.IsNullOrWhiteSpace(parent)) System.IO.Directory.CreateDirectory(parent);
        object shell = null;
        object shortcut = null;
        try
        {
            System.Type shellType = System.Type.GetTypeFromProgID("WScript.Shell", true);
            shell = System.Activator.CreateInstance(shellType);
            shortcut = shellType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
            System.Type shortcutType = shortcut.GetType();
            shortcutType.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
            shortcutType.InvokeMember("Arguments", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { arguments ?? string.Empty });
            shortcutType.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { workingDirectory });
            shortcutType.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { description });
            shortcutType.InvokeMember("IconLocation", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { targetPath + ",0" });
            shortcutType.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, shortcut, null);
        }
        finally
        {
            if (shortcut != null && System.Runtime.InteropServices.Marshal.IsComObject(shortcut)) System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shortcut);
            if (shell != null && System.Runtime.InteropServices.Marshal.IsComObject(shell)) System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
        }
    }

    private static void WaitForExit(int processId, string name)
    {
        if (processId <= 0 || processId == System.Diagnostics.Process.GetCurrentProcess().Id) return;
        System.DateTime deadline = System.DateTime.UtcNow.AddSeconds(45);
        while (System.DateTime.UtcNow < deadline)
        {
            try
            {
                using (System.Diagnostics.Process process = System.Diagnostics.Process.GetProcessById(processId))
                {
                    if (process.HasExited) return;
                }
            }
            catch (System.ArgumentException)
            {
                return;
            }
            System.Threading.Thread.Sleep(200);
        }
        throw new System.TimeoutException(name + " is still running. Close it and try again.");
    }

    private static void ScheduleWorkerCleanup(NativeSelfIconUpdaterOptions options)
    {
        string worker = System.Windows.Forms.Application.ExecutablePath;
        string folder = System.IO.Path.GetDirectoryName(worker);
        if (string.IsNullOrWhiteSpace(folder) || !new System.IO.DirectoryInfo(folder).Name.StartsWith("AppIconChanger-SelfIconUpdater-", System.StringComparison.OrdinalIgnoreCase)) return;
        string updaterExe = System.IO.Path.Combine(ResolveInstallDirectory(options), "AppIconChanger-Updater.exe");
        if (!System.IO.File.Exists(updaterExe)) return;
        string[] cleanupArgs = new string[]
        {
            "-CleanupTempFolder",
            folder,
            "-WaitForProcessId",
            System.Diagnostics.Process.GetCurrentProcess().Id.ToString(),
            "-Quiet"
        };
        System.Diagnostics.ProcessStartInfo start = new System.Diagnostics.ProcessStartInfo();
        start.FileName = updaterExe;
        start.Arguments = JoinArguments(cleanupArgs);
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        start.WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden;
        System.Diagnostics.Process process = System.Diagnostics.Process.Start(start);
        if (process != null) process.Dispose();
    }

    private static void CleanupTempFolder(NativeSelfIconUpdaterOptions options)
    {
        string folder = RequireSelfIconTempFolder(options.CleanupPath);
        WaitForExit(options.WaitForProcessId, "AppIconChanger-Updater-Worker.exe");
        if (!System.IO.Directory.Exists(folder)) return;

        System.DateTime deadline = System.DateTime.UtcNow.AddSeconds(20);
        System.Exception lastError = null;
        while (System.DateTime.UtcNow < deadline)
        {
            try
            {
                System.IO.Directory.Delete(folder, true);
                return;
            }
            catch (System.IO.IOException ex)
            {
                lastError = ex;
            }
            catch (System.UnauthorizedAccessException ex)
            {
                lastError = ex;
            }
            System.Threading.Thread.Sleep(250);
        }
        if (lastError != null) throw lastError;
    }

    private static string RequireSelfIconTempFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new System.ArgumentException("Missing temp folder cleanup path.");
        string full = System.IO.Path.GetFullPath(path.Trim().Trim('"'));
        string tempRoot = System.IO.Path.GetFullPath(System.IO.Path.GetTempPath());
        if (!tempRoot.EndsWith(System.IO.Path.DirectorySeparatorChar.ToString(), System.StringComparison.Ordinal))
        {
            tempRoot += System.IO.Path.DirectorySeparatorChar;
        }
        if (!full.StartsWith(tempRoot, System.StringComparison.OrdinalIgnoreCase))
        {
            throw new System.InvalidOperationException("Refusing to clean a folder outside the temp directory: " + full);
        }
        string name = new System.IO.DirectoryInfo(full).Name;
        if (!name.StartsWith("AppIconChanger-SelfIconUpdater-", System.StringComparison.OrdinalIgnoreCase))
        {
            throw new System.InvalidOperationException("Refusing to clean an unrelated temp folder: " + full);
        }
        return full;
    }

    internal static void SelfTest()
    {
        string testRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AppIconChanger-NativeUpdater-Test-" + System.Guid.NewGuid().ToString("N"));
        string installDir = System.IO.Path.Combine(testRoot, "AppIconChanger");
        System.IO.Directory.CreateDirectory(installDir);
        try
        {
            string sourceExe = System.Windows.Forms.Application.ExecutablePath;
            foreach (string name in new string[] { "AppIconChanger.exe", "AppIconChanger-Updater.exe", "Uninstall-AppIconChanger.exe" })
            {
                System.IO.File.Copy(sourceExe, System.IO.Path.Combine(installDir, name), true);
            }
            string image = System.IO.Path.Combine(testRoot, "self-icon.png");
            using (System.Drawing.Bitmap bitmap = new System.Drawing.Bitmap(64, 48, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (System.Drawing.Graphics graphics = System.Drawing.Graphics.FromImage(bitmap))
            using (System.Drawing.SolidBrush brush = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(255, 240, 130, 190)))
            {
                graphics.Clear(System.Drawing.Color.Transparent);
                graphics.FillEllipse(brush, 8, 2, 46, 46);
                bitmap.Save(image, System.Drawing.Imaging.ImageFormat.Png);
            }
            string before = HashFile(System.IO.Path.Combine(installDir, "AppIconChanger.exe"));
            NativeSelfIconUpdaterOptions options = new NativeSelfIconUpdaterOptions();
            options.SelfIcon = true;
            options.Worker = true;
            options.ImagePath = image;
            options.InstallDir = installDir;
            NativeAuthenticodeInfo sourceSignature = NativeAuthenticodeService.Probe(sourceExe);
            bool signedFixture = sourceSignature.HasEmbeddedSignature || NativeAuthenticodeService.IsSignedStatus(sourceSignature.Status);
            if (signedFixture)
            {
                bool blocked = false;
                try
                {
                    Apply(options, false);
                }
                catch (System.InvalidOperationException ex)
                {
                    blocked = ex.Message.IndexOf("Authenticode", System.StringComparison.OrdinalIgnoreCase) >= 0;
                }
                if (!blocked || before != HashFile(System.IO.Path.Combine(installDir, "AppIconChanger.exe")))
                {
                    throw new System.InvalidOperationException("Signed self-icon fixture was not blocked before modification.");
                }
            }
            else
            {
                string backup = Apply(options, false);
                if (!System.IO.File.Exists(System.IO.Path.Combine(backup, "backup-info.txt")) ||
                    !System.IO.File.Exists(System.IO.Path.Combine(installDir, "Resources", "ProductIcon.ico")) ||
                    before == HashFile(System.IO.Path.Combine(installDir, "AppIconChanger.exe")))
                {
                    throw new System.InvalidOperationException("Native self-icon updater did not patch and back up the fixture.");
                }
            }

            string cleanupFolder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AppIconChanger-SelfIconUpdater-" + System.Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(cleanupFolder);
            System.IO.File.WriteAllText(System.IO.Path.Combine(cleanupFolder, "marker.txt"), "cleanup", new System.Text.UTF8Encoding(false));
            NativeSelfIconUpdaterOptions cleanupOptions = new NativeSelfIconUpdaterOptions();
            cleanupOptions.CleanupTempFolder = true;
            cleanupOptions.CleanupPath = cleanupFolder;
            CleanupTempFolder(cleanupOptions);
            if (System.IO.Directory.Exists(cleanupFolder))
            {
                throw new System.InvalidOperationException("Native self-icon updater temp cleanup did not remove the fixture folder.");
            }
        }
        finally
        {
            try { if (System.IO.Directory.Exists(testRoot)) System.IO.Directory.Delete(testRoot, true); } catch { }
        }
    }

    private static string HashFile(string path)
    {
        using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
        {
            return System.Convert.ToBase64String(sha.ComputeHash(System.IO.File.ReadAllBytes(path)));
        }
    }

    private static string NextValue(string[] args, ref int index, string name)
    {
        index++;
        if (args == null || index >= args.Length) throw new System.ArgumentException("Missing value for " + name);
        return args[index];
    }

    private static int ParseProcessId(string value, string name)
    {
        int result;
        if (!int.TryParse(value, out result) || result < 0) throw new System.ArgumentException("Invalid process id for " + name);
        return result;
    }

    private static bool EqualsArg(string value, string expected)
    {
        return string.Equals(value, expected, System.StringComparison.OrdinalIgnoreCase);
    }

    private static string JoinArguments(string[] values)
    {
        return string.Join(" ", System.Array.ConvertAll(values, delegate(string value) { return QuoteArgument(value); }));
    }

    private static string QuoteArgument(string value)
    {
        if (value == null) return "\"\"";
        return "\"" + value.Replace("\"", "\\\"") + "\"";
    }

    private static void WriteResult(string path, string text)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        string full = System.IO.Path.GetFullPath(path);
        string parent = System.IO.Path.GetDirectoryName(full);
        if (!string.IsNullOrWhiteSpace(parent)) System.IO.Directory.CreateDirectory(parent);
        System.IO.File.WriteAllText(full, text, new System.Text.UTF8Encoding(false));
    }
}
