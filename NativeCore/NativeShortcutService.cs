internal sealed class NativeShortcutApplyResult
{
    public readonly string IconPath;
    public readonly string PreviousIconLocation;
    public readonly string BackupFolder;
    public readonly string Output;

    public NativeShortcutApplyResult(string iconPath, string previousIconLocation, string backupFolder, string output)
    {
        IconPath = iconPath;
        PreviousIconLocation = previousIconLocation ?? string.Empty;
        BackupFolder = backupFolder ?? string.Empty;
        Output = output ?? string.Empty;
    }
}

internal sealed class NativeShortcutRestoreResult
{
    public readonly string RestoredBackupFolder;
    public readonly string CurrentStateBackupFolder;
    public readonly string Output;

    public NativeShortcutRestoreResult(string restoredBackupFolder, string currentStateBackupFolder, string output)
    {
        RestoredBackupFolder = restoredBackupFolder ?? string.Empty;
        CurrentStateBackupFolder = currentStateBackupFolder ?? string.Empty;
        Output = output ?? string.Empty;
    }
}

internal static class NativeShortcutService
{
    private const int ShcneAssocChanged = 0x08000000;

    [System.Runtime.InteropServices.DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, System.IntPtr item1, System.IntPtr item2);

    internal static void CreateIconFile(string sourcePath, string destinationPath)
    {
        CreateIcon(sourcePath, destinationPath);
    }

    internal static string SetShortcutIconLocation(string shortcutPath, string iconPath)
    {
        NativeDistributionService.EnsureStorePathAllowed(shortcutPath, "modify");
        return SetShortcutIcon(shortcutPath, iconPath);
    }

    internal static void SetShortcutIconLocationRaw(string shortcutPath, string iconLocation)
    {
        NativeDistributionService.EnsureStorePathAllowed(shortcutPath, "restore");
        SetShortcutIconRaw(shortcutPath, iconLocation);
    }

    internal static string ReadShortcutIconLocationValue(string shortcutPath)
    {
        return ReadShortcutIconLocation(shortcutPath);
    }

    internal static void RefreshIconCache()
    {
        RefreshShellIconCache();
    }

    internal static bool RefreshIconCacheWithResult()
    {
        return RefreshShellIconCache();
    }

    public static NativeShortcutApplyResult Apply(string shortcutPath, string imagePath, string iconStore, bool refreshCache)
    {
        return Apply(shortcutPath, imagePath, iconStore, refreshCache, GetDefaultBackupRoot(shortcutPath), "standard-lnk", "safe");
    }

    public static NativeShortcutApplyResult Apply(string shortcutPath, string imagePath, string iconStore, bool refreshCache, string backupRoot, string appKind, string riskLevel)
    {
        shortcutPath = RequireFile(shortcutPath, ".lnk", "Shortcut does not exist");
        NativeDistributionService.EnsureStorePathAllowed(shortcutPath, "modify");
        imagePath = RequireFile(imagePath, null, "Image does not exist");
        if (string.IsNullOrWhiteSpace(iconStore))
        {
            throw new System.ArgumentException("Icon store is empty.");
        }

        System.IO.Directory.CreateDirectory(iconStore);
        string baseName = MakeSafeFileName(System.IO.Path.GetFileNameWithoutExtension(shortcutPath));
        string iconPath = System.IO.Path.Combine(iconStore, baseName + "-icon-" + System.DateTime.Now.ToString("yyyyMMdd-HHmmssfff") + ".ico");
        string backupFolder = string.Empty;
        bool iconCreated = false;
        bool shortcutUpdated = false;
        try
        {
            CreateIcon(imagePath, iconPath);
            iconCreated = true;
            string previousBeforeBackup = ReadShortcutIconLocation(shortcutPath);
            backupFolder = CreateShortcutBackup(shortcutPath, backupRoot, appKind, riskLevel, previousBeforeBackup, imagePath, iconPath, "before-apply");
            string previous = SetShortcutIcon(shortcutPath, iconPath);
            shortcutUpdated = true;
            if (refreshCache)
            {
                RefreshShellIconCache();
            }

            System.Text.StringBuilder output = new System.Text.StringBuilder();
            output.AppendLine("AppIconChanger Native Core / 原生核心");
            output.AppendLine("====================================");
            output.AppendLine("[INFO] Shortcut: " + shortcutPath);
            output.AppendLine("[INFO] Source image: " + imagePath);
            output.AppendLine("[INFO] Icon file: " + iconPath);
            output.AppendLine("[OK] Backup created: " + backupFolder);
            output.AppendLine("[INFO] Previous IconLocation: " + (string.IsNullOrWhiteSpace(previous) ? "<none>" : previous));
            output.AppendLine("[OK] Shortcut IconLocation updated without PowerShell.");
            output.AppendLine(refreshCache ? "[OK] Icon cache refresh notification sent." : "[INFO] Icon cache refresh skipped.");
            return new NativeShortcutApplyResult(iconPath, previous, backupFolder, output.ToString().Trim());
        }
        catch
        {
            if (iconCreated && !shortcutUpdated)
            {
                TryDeleteFile(iconPath);
                TryDeleteDirectory(backupFolder);
            }
            throw;
        }
    }

    public static NativeShortcutRestoreResult Restore(string shortcutPath, string backupRoot, string selectedBackupFolder, bool refreshCache)
    {
        shortcutPath = RequireFile(shortcutPath, ".lnk", "Shortcut does not exist");
        NativeDistributionService.EnsureStorePathAllowed(shortcutPath, "restore");
        backupRoot = NormalizeBackupRoot(backupRoot, shortcutPath);
        string restoreFolder = string.IsNullOrWhiteSpace(selectedBackupFolder)
            ? FindLatestBackupFolder(backupRoot, shortcutPath)
            : ValidateBackupFolder(backupRoot, selectedBackupFolder, shortcutPath);
        string backupShortcut = System.IO.Path.Combine(restoreFolder, System.IO.Path.GetFileName(shortcutPath));
        if (!System.IO.File.Exists(backupShortcut))
        {
            throw new System.IO.FileNotFoundException("Shortcut backup file is missing.", backupShortcut);
        }

        string currentIconLocation = ReadShortcutIconLocation(shortcutPath);
        string currentBackup = CreateShortcutBackup(shortcutPath, backupRoot, "shortcut-only", "safe", currentIconLocation, string.Empty, string.Empty, "before-rollback");
        try
        {
            System.IO.File.Copy(backupShortcut, shortcutPath, true);
            if (refreshCache)
            {
                RefreshShellIconCache();
            }
        }
        catch
        {
            try
            {
                string currentBackupShortcut = System.IO.Path.Combine(currentBackup, System.IO.Path.GetFileName(shortcutPath));
                if (System.IO.File.Exists(currentBackupShortcut))
                {
                    System.IO.File.Copy(currentBackupShortcut, shortcutPath, true);
                }
            }
            catch
            {
            }
            throw;
        }

        System.Text.StringBuilder output = new System.Text.StringBuilder();
        output.AppendLine("AppIconChanger Native Shortcut Restore / 原生快捷方式回滚");
        output.AppendLine("======================================================");
        output.AppendLine("[INFO] Shortcut: " + shortcutPath);
        output.AppendLine("[INFO] Selected backup: " + restoreFolder);
        output.AppendLine("[OK] Current shortcut saved before rollback: " + currentBackup);
        output.AppendLine("[OK] Shortcut restored without modifying the target EXE.");
        output.AppendLine(refreshCache ? "[OK] Icon cache refresh notification sent." : "[INFO] Icon cache refresh skipped.");
        return new NativeShortcutRestoreResult(restoreFolder, currentBackup, output.ToString().Trim());
    }

    public static string[] ListBackupFolders(string backupRoot, string shortcutPath)
    {
        backupRoot = NormalizeBackupRoot(backupRoot, shortcutPath);
        if (!System.IO.Directory.Exists(backupRoot))
        {
            return new string[0];
        }
        System.Collections.Generic.List<string> folders = new System.Collections.Generic.List<string>();
        foreach (System.IO.DirectoryInfo folder in new System.IO.DirectoryInfo(backupRoot).GetDirectories())
        {
            if (IsValidShortcutBackup(folder.FullName, shortcutPath))
            {
                folders.Add(folder.FullName);
            }
        }
        folders.Sort(delegate(string a, string b) { return string.Compare(b, a, System.StringComparison.OrdinalIgnoreCase); });
        return folders.ToArray();
    }

    public static string[] MigrateLegacySystemLauncherBackups(string shortcutPath, string resolvedExe, string legacyBackupRoot, string destinationBackupRoot)
    {
        shortcutPath = RequireFile(shortcutPath, ".lnk", "System launcher shortcut does not exist");
        resolvedExe = System.IO.Path.GetFullPath((resolvedExe ?? string.Empty).Trim().Trim('"'));
        if (!NativeAppDetectionService.IsProtectedSystemExe(resolvedExe))
        {
            throw new System.InvalidOperationException("Legacy migration is restricted to protected Windows launcher targets.");
        }

        legacyBackupRoot = System.IO.Path.GetFullPath((legacyBackupRoot ?? string.Empty).Trim().Trim('"'));
        destinationBackupRoot = NormalizeBackupRoot(destinationBackupRoot, shortcutPath);
        if (NativeAppDetectionService.IsProtectedSystemExe(System.IO.Path.Combine(destinationBackupRoot, "backup.placeholder")))
        {
            throw new System.InvalidOperationException("Legacy backup migration destination must not be inside a protected Windows location.");
        }
        if (!System.IO.Directory.Exists(legacyBackupRoot) || PathsEqual(legacyBackupRoot, destinationBackupRoot))
        {
            return new string[0];
        }

        System.IO.Directory.CreateDirectory(destinationBackupRoot);
        System.IO.DirectoryInfo[] legacyFolders;
        try
        {
            legacyFolders = new System.IO.DirectoryInfo(legacyBackupRoot).GetDirectories();
        }
        catch (System.UnauthorizedAccessException)
        {
            return new string[0];
        }
        catch (System.IO.IOException)
        {
            return new string[0];
        }
        System.Collections.Generic.List<string> migrated = new System.Collections.Generic.List<string>();
        foreach (System.IO.DirectoryInfo legacyFolder in legacyFolders)
        {
            string infoPath = System.IO.Path.Combine(legacyFolder.FullName, "backup-info.txt");
            if (!System.IO.File.Exists(infoPath)) continue;
            System.Collections.Generic.Dictionary<string, string> info = ReadInfoFile(infoPath);
            string legacyShortcut = GetInfoValue(info, "Shortcut sync target", "Input app", "Shortcut path");
            string previousIcon = GetInfoValue(info, "Previous shortcut IconLocation");
            string legacyResolvedExe = GetInfoValue(info, "Resolved EXE");
            if (string.IsNullOrWhiteSpace(legacyShortcut) || string.IsNullOrWhiteSpace(previousIcon) ||
                !PathsEqual(legacyShortcut, shortcutPath) ||
                (!string.IsNullOrWhiteSpace(legacyResolvedExe) && !PathsEqual(legacyResolvedExe, resolvedExe)))
            {
                continue;
            }

            string destination = System.IO.Path.Combine(destinationBackupRoot, "legacy-" + MakeSafeFileName(legacyFolder.Name));
            string destinationShortcut = System.IO.Path.Combine(destination, System.IO.Path.GetFileName(shortcutPath));
            string destinationInfo = System.IO.Path.Combine(destination, "backup-info.txt");
            if (System.IO.File.Exists(destinationInfo) && System.IO.File.Exists(destinationShortcut))
            {
                migrated.Add(destination);
                continue;
            }

            System.IO.Directory.CreateDirectory(destination);
            try
            {
                System.IO.File.Copy(shortcutPath, destinationShortcut, true);
                SetShortcutIconRaw(destinationShortcut, previousIcon);
                string created = GetInfoValue(info, "Created");
                if (string.IsNullOrWhiteSpace(created)) created = legacyFolder.Name;
                string legacyBackupFile = GetInfoValue(info, "Backup file");
                DetectionInfo mechanism = NativeAppDetectionService.CreateMechanismProfile("system-launcher", "safe");
                System.Text.StringBuilder text = new System.Text.StringBuilder();
                text.AppendLine("Schema: appiconchanger.backup.v1");
                text.AppendLine("Created: " + created);
                text.AppendLine("Backup type: shortcut-only");
                text.AppendLine("App kind: system-launcher");
                text.AppendLine("Risk level: safe");
                text.AppendLine("MechanismRule: " + EmptyToNone(mechanism.MechanismRule));
                text.AppendLine("MechanismStableStrategy: " + EmptyToNone(mechanism.MechanismStableStrategy));
                text.AppendLine("MechanismDisabledReason: " + EmptyToNone(mechanism.MechanismDisabledReason));
                text.AppendLine("MechanismRollback: " + EmptyToNone(mechanism.MechanismRollback));
                text.AppendLine("MechanismUpdateRisk: " + EmptyToNone(mechanism.MechanismUpdateRisk));
                text.AppendLine("Operation: legacy-migration");
                text.AppendLine("Input path: " + shortcutPath);
                text.AppendLine("Resolved EXE: " + resolvedExe);
                text.AppendLine("Shortcut path: " + shortcutPath);
                text.AppendLine("Shortcut backup file: " + destinationShortcut);
                text.AppendLine("Previous shortcut IconLocation: " + previousIcon);
                text.AppendLine("Source image: " + EmptyToNone(GetInfoValue(info, "Source image")));
                text.AppendLine("Icon file: " + EmptyToNone(GetInfoValue(info, "Icon file")));
                text.AppendLine("Has runtime assets: false");
                text.AppendLine("Rollback scope: shortcut-only; target EXE must not be modified");
                text.AppendLine("Migrated from legacy folder: " + legacyFolder.FullName);
                text.AppendLine("Legacy backup file: " + EmptyToNone(legacyBackupFile));
                text.AppendLine("Migration note: legacy EXE files were intentionally not copied or restored");
                System.IO.File.WriteAllText(destinationInfo, text.ToString(), new System.Text.UTF8Encoding(false));
                migrated.Add(destination);
            }
            catch
            {
                TryDeleteDirectory(destination);
                throw;
            }
        }
        migrated.Sort(delegate(string a, string b) { return string.Compare(b, a, System.StringComparison.OrdinalIgnoreCase); });
        return migrated.ToArray();
    }

    private static System.Collections.Generic.Dictionary<string, string> ReadInfoFile(string path)
    {
        System.Collections.Generic.Dictionary<string, string> values = new System.Collections.Generic.Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (string line in System.IO.File.ReadAllLines(path))
        {
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            string key = line.Substring(0, colon).Trim();
            if (!values.ContainsKey(key)) values[key] = line.Substring(colon + 1).Trim();
        }
        return values;
    }

    private static string GetInfoValue(System.Collections.Generic.Dictionary<string, string> info, params string[] names)
    {
        if (info == null) return string.Empty;
        foreach (string name in names)
        {
            string value;
            if (info.TryGetValue(name, out value) && !string.IsNullOrWhiteSpace(value) && value != "<none>") return value.Trim().Trim('"');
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

    private static string CreateShortcutBackup(string shortcutPath, string backupRoot, string appKind, string riskLevel, string previousIconLocation, string sourceImage, string iconPath, string operation)
    {
        backupRoot = NormalizeBackupRoot(backupRoot, shortcutPath);
        System.IO.Directory.CreateDirectory(backupRoot);
        string folder = System.IO.Path.Combine(backupRoot, System.DateTime.Now.ToString("yyyyMMdd-HHmmssfff"));
        if (System.IO.Directory.Exists(folder))
        {
            folder += "-" + System.Guid.NewGuid().ToString("N").Substring(0, 8);
        }
        System.IO.Directory.CreateDirectory(folder);
        try
        {
            string shortcutBackup = System.IO.Path.Combine(folder, System.IO.Path.GetFileName(shortcutPath));
            System.IO.File.Copy(shortcutPath, shortcutBackup, true);
            string targetPath = ReadShortcutTargetPath(shortcutPath);
            DetectionInfo mechanism = NativeAppDetectionService.CreateMechanismProfile(appKind, riskLevel);
            System.Text.StringBuilder info = new System.Text.StringBuilder();
            info.AppendLine("Schema: appiconchanger.backup.v1");
            info.AppendLine("Created: " + System.DateTime.Now.ToString("o"));
            info.AppendLine("Backup type: shortcut-only");
            info.AppendLine("App kind: " + EmptyToNone(appKind));
            info.AppendLine("Risk level: " + EmptyToNone(riskLevel));
            info.AppendLine("MechanismRule: " + EmptyToNone(mechanism.MechanismRule));
            info.AppendLine("MechanismStableStrategy: " + EmptyToNone(mechanism.MechanismStableStrategy));
            info.AppendLine("MechanismDisabledReason: " + EmptyToNone(mechanism.MechanismDisabledReason));
            info.AppendLine("MechanismRollback: " + EmptyToNone(mechanism.MechanismRollback));
            info.AppendLine("MechanismUpdateRisk: " + EmptyToNone(mechanism.MechanismUpdateRisk));
            info.AppendLine("Operation: " + EmptyToNone(operation));
            info.AppendLine("Input path: " + shortcutPath);
            info.AppendLine("Resolved EXE: " + EmptyToNone(targetPath));
            info.AppendLine("Shortcut path: " + shortcutPath);
            info.AppendLine("Shortcut backup file: " + shortcutBackup);
            info.AppendLine("Previous shortcut IconLocation: " + EmptyToNone(previousIconLocation));
            info.AppendLine("Source image: " + EmptyToNone(sourceImage));
            info.AppendLine("Icon file: " + EmptyToNone(iconPath));
            info.AppendLine("Has runtime assets: false");
            info.AppendLine("Rollback scope: shortcut-only; target EXE must not be modified");
            System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "backup-info.txt"), info.ToString(), new System.Text.UTF8Encoding(false));
            return folder;
        }
        catch
        {
            TryDeleteDirectory(folder);
            throw;
        }
    }

    private static string NormalizeBackupRoot(string backupRoot, string shortcutPath)
    {
        string value = string.IsNullOrWhiteSpace(backupRoot) ? GetDefaultBackupRoot(shortcutPath) : backupRoot;
        return System.IO.Path.GetFullPath(value.Trim().Trim('"'));
    }

    private static string GetDefaultBackupRoot(string shortcutPath)
    {
        string local = System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(local))
        {
            local = System.IO.Path.GetTempPath();
        }
        string name = MakeSafeFileName(System.IO.Path.GetFileNameWithoutExtension(shortcutPath));
        return System.IO.Path.Combine(local, "AppIconChanger", "Backups", "Shortcuts", name);
    }

    private static string FindLatestBackupFolder(string backupRoot, string shortcutPath)
    {
        string[] folders = ListBackupFolders(backupRoot, shortcutPath);
        if (folders.Length == 0)
        {
            throw new System.IO.DirectoryNotFoundException("No native shortcut backup was found for: " + shortcutPath);
        }
        return folders[0];
    }

    private static string ValidateBackupFolder(string backupRoot, string selectedBackupFolder, string shortcutPath)
    {
        string root = System.IO.Path.GetFullPath(backupRoot).TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar;
        string selected = System.IO.Path.GetFullPath(selectedBackupFolder).TrimEnd(System.IO.Path.DirectorySeparatorChar);
        if (!selected.StartsWith(root, System.StringComparison.OrdinalIgnoreCase))
        {
            throw new System.InvalidOperationException("Selected backup is outside the expected backup root.");
        }
        if (!IsValidShortcutBackup(selected, shortcutPath))
        {
            throw new System.IO.InvalidDataException("Selected folder is not a valid shortcut-only backup: " + selected);
        }
        return selected;
    }

    private static bool IsValidShortcutBackup(string folder, string shortcutPath)
    {
        if (!System.IO.Directory.Exists(folder))
        {
            return false;
        }

        string infoPath = System.IO.Path.Combine(folder, "backup-info.txt");
        string shortcutBackup = System.IO.Path.Combine(folder, System.IO.Path.GetFileName(shortcutPath));
        if (!System.IO.File.Exists(infoPath) || !System.IO.File.Exists(shortcutBackup))
        {
            return false;
        }

        try
        {
            if (System.IO.Directory.GetFiles(folder, "*.exe", System.IO.SearchOption.AllDirectories).Length > 0)
            {
                return false;
            }

            System.Collections.Generic.Dictionary<string, string> info = ReadInfoFile(infoPath);
            string backupType = GetInfoValue(info, "Backup type");
            if (!string.Equals(backupType, "shortcut-only", System.StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string rollbackScope = GetInfoValue(info, "Rollback scope");
            if (!string.IsNullOrWhiteSpace(rollbackScope) &&
                rollbackScope.IndexOf("shortcut-only", System.StringComparison.OrdinalIgnoreCase) < 0)
            {
                return false;
            }

            string recordedShortcut = GetInfoValue(info, "Shortcut path", "Input path", "Shortcut sync target");
            if (!string.IsNullOrWhiteSpace(recordedShortcut) && !PathsEqual(recordedShortcut, shortcutPath))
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

    private static string ReadShortcutTargetPath(string shortcutPath)
    {
        object shell = null;
        object shortcut = null;
        try
        {
            System.Type shellType = System.Type.GetTypeFromProgID("WScript.Shell");
            shell = System.Activator.CreateInstance(shellType);
            shortcut = shellType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
            string target = shortcut.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, shortcut, null) as string;
            return string.IsNullOrWhiteSpace(target) ? string.Empty : System.Environment.ExpandEnvironmentVariables(target);
        }
        finally
        {
            ReleaseComObject(shortcut);
            ReleaseComObject(shell);
        }
    }

    private static string EmptyToNone(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? "<none>" : value;
    }

    public static void SelfTest()
    {
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AppIconChanger 原生测试 日本語 " + System.Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(root);
        try
        {
            string fixtureRoot = System.IO.Path.Combine(root, "较长路径 compatibility segment 01", "日本語 path segment 02", "space path segment 03");
            System.IO.Directory.CreateDirectory(fixtureRoot);
            string imagePath = System.IO.Path.Combine(fixtureRoot, "头像 source image.png");
            using (System.Drawing.Bitmap bitmap = new System.Drawing.Bitmap(80, 48, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (System.Drawing.Graphics graphics = System.Drawing.Graphics.FromImage(bitmap))
            using (System.Drawing.SolidBrush brush = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(255, 238, 170, 202)))
            {
                graphics.Clear(System.Drawing.Color.Transparent);
                graphics.FillEllipse(brush, 8, 4, 40, 40);
                bitmap.Save(imagePath, System.Drawing.Imaging.ImageFormat.Png);
            }

            string fakeIco = System.IO.Path.Combine(fixtureRoot, "伪装图标 fake.ico");
            string corruptPng = System.IO.Path.Combine(fixtureRoot, "损坏图片 corrupt.png");
            System.IO.File.WriteAllText(fakeIco, "this is not an ico", new System.Text.UTF8Encoding(false));
            System.IO.File.WriteAllBytes(corruptPng, new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4 });
            bool fakeIcoRejected = false;
            bool corruptPngRejected = false;
            try
            {
                CreateIconFile(fakeIco, System.IO.Path.Combine(fixtureRoot, "fake-output.ico"));
            }
            catch (System.IO.InvalidDataException)
            {
                fakeIcoRejected = true;
            }
            try
            {
                CreateIconFile(corruptPng, System.IO.Path.Combine(fixtureRoot, "corrupt-output.ico"));
            }
            catch
            {
                corruptPngRejected = true;
            }
            if (!fakeIcoRejected || !corruptPngRejected)
            {
                throw new System.InvalidOperationException("Native Core self-test did not reject a disguised ICO and corrupt PNG.");
            }

            string shortcutPath = System.IO.Path.Combine(fixtureRoot, "原生 shortcut 日本語 test.lnk");
            string commandPath = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.System), "cmd.exe");
            CreateTestShortcut(shortcutPath, commandPath);
            string originalIconLocation = ReadShortcutIconLocation(shortcutPath);
            string backupRoot = System.IO.Path.Combine(fixtureRoot, "backups");
            NativeShortcutApplyResult result = Apply(shortcutPath, imagePath, System.IO.Path.Combine(fixtureRoot, "icons"), false, backupRoot, "system-launcher", "safe");
            if (!System.IO.File.Exists(result.IconPath) || !IsRealIco(result.IconPath))
            {
                throw new System.InvalidOperationException("Native Core self-test did not create a valid ICO.");
            }
            if (ReadShortcutIconLocation(shortcutPath).IndexOf(result.IconPath, System.StringComparison.OrdinalIgnoreCase) < 0)
            {
                throw new System.InvalidOperationException("Native Core self-test did not update shortcut IconLocation.");
            }
            if (!System.IO.File.Exists(System.IO.Path.Combine(result.BackupFolder, "backup-info.txt")) ||
                !System.IO.File.Exists(System.IO.Path.Combine(result.BackupFolder, System.IO.Path.GetFileName(shortcutPath))))
            {
                throw new System.InvalidOperationException("Native Core self-test did not create a complete shortcut backup.");
            }
            string shortcutBackupInfo = System.IO.File.ReadAllText(System.IO.Path.Combine(result.BackupFolder, "backup-info.txt"));
            if (shortcutBackupInfo.IndexOf("MechanismRule:", System.StringComparison.Ordinal) < 0 ||
                shortcutBackupInfo.IndexOf("MechanismStableStrategy:", System.StringComparison.Ordinal) < 0 ||
                shortcutBackupInfo.IndexOf("MechanismRollback:", System.StringComparison.Ordinal) < 0)
            {
                throw new System.InvalidOperationException("Native Core self-test did not write mechanism fields into shortcut backup-info.");
            }
            NativeShortcutRestoreResult restore = Restore(shortcutPath, backupRoot, result.BackupFolder, false);
            if (!string.Equals(ReadShortcutIconLocation(shortcutPath), originalIconLocation, System.StringComparison.OrdinalIgnoreCase))
            {
                throw new System.InvalidOperationException("Native Core self-test did not restore the original shortcut IconLocation.");
            }
            if (!System.IO.Directory.Exists(restore.CurrentStateBackupFolder) || ListBackupFolders(backupRoot, shortcutPath).Length < 2)
            {
                throw new System.InvalidOperationException("Native Core self-test did not save current state before rollback.");
            }

            string badTypeFolder = System.IO.Path.Combine(backupRoot, "bad-exe-type");
            System.IO.Directory.CreateDirectory(badTypeFolder);
            System.IO.File.Copy(shortcutPath, System.IO.Path.Combine(badTypeFolder, System.IO.Path.GetFileName(shortcutPath)), true);
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(badTypeFolder, "backup-info.txt"),
                "Schema: appiconchanger.backup.v1\r\n" +
                "Backup type: exe\r\n" +
                "App kind: standard-exe\r\n" +
                "Input path: " + shortcutPath + "\r\n" +
                "Rollback scope: exe\r\n",
                new System.Text.UTF8Encoding(false));
            string badExeFolder = System.IO.Path.Combine(backupRoot, "bad-shortcut-with-exe");
            System.IO.Directory.CreateDirectory(badExeFolder);
            System.IO.File.Copy(shortcutPath, System.IO.Path.Combine(badExeFolder, System.IO.Path.GetFileName(shortcutPath)), true);
            System.IO.File.WriteAllText(System.IO.Path.Combine(badExeFolder, "payload.exe"), "must-not-restore");
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(badExeFolder, "backup-info.txt"),
                "Schema: appiconchanger.backup.v1\r\n" +
                "Backup type: shortcut-only\r\n" +
                "App kind: system-launcher\r\n" +
                "Input path: " + shortcutPath + "\r\n" +
                "Rollback scope: shortcut-only; target EXE must not be modified\r\n",
                new System.Text.UTF8Encoding(false));
            string[] shortcutBackups = ListBackupFolders(backupRoot, shortcutPath);
            if (ContainsPath(shortcutBackups, badTypeFolder) || ContainsPath(shortcutBackups, badExeFolder))
            {
                throw new System.InvalidOperationException("Native Core self-test accepted a non-shortcut or EXE-bearing shortcut backup.");
            }
            bool rejectedBadType = false;
            bool rejectedBadExe = false;
            try { Restore(shortcutPath, backupRoot, badTypeFolder, false); }
            catch (System.IO.InvalidDataException) { rejectedBadType = true; }
            try { Restore(shortcutPath, backupRoot, badExeFolder, false); }
            catch (System.IO.InvalidDataException) { rejectedBadExe = true; }
            if (!rejectedBadType || !rejectedBadExe)
            {
                throw new System.InvalidOperationException("Native Core self-test did not reject invalid shortcut backup folders.");
            }

            string legacyRoot = System.IO.Path.Combine(root, "legacy-system-backups");
            string legacyFolder = System.IO.Path.Combine(legacyRoot, "20260612-222433");
            string migratedRoot = System.IO.Path.Combine(root, "migrated-system-backups");
            string previousLegacyIcon = System.IO.Path.Combine(root, "original.ico") + ",0";
            System.IO.Directory.CreateDirectory(legacyFolder);
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(legacyFolder, "backup-info.txt"),
                "Created: 2026-06-12T22:24:33\r\n" +
                "Input app: " + shortcutPath + "\r\n" +
                "Resolved EXE: " + commandPath + "\r\n" +
                "Shortcut sync target: " + shortcutPath + "\r\n" +
                "Previous shortcut IconLocation: " + previousLegacyIcon + "\r\n" +
                "Backup file: " + System.IO.Path.Combine(legacyFolder, "cmd.exe") + "\r\n",
                new System.Text.UTF8Encoding(false));
            System.IO.File.WriteAllText(System.IO.Path.Combine(legacyFolder, "cmd.exe"), "legacy-system-exe-must-not-copy");
            string[] migrated = MigrateLegacySystemLauncherBackups(shortcutPath, commandPath, legacyRoot, migratedRoot);
            if (migrated.Length != 1 || System.IO.Directory.GetFiles(migrated[0], "*.exe", System.IO.SearchOption.AllDirectories).Length != 0)
            {
                throw new System.InvalidOperationException("Legacy system backup migration copied an EXE or did not produce one shortcut-only backup.");
            }
            string migratedShortcut = System.IO.Path.Combine(migrated[0], System.IO.Path.GetFileName(shortcutPath));
            if (!string.Equals(ReadShortcutIconLocation(migratedShortcut), previousLegacyIcon, System.StringComparison.OrdinalIgnoreCase) ||
                System.IO.File.ReadAllText(System.IO.Path.Combine(migrated[0], "backup-info.txt")).IndexOf("intentionally not copied", System.StringComparison.OrdinalIgnoreCase) < 0 ||
                System.IO.File.ReadAllText(System.IO.Path.Combine(migrated[0], "backup-info.txt")).IndexOf("MechanismRule:", System.StringComparison.Ordinal) < 0)
            {
                throw new System.InvalidOperationException("Legacy system backup migration did not reconstruct the previous shortcut icon safely.");
            }
            if (MigrateLegacySystemLauncherBackups(shortcutPath, commandPath, legacyRoot, migratedRoot).Length != 1 ||
                ListBackupFolders(migratedRoot, shortcutPath).Length != 1)
            {
                throw new System.InvalidOperationException("Legacy system backup migration is not idempotent.");
            }
        }
        finally
        {
            TryDeleteDirectory(root);
        }
    }

    private static string RequireFile(string path, string extension, string message)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new System.ArgumentException(message + ": <empty>");
        }
        string fullPath = System.IO.Path.GetFullPath(path.Trim().Trim('"'));
        if (!System.IO.File.Exists(fullPath))
        {
            throw new System.IO.FileNotFoundException(message, fullPath);
        }
        if (!string.IsNullOrWhiteSpace(extension) && !string.Equals(System.IO.Path.GetExtension(fullPath), extension, System.StringComparison.OrdinalIgnoreCase))
        {
            throw new System.InvalidOperationException("Unsupported file type: " + fullPath);
        }
        return fullPath;
    }

    private static string MakeSafeFileName(string value)
    {
        string result = string.IsNullOrWhiteSpace(value) ? "shortcut" : value;
        foreach (char invalid in System.IO.Path.GetInvalidFileNameChars())
        {
            result = result.Replace(invalid, '_');
        }
        return result;
    }

    private static bool IsRealIco(string path)
    {
        System.IO.FileInfo file = new System.IO.FileInfo(path);
        if (!file.Exists || file.Length < 6)
        {
            return false;
        }
        using (System.IO.FileStream stream = System.IO.File.OpenRead(path))
        {
            byte[] header = new byte[4];
            return stream.Read(header, 0, 4) == 4 && header[0] == 0 && header[1] == 0 && header[2] == 1 && header[3] == 0;
        }
    }

    private static void CreateIcon(string sourcePath, string destinationPath)
    {
        if (string.Equals(System.IO.Path.GetExtension(sourcePath), ".ico", System.StringComparison.OrdinalIgnoreCase))
        {
            if (!IsRealIco(sourcePath))
            {
                throw new System.IO.InvalidDataException("The file has an .ico extension but is not a valid Windows ICO.");
            }
            System.IO.File.Copy(sourcePath, destinationPath, true);
        }
        else
        {
            ConvertImageToIco(sourcePath, destinationPath);
        }
        if (!IsRealIco(destinationPath))
        {
            throw new System.IO.InvalidDataException("ICO creation failed: " + destinationPath);
        }
        using (System.Drawing.Icon testIcon = new System.Drawing.Icon(destinationPath))
        {
        }
    }

    private static void ConvertImageToIco(string sourcePath, string destinationPath)
    {
        int[] sizes = new int[] { 256, 128, 64, 48, 32, 16 };
        System.Collections.Generic.List<byte[]> frames = new System.Collections.Generic.List<byte[]>();
        using (System.Drawing.Image source = System.Drawing.Image.FromFile(sourcePath))
        {
            foreach (int size in sizes)
            {
                frames.Add(RenderPngFrame(source, size));
            }
        }
        using (System.IO.FileStream stream = System.IO.File.Create(destinationPath))
        using (System.IO.BinaryWriter writer = new System.IO.BinaryWriter(stream))
        {
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)frames.Count);
            int offset = 6 + (16 * frames.Count);
            for (int i = 0; i < frames.Count; i++)
            {
                int size = sizes[i];
                writer.Write((byte)(size == 256 ? 0 : size));
                writer.Write((byte)(size == 256 ? 0 : size));
                writer.Write((byte)0);
                writer.Write((byte)0);
                writer.Write((ushort)1);
                writer.Write((ushort)32);
                writer.Write((uint)frames[i].Length);
                writer.Write((uint)offset);
                offset += frames[i].Length;
            }
            foreach (byte[] frame in frames)
            {
                writer.Write(frame);
            }
        }
    }

    private static byte[] RenderPngFrame(System.Drawing.Image source, int size)
    {
        using (System.Drawing.Bitmap bitmap = new System.Drawing.Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
        using (System.Drawing.Graphics graphics = System.Drawing.Graphics.FromImage(bitmap))
        using (System.IO.MemoryStream memory = new System.IO.MemoryStream())
        {
            graphics.Clear(System.Drawing.Color.Transparent);
            graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
            graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            graphics.CompositingQuality = System.Drawing.Drawing2D.CompositingQuality.HighQuality;
            double scale = System.Math.Min((double)size / source.Width, (double)size / source.Height);
            int width = System.Math.Max(1, (int)System.Math.Round(source.Width * scale));
            int height = System.Math.Max(1, (int)System.Math.Round(source.Height * scale));
            graphics.DrawImage(source, (size - width) / 2, (size - height) / 2, width, height);
            bitmap.Save(memory, System.Drawing.Imaging.ImageFormat.Png);
            return memory.ToArray();
        }
    }

    private static string SetShortcutIcon(string shortcutPath, string iconPath)
    {
        object shell = null;
        object shortcut = null;
        try
        {
            System.Type shellType = System.Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null)
            {
                throw new System.InvalidOperationException("Windows Shortcut COM service is unavailable.");
            }
            shell = System.Activator.CreateInstance(shellType);
            shortcut = shellType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
            System.Type shortcutType = shortcut.GetType();
            string previous = shortcutType.InvokeMember("IconLocation", System.Reflection.BindingFlags.GetProperty, null, shortcut, null) as string;
            shortcutType.InvokeMember("IconLocation", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { iconPath + ",0" });
            shortcutType.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, shortcut, null);
            return previous ?? string.Empty;
        }
        finally
        {
            ReleaseComObject(shortcut);
            ReleaseComObject(shell);
        }
    }

    private static void SetShortcutIconRaw(string shortcutPath, string iconLocation)
    {
        object shell = null;
        object shortcut = null;
        try
        {
            System.Type shellType = System.Type.GetTypeFromProgID("WScript.Shell");
            shell = System.Activator.CreateInstance(shellType);
            shortcut = shellType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
            System.Type shortcutType = shortcut.GetType();
            shortcutType.InvokeMember("IconLocation", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { iconLocation ?? string.Empty });
            shortcutType.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, shortcut, null);
        }
        finally
        {
            ReleaseComObject(shortcut);
            ReleaseComObject(shell);
        }
    }

    private static void CreateTestShortcut(string shortcutPath, string targetPath)
    {
        object shell = null;
        object shortcut = null;
        try
        {
            System.Type shellType = System.Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null)
            {
                throw new System.InvalidOperationException("Windows Shortcut COM service is unavailable.");
            }
            shell = System.Activator.CreateInstance(shellType);
            shortcut = shellType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
            System.Type shortcutType = shortcut.GetType();
            shortcutType.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
            shortcutType.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, shortcut, null);
        }
        finally
        {
            ReleaseComObject(shortcut);
            ReleaseComObject(shell);
        }
    }

    private static string ReadShortcutIconLocation(string shortcutPath)
    {
        object shell = null;
        object shortcut = null;
        try
        {
            System.Type shellType = System.Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null)
            {
                throw new System.InvalidOperationException("Windows Shortcut COM service is unavailable.");
            }
            shell = System.Activator.CreateInstance(shellType);
            shortcut = shellType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
            return shortcut.GetType().InvokeMember("IconLocation", System.Reflection.BindingFlags.GetProperty, null, shortcut, null) as string ?? string.Empty;
        }
        finally
        {
            ReleaseComObject(shortcut);
            ReleaseComObject(shell);
        }
    }

    private static bool RefreshShellIconCache()
    {
        bool dispatched = false;
        string ie4uinit = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.Windows), "System32", "ie4uinit.exe");
        if (System.IO.File.Exists(ie4uinit))
        {
            try
            {
                System.Diagnostics.ProcessStartInfo startInfo = new System.Diagnostics.ProcessStartInfo(ie4uinit, "-show");
                startInfo.UseShellExecute = false;
                startInfo.CreateNoWindow = true;
                using (System.Diagnostics.Process process = System.Diagnostics.Process.Start(startInfo))
                {
                    if (process != null)
                    {
                        dispatched = true;
                        process.WaitForExit(5000);
                    }
                }
            }
            catch
            {
            }
        }
        try
        {
            SHChangeNotify(ShcneAssocChanged, 0, System.IntPtr.Zero, System.IntPtr.Zero);
            dispatched = true;
        }
        catch
        {
        }
        return dispatched;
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
        try
        {
            if (System.IO.File.Exists(path))
            {
                System.IO.File.Delete(path);
            }
        }
        catch
        {
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (System.IO.Directory.Exists(path))
            {
                System.IO.Directory.Delete(path, true);
            }
        }
        catch
        {
        }
    }
}
