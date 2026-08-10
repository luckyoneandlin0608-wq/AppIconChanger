internal sealed class NativePwaInfo
{
    public string AppKind = string.Empty;
    public string AppId = string.Empty;
    public string TargetPath = string.Empty;
    public string Arguments = string.Empty;
    public string WebAppDirectory = string.Empty;
    public string IconPath = string.Empty;
    public string Md5Path = string.Empty;
    public string InternalShortcutPath = string.Empty;
    public string BackupRoot = string.Empty;
}

internal sealed class NativePwaResult
{
    public readonly string BackupFolder;
    public readonly string Output;

    public NativePwaResult(string backupFolder, string output)
    {
        BackupFolder = backupFolder ?? string.Empty;
        Output = output ?? string.Empty;
    }
}

internal static class NativePwaService
{
    public static bool TryResolve(string shortcutPath, out NativePwaInfo info)
    {
        info = null;
        if (string.IsNullOrWhiteSpace(shortcutPath) || !System.IO.File.Exists(shortcutPath) ||
            !string.Equals(System.IO.Path.GetExtension(shortcutPath), ".lnk", System.StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        NativeShortcutData shortcut;
        if (!TryReadShortcut(shortcutPath, out shortcut))
        {
            return false;
        }
        string target = ExpandPath(shortcut.TargetPath);
        string targetName = System.IO.Path.GetFileName(target);
        bool chrome = string.Equals(targetName, "chrome_proxy.exe", System.StringComparison.OrdinalIgnoreCase);
        bool edge = string.Equals(targetName, "msedge_proxy.exe", System.StringComparison.OrdinalIgnoreCase);
        if (!chrome && !edge)
        {
            return false;
        }
        string appId = ExtractSwitchValue(shortcut.Arguments, "--app-id");
        string iconPath = GetIconPath(shortcut.IconLocation);
        if (string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(iconPath) || !System.IO.File.Exists(iconPath))
        {
            return false;
        }
        string webAppDirectory = System.IO.Path.GetDirectoryName(iconPath);
        if (!string.Equals(System.IO.Path.GetFileName(webAppDirectory), "_crx_" + appId, System.StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        info = new NativePwaInfo();
        info.AppKind = edge ? "edge-pwa" : "chrome-pwa";
        info.AppId = appId;
        info.TargetPath = target;
        info.Arguments = shortcut.Arguments;
        info.WebAppDirectory = webAppDirectory;
        info.IconPath = System.IO.Path.GetFullPath(iconPath);
        info.Md5Path = iconPath + ".md5";
        info.InternalShortcutPath = System.IO.Path.Combine(webAppDirectory, System.IO.Path.GetFileName(shortcutPath));
        info.BackupRoot = System.IO.Path.Combine(webAppDirectory, "AppIconChanger_Backups");
        return true;
    }

    public static string Plan(string shortcutPath, string imagePath)
    {
        NativePwaInfo info;
        if (!TryResolve(shortcutPath, out info))
        {
            throw new System.InvalidOperationException("The selected shortcut is not a supported Chrome/Edge PWA shortcut.");
        }

        System.Text.StringBuilder output = new System.Text.StringBuilder();
        output.AppendLine("AppIconChanger Native PWA Plan / 原生 PWA 预检查");
        output.AppendLine("================================================");
        output.AppendLine("Mode: 同步 PWA 图标源和快捷方式 / Sync PWA icon source and shortcuts");
        output.AppendLine("App kind: " + info.AppKind);
        output.AppendLine("App id: " + info.AppId);
        output.AppendLine("Shortcut: " + System.IO.Path.GetFullPath(shortcutPath));
        output.AppendLine("Image: " + (string.IsNullOrWhiteSpace(imagePath) ? "<未选择 / Not selected>" : System.IO.Path.GetFullPath(imagePath)));
        output.AppendLine("PWA icon source: " + info.IconPath);
        output.AppendLine("PWA binary MD5: " + info.Md5Path);
        output.AppendLine("PWA internal shortcut: " + (System.IO.File.Exists(info.InternalShortcutPath) ? info.InternalShortcutPath : "<none>"));
        output.AppendLine("Backup root: " + info.BackupRoot);
        output.AppendLine("Shared browser host: " + info.TargetPath);
        output.AppendLine("Will update icon source: yes");
        output.AppendLine("Will update binary MD5: yes");
        output.AppendLine("Will synchronize shortcuts: yes");
        output.AppendLine("Will patch browser host EXE: no");
        output.AppendLine(NativeDistributionService.BuildPolicyReport(shortcutPath, info.TargetPath, false));
        output.AppendLine("Risk summary:");
        output.AppendLine("- 修改前会备份 PWA 图标源、MD5 和快捷方式。 / The PWA icon source, MD5 and shortcuts are backed up first.");
        output.AppendLine("- Chrome/Edge 宿主 EXE 保持不变。 / The shared Chrome/Edge host EXE remains unchanged.");
        output.AppendLine("- 浏览器或 PWA 更新可能重新生成图标资产。 / A browser or PWA update may regenerate these icon assets.");
        return output.ToString().Trim();
    }

    public static NativePwaResult Apply(string shortcutPath, string imagePath, string iconStore, bool refreshCache)
    {
        NativePwaInfo info;
        if (!TryResolve(shortcutPath, out info))
        {
            throw new System.InvalidOperationException("The selected shortcut is not a supported Chrome/Edge PWA shortcut.");
        }
        if (string.IsNullOrWhiteSpace(imagePath) || !System.IO.File.Exists(imagePath))
        {
            throw new System.IO.FileNotFoundException("PWA source image does not exist.", imagePath);
        }
        EnsureStoreTargetsAllowed(info, shortcutPath, "modify");
        System.IO.Directory.CreateDirectory(iconStore);
        string convertedIcon = System.IO.Path.Combine(iconStore, "pwa-" + info.AppId + "-" + System.DateTime.Now.ToString("yyyyMMdd-HHmmssfff") + ".ico");
        string backupFolder = string.Empty;
        try
        {
            NativeShortcutService.CreateIconFile(imagePath, convertedIcon);
            backupFolder = CreateBackup(info, shortcutPath, imagePath, "before-apply");
            try
            {
                System.IO.File.Copy(convertedIcon, info.IconPath, true);
                WriteBinaryMd5(info.IconPath, info.Md5Path);
                NativeShortcutService.SetShortcutIconLocation(shortcutPath, info.IconPath);
                if (System.IO.File.Exists(info.InternalShortcutPath))
                {
                    NativeShortcutService.SetShortcutIconLocation(info.InternalShortcutPath, info.IconPath);
                }
                if (refreshCache)
                {
                    NativeShortcutService.RefreshIconCache();
                }
            }
            catch
            {
                RestoreBackupFiles(info, shortcutPath, backupFolder);
                throw;
            }

            System.Text.StringBuilder output = new System.Text.StringBuilder();
            output.AppendLine("AppIconChanger Native PWA Apply / 原生 PWA 应用");
            output.AppendLine("==============================================");
            output.AppendLine("[INFO] App kind: " + info.AppKind);
            output.AppendLine("[INFO] App id: " + info.AppId);
            output.AppendLine("[INFO] Shared browser host left unchanged: " + info.TargetPath);
            output.AppendLine("[OK] Backup created: " + backupFolder);
            output.AppendLine("[OK] PWA icon source and binary MD5 synchronized: " + info.IconPath);
            output.AppendLine("[OK] Desktop and internal shortcuts synchronized.");
            return new NativePwaResult(backupFolder, output.ToString().Trim());
        }
        finally
        {
            TryDeleteFile(convertedIcon);
        }
    }

    public static NativePwaResult Restore(string shortcutPath, string selectedBackupFolder, bool refreshCache)
    {
        NativePwaInfo info;
        if (!TryResolve(shortcutPath, out info))
        {
            throw new System.InvalidOperationException("The selected shortcut is not a supported Chrome/Edge PWA shortcut.");
        }
        EnsureStoreTargetsAllowed(info, shortcutPath, "restore");
        string restoreFolder = string.IsNullOrWhiteSpace(selectedBackupFolder)
            ? FindLatestBackup(info, shortcutPath)
            : ValidateBackupFolder(info, shortcutPath, selectedBackupFolder);
        string currentBackup = CreateBackup(info, shortcutPath, string.Empty, "before-rollback");
        try
        {
            RestoreBackupFiles(info, shortcutPath, restoreFolder);
            if (refreshCache)
            {
                NativeShortcutService.RefreshIconCache();
            }
        }
        catch
        {
            try { RestoreBackupFiles(info, shortcutPath, currentBackup); } catch { }
            throw;
        }

        System.Text.StringBuilder output = new System.Text.StringBuilder();
        output.AppendLine("AppIconChanger Native PWA Restore / 原生 PWA 回滚");
        output.AppendLine("================================================");
        output.AppendLine("[INFO] App kind: " + info.AppKind);
        output.AppendLine("[INFO] Selected backup: " + restoreFolder);
        output.AppendLine("[OK] Current PWA state saved before rollback: " + currentBackup);
        output.AppendLine("[OK] PWA icon source, MD5 and shortcuts restored.");
        output.AppendLine("[OK] Shared browser host was not modified: " + info.TargetPath);
        return new NativePwaResult(currentBackup, output.ToString().Trim());
    }

    public static string[] ListBackupFolders(string shortcutPath)
    {
        NativePwaInfo info;
        if (!TryResolve(shortcutPath, out info) || !System.IO.Directory.Exists(info.BackupRoot))
        {
            return new string[0];
        }
        System.Collections.Generic.List<string> result = new System.Collections.Generic.List<string>();
        foreach (System.IO.DirectoryInfo folder in new System.IO.DirectoryInfo(info.BackupRoot).GetDirectories())
        {
            if (IsValidBackup(info, shortcutPath, folder.FullName))
            {
                result.Add(folder.FullName);
            }
        }
        result.Sort(delegate(string a, string b) { return string.Compare(b, a, System.StringComparison.OrdinalIgnoreCase); });
        return result.ToArray();
    }

    private static string CreateBackup(NativePwaInfo info, string shortcutPath, string sourceImage, string operation)
    {
        System.IO.Directory.CreateDirectory(info.BackupRoot);
        string folder = System.IO.Path.Combine(info.BackupRoot, System.DateTime.Now.ToString("yyyyMMdd-HHmmssfff"));
        if (System.IO.Directory.Exists(folder))
        {
            folder += "-" + System.Guid.NewGuid().ToString("N").Substring(0, 8);
        }
        System.IO.Directory.CreateDirectory(folder);
        try
        {
            string iconBackup = System.IO.Path.Combine(folder, System.IO.Path.GetFileName(info.IconPath));
            string md5Backup = System.IO.Path.Combine(folder, System.IO.Path.GetFileName(info.Md5Path));
            string shortcutBackup = System.IO.Path.Combine(folder, System.IO.Path.GetFileName(shortcutPath));
            string internalBackup = System.IO.Path.Combine(folder, "internal-shortcut.lnk");
            System.IO.File.Copy(info.IconPath, iconBackup, true);
            if (System.IO.File.Exists(info.Md5Path))
            {
                System.IO.File.Copy(info.Md5Path, md5Backup, true);
            }
            System.IO.File.Copy(shortcutPath, shortcutBackup, true);
            if (System.IO.File.Exists(info.InternalShortcutPath))
            {
                System.IO.File.Copy(info.InternalShortcutPath, internalBackup, true);
            }
            DetectionInfo mechanism = NativeAppDetectionService.CreateMechanismProfile(info.AppKind, "normal");

            System.Text.StringBuilder text = new System.Text.StringBuilder();
            text.AppendLine("Schema: appiconchanger.backup.v1");
            text.AppendLine("Created: " + System.DateTime.Now.ToString("o"));
            text.AppendLine("Backup type: pwa");
            text.AppendLine("App kind: " + info.AppKind);
            text.AppendLine("Risk level: normal");
            text.AppendLine("MechanismRule: " + EmptyToNone(mechanism.MechanismRule));
            text.AppendLine("MechanismStableStrategy: " + EmptyToNone(mechanism.MechanismStableStrategy));
            text.AppendLine("MechanismDisabledReason: " + EmptyToNone(mechanism.MechanismDisabledReason));
            text.AppendLine("MechanismRollback: " + EmptyToNone(mechanism.MechanismRollback));
            text.AppendLine("MechanismUpdateRisk: " + EmptyToNone(mechanism.MechanismUpdateRisk));
            text.AppendLine("Operation: " + operation);
            text.AppendLine("Input path: " + shortcutPath);
            text.AppendLine("Resolved EXE: " + info.TargetPath);
            text.AppendLine("Shortcut: " + shortcutPath);
            text.AppendLine("Shortcut backup file: " + shortcutBackup);
            text.AppendLine("Source image: " + EmptyToNone(sourceImage));
            text.AppendLine("PWA app id: " + info.AppId);
            text.AppendLine("PWA web app dir: " + info.WebAppDirectory);
            text.AppendLine("PWA icon source: " + info.IconPath);
            text.AppendLine("PWA md5 file: " + info.Md5Path);
            text.AppendLine("PWA source icon backup: " + iconBackup);
            text.AppendLine("PWA md5 backup: " + (System.IO.File.Exists(md5Backup) ? md5Backup : "<none>"));
            text.AppendLine("PWA internal shortcut: " + info.InternalShortcutPath);
            text.AppendLine("PWA internal shortcut backup: " + (System.IO.File.Exists(internalBackup) ? internalBackup : "<none>"));
            text.AppendLine("Disabled actions: host-exe-resource");
            text.AppendLine("Rollback scope: pwa-icon-source, md5, desktop-shortcut, internal-shortcut");
            System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "backup-info.txt"), text.ToString(), new System.Text.UTF8Encoding(false));
            return folder;
        }
        catch
        {
            TryDeleteDirectory(folder);
            throw;
        }
    }

    private static void RestoreBackupFiles(NativePwaInfo info, string shortcutPath, string folder)
    {
        EnsureStoreTargetsAllowed(info, shortcutPath, "restore");
        folder = ValidateBackupFolder(info, shortcutPath, folder);
        string iconBackup = System.IO.Path.Combine(folder, System.IO.Path.GetFileName(info.IconPath));
        string md5Backup = System.IO.Path.Combine(folder, System.IO.Path.GetFileName(info.Md5Path));
        string shortcutBackup = System.IO.Path.Combine(folder, System.IO.Path.GetFileName(shortcutPath));
        string internalBackup = System.IO.Path.Combine(folder, "internal-shortcut.lnk");
        System.IO.File.Copy(iconBackup, info.IconPath, true);
        if (System.IO.File.Exists(md5Backup))
        {
            System.IO.File.Copy(md5Backup, info.Md5Path, true);
        }
        else
        {
            WriteBinaryMd5(info.IconPath, info.Md5Path);
        }
        if (System.IO.File.Exists(shortcutBackup))
        {
            System.IO.File.Copy(shortcutBackup, shortcutPath, true);
        }
        NativeShortcutService.SetShortcutIconLocation(shortcutPath, info.IconPath);
        if (System.IO.File.Exists(internalBackup))
        {
            System.IO.File.Copy(internalBackup, info.InternalShortcutPath, true);
        }
        if (System.IO.File.Exists(info.InternalShortcutPath))
        {
            NativeShortcutService.SetShortcutIconLocation(info.InternalShortcutPath, info.IconPath);
        }
    }

    private static void EnsureStoreTargetsAllowed(NativePwaInfo info, string shortcutPath, string operation)
    {
        if (!NativeDistributionService.IsStoreMode) return;
        NativeDistributionService.EnsureStorePathAllowed(shortcutPath, operation);
        NativeDistributionService.EnsureStorePathAllowed(info.IconPath, operation);
        NativeDistributionService.EnsureStorePathAllowed(info.Md5Path, operation);
        NativeDistributionService.EnsureStorePathAllowed(info.BackupRoot, "write");
        if (!string.IsNullOrWhiteSpace(info.InternalShortcutPath) && System.IO.File.Exists(info.InternalShortcutPath))
        {
            NativeDistributionService.EnsureStorePathAllowed(info.InternalShortcutPath, operation);
        }
    }

    private static string FindLatestBackup(NativePwaInfo info, string shortcutPath)
    {
        string[] folders = ListBackupFolders(shortcutPath);
        if (folders.Length == 0)
        {
            throw new System.IO.DirectoryNotFoundException("No native PWA backup was found.");
        }
        return folders[0];
    }

    private static string ValidateBackupFolder(NativePwaInfo info, string shortcutPath, string folder)
    {
        string root = System.IO.Path.GetFullPath(info.BackupRoot).TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar;
        string selected = System.IO.Path.GetFullPath(folder).TrimEnd(System.IO.Path.DirectorySeparatorChar);
        if (!selected.StartsWith(root, System.StringComparison.OrdinalIgnoreCase))
        {
            throw new System.InvalidOperationException("Selected PWA backup is outside the expected backup root.");
        }
        if (!IsValidBackup(info, shortcutPath, selected))
        {
            throw new System.IO.InvalidDataException("Selected folder is not a valid PWA backup: " + selected);
        }
        return selected;
    }

    private static bool IsValidBackup(NativePwaInfo info, string shortcutPath, string folder)
    {
        if (!System.IO.Directory.Exists(folder))
        {
            return false;
        }

        string infoPath = System.IO.Path.Combine(folder, "backup-info.txt");
        if (!System.IO.File.Exists(infoPath) ||
            !System.IO.File.Exists(System.IO.Path.Combine(folder, System.IO.Path.GetFileName(info.IconPath))) ||
            !System.IO.File.Exists(System.IO.Path.Combine(folder, System.IO.Path.GetFileName(shortcutPath))))
        {
            return false;
        }

        try
        {
            if (System.IO.Directory.GetFiles(folder, "*.exe", System.IO.SearchOption.AllDirectories).Length > 0)
            {
                return false;
            }

            System.Collections.Generic.Dictionary<string, string> values = ReadInfoFile(infoPath);
            if (!string.Equals(GetInfoValue(values, "Backup type"), "pwa", System.StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (!string.Equals(GetInfoValue(values, "App kind"), info.AppKind, System.StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (!string.Equals(GetInfoValue(values, "PWA app id"), info.AppId, System.StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (!PathsEqual(GetInfoValue(values, "PWA web app dir"), info.WebAppDirectory) ||
                !PathsEqual(GetInfoValue(values, "PWA icon source"), info.IconPath))
            {
                return false;
            }
            string recordedShortcut = GetInfoValue(values, "Shortcut", "Input path");
            if (!string.IsNullOrWhiteSpace(recordedShortcut) && !PathsEqual(recordedShortcut, shortcutPath))
            {
                return false;
            }
            string rollbackScope = GetInfoValue(values, "Rollback scope");
            if (rollbackScope.IndexOf("pwa-icon-source", System.StringComparison.OrdinalIgnoreCase) < 0 ||
                rollbackScope.IndexOf("host-exe", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                rollbackScope.IndexOf("exe-resource", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }
        }
        catch
        {
            return false;
        }

        return true;
    }

    private static System.Collections.Generic.Dictionary<string, string> ReadInfoFile(string path)
    {
        System.Collections.Generic.Dictionary<string, string> values = new System.Collections.Generic.Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (string line in System.IO.File.ReadAllLines(path, System.Text.Encoding.UTF8))
        {
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            string key = line.Substring(0, colon).Trim();
            if (!values.ContainsKey(key))
            {
                values[key] = line.Substring(colon + 1).Trim();
            }
        }
        return values;
    }

    private static string GetInfoValue(System.Collections.Generic.Dictionary<string, string> values, params string[] keys)
    {
        if (values == null || keys == null) return string.Empty;
        foreach (string key in keys)
        {
            string value;
            if (values.TryGetValue(key, out value) && !string.IsNullOrWhiteSpace(value) && value != "<none>")
            {
                return value.Trim().Trim('"');
            }
        }
        return string.Empty;
    }

    private static bool PathsEqual(string left, string right)
    {
        try
        {
            return string.Equals(
                System.IO.Path.GetFullPath((left ?? string.Empty).Trim().Trim('"')).TrimEnd(System.IO.Path.DirectorySeparatorChar),
                System.IO.Path.GetFullPath((right ?? string.Empty).Trim().Trim('"')).TrimEnd(System.IO.Path.DirectorySeparatorChar),
                System.StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals((left ?? string.Empty).Trim(), (right ?? string.Empty).Trim(), System.StringComparison.OrdinalIgnoreCase);
        }
    }

    private static bool ContainsPath(string[] paths, string expected)
    {
        if (paths == null) return false;
        foreach (string path in paths)
        {
            if (PathsEqual(path, expected))
            {
                return true;
            }
        }
        return false;
    }

    private static void WriteBinaryMd5(string sourcePath, string md5Path)
    {
        using (System.Security.Cryptography.MD5 md5 = System.Security.Cryptography.MD5.Create())
        {
            byte[] hash = md5.ComputeHash(System.IO.File.ReadAllBytes(sourcePath));
            System.IO.File.WriteAllBytes(md5Path, hash);
        }
    }

    private static bool TryReadShortcut(string shortcutPath, out NativeShortcutData data)
    {
        data = null;
        object shell = null;
        object shortcut = null;
        try
        {
            System.Type shellType = System.Type.GetTypeFromProgID("WScript.Shell");
            shell = System.Activator.CreateInstance(shellType);
            shortcut = shellType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
            System.Type shortcutType = shortcut.GetType();
            data = new NativeShortcutData();
            data.TargetPath = shortcutType.InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, shortcut, null) as string ?? string.Empty;
            data.Arguments = shortcutType.InvokeMember("Arguments", System.Reflection.BindingFlags.GetProperty, null, shortcut, null) as string ?? string.Empty;
            data.WorkingDirectory = shortcutType.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.GetProperty, null, shortcut, null) as string ?? string.Empty;
            data.IconLocation = shortcutType.InvokeMember("IconLocation", System.Reflection.BindingFlags.GetProperty, null, shortcut, null) as string ?? string.Empty;
            return true;
        }
        catch
        {
            data = null;
            return false;
        }
        finally
        {
            ReleaseComObject(shortcut);
            ReleaseComObject(shell);
        }
    }

    private static string ExtractSwitchValue(string arguments, string switchName)
    {
        if (string.IsNullOrWhiteSpace(arguments)) return string.Empty;
        int index = arguments.IndexOf(switchName, System.StringComparison.OrdinalIgnoreCase);
        if (index < 0) return string.Empty;
        int position = index + switchName.Length;
        while (position < arguments.Length && (char.IsWhiteSpace(arguments[position]) || arguments[position] == '=')) position++;
        if (position >= arguments.Length) return string.Empty;
        if (arguments[position] == '"')
        {
            int endQuote = arguments.IndexOf('"', position + 1);
            return endQuote > position ? arguments.Substring(position + 1, endQuote - position - 1) : string.Empty;
        }
        int end = position;
        while (end < arguments.Length && !char.IsWhiteSpace(arguments[end])) end++;
        return arguments.Substring(position, end - position);
    }

    private static string GetIconPath(string iconLocation)
    {
        if (string.IsNullOrWhiteSpace(iconLocation)) return string.Empty;
        string value = iconLocation.Trim();
        int comma = value.LastIndexOf(',');
        int index;
        if (comma > 0 && int.TryParse(value.Substring(comma + 1).Trim(), out index)) value = value.Substring(0, comma);
        return ExpandPath(value.Trim().Trim('"'));
    }

    private static string ExpandPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        string expanded = System.Environment.ExpandEnvironmentVariables(path);
        try { return System.IO.Path.GetFullPath(expanded); } catch { return expanded; }
    }

    public static void SelfTest()
    {
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AppIconChanger-NativePwa-Test-" + System.Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(root);
        try
        {
            string systemExe = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.System), "cmd.exe");
            string proxyExe = System.IO.Path.Combine(root, "chrome_proxy.exe");
            System.IO.File.Copy(systemExe, proxyExe, true);
            string proxyHash = HashFile(proxyExe);
            string appId = "abcdefghijklmnopabcdefghijklmnop";
            string webAppDirectory = System.IO.Path.Combine(root, "_crx_" + appId);
            System.IO.Directory.CreateDirectory(webAppDirectory);
            string iconPath = System.IO.Path.Combine(webAppDirectory, "app.ico");
            string firstImage = System.IO.Path.Combine(root, "first.png");
            string secondImage = System.IO.Path.Combine(root, "second.png");
            CreateTestImage(firstImage, System.Drawing.Color.FromArgb(255, 120, 170, 230));
            CreateTestImage(secondImage, System.Drawing.Color.FromArgb(255, 238, 150, 195));
            NativeShortcutService.CreateIconFile(firstImage, iconPath);
            WriteBinaryMd5(iconPath, iconPath + ".md5");
            string originalIconHash = HashFile(iconPath);

            string desktopShortcut = System.IO.Path.Combine(root, "PwaDemo.lnk");
            string internalShortcut = System.IO.Path.Combine(webAppDirectory, "PwaDemo.lnk");
            CreateTestShortcut(desktopShortcut, proxyExe, "--app-id=" + appId, iconPath);
            CreateTestShortcut(internalShortcut, proxyExe, "--app-id=" + appId, iconPath);

            string plan = Plan(desktopShortcut, secondImage);
            if (plan.IndexOf("Will patch browser host EXE: no", System.StringComparison.Ordinal) < 0 ||
                plan.IndexOf(iconPath, System.StringComparison.OrdinalIgnoreCase) < 0 ||
                plan.IndexOf(appId, System.StringComparison.OrdinalIgnoreCase) < 0)
            {
                throw new System.InvalidOperationException("Native PWA self-test did not produce a safe dedicated plan.");
            }

            NativePwaResult apply = Apply(desktopShortcut, secondImage, System.IO.Path.Combine(root, "icons"), false);
            string pwaBackupInfo = System.IO.File.Exists(System.IO.Path.Combine(apply.BackupFolder, "backup-info.txt"))
                ? System.IO.File.ReadAllText(System.IO.Path.Combine(apply.BackupFolder, "backup-info.txt"))
                : string.Empty;
            if (HashFile(iconPath) == originalIconHash ||
                pwaBackupInfo.IndexOf("MechanismRule:", System.StringComparison.Ordinal) < 0 ||
                pwaBackupInfo.IndexOf("MechanismStableStrategy:", System.StringComparison.Ordinal) < 0 ||
                pwaBackupInfo.IndexOf("MechanismRollback:", System.StringComparison.Ordinal) < 0)
            {
                throw new System.InvalidOperationException("Native PWA self-test did not update and back up the icon source.");
            }
            if (new System.IO.FileInfo(iconPath + ".md5").Length != 16 || ListBackupFolders(desktopShortcut).Length != 1)
            {
                throw new System.InvalidOperationException("Native PWA self-test did not write binary MD5 or list the backup.");
            }

            Restore(desktopShortcut, apply.BackupFolder, false);
            if (HashFile(iconPath) != originalIconHash || HashFile(proxyExe) != proxyHash || ListBackupFolders(desktopShortcut).Length < 2)
            {
                throw new System.InvalidOperationException("Native PWA self-test did not restore the source or preserve the browser host.");
            }
            NativePwaInfo chromeInfo;
            if (!TryResolve(desktopShortcut, out chromeInfo))
            {
                throw new System.InvalidOperationException("Native PWA self-test could not resolve the Chrome PWA after restore.");
            }
            string badTypeFolder = System.IO.Path.Combine(chromeInfo.BackupRoot, "bad-pwa-type");
            System.IO.Directory.CreateDirectory(badTypeFolder);
            System.IO.File.Copy(chromeInfo.IconPath, System.IO.Path.Combine(badTypeFolder, System.IO.Path.GetFileName(chromeInfo.IconPath)), true);
            System.IO.File.Copy(desktopShortcut, System.IO.Path.Combine(badTypeFolder, System.IO.Path.GetFileName(desktopShortcut)), true);
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(badTypeFolder, "backup-info.txt"),
                "Schema: appiconchanger.backup.v1\r\n" +
                "Backup type: exe\r\n" +
                "App kind: standard-exe\r\n" +
                "Input path: " + desktopShortcut + "\r\n" +
                "PWA app id: " + chromeInfo.AppId + "\r\n" +
                "PWA web app dir: " + chromeInfo.WebAppDirectory + "\r\n" +
                "PWA icon source: " + chromeInfo.IconPath + "\r\n" +
                "Rollback scope: exe\r\n",
                new System.Text.UTF8Encoding(false));
            string badExeFolder = System.IO.Path.Combine(chromeInfo.BackupRoot, "bad-pwa-with-exe");
            System.IO.Directory.CreateDirectory(badExeFolder);
            System.IO.File.Copy(chromeInfo.IconPath, System.IO.Path.Combine(badExeFolder, System.IO.Path.GetFileName(chromeInfo.IconPath)), true);
            System.IO.File.Copy(desktopShortcut, System.IO.Path.Combine(badExeFolder, System.IO.Path.GetFileName(desktopShortcut)), true);
            System.IO.File.WriteAllText(System.IO.Path.Combine(badExeFolder, "chrome.exe"), "browser-host-must-not-restore");
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(badExeFolder, "backup-info.txt"),
                "Schema: appiconchanger.backup.v1\r\n" +
                "Backup type: pwa\r\n" +
                "App kind: " + chromeInfo.AppKind + "\r\n" +
                "Input path: " + desktopShortcut + "\r\n" +
                "PWA app id: " + chromeInfo.AppId + "\r\n" +
                "PWA web app dir: " + chromeInfo.WebAppDirectory + "\r\n" +
                "PWA icon source: " + chromeInfo.IconPath + "\r\n" +
                "Rollback scope: pwa-icon-source, md5, desktop-shortcut, internal-shortcut\r\n",
                new System.Text.UTF8Encoding(false));
            string[] pwaBackups = ListBackupFolders(desktopShortcut);
            if (ContainsPath(pwaBackups, badTypeFolder) || ContainsPath(pwaBackups, badExeFolder))
            {
                throw new System.InvalidOperationException("Native PWA self-test accepted a non-PWA or EXE-bearing backup folder.");
            }
            bool rejectedBadType = false;
            bool rejectedBadExe = false;
            try { Restore(desktopShortcut, badTypeFolder, false); }
            catch (System.IO.InvalidDataException) { rejectedBadType = true; }
            try { Restore(desktopShortcut, badExeFolder, false); }
            catch (System.IO.InvalidDataException) { rejectedBadExe = true; }
            if (!rejectedBadType || !rejectedBadExe)
            {
                throw new System.InvalidOperationException("Native PWA self-test did not reject invalid PWA backup folders.");
            }

            string edgeId = "ponmlkjihgfedcbaponmlkjihgfedcba";
            string edgeDirectory = System.IO.Path.Combine(root, "_crx_" + edgeId);
            System.IO.Directory.CreateDirectory(edgeDirectory);
            string edgeIcon = System.IO.Path.Combine(edgeDirectory, "app.ico");
            System.IO.File.Copy(iconPath, edgeIcon, true);
            string edgeProxy = System.IO.Path.Combine(root, "msedge_proxy.exe");
            System.IO.File.Copy(systemExe, edgeProxy, true);
            string edgeProxyHash = HashFile(edgeProxy);
            string edgeOriginalIconHash = HashFile(edgeIcon);
            string edgeShortcut = System.IO.Path.Combine(root, "EdgePwa.lnk");
            CreateTestShortcut(edgeShortcut, edgeProxy, "--app-id=" + edgeId, edgeIcon);
            NativePwaInfo edgeInfo;
            if (!TryResolve(edgeShortcut, out edgeInfo) || edgeInfo.AppKind != "edge-pwa")
            {
                throw new System.InvalidOperationException("Native PWA self-test did not recognize Edge PWA.");
            }
            NativePwaResult edgeApply = Apply(edgeShortcut, secondImage, System.IO.Path.Combine(root, "edge-icons"), false);
            if (HashFile(edgeIcon) == edgeOriginalIconHash ||
                !System.IO.File.Exists(System.IO.Path.Combine(edgeApply.BackupFolder, "backup-info.txt")))
            {
                throw new System.InvalidOperationException("Native PWA self-test did not apply and back up the Edge PWA icon source.");
            }
            Restore(edgeShortcut, edgeApply.BackupFolder, false);
            if (HashFile(edgeIcon) != edgeOriginalIconHash ||
                HashFile(edgeProxy) != edgeProxyHash ||
                ListBackupFolders(edgeShortcut).Length < 2)
            {
                throw new System.InvalidOperationException("Native PWA self-test did not restore the Edge PWA source or preserve the Edge browser host.");
            }
        }
        finally
        {
            TryDeleteDirectory(root);
        }
    }

    private static void CreateTestImage(string path, System.Drawing.Color color)
    {
        using (System.Drawing.Bitmap bitmap = new System.Drawing.Bitmap(72, 48, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
        using (System.Drawing.Graphics graphics = System.Drawing.Graphics.FromImage(bitmap))
        using (System.Drawing.SolidBrush brush = new System.Drawing.SolidBrush(color))
        {
            graphics.Clear(System.Drawing.Color.Transparent);
            graphics.FillEllipse(brush, 8, 4, 40, 40);
            bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        }
    }

    private static void CreateTestShortcut(string path, string target, string arguments, string iconPath)
    {
        object shell = null;
        object shortcut = null;
        try
        {
            System.Type shellType = System.Type.GetTypeFromProgID("WScript.Shell");
            shell = System.Activator.CreateInstance(shellType);
            shortcut = shellType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { path });
            System.Type shortcutType = shortcut.GetType();
            shortcutType.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { target });
            shortcutType.InvokeMember("Arguments", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { arguments });
            shortcutType.InvokeMember("IconLocation", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { iconPath + ",0" });
            shortcutType.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, shortcut, null);
        }
        finally
        {
            ReleaseComObject(shortcut);
            ReleaseComObject(shell);
        }
    }

    private static string HashFile(string path)
    {
        using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
        {
            return System.Convert.ToBase64String(sha.ComputeHash(System.IO.File.ReadAllBytes(path)));
        }
    }

    private static string EmptyToNone(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? "<none>" : value;
    }

    private static void ReleaseComObject(object value)
    {
        if (value != null && System.Runtime.InteropServices.Marshal.IsComObject(value))
        {
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(value);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try { if (System.IO.File.Exists(path)) System.IO.File.Delete(path); } catch { }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (System.IO.Directory.Exists(path)) System.IO.Directory.Delete(path, true); } catch { }
    }
}
