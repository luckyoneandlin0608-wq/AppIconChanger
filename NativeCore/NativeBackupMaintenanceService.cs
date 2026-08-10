internal sealed class NativeBackupSummary
{
    public string Folder = string.Empty;
    public string Created = string.Empty;
    public string BackupType = string.Empty;
    public string AppKind = string.Empty;
    public string RiskLevel = string.Empty;
    public string ResolvedExe = string.Empty;
    public string Shortcut = string.Empty;
    public bool HasRuntimeAssets;

    public string ToDisplayString()
    {
        return Created +
            " | 类型 / Type: " + BackupType +
            " | 应用 / App: " + AppKind +
            " | 风险 / Risk: " + RiskLevel +
            " | EXE: " + ResolvedExe +
            " | 快捷方式 / Shortcut: " + (string.IsNullOrWhiteSpace(Shortcut) || Shortcut == "<none>" ? "否 / No" : Shortcut) +
            " | 运行时资产 / Runtime: " + (HasRuntimeAssets ? "是 / Yes" : "否 / No") +
            " | 备份 / Backup: " + Folder;
    }
}

internal static class NativeBackupMaintenanceService
{
    public static NativeBackupSummary ReadSummary(string folder, string fallbackType, bool fallbackRuntimeAssets)
    {
        if (string.IsNullOrWhiteSpace(folder) || !System.IO.Directory.Exists(folder))
            throw new System.IO.DirectoryNotFoundException("Backup folder was not found: " + folder);
        string fullFolder = System.IO.Path.GetFullPath(folder).TrimEnd(System.IO.Path.DirectorySeparatorChar);
        string infoPath = System.IO.Path.Combine(fullFolder, "backup-info.txt");
        if (!System.IO.File.Exists(infoPath)) throw new System.IO.FileNotFoundException("backup-info.txt was not found.", infoPath);
        if (new System.IO.FileInfo(infoPath).Length > 1048576)
            throw new System.InvalidOperationException("backup-info.txt is larger than 1 MB.");

        System.Collections.Generic.Dictionary<string, string> values = new System.Collections.Generic.Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (string rawLine in System.IO.File.ReadAllLines(infoPath))
        {
            int separator = rawLine.IndexOf(':');
            if (separator <= 0) continue;
            string key = rawLine.Substring(0, separator).Trim();
            string value = rawLine.Substring(separator + 1).Trim();
            if (key.Length > 0 && !values.ContainsKey(key)) values.Add(key, value);
        }

        NativeBackupSummary summary = new NativeBackupSummary();
        summary.Folder = fullFolder;
        summary.Created = FormatCreated(GetValue(values, "Created"), fullFolder);
        summary.BackupType = FirstNonEmpty(GetValue(values, "Backup type"), fallbackType, "unknown");
        summary.AppKind = FirstNonEmpty(GetValue(values, "App kind"), InferAppKind(summary.BackupType), "unknown");
        if (string.Equals(summary.AppKind, "squirrel", System.StringComparison.OrdinalIgnoreCase)) summary.BackupType = "squirrel";
        summary.RiskLevel = FirstNonEmpty(GetValue(values, "Risk level"), "unknown");
        summary.ResolvedExe = FirstNonEmpty(GetValue(values, "Resolved EXE"), "<none>");
        summary.Shortcut = FirstNonEmpty(
            GetValue(values, "Shortcut"),
            GetValue(values, "Shortcut path"),
            GetValue(values, "Shortcut sync target"),
            "<none>");
        string runtimeSync = GetValue(values, "Runtime asset sync");
        summary.HasRuntimeAssets = fallbackRuntimeAssets ||
            System.IO.File.Exists(System.IO.Path.Combine(fullFolder, "runtime-assets-info.txt")) ||
            string.Equals(runtimeSync, "enabled", System.StringComparison.OrdinalIgnoreCase) ||
            string.Equals(runtimeSync, "yes", System.StringComparison.OrdinalIgnoreCase);
        return summary;
    }

    public static string Cleanup(string inputPath, string backupType, int keepNewest, bool previewOnly)
    {
        if (keepNewest < 0) throw new System.ArgumentOutOfRangeException("keepNewest");
        DetectionInfo info;
        string report;
        if (!NativeAppDetectionService.TryDetect(inputPath, "Off", out info, out report) || info == null)
            throw new System.InvalidOperationException("Native Core could not resolve the target for backup cleanup.");

        string expectedRoot = info.BackupRoot;
        string[] folders;
        string detectedType;
        if (info.AppKind == "chrome-pwa" || info.AppKind == "edge-pwa")
        {
            NativePwaInfo pwa;
            if (!NativePwaService.TryResolve(inputPath, out pwa)) throw new System.InvalidOperationException("PWA backup root could not be resolved.");
            expectedRoot = pwa.BackupRoot;
            folders = NativePwaService.ListBackupFolders(inputPath);
            detectedType = "pwa";
        }
        else if (info.AppKind == "standard-lnk" || info.AppKind == "system-launcher" || info.AppKind == "wsl-ollama" || info.AppKind == "msix-uwp")
        {
            folders = NativeShortcutService.ListBackupFolders(info.BackupRoot, inputPath);
            detectedType = "shortcut-only";
        }
        else if (info.AppKind == "protected-system-exe")
        {
            throw new System.InvalidOperationException("Protected Windows executable backups cannot be cleaned from this target.");
        }
        else
        {
            folders = NativeExeIconService.ListBackupFolders(inputPath);
            detectedType = info.AppKind == "squirrel" ? "squirrel" : "exe";
        }

        string[] filtered = FilterFoldersBySummary(folders, detectedType, backupType);
        return CleanupValidatedFolders(expectedRoot, filtered, backupType, keepNewest, previewOnly);
    }

    private static string[] FilterFoldersBySummary(string[] folders, string detectedType, string backupType)
    {
        System.Collections.Generic.List<string> filtered = new System.Collections.Generic.List<string>();
        foreach (string folder in folders ?? new string[0])
        {
            bool hasRuntimeFile = System.IO.File.Exists(System.IO.Path.Combine(folder, "runtime-assets-info.txt"));
            string type = detectedType;
            bool hasRuntime = hasRuntimeFile;
            try
            {
                NativeBackupSummary summary = ReadSummary(folder, detectedType, hasRuntimeFile);
                type = summary.BackupType;
                hasRuntime = summary.HasRuntimeAssets;
            }
            catch
            {
                // Damaged metadata is ignored later by CleanupValidatedFolders; keep filtering conservative here.
            }

            if (MatchesFilter(backupType, type, hasRuntime)) filtered.Add(folder);
        }
        return filtered.ToArray();
    }

    private static bool MatchesFilter(string filter, string type, bool hasRuntime)
    {
        if (string.IsNullOrWhiteSpace(filter) || string.Equals(filter, "all", System.StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(filter, "runtime", System.StringComparison.OrdinalIgnoreCase)) return hasRuntime;
        return string.Equals(filter, type, System.StringComparison.OrdinalIgnoreCase);
    }

    private static string CleanupValidatedFolders(string expectedRoot, string[] folders, string backupType, int keepNewest, bool previewOnly)
    {
        string root = System.IO.Path.GetFullPath(expectedRoot).TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar;
        System.Collections.Generic.List<string> safe = new System.Collections.Generic.List<string>();
        foreach (string folder in folders ?? new string[0])
        {
            string full = System.IO.Path.GetFullPath(folder).TrimEnd(System.IO.Path.DirectorySeparatorChar);
            if (!full.StartsWith(root, System.StringComparison.OrdinalIgnoreCase))
                throw new System.InvalidOperationException("Backup cleanup candidate escaped the expected root: " + full);
            if (!System.IO.Directory.Exists(full) || !System.IO.File.Exists(System.IO.Path.Combine(full, "backup-info.txt"))) continue;
            safe.Add(full);
        }
        safe.Sort(delegate(string a, string b) { return string.Compare(b, a, System.StringComparison.OrdinalIgnoreCase); });
        System.Text.StringBuilder output = new System.Text.StringBuilder();
        output.AppendLine("AppIconChanger Native Backup Cleanup / 原生备份清理");
        output.AppendLine("====================================================");
        output.AppendLine("[INFO] Backup root: " + expectedRoot);
        output.AppendLine("[INFO] Backup type filter: " + (string.IsNullOrWhiteSpace(backupType) ? "all" : backupType));
        output.AppendLine("[INFO] Keep newest: " + keepNewest.ToString());
        output.AppendLine("[INFO] Mode: " + (previewOnly ? "preview" : "delete"));
        for (int i = 0; i < safe.Count; i++)
        {
            if (i < keepNewest)
            {
                output.AppendLine("[KEEP] " + safe[i]);
            }
            else if (previewOnly)
            {
                output.AppendLine("[CANDIDATE] " + safe[i]);
            }
            else
            {
                System.IO.Directory.Delete(safe[i], true);
                output.AppendLine("[DELETED] " + safe[i]);
            }
        }
        if (safe.Count <= keepNewest) output.AppendLine("[OK] No old backups matched the cleanup filter.");
        else output.AppendLine(previewOnly ? "[OK] Preview completed; no files were deleted." : "[OK] Old backups deleted.");
        return output.ToString().Trim();
    }

    public static void SelfTest()
    {
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AppIconChanger-NativeCleanup-Test-" + System.Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(root);
        try
        {
            string[] folders = new string[3];
            for (int i = 0; i < folders.Length; i++)
            {
                folders[i] = System.IO.Path.Combine(root, "20260101-00000" + i.ToString());
                System.IO.Directory.CreateDirectory(folders[i]);
                System.IO.File.WriteAllText(System.IO.Path.Combine(folders[i], "backup-info.txt"), "Backup type: exe", new System.Text.UTF8Encoding(false));
            }
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(folders[0], "backup-info.txt"),
                "Created: 2026-06-19T20:00:00-07:00\r\n" +
                "Backup type: squirrel\r\n" +
                "App kind: squirrel\r\n" +
                "Risk level: medium\r\n" +
                "Resolved EXE: C:\\Apps\\Demo.exe\r\n" +
                "Shortcut: C:\\Users\\Test\\Desktop\\Demo.lnk\r\n" +
                "Runtime asset sync: enabled\r\n",
                new System.Text.UTF8Encoding(false));
            NativeBackupSummary summary = ReadSummary(folders[0], "exe", false);
            string display = summary.ToDisplayString();
            if (summary.BackupType != "squirrel" || summary.AppKind != "squirrel" || summary.RiskLevel != "medium" ||
                !summary.HasRuntimeAssets || display.IndexOf("Demo.exe", System.StringComparison.OrdinalIgnoreCase) < 0 ||
                display.IndexOf("Demo.lnk", System.StringComparison.OrdinalIgnoreCase) < 0)
            {
                throw new System.InvalidOperationException("Native backup summary self-test failed.");
            }
            string[] runtimeFiltered = FilterFoldersBySummary(folders, "exe", "runtime");
            if (runtimeFiltered.Length != 1 || !string.Equals(runtimeFiltered[0], folders[0], System.StringComparison.OrdinalIgnoreCase))
                throw new System.InvalidOperationException("Native backup runtime filter self-test failed.");
            string[] squirrelFiltered = FilterFoldersBySummary(folders, "exe", "squirrel");
            if (squirrelFiltered.Length != 1 || !string.Equals(squirrelFiltered[0], folders[0], System.StringComparison.OrdinalIgnoreCase))
                throw new System.InvalidOperationException("Native backup type filter self-test failed.");
            string preview = CleanupValidatedFolders(root, folders, "exe", 1, true);
            if (preview.IndexOf("[CANDIDATE]", System.StringComparison.Ordinal) < 0 || System.IO.Directory.GetDirectories(root).Length != 3)
                throw new System.InvalidOperationException("Native backup cleanup preview self-test failed.");
            CleanupValidatedFolders(root, folders, "exe", 1, false);
            if (System.IO.Directory.GetDirectories(root).Length != 1)
                throw new System.InvalidOperationException("Native backup cleanup delete self-test failed.");
        }
        finally { TryDeleteDirectory(root); }
    }

    private static void TryDeleteDirectory(string path) { try { if (System.IO.Directory.Exists(path)) System.IO.Directory.Delete(path, true); } catch { } }

    private static string GetValue(System.Collections.Generic.Dictionary<string, string> values, string key)
    {
        string value;
        return values.TryGetValue(key, out value) ? value : string.Empty;
    }

    private static string FirstNonEmpty(params string[] values)
    {
        foreach (string value in values)
        {
            if (!string.IsNullOrWhiteSpace(value)) return value.Trim();
        }
        return string.Empty;
    }

    private static string InferAppKind(string backupType)
    {
        if (string.Equals(backupType, "shortcut-only", System.StringComparison.OrdinalIgnoreCase)) return "standard-lnk";
        if (string.Equals(backupType, "pwa", System.StringComparison.OrdinalIgnoreCase)) return "chrome-pwa/edge-pwa";
        if (string.Equals(backupType, "squirrel", System.StringComparison.OrdinalIgnoreCase)) return "squirrel";
        if (string.Equals(backupType, "msix", System.StringComparison.OrdinalIgnoreCase)) return "msix/uwp";
        if (string.Equals(backupType, "exe", System.StringComparison.OrdinalIgnoreCase)) return "standard-exe";
        return "unknown";
    }

    private static string FormatCreated(string value, string folder)
    {
        System.DateTimeOffset parsed;
        if (!string.IsNullOrWhiteSpace(value) && System.DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AllowWhiteSpaces, out parsed))
            return parsed.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        try { return System.IO.Directory.GetLastWriteTime(folder).ToString("yyyy-MM-dd HH:mm:ss"); }
        catch { return "<unknown>"; }
    }
}
