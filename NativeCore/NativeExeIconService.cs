internal sealed class NativeExeIconResult
{
    public readonly string BackupFolder;
    public readonly string IconPath;
    public readonly string Output;

    public NativeExeIconResult(string backupFolder, string iconPath, string output)
    {
        BackupFolder = backupFolder ?? string.Empty;
        IconPath = iconPath ?? string.Empty;
        Output = output ?? string.Empty;
    }
}

internal sealed class NativeRuntimeAssetTarget
{
    public string FullPath = string.Empty;
    public string Kind = string.Empty;
}

internal static class NativeExeIconService
{
    private const uint LoadLibraryAsDataFile = 0x00000002;
    private static readonly System.IntPtr RtIcon = (System.IntPtr)3;
    private static readonly System.IntPtr RtGroupIcon = (System.IntPtr)14;

    private delegate bool EnumResNameProc(System.IntPtr module, System.IntPtr type, System.IntPtr name, System.IntPtr parameter);
    private delegate bool EnumResLangProc(System.IntPtr module, System.IntPtr type, System.IntPtr name, ushort language, System.IntPtr parameter);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern System.IntPtr LoadLibraryEx(string fileName, System.IntPtr file, uint flags);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeLibrary(System.IntPtr module);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool EnumResourceNames(System.IntPtr module, System.IntPtr type, EnumResNameProc callback, System.IntPtr parameter);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool EnumResourceLanguages(System.IntPtr module, System.IntPtr type, System.IntPtr name, EnumResLangProc callback, System.IntPtr parameter);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern System.IntPtr BeginUpdateResource(string fileName, bool deleteExistingResources);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateResource(System.IntPtr update, System.IntPtr type, System.IntPtr name, ushort language, byte[] data, int dataSize);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool EndUpdateResource(System.IntPtr update, bool discard);

    public static string Plan(string inputPath, string imagePath)
    {
        return Plan(inputPath, imagePath, false, "Off");
    }

    public static string Plan(string inputPath, string imagePath, bool patchRuntimeAssets, string scanDepth)
    {
        DetectionInfo info = ResolveSupportedTarget(inputPath);
        int[] groups = GetNumericResourceIds(info.ResolvedExe, 14);
        int[] icons = GetNumericResourceIds(info.ResolvedExe, 3);
        NativeRuntimeAssetTarget[] runtimeTargets = patchRuntimeAssets ? FindRuntimeAssetTargets(info.ResolvedExe, scanDepth) : new NativeRuntimeAssetTarget[0];
        NativeAuthenticodeInfo signature = NativeAuthenticodeService.Probe(info.ResolvedExe);
        System.Text.StringBuilder output = new System.Text.StringBuilder();
        output.AppendLine("AppIconChanger Native EXE Plan / 原生 EXE 预检查");
        output.AppendLine("================================================");
        output.AppendLine("[INFO] Input: " + inputPath);
        output.AppendLine("[INFO] App kind: " + info.AppKind);
        output.AppendLine("[INFO] Resolved EXE: " + info.ResolvedExe);
        output.AppendLine("[INFO] Image: " + EmptyToNone(imagePath));
        output.AppendLine("[INFO] Backup root: " + info.BackupRoot);
        output.AppendLine("[INFO] Group icon resources: " + JoinInts(groups));
        output.AppendLine("[INFO] Existing icon resources: " + JoinInts(icons));
        output.AppendLine("[INFO] Runtime asset patch: " + (patchRuntimeAssets ? "yes" : "no"));
        output.AppendLine("[INFO] Runtime scan depth: " + NormalizeScanDepth(scanDepth));
        output.AppendLine("[INFO] Runtime asset files: " + JoinRuntimeTargets(runtimeTargets));
        output.AppendLine("[INFO] Signature status: " + EmptyToNone(signature.Status));
        output.AppendLine("[INFO] Signer: " + EmptyToNone(signature.SignerSubject));
        output.AppendLine("[INFO] Signature status code: " + EmptyToNone(signature.StatusCode));
        output.AppendLine("[INFO] Operation risk: " + NativeAuthenticodeService.GetOperationRisk(signature.Status, true));
        output.AppendLine(NativeDistributionService.BuildPolicyReport(inputPath, info.ResolvedExe, true));
        output.AppendLine(groups.Length == 0
            ? "[BLOCKED] This EXE has no numeric standard Windows group icon resource."
            : "[READY] Standard EXE icon resource can be patched by Native Core.");
        output.AppendLine(NativeAuthenticodeService.IsSignedStatus(signature.Status)
            ? "[RISK] This EXE has an embedded signature. Patching will invalidate it; the original signed file is preserved in the backup."
            : "[RISK] Patching can be overwritten by app updates. No valid embedded signature was detected.");
        return output.ToString().Trim();
    }

    public static NativeExeIconResult Apply(string inputPath, string imagePath, string iconStore, bool refreshCache)
    {
        return Apply(inputPath, imagePath, iconStore, refreshCache, false, "Off");
    }

    public static NativeExeIconResult Apply(string inputPath, string imagePath, string iconStore, bool refreshCache, bool patchRuntimeAssets, string scanDepth)
    {
        DetectionInfo info = ResolveSupportedTarget(inputPath);
        NativeDistributionService.EnsureStoreExecutablePatchAllowed(info.ResolvedExe);
        RequireFile(imagePath, "Source image does not exist.");
        if (string.IsNullOrWhiteSpace(iconStore))
        {
            throw new System.ArgumentException("Icon store is empty.");
        }

        int[] groupIds = GetNumericResourceIds(info.ResolvedExe, 14);
        if (groupIds.Length == 0)
        {
            throw new System.InvalidOperationException("This EXE does not contain a numeric standard Windows group icon resource.");
        }
        int[] existingIconIds = GetNumericResourceIds(info.ResolvedExe, 3);
        System.IO.Directory.CreateDirectory(iconStore);
        string iconPath = System.IO.Path.Combine(iconStore, MakeSafeName(System.IO.Path.GetFileNameWithoutExtension(info.ResolvedExe)) + ".exe-icon-" + System.DateTime.Now.ToString("yyyyMMdd-HHmmssfff") + ".ico");
        NativeShortcutService.CreateIconFile(imagePath, iconPath);

        IcoFrame[] frames = ReadIcoFrames(iconPath);
        int[] targetIconIds = AllocateIconIds(existingIconIds, frames.Length);
        int groupId = groupIds[0];
        ushort[] languages = GetResourceLanguages(info.ResolvedExe, 14, groupId);
        byte[] groupData = BuildGroupData(frames, targetIconIds);
        byte[][] iconData = new byte[frames.Length][];
        for (int i = 0; i < frames.Length; i++) iconData[i] = frames[i].ImageData;

        string shortcutPath = string.Equals(System.IO.Path.GetExtension(inputPath), ".lnk", System.StringComparison.OrdinalIgnoreCase)
            ? System.IO.Path.GetFullPath(inputPath)
            : string.Empty;
        if (!string.IsNullOrWhiteSpace(shortcutPath)) NativeDistributionService.EnsureStorePathAllowed(shortcutPath, "modify");
        string squirrelIcon = FindSquirrelRootIcon(info, shortcutPath);
        NativeRuntimeAssetTarget[] runtimeTargets = patchRuntimeAssets ? FindRuntimeAssetTargets(info.ResolvedExe, scanDepth) : new NativeRuntimeAssetTarget[0];
        if (!string.IsNullOrWhiteSpace(squirrelIcon)) NativeDistributionService.EnsureStorePathAllowed(squirrelIcon, "modify");
        EnsureStoreRuntimeTargetsAllowed(runtimeTargets, "modify");
        NativeAuthenticodeInfo signatureBefore = NativeAuthenticodeService.Probe(info.ResolvedExe);
        string operationId = "EXE-" + System.DateTime.Now.ToString("yyyyMMddHHmmssfff") + "-" + System.Guid.NewGuid().ToString("N").Substring(0, 6).ToUpperInvariant();
        StopRunningExe(info.ResolvedExe);
        string backupFolder = CreateBackup(info, inputPath, shortcutPath, squirrelIcon, imagePath, iconPath, "before-apply", runtimeTargets, scanDepth, operationId, signatureBefore);
        bool cacheNotificationSent = !refreshCache;
        string verificationOutput = string.Empty;
        NativeAuthenticodeInfo signatureAfter = null;
        try
        {
            try
            {
                ReplaceIconResources(info.ResolvedExe, groupId, languages, targetIconIds, iconData, groupData);
            }
            catch (System.Exception ex)
            {
                throw new System.InvalidOperationException("EXE resource patch failed: " + ex.Message, ex);
            }
            if (!string.IsNullOrWhiteSpace(squirrelIcon))
            {
                System.IO.File.Copy(iconPath, squirrelIcon, true);
            }
            if (!string.IsNullOrWhiteSpace(shortcutPath))
            {
                NativeShortcutService.SetShortcutIconLocation(shortcutPath, string.IsNullOrWhiteSpace(squirrelIcon) ? iconPath : squirrelIcon);
            }
            PatchRuntimeAssets(runtimeTargets, iconPath, imagePath);
            if (refreshCache) cacheNotificationSent = NativeShortcutService.RefreshIconCacheWithResult();
            verificationOutput = VerifyApplyResult(info, groupId, targetIconIds, iconPath, shortcutPath, squirrelIcon, runtimeTargets, refreshCache, cacheNotificationSent);
            signatureAfter = NativeAuthenticodeService.Probe(info.ResolvedExe);
            AppendBackupCompletionMetadata(backupFolder, info.ResolvedExe, signatureAfter, "passed");
        }
        catch (System.Exception applyException)
        {
            try
            {
                RestoreBackupFiles(info, inputPath, shortcutPath, backupFolder);
                VerifyRestoredBackupFiles(info, shortcutPath, backupFolder);
            }
            catch (System.Exception rollbackException)
            {
                throw new System.InvalidOperationException(
                    "[ERROR] Apply failed and automatic rollback verification also failed. Apply: " + applyException.Message +
                    " Rollback: " + rollbackException.Message,
                    applyException);
            }
            throw new System.InvalidOperationException("[ROLLBACK] Apply failed; automatic rollback completed and was verified.\r\n[ERROR] " + applyException.Message, applyException);
        }

        System.Text.StringBuilder output = new System.Text.StringBuilder();
        output.AppendLine("AppIconChanger Native EXE Apply / 原生 EXE 应用");
        output.AppendLine("==============================================");
        output.AppendLine("[INFO] App kind: " + info.AppKind);
        output.AppendLine("[INFO] Operation ID: " + operationId);
        output.AppendLine("[INFO] Resolved EXE: " + info.ResolvedExe);
        output.AppendLine("[INFO] Signature before: " + EmptyToNone(signatureBefore.Status));
        output.AppendLine("[INFO] Signer before: " + EmptyToNone(signatureBefore.SignerSubject));
        output.AppendLine("[INFO] Signature after: " + EmptyToNone(signatureAfter == null ? string.Empty : signatureAfter.Status));
        output.AppendLine("[INFO] Group icon resource: #" + groupId.ToString());
        output.AppendLine("[INFO] Icon resource ids: " + JoinInts(targetIconIds));
        output.AppendLine("[INFO] Languages: " + JoinUShorts(languages));
        output.AppendLine("[OK] Backup created: " + backupFolder);
        output.AppendLine("[OK] EXE icon resources patched without PowerShell.");
        if (!string.IsNullOrWhiteSpace(shortcutPath)) output.AppendLine("[OK] Shortcut icon synchronized: " + shortcutPath);
        if (!string.IsNullOrWhiteSpace(squirrelIcon)) output.AppendLine("[OK] Squirrel root icon synchronized: " + squirrelIcon);
        if (runtimeTargets.Length > 0) output.AppendLine("[OK] Runtime icon assets synchronized: " + JoinRuntimeTargets(runtimeTargets));
        output.AppendLine(refreshCache ? "[OK] Icon cache refresh notification sent." : "[INFO] Icon cache refresh skipped.");
        output.AppendLine(verificationOutput);
        return new NativeExeIconResult(backupFolder, iconPath, output.ToString().Trim());
    }

    internal static void PatchExecutableResource(string targetExe, string iconPath)
    {
        RequireFile(targetExe, "Target EXE does not exist.");
        NativeDistributionService.EnsureStoreExecutablePatchAllowed(targetExe);
        RequireFile(iconPath, "ICO file does not exist.");

        int[] groupIds = GetNumericResourceIds(targetExe, 14);
        if (groupIds.Length == 0)
        {
            throw new System.InvalidOperationException("This EXE does not contain a numeric standard Windows group icon resource: " + targetExe);
        }

        int[] existingIconIds = GetNumericResourceIds(targetExe, 3);
        IcoFrame[] frames = ReadIcoFrames(iconPath);
        int[] targetIconIds = AllocateIconIds(existingIconIds, frames.Length);
        int groupId = groupIds[0];
        ushort[] languages = GetResourceLanguages(targetExe, 14, groupId);
        byte[] groupData = BuildGroupData(frames, targetIconIds);
        byte[][] iconData = new byte[frames.Length][];
        for (int i = 0; i < frames.Length; i++)
        {
            iconData[i] = frames[i].ImageData;
        }

        ReplaceIconResources(targetExe, groupId, languages, targetIconIds, iconData, groupData);
    }

    public static NativeExeIconResult Restore(string inputPath, string selectedBackupFolder, bool refreshCache)
    {
        DetectionInfo info = ResolveSupportedTarget(inputPath);
        NativeDistributionService.EnsureStorePathAllowed(info.ResolvedExe, "restore");
        string shortcutPath = string.Equals(System.IO.Path.GetExtension(inputPath), ".lnk", System.StringComparison.OrdinalIgnoreCase)
            ? System.IO.Path.GetFullPath(inputPath)
            : string.Empty;
        if (!string.IsNullOrWhiteSpace(shortcutPath)) NativeDistributionService.EnsureStorePathAllowed(shortcutPath, "restore");
        string restoreFolder = string.IsNullOrWhiteSpace(selectedBackupFolder)
            ? FindLatestBackup(info, inputPath)
            : ValidateBackupFolder(info, inputPath, selectedBackupFolder);
        string squirrelIcon = ReadInfoValue(restoreFolder, "Squirrel root icon target");
        if (string.IsNullOrWhiteSpace(squirrelIcon)) squirrelIcon = ReadInfoValue(restoreFolder, "Squirrel root icon restore target");
        NativeRuntimeAssetTarget[] currentRuntimeTargets = ReadRuntimeTargets(restoreFolder);
        if (!string.IsNullOrWhiteSpace(squirrelIcon)) NativeDistributionService.EnsureStorePathAllowed(squirrelIcon, "restore");
        EnsureStoreRuntimeTargetsAllowed(currentRuntimeTargets, "restore");
        StopRunningExe(info.ResolvedExe);
        string operationId = "RESTORE-" + System.DateTime.Now.ToString("yyyyMMddHHmmssfff") + "-" + System.Guid.NewGuid().ToString("N").Substring(0, 6).ToUpperInvariant();
        NativeAuthenticodeInfo signatureBeforeRollback = NativeAuthenticodeService.Probe(info.ResolvedExe);
        string currentBackup = CreateBackup(info, inputPath, shortcutPath, squirrelIcon, string.Empty, string.Empty, "before-rollback", currentRuntimeTargets, ReadInfoValue(restoreFolder, "Runtime scan depth"), operationId, signatureBeforeRollback);
        string verificationOutput = string.Empty;
        try
        {
            RestoreBackupFiles(info, inputPath, shortcutPath, restoreFolder);
            verificationOutput = VerifyRestoredBackupFiles(info, shortcutPath, restoreFolder);
            if (refreshCache && !NativeShortcutService.RefreshIconCacheWithResult())
            {
                throw new System.InvalidOperationException("Windows icon cache refresh notification could not be dispatched.");
            }
            AppendRollbackCompletionMetadata(currentBackup, restoreFolder, info.ResolvedExe, "passed");
        }
        catch (System.Exception restoreException)
        {
            try
            {
                RestoreBackupFiles(info, inputPath, shortcutPath, currentBackup);
                VerifyRestoredBackupFiles(info, shortcutPath, currentBackup);
            }
            catch (System.Exception recoveryException)
            {
                throw new System.InvalidOperationException(
                    "[ERROR] Rollback failed and restoring the pre-rollback state also failed. Rollback: " + restoreException.Message +
                    " Recovery: " + recoveryException.Message,
                    restoreException);
            }
            throw new System.InvalidOperationException("[ROLLBACK] Selected backup verification failed; the pre-rollback state was restored and verified.\r\n[ERROR] " + restoreException.Message, restoreException);
        }

        System.Text.StringBuilder output = new System.Text.StringBuilder();
        output.AppendLine("AppIconChanger Native EXE Restore / 原生 EXE 回滚");
        output.AppendLine("================================================");
        output.AppendLine("[INFO] Operation ID: " + operationId);
        output.AppendLine("[INFO] Resolved EXE: " + info.ResolvedExe);
        output.AppendLine("[INFO] Selected backup: " + restoreFolder);
        output.AppendLine("[OK] Current state saved before rollback: " + currentBackup);
        output.AppendLine("[OK] EXE and synchronized shortcut/icon source restored without PowerShell.");
        if (currentRuntimeTargets.Length > 0) output.AppendLine("[OK] Runtime icon assets restored from the selected backup.");
        output.AppendLine(verificationOutput);
        return new NativeExeIconResult(currentBackup, string.Empty, output.ToString().Trim());
    }

    public static string[] ListBackupFolders(string inputPath)
    {
        DetectionInfo info = ResolveSupportedTarget(inputPath);
        if (!System.IO.Directory.Exists(info.BackupRoot)) return new string[0];
        System.Collections.Generic.List<string> result = new System.Collections.Generic.List<string>();
        foreach (System.IO.DirectoryInfo folder in new System.IO.DirectoryInfo(info.BackupRoot).GetDirectories())
        {
            if (IsValidBackup(info, inputPath, folder.FullName)) result.Add(folder.FullName);
        }
        result.Sort(delegate(string a, string b) { return string.Compare(b, a, System.StringComparison.OrdinalIgnoreCase); });
        return result.ToArray();
    }

    internal static string[] ListRuntimeAssetPaths(string exePath, string scanDepth)
    {
        NativeRuntimeAssetTarget[] targets = FindRuntimeAssetTargets(exePath, scanDepth);
        string[] paths = new string[targets.Length];
        for (int i = 0; i < targets.Length; i++) paths[i] = targets[i].FullPath;
        return paths;
    }

    private static DetectionInfo ResolveSupportedTarget(string inputPath)
    {
        DetectionInfo info;
        string report;
        if (!NativeAppDetectionService.TryDetect(inputPath, "Off", out info, out report) || info == null)
        {
            throw new System.InvalidOperationException("Native Core could not resolve this application target.");
        }
        if (info.AppKind == "chrome-pwa" || info.AppKind == "edge-pwa" || info.AppKind == "system-launcher" ||
            info.AppKind == "wsl-ollama" || info.AppKind == "broken-lnk" ||
            info.AppKind == "protected-system-exe" || info.AppKind == "msix-uwp")
        {
            throw new System.InvalidOperationException("This target must not be patched as an EXE: " + info.AppKind);
        }
        RequireFile(info.ResolvedExe, "Resolved EXE does not exist.");
        return info;
    }

    private static string CreateBackup(DetectionInfo info, string inputPath, string shortcutPath, string squirrelIcon, string imagePath, string iconPath, string operation, NativeRuntimeAssetTarget[] runtimeTargets, string scanDepth, string operationId, NativeAuthenticodeInfo signatureBefore)
    {
        System.IO.Directory.CreateDirectory(info.BackupRoot);
        string folder = System.IO.Path.Combine(info.BackupRoot, System.DateTime.Now.ToString("yyyyMMdd-HHmmssfff"));
        if (System.IO.Directory.Exists(folder)) folder += "-" + System.Guid.NewGuid().ToString("N").Substring(0, 8);
        System.IO.Directory.CreateDirectory(folder);
        try
        {
            string backupExe = System.IO.Path.Combine(folder, System.IO.Path.GetFileName(info.ResolvedExe));
            System.IO.File.Copy(info.ResolvedExe, backupExe, true);
            string shortcutBackup = string.Empty;
            if (!string.IsNullOrWhiteSpace(shortcutPath) && System.IO.File.Exists(shortcutPath))
            {
                shortcutBackup = System.IO.Path.Combine(folder, System.IO.Path.GetFileName(shortcutPath));
                System.IO.File.Copy(shortcutPath, shortcutBackup, true);
            }
            string squirrelBackup = string.Empty;
            if (!string.IsNullOrWhiteSpace(squirrelIcon) && System.IO.File.Exists(squirrelIcon))
            {
                squirrelBackup = System.IO.Path.Combine(folder, "squirrel-root-" + System.IO.Path.GetFileName(squirrelIcon));
                System.IO.File.Copy(squirrelIcon, squirrelBackup, true);
            }
            string runtimeInfoPath = BackupRuntimeAssets(folder, runtimeTargets, scanDepth);

            System.Text.StringBuilder text = new System.Text.StringBuilder();
            text.AppendLine("Schema: appiconchanger.backup.v2");
            text.AppendLine("Created: " + System.DateTime.Now.ToString("o"));
            text.AppendLine("Backup type: " + (string.Equals(info.AppKind, "squirrel", System.StringComparison.OrdinalIgnoreCase) ? "squirrel" : "exe"));
            text.AppendLine("App kind: " + info.AppKind);
            text.AppendLine("Risk level: " + info.RiskLevel);
            text.AppendLine("MechanismRule: " + EmptyToNone(info.MechanismRule));
            text.AppendLine("MechanismStableStrategy: " + EmptyToNone(info.MechanismStableStrategy));
            text.AppendLine("MechanismDisabledReason: " + EmptyToNone(info.MechanismDisabledReason));
            text.AppendLine("MechanismRollback: " + EmptyToNone(info.MechanismRollback));
            text.AppendLine("MechanismUpdateRisk: " + EmptyToNone(info.MechanismUpdateRisk));
            text.AppendLine("Operation: " + operation);
            text.AppendLine("Operation ID: " + EmptyToNone(operationId));
            text.AppendLine("Input path: " + inputPath);
            text.AppendLine("Resolved EXE: " + info.ResolvedExe);
            text.AppendLine("Backup file: " + backupExe);
            text.AppendLine("EXE SHA256 before: " + ComputeSha256Hex(backupExe));
            text.AppendLine("Signature status before: " + EmptyToNone(signatureBefore == null ? string.Empty : signatureBefore.Status));
            text.AppendLine("Signer before: " + EmptyToNone(signatureBefore == null ? string.Empty : signatureBefore.SignerSubject));
            text.AppendLine("Signature status code before: " + EmptyToNone(signatureBefore == null ? string.Empty : signatureBefore.StatusCode));
            text.AppendLine("Operation risk: " + NativeAuthenticodeService.GetOperationRisk(signatureBefore == null ? string.Empty : signatureBefore.Status, string.Equals(operation, "before-apply", System.StringComparison.OrdinalIgnoreCase)));
            text.AppendLine("Expected signature impact: " + NativeAuthenticodeService.GetExpectedImpact(signatureBefore == null ? string.Empty : signatureBefore.Status, string.Equals(operation, "before-apply", System.StringComparison.OrdinalIgnoreCase)));
            text.AppendLine("Source image: " + EmptyToNone(imagePath));
            text.AppendLine("Icon file: " + EmptyToNone(iconPath));
            text.AppendLine("Shortcut: " + EmptyToNone(shortcutPath));
            text.AppendLine("Shortcut backup file: " + EmptyToNone(shortcutBackup));
            text.AppendLine("Squirrel root icon target: " + EmptyToNone(squirrelIcon));
            text.AppendLine("Squirrel root icon backup: " + EmptyToNone(squirrelBackup));
            text.AppendLine("Native core: exe-resource-runtime-v1");
            text.AppendLine("Runtime asset sync: " + (runtimeTargets.Length > 0 ? "enabled" : "disabled"));
            text.AppendLine("Runtime scan depth: " + NormalizeScanDepth(scanDepth));
            text.AppendLine("Runtime asset info: " + EmptyToNone(runtimeInfoPath));
            text.AppendLine("Rollback scope: exe, shortcut, squirrel-root-icon, runtime-assets");
            System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "backup-info.txt"), text.ToString(), new System.Text.UTF8Encoding(false));
            return folder;
        }
        catch
        {
            TryDeleteDirectory(folder);
            throw;
        }
    }

    private static void RestoreBackupFiles(DetectionInfo info, string inputPath, string shortcutPath, string folder)
    {
        folder = ValidateBackupFolder(info, inputPath, folder);
        string backupExe = System.IO.Path.Combine(folder, System.IO.Path.GetFileName(info.ResolvedExe));
        NativeDistributionService.EnsureStorePathAllowed(info.ResolvedExe, "restore");
        System.IO.File.Copy(backupExe, info.ResolvedExe, true);
        string shortcutBackup = System.IO.Path.Combine(folder, System.IO.Path.GetFileName(shortcutPath));
        if (!string.IsNullOrWhiteSpace(shortcutPath) && System.IO.File.Exists(shortcutBackup))
        {
            NativeDistributionService.EnsureStorePathAllowed(shortcutPath, "restore");
            System.IO.File.Copy(shortcutBackup, shortcutPath, true);
        }
        else
        {
            string legacyShortcut = ReadInfoValue(folder, "Shortcut sync target");
            string previousIcon = ReadInfoValue(folder, "Previous shortcut IconLocation");
            if (string.IsNullOrWhiteSpace(legacyShortcut)) legacyShortcut = shortcutPath;
            if (!string.IsNullOrWhiteSpace(legacyShortcut) && System.IO.File.Exists(legacyShortcut) && !string.IsNullOrWhiteSpace(previousIcon))
            {
                NativeShortcutService.SetShortcutIconLocationRaw(legacyShortcut, previousIcon);
            }
        }
        string squirrelTarget = ReadInfoValue(folder, "Squirrel root icon target");
        if (string.IsNullOrWhiteSpace(squirrelTarget)) squirrelTarget = ReadInfoValue(folder, "Squirrel root icon restore target");
        string squirrelBackup = ReadInfoValue(folder, "Squirrel root icon backup");
        if (!string.IsNullOrWhiteSpace(squirrelTarget) && !string.IsNullOrWhiteSpace(squirrelBackup) && System.IO.File.Exists(squirrelBackup))
        {
            NativeDistributionService.EnsureStorePathAllowed(squirrelTarget, "restore");
            System.IO.File.Copy(squirrelBackup, squirrelTarget, true);
        }
        RestoreRuntimeAssets(folder);
    }

    private static string VerifyApplyResult(DetectionInfo info, int groupId, int[] targetIconIds, string iconPath, string shortcutPath, string squirrelIcon, NativeRuntimeAssetTarget[] runtimeTargets, bool refreshRequested, bool cacheNotificationSent)
    {
        int[] groupsAfter = GetNumericResourceIds(info.ResolvedExe, 14);
        if (!ContainsInt(groupsAfter, groupId))
        {
            throw new System.IO.InvalidDataException("Post-apply verification could not read the patched group icon resource.");
        }
        int[] iconsAfter = GetNumericResourceIds(info.ResolvedExe, 3);
        foreach (int iconId in targetIconIds)
        {
            if (!ContainsInt(iconsAfter, iconId))
            {
                throw new System.IO.InvalidDataException("Post-apply verification could not read icon resource #" + iconId.ToString() + ".");
            }
        }

        IcoFrame[] frames = ReadIcoFrames(iconPath);
        if (frames.Length == 0)
        {
            throw new System.IO.InvalidDataException("Generated ICO verification returned no image frames.");
        }

        string expectedShortcutIcon = string.IsNullOrWhiteSpace(squirrelIcon) ? iconPath : squirrelIcon;
        if (!string.IsNullOrWhiteSpace(shortcutPath))
        {
            string currentLocation = NativeShortcutService.ReadShortcutIconLocationValue(shortcutPath);
            if (!PathsEqual(ExtractIconLocationPath(currentLocation), expectedShortcutIcon))
            {
                throw new System.IO.InvalidDataException("Shortcut IconLocation verification failed. Current value: " + currentLocation);
            }
        }

        if (!string.IsNullOrWhiteSpace(squirrelIcon) &&
            (!System.IO.File.Exists(squirrelIcon) || !string.Equals(ComputeSha256Hex(squirrelIcon), ComputeSha256Hex(iconPath), System.StringComparison.OrdinalIgnoreCase)))
        {
            throw new System.IO.InvalidDataException("Squirrel root icon verification failed.");
        }

        VerifyPatchedRuntimeAssets(runtimeTargets, iconPath);
        if (refreshRequested && !cacheNotificationSent)
        {
            throw new System.InvalidOperationException("Windows icon cache refresh notification could not be dispatched.");
        }

        System.Text.StringBuilder output = new System.Text.StringBuilder();
        output.AppendLine("[OK] Post-apply verification passed: EXE group icon and " + targetIconIds.Length.ToString() + " icon resources are readable.");
        output.AppendLine("[OK] Generated ICO verified: " + frames.Length.ToString() + " frame(s), SHA256=" + ComputeSha256Hex(iconPath));
        if (!string.IsNullOrWhiteSpace(shortcutPath)) output.AppendLine("[OK] Shortcut IconLocation verified.");
        if (runtimeTargets != null && runtimeTargets.Length > 0) output.AppendLine("[OK] Runtime asset formats and paths verified: " + runtimeTargets.Length.ToString());
        return output.ToString().Trim();
    }

    private static string VerifyRestoredBackupFiles(DetectionInfo info, string shortcutPath, string folder)
    {
        string backupExe = System.IO.Path.Combine(folder, System.IO.Path.GetFileName(info.ResolvedExe));
        string expectedHash = ComputeSha256Hex(backupExe);
        string restoredHash = ComputeSha256Hex(info.ResolvedExe);
        if (!string.Equals(expectedHash, restoredHash, System.StringComparison.OrdinalIgnoreCase))
        {
            throw new System.IO.InvalidDataException("Restored EXE hash does not match the selected backup.");
        }

        string recordedHash = ReadInfoValue(folder, "EXE SHA256 before");
        if (!string.IsNullOrWhiteSpace(recordedHash) && !string.Equals(recordedHash, restoredHash, System.StringComparison.OrdinalIgnoreCase))
        {
            throw new System.IO.InvalidDataException("Restored EXE hash does not match backup metadata.");
        }

        NativeAuthenticodeInfo expectedSignature = NativeAuthenticodeService.Probe(backupExe);
        NativeAuthenticodeInfo restoredSignature = NativeAuthenticodeService.Probe(info.ResolvedExe);
        if (!string.Equals(expectedSignature.Status, "error", System.StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(restoredSignature.Status, expectedSignature.Status, System.StringComparison.OrdinalIgnoreCase))
        {
            throw new System.IO.InvalidDataException("Restored EXE signature status does not match the backup. Expected " + expectedSignature.Status + ", got " + restoredSignature.Status + ".");
        }

        if (!string.IsNullOrWhiteSpace(shortcutPath))
        {
            string backupShortcut = System.IO.Path.Combine(folder, System.IO.Path.GetFileName(shortcutPath));
            if (System.IO.File.Exists(backupShortcut) &&
                !string.Equals(ComputeSha256Hex(backupShortcut), ComputeSha256Hex(shortcutPath), System.StringComparison.OrdinalIgnoreCase))
            {
                throw new System.IO.InvalidDataException("Restored shortcut hash does not match the selected backup.");
            }
        }

        string squirrelTarget = ReadInfoValue(folder, "Squirrel root icon target");
        if (string.IsNullOrWhiteSpace(squirrelTarget)) squirrelTarget = ReadInfoValue(folder, "Squirrel root icon restore target");
        string squirrelBackup = ReadInfoValue(folder, "Squirrel root icon backup");
        if (!string.IsNullOrWhiteSpace(squirrelTarget) && !string.IsNullOrWhiteSpace(squirrelBackup) && System.IO.File.Exists(squirrelBackup) &&
            !string.Equals(ComputeSha256Hex(squirrelTarget), ComputeSha256Hex(squirrelBackup), System.StringComparison.OrdinalIgnoreCase))
        {
            throw new System.IO.InvalidDataException("Restored Squirrel root icon does not match the selected backup.");
        }

        VerifyRestoredRuntimeAssets(folder);
        return "[OK] Rollback verification passed: EXE SHA256=" + restoredHash + "; signature=" + restoredSignature.Status + ".";
    }

    private static void VerifyPatchedRuntimeAssets(NativeRuntimeAssetTarget[] targets, string iconPath)
    {
        if (targets == null) return;
        foreach (NativeRuntimeAssetTarget target in targets)
        {
            if (target == null || string.IsNullOrWhiteSpace(target.FullPath) || !System.IO.File.Exists(target.FullPath))
            {
                throw new System.IO.FileNotFoundException("Patched runtime asset is missing.", target == null ? string.Empty : target.FullPath);
            }
            string extension = System.IO.Path.GetExtension(target.FullPath).ToLowerInvariant();
            if (extension == ".ico")
            {
                if (!string.Equals(ComputeSha256Hex(target.FullPath), ComputeSha256Hex(iconPath), System.StringComparison.OrdinalIgnoreCase))
                {
                    throw new System.IO.InvalidDataException("Patched ICO asset does not match the generated ICO: " + target.FullPath);
                }
            }
            else if (extension == ".png")
            {
                using (System.Drawing.Image image = System.Drawing.Image.FromFile(target.FullPath))
                {
                    if (image.Width <= 0 || image.Height <= 0)
                    {
                        throw new System.IO.InvalidDataException("Patched PNG asset has invalid dimensions: " + target.FullPath);
                    }
                }
            }
        }
    }

    private static void VerifyRestoredRuntimeAssets(string backupFolder)
    {
        string infoPath = System.IO.Path.Combine(backupFolder, "runtime-assets-info.txt");
        string assetFolder = System.IO.Path.Combine(backupFolder, "runtime-assets");
        if (!System.IO.File.Exists(infoPath)) return;
        foreach (string line in System.IO.File.ReadAllLines(infoPath, System.Text.Encoding.UTF8))
        {
            if (!line.StartsWith("Target:", System.StringComparison.OrdinalIgnoreCase)) continue;
            int colon = line.IndexOf(':');
            int arrow = line.IndexOf("=>", System.StringComparison.Ordinal);
            if (colon < 0 || arrow <= colon) continue;
            string backupName = line.Substring(colon + 1, arrow - colon - 1).Trim();
            string target = line.Substring(arrow + 2).Trim();
            string backupPath = System.IO.Path.Combine(assetFolder, backupName);
            if (!System.IO.File.Exists(backupPath) || !System.IO.File.Exists(target) ||
                !string.Equals(ComputeSha256Hex(backupPath), ComputeSha256Hex(target), System.StringComparison.OrdinalIgnoreCase))
            {
                throw new System.IO.InvalidDataException("Restored runtime asset does not match its backup: " + target);
            }
        }
    }

    private static void AppendBackupCompletionMetadata(string backupFolder, string resolvedExe, NativeAuthenticodeInfo signatureAfter, string verification)
    {
        string path = System.IO.Path.Combine(backupFolder, "backup-info.txt");
        System.Text.StringBuilder text = new System.Text.StringBuilder();
        text.AppendLine("Modified EXE SHA256: " + ComputeSha256Hex(resolvedExe));
        text.AppendLine("Signature status after: " + EmptyToNone(signatureAfter == null ? string.Empty : signatureAfter.Status));
        text.AppendLine("Signature status code after: " + EmptyToNone(signatureAfter == null ? string.Empty : signatureAfter.StatusCode));
        text.AppendLine("Apply verification: " + EmptyToNone(verification));
        System.IO.File.AppendAllText(path, text.ToString(), new System.Text.UTF8Encoding(false));
    }

    private static void AppendRollbackCompletionMetadata(string currentBackupFolder, string selectedBackupFolder, string resolvedExe, string verification)
    {
        string path = System.IO.Path.Combine(currentBackupFolder, "backup-info.txt");
        NativeAuthenticodeInfo restored = NativeAuthenticodeService.Probe(resolvedExe);
        System.Text.StringBuilder text = new System.Text.StringBuilder();
        text.AppendLine("Rollback selected backup: " + selectedBackupFolder);
        text.AppendLine("Restored EXE SHA256: " + ComputeSha256Hex(resolvedExe));
        text.AppendLine("Restored signature status: " + EmptyToNone(restored.Status));
        text.AppendLine("Rollback verification: " + EmptyToNone(verification));
        System.IO.File.AppendAllText(path, text.ToString(), new System.Text.UTF8Encoding(false));
    }

    private static string ExtractIconLocationPath(string iconLocation)
    {
        string value = (iconLocation ?? string.Empty).Trim().Trim('"');
        int comma = value.LastIndexOf(',');
        if (comma > 0)
        {
            int ignored;
            if (int.TryParse(value.Substring(comma + 1).Trim(), out ignored)) value = value.Substring(0, comma).Trim().Trim('"');
        }
        return value;
    }

    private static bool ContainsInt(int[] values, int expected)
    {
        if (values == null) return false;
        foreach (int value in values) if (value == expected) return true;
        return false;
    }

    private static string FindLatestBackup(DetectionInfo info, string inputPath)
    {
        string[] folders = ListBackupFolders(inputPath);
        if (folders.Length == 0) throw new System.IO.DirectoryNotFoundException("No native EXE backup was found.");
        return folders[0];
    }

    private static string ValidateBackupFolder(DetectionInfo info, string inputPath, string folder)
    {
        string root = System.IO.Path.GetFullPath(info.BackupRoot).TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar;
        string selected = System.IO.Path.GetFullPath(folder).TrimEnd(System.IO.Path.DirectorySeparatorChar);
        if (!selected.StartsWith(root, System.StringComparison.OrdinalIgnoreCase))
        {
            throw new System.InvalidOperationException("Selected EXE backup is outside the expected backup root.");
        }
        if (!IsValidBackup(info, inputPath, selected))
        {
            throw new System.IO.InvalidDataException("Selected folder is not a valid native EXE backup: " + selected);
        }
        return selected;
    }

    private static bool IsValidBackup(DetectionInfo info, string inputPath, string folder)
    {
        if (!System.IO.Directory.Exists(folder) || !System.IO.File.Exists(System.IO.Path.Combine(folder, "backup-info.txt")) ||
            !System.IO.File.Exists(System.IO.Path.Combine(folder, System.IO.Path.GetFileName(info.ResolvedExe)))) return false;
        string type = ReadInfoValue(folder, "Backup type");
        string appKind = ReadInfoValue(folder, "App kind");
        string resolved = ReadInfoValue(folder, "Resolved EXE");
        bool isSquirrel = string.Equals(info.AppKind, "squirrel", System.StringComparison.OrdinalIgnoreCase);
        if (isSquirrel)
        {
            if (!string.Equals(type, "squirrel", System.StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(appKind, "squirrel", System.StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(resolved) ||
                !PathsEqual(resolved, info.ResolvedExe) ||
                string.Equals(System.IO.Path.GetFileName(info.ResolvedExe), "Update.exe", System.StringComparison.OrdinalIgnoreCase) ||
                System.IO.Directory.GetFiles(folder, "Update.exe", System.IO.SearchOption.AllDirectories).Length > 0)
            {
                return false;
            }

            string squirrelRoot = System.IO.Path.GetDirectoryName(info.BackupRoot);
            string appDirectory = System.IO.Path.GetDirectoryName(info.ResolvedExe);
            if (string.IsNullOrWhiteSpace(squirrelRoot) ||
                string.IsNullOrWhiteSpace(appDirectory) ||
                !System.IO.Path.GetFileName(appDirectory).StartsWith("app-", System.StringComparison.OrdinalIgnoreCase) ||
                !IsUnderRoot(info.ResolvedExe, squirrelRoot))
            {
                return false;
            }

            string recordedShortcut = ReadInfoValue(folder, "Shortcut");
            if (string.IsNullOrWhiteSpace(recordedShortcut)) recordedShortcut = ReadInfoValue(folder, "Input path");
            if (!string.IsNullOrWhiteSpace(recordedShortcut) && !PathsEqual(recordedShortcut, inputPath))
            {
                return false;
            }

            string backupFile = ReadInfoValue(folder, "Backup file");
            if (!string.IsNullOrWhiteSpace(backupFile) && !PathsEqual(backupFile, System.IO.Path.Combine(folder, System.IO.Path.GetFileName(info.ResolvedExe))))
            {
                return false;
            }

            string squirrelTarget = ReadInfoValue(folder, "Squirrel root icon target");
            if (string.IsNullOrWhiteSpace(squirrelTarget)) squirrelTarget = ReadInfoValue(folder, "Squirrel root icon restore target");
            string squirrelBackup = ReadInfoValue(folder, "Squirrel root icon backup");
            if (!string.IsNullOrWhiteSpace(squirrelTarget))
            {
                if (!string.Equals(System.IO.Path.GetExtension(squirrelTarget), ".ico", System.StringComparison.OrdinalIgnoreCase) ||
                    !IsUnderRoot(squirrelTarget, squirrelRoot) ||
                    (!string.IsNullOrWhiteSpace(squirrelBackup) && (!System.IO.File.Exists(squirrelBackup) || !IsUnderRoot(squirrelBackup, folder))))
                {
                    return false;
                }
            }

            string rollbackScope = ReadInfoValue(folder, "Rollback scope");
            if (!string.IsNullOrWhiteSpace(rollbackScope) &&
                (rollbackScope.IndexOf("squirrel-root-icon", System.StringComparison.OrdinalIgnoreCase) < 0 ||
                 rollbackScope.IndexOf("Update.exe", System.StringComparison.OrdinalIgnoreCase) >= 0))
            {
                return false;
            }
            return true;
        }
        bool typeValid = string.IsNullOrWhiteSpace(type) ||
            string.Equals(type, "exe", System.StringComparison.OrdinalIgnoreCase) ||
            (isSquirrel && string.Equals(type, "squirrel", System.StringComparison.OrdinalIgnoreCase));
        bool appKindValid = string.IsNullOrWhiteSpace(appKind) ||
            string.Equals(appKind, info.AppKind, System.StringComparison.OrdinalIgnoreCase);
        return typeValid &&
            appKindValid &&
            (string.IsNullOrWhiteSpace(resolved) || string.Equals(System.IO.Path.GetFullPath(resolved), System.IO.Path.GetFullPath(info.ResolvedExe), System.StringComparison.OrdinalIgnoreCase));
    }

    private static string ReadInfoValue(string folder, string key)
    {
        string path = System.IO.Path.Combine(folder, "backup-info.txt");
        if (!System.IO.File.Exists(path)) return string.Empty;
        foreach (string line in System.IO.File.ReadAllLines(path, System.Text.Encoding.UTF8))
        {
            int separator = line.IndexOf(':');
            if (separator > 0 && string.Equals(line.Substring(0, separator).Trim(), key, System.StringComparison.OrdinalIgnoreCase))
            {
                string value = line.Substring(separator + 1).Trim();
                return value == "<none>" ? string.Empty : value;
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

    private static bool IsUnderRoot(string path, string root)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(root)) return false;
        try
        {
            string fullPath = System.IO.Path.GetFullPath(path.Trim().Trim('"')).TrimEnd(System.IO.Path.DirectorySeparatorChar);
            string fullRoot = System.IO.Path.GetFullPath(root.Trim().Trim('"')).TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar;
            return fullPath.StartsWith(fullRoot, System.StringComparison.OrdinalIgnoreCase) ||
                string.Equals(fullPath, fullRoot.TrimEnd(System.IO.Path.DirectorySeparatorChar), System.StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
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

    private static string FindSquirrelRootIcon(DetectionInfo info, string shortcutPath)
    {
        if (!string.Equals(info.AppKind, "squirrel", System.StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(shortcutPath)) return string.Empty;
        string iconLocation = NativeShortcutService.ReadShortcutIconLocationValue(shortcutPath);
        string iconPath = GetIconPath(iconLocation);
        if (System.IO.File.Exists(iconPath) && string.Equals(System.IO.Path.GetExtension(iconPath), ".ico", System.StringComparison.OrdinalIgnoreCase)) return iconPath;
        string root = System.IO.Path.GetDirectoryName(info.BackupRoot);
        string candidate = System.IO.Path.Combine(root, "app.ico");
        return System.IO.File.Exists(candidate) ? candidate : string.Empty;
    }

    private static string GetIconPath(string iconLocation)
    {
        if (string.IsNullOrWhiteSpace(iconLocation)) return string.Empty;
        string value = iconLocation.Trim();
        int comma = value.LastIndexOf(',');
        int index;
        if (comma > 0 && int.TryParse(value.Substring(comma + 1).Trim(), out index)) value = value.Substring(0, comma);
        return System.Environment.ExpandEnvironmentVariables(value.Trim().Trim('"'));
    }

    private static NativeRuntimeAssetTarget[] FindRuntimeAssetTargets(string exePath, string scanDepth)
    {
        string depth = NormalizeScanDepth(scanDepth);
        string exeDirectory = System.IO.Path.GetDirectoryName(exePath);
        string parentDirectory = System.IO.Path.GetDirectoryName(exeDirectory);
        System.Collections.Generic.List<NativeRuntimeAssetTarget> result = new System.Collections.Generic.List<NativeRuntimeAssetTarget>();
        System.Collections.Generic.Dictionary<string, bool> seen = new System.Collections.Generic.Dictionary<string, bool>(System.StringComparer.OrdinalIgnoreCase);

        AddMatchingFiles(result, seen, exeDirectory, false, 0, "root-ico", delegate(string path)
        {
            return string.Equals(System.IO.Path.GetExtension(path), ".ico", System.StringComparison.OrdinalIgnoreCase);
        });

        string[] flutterDirectories = new string[]
        {
            System.IO.Path.Combine(exeDirectory, "data", "flutter_assets", "assets", "images"),
            string.IsNullOrWhiteSpace(parentDirectory) ? string.Empty : System.IO.Path.Combine(parentDirectory, "data", "flutter_assets", "assets", "images")
        };
        foreach (string directory in flutterDirectories)
        {
            AddMatchingFiles(result, seen, directory, false, 0, "flutter", delegate(string path)
            {
                string extension = System.IO.Path.GetExtension(path);
                string name = System.IO.Path.GetFileNameWithoutExtension(path);
                return (string.Equals(extension, ".ico", System.StringComparison.OrdinalIgnoreCase) || string.Equals(extension, ".png", System.StringComparison.OrdinalIgnoreCase)) &&
                    name.StartsWith("icon", System.StringComparison.OrdinalIgnoreCase);
            });
        }

        if (depth != "Off")
        {
            string[] relativeRoots = new string[] { "", "resources", "assets", "public", "images", "img", "static", "app", System.IO.Path.Combine("resources", "app"), System.IO.Path.Combine("resources", "assets") };
            foreach (string relative in relativeRoots)
            {
                string root = string.IsNullOrWhiteSpace(relative) ? exeDirectory : System.IO.Path.Combine(exeDirectory, relative);
                int recursion = depth == "Deep" ? int.MaxValue : (depth == "Medium" ? 1 : 0);
                AddMatchingFiles(result, seen, root, recursion > 0, recursion, "experimental-" + depth.ToLowerInvariant(), delegate(string path)
                {
                    string extension = System.IO.Path.GetExtension(path);
                    if (!string.Equals(extension, ".ico", System.StringComparison.OrdinalIgnoreCase) && !string.Equals(extension, ".png", System.StringComparison.OrdinalIgnoreCase)) return false;
                    if (depth == "Deep") return true;
                    string name = System.IO.Path.GetFileNameWithoutExtension(path);
                    return System.Text.RegularExpressions.Regex.IsMatch(name, "^(app|icon|logo|tray|window|taskbar|shortcut|smalllogo|square.*logo|storelogo)([-_. ].*)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                });
            }
        }
        result.Sort(delegate(NativeRuntimeAssetTarget a, NativeRuntimeAssetTarget b) { return string.Compare(a.FullPath, b.FullPath, System.StringComparison.OrdinalIgnoreCase); });
        return result.ToArray();
    }

    private static void AddMatchingFiles(System.Collections.Generic.List<NativeRuntimeAssetTarget> result, System.Collections.Generic.Dictionary<string, bool> seen, string root, bool recurse, int maxDepth, string kind, System.Predicate<string> predicate)
    {
        if (string.IsNullOrWhiteSpace(root) || !System.IO.Directory.Exists(root)) return;
        System.Collections.Generic.Queue<System.Tuple<string, int>> queue = new System.Collections.Generic.Queue<System.Tuple<string, int>>();
        queue.Enqueue(System.Tuple.Create(root, 0));
        while (queue.Count > 0)
        {
            System.Tuple<string, int> item = queue.Dequeue();
            string[] files;
            try { files = System.IO.Directory.GetFiles(item.Item1); } catch { continue; }
            foreach (string file in files)
            {
                if (!predicate(file)) continue;
                string full = System.IO.Path.GetFullPath(file);
                if (seen.ContainsKey(full)) continue;
                seen.Add(full, true);
                result.Add(new NativeRuntimeAssetTarget { FullPath = full, Kind = kind });
            }
            if (!recurse || item.Item2 >= maxDepth) continue;
            string[] children;
            try { children = System.IO.Directory.GetDirectories(item.Item1); } catch { continue; }
            foreach (string child in children) queue.Enqueue(System.Tuple.Create(child, item.Item2 + 1));
        }
    }

    private static string BackupRuntimeAssets(string backupFolder, NativeRuntimeAssetTarget[] targets, string scanDepth)
    {
        if (targets == null || targets.Length == 0) return string.Empty;
        string assetFolder = System.IO.Path.Combine(backupFolder, "runtime-assets");
        System.IO.Directory.CreateDirectory(assetFolder);
        System.Text.StringBuilder info = new System.Text.StringBuilder();
        info.AppendLine("AppIconChanger native runtime asset backup");
        info.AppendLine("Scan depth: " + NormalizeScanDepth(scanDepth));
        for (int i = 0; i < targets.Length; i++)
        {
            NativeRuntimeAssetTarget target = targets[i];
            if (!System.IO.File.Exists(target.FullPath)) continue;
            string backupName = i.ToString("D4") + "-" + MakeSafeName(System.IO.Path.GetFileName(target.FullPath));
            string backupPath = System.IO.Path.Combine(assetFolder, backupName);
            System.IO.File.Copy(target.FullPath, backupPath, true);
            info.AppendLine("Target: " + backupName + " => " + target.FullPath);
            info.AppendLine("Kind: " + backupName + " => " + target.Kind);
        }
        string infoPath = System.IO.Path.Combine(backupFolder, "runtime-assets-info.txt");
        System.IO.File.WriteAllText(infoPath, info.ToString(), new System.Text.UTF8Encoding(false));
        return infoPath;
    }

    private static NativeRuntimeAssetTarget[] ReadRuntimeTargets(string backupFolder)
    {
        string infoPath = System.IO.Path.Combine(backupFolder, "runtime-assets-info.txt");
        if (!System.IO.File.Exists(infoPath)) return new NativeRuntimeAssetTarget[0];
        System.Collections.Generic.List<NativeRuntimeAssetTarget> result = new System.Collections.Generic.List<NativeRuntimeAssetTarget>();
        foreach (string line in System.IO.File.ReadAllLines(infoPath, System.Text.Encoding.UTF8))
        {
            if (!line.StartsWith("Target:", System.StringComparison.OrdinalIgnoreCase)) continue;
            int arrow = line.IndexOf("=>", System.StringComparison.Ordinal);
            if (arrow < 0) continue;
            string target = line.Substring(arrow + 2).Trim();
            if (!string.IsNullOrWhiteSpace(target)) result.Add(new NativeRuntimeAssetTarget { FullPath = target, Kind = "restore" });
        }
        return result.ToArray();
    }

    private static void RestoreRuntimeAssets(string backupFolder)
    {
        string infoPath = System.IO.Path.Combine(backupFolder, "runtime-assets-info.txt");
        string assetFolder = System.IO.Path.Combine(backupFolder, "runtime-assets");
        if (!System.IO.File.Exists(infoPath) || !System.IO.Directory.Exists(assetFolder)) return;
        foreach (string line in System.IO.File.ReadAllLines(infoPath, System.Text.Encoding.UTF8))
        {
            if (!line.StartsWith("Target:", System.StringComparison.OrdinalIgnoreCase)) continue;
            int colon = line.IndexOf(':');
            int arrow = line.IndexOf("=>", System.StringComparison.Ordinal);
            if (colon < 0 || arrow < 0 || arrow <= colon) continue;
            string backupName = line.Substring(colon + 1, arrow - colon - 1).Trim();
            string target = line.Substring(arrow + 2).Trim();
            string backupPath = System.IO.Path.Combine(assetFolder, backupName);
            if (!System.IO.File.Exists(backupPath) || string.IsNullOrWhiteSpace(target)) continue;
            NativeDistributionService.EnsureStorePathAllowed(target, "restore");
            string parent = System.IO.Path.GetDirectoryName(target);
            if (!string.IsNullOrWhiteSpace(parent)) System.IO.Directory.CreateDirectory(parent);
            System.IO.File.Copy(backupPath, target, true);
        }
    }

    private static void PatchRuntimeAssets(NativeRuntimeAssetTarget[] targets, string iconPath, string sourceImagePath)
    {
        if (targets == null || targets.Length == 0) return;
        string temp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AppIconChanger-NativeRuntime-" + System.Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(temp);
        try
        {
            for (int i = 0; i < targets.Length; i++)
            {
                string target = targets[i].FullPath;
                NativeDistributionService.EnsureStorePathAllowed(target, "modify");
                try
                {
                    string extension = System.IO.Path.GetExtension(target).ToLowerInvariant();
                    if (extension == ".ico")
                    {
                        System.IO.File.Copy(iconPath, target, true);
                    }
                    else if (extension == ".png")
                    {
                        int width;
                        int height;
                        using (System.Drawing.Image source = System.Drawing.Image.FromFile(target))
                        {
                            width = source.Width;
                            height = source.Height;
                        }
                        string temporaryPng = System.IO.Path.Combine(temp, i.ToString("D4") + ".png");
                        using (System.Drawing.Image replacement = LoadRuntimeSourceImage(sourceImagePath))
                        using (System.Drawing.Bitmap bitmap = new System.Drawing.Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                        using (System.Drawing.Graphics graphics = System.Drawing.Graphics.FromImage(bitmap))
                        {
                            graphics.Clear(System.Drawing.Color.Transparent);
                            graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                            graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
                            int cropSize = System.Math.Min(replacement.Width, replacement.Height);
                            int sourceX = (replacement.Width - cropSize) / 2;
                            int sourceY = (replacement.Height - cropSize) / 2;
                            graphics.DrawImage(replacement, new System.Drawing.Rectangle(0, 0, width, height), sourceX, sourceY, cropSize, cropSize, System.Drawing.GraphicsUnit.Pixel);
                            bitmap.Save(temporaryPng, System.Drawing.Imaging.ImageFormat.Png);
                        }
                        System.IO.File.Copy(temporaryPng, target, true);
                    }
                }
                catch (System.Exception ex)
                {
                    throw new System.InvalidOperationException("Runtime asset patch failed for " + target + ": " + ex.Message, ex);
                }
            }
        }
        finally { TryDeleteDirectory(temp); }
    }

    private static System.Drawing.Image LoadRuntimeSourceImage(string path)
    {
        if (string.Equals(System.IO.Path.GetExtension(path), ".ico", System.StringComparison.OrdinalIgnoreCase))
        {
            using (System.Drawing.Icon icon = new System.Drawing.Icon(path))
            {
                return icon.ToBitmap();
            }
        }
        using (System.Drawing.Image source = System.Drawing.Image.FromFile(path))
        {
            return new System.Drawing.Bitmap(source);
        }
    }

    private static void EnsureStoreRuntimeTargetsAllowed(NativeRuntimeAssetTarget[] targets, string operation)
    {
        if (!NativeDistributionService.IsStoreMode || targets == null) return;
        for (int i = 0; i < targets.Length; i++)
        {
            if (targets[i] != null && !string.IsNullOrWhiteSpace(targets[i].FullPath))
            {
                NativeDistributionService.EnsureStorePathAllowed(targets[i].FullPath, operation);
            }
        }
    }

    private static string NormalizeScanDepth(string value)
    {
        if (string.Equals(value, "Shallow", System.StringComparison.OrdinalIgnoreCase)) return "Shallow";
        if (string.Equals(value, "Medium", System.StringComparison.OrdinalIgnoreCase)) return "Medium";
        if (string.Equals(value, "Deep", System.StringComparison.OrdinalIgnoreCase)) return "Deep";
        return "Off";
    }

    private static string JoinRuntimeTargets(NativeRuntimeAssetTarget[] targets)
    {
        if (targets == null || targets.Length == 0) return "<none>";
        string[] values = new string[targets.Length];
        for (int i = 0; i < targets.Length; i++) values[i] = targets[i].FullPath;
        return string.Join("; ", values);
    }

    private sealed class IcoFrame
    {
        public byte Width;
        public byte Height;
        public byte ColorCount;
        public byte Reserved;
        public ushort Planes;
        public ushort BitCount;
        public uint Size;
        public byte[] ImageData;
    }

    private static IcoFrame[] ReadIcoFrames(string path)
    {
        byte[] bytes = System.IO.File.ReadAllBytes(path);
        if (bytes.Length < 22 || System.BitConverter.ToUInt16(bytes, 0) != 0 || System.BitConverter.ToUInt16(bytes, 2) != 1)
        {
            throw new System.IO.InvalidDataException("Not a valid Windows ICO file: " + path);
        }
        int count = System.BitConverter.ToUInt16(bytes, 4);
        if (count < 1 || 6 + count * 16 > bytes.Length) throw new System.IO.InvalidDataException("Invalid ICO directory.");
        IcoFrame[] frames = new IcoFrame[count];
        for (int i = 0; i < count; i++)
        {
            int offset = 6 + i * 16;
            uint size = System.BitConverter.ToUInt32(bytes, offset + 8);
            uint imageOffset = System.BitConverter.ToUInt32(bytes, offset + 12);
            if ((ulong)imageOffset + (ulong)size > (ulong)bytes.Length) throw new System.IO.InvalidDataException("Invalid ICO image data offset.");
            byte[] data = new byte[size];
            System.Array.Copy(bytes, (int)imageOffset, data, 0, (int)size);
            frames[i] = new IcoFrame
            {
                Width = bytes[offset], Height = bytes[offset + 1], ColorCount = bytes[offset + 2], Reserved = bytes[offset + 3],
                Planes = System.BitConverter.ToUInt16(bytes, offset + 4), BitCount = System.BitConverter.ToUInt16(bytes, offset + 6),
                Size = size, ImageData = data
            };
        }
        return frames;
    }

    private static byte[] BuildGroupData(IcoFrame[] frames, int[] iconIds)
    {
        using (System.IO.MemoryStream memory = new System.IO.MemoryStream())
        using (System.IO.BinaryWriter writer = new System.IO.BinaryWriter(memory))
        {
            writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)frames.Length);
            for (int i = 0; i < frames.Length; i++)
            {
                IcoFrame frame = frames[i];
                writer.Write(frame.Width); writer.Write(frame.Height); writer.Write(frame.ColorCount); writer.Write(frame.Reserved);
                writer.Write(frame.Planes); writer.Write(frame.BitCount); writer.Write(frame.Size); writer.Write((ushort)iconIds[i]);
            }
            return memory.ToArray();
        }
    }

    private static int[] GetNumericResourceIds(string path, int type)
    {
        System.IntPtr module = LoadLibraryEx(path, System.IntPtr.Zero, LoadLibraryAsDataFile);
        if (module == System.IntPtr.Zero) throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        System.Collections.Generic.List<int> result = new System.Collections.Generic.List<int>();
        try
        {
            EnumResNameProc callback = delegate(System.IntPtr h, System.IntPtr t, System.IntPtr name, System.IntPtr parameter)
            {
                long value = name.ToInt64();
                if ((value >> 16) == 0) result.Add((int)(value & 0xffff));
                return true;
            };
            if (!EnumResourceNames(module, MakeIntResource(type), callback, System.IntPtr.Zero))
            {
                int error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                if (error != 1813) throw new System.ComponentModel.Win32Exception(error);
            }
        }
        finally { FreeLibrary(module); }
        result.Sort();
        return result.ToArray();
    }

    private static ushort[] GetResourceLanguages(string path, int type, int nameId)
    {
        System.IntPtr module = LoadLibraryEx(path, System.IntPtr.Zero, LoadLibraryAsDataFile);
        if (module == System.IntPtr.Zero) throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        System.Collections.Generic.List<ushort> result = new System.Collections.Generic.List<ushort>();
        try
        {
            EnumResLangProc callback = delegate(System.IntPtr h, System.IntPtr t, System.IntPtr name, ushort language, System.IntPtr parameter)
            {
                result.Add(language);
                return true;
            };
            if (!EnumResourceLanguages(module, MakeIntResource(type), MakeIntResource(nameId), callback, System.IntPtr.Zero))
            {
                int error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                if (error != 1813 && error != 1814 && error != 1815) throw new System.ComponentModel.Win32Exception(error);
            }
        }
        finally { FreeLibrary(module); }
        if (result.Count == 0) result.Add(0);
        result.Sort();
        return result.ToArray();
    }

    private static void ReplaceIconResources(string path, int groupId, ushort[] languages, int[] iconIds, byte[][] iconData, byte[] groupData)
    {
        System.IntPtr update = BeginUpdateResource(path, false);
        if (update == System.IntPtr.Zero) throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        bool discard = true;
        try
        {
            foreach (ushort language in languages)
            {
                for (int i = 0; i < iconIds.Length; i++)
                {
                    if (!UpdateResource(update, RtIcon, MakeIntResource(iconIds[i]), language, iconData[i], iconData[i].Length))
                        throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
                }
                if (!UpdateResource(update, RtGroupIcon, MakeIntResource(groupId), language, groupData, groupData.Length))
                    throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
            }
            discard = false;
        }
        finally
        {
            if (!EndUpdateResource(update, discard)) throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        }
    }

    private static int[] AllocateIconIds(int[] existing, int count)
    {
        int[] result = new int[count];
        for (int i = 0; i < count; i++) result[i] = i < existing.Length ? existing[i] : 1000 + i;
        return result;
    }

    private static System.IntPtr MakeIntResource(int id) { return (System.IntPtr)(id & 0xffff); }

    private static void StopRunningExe(string exePath)
    {
        string processName = System.IO.Path.GetFileNameWithoutExtension(exePath);
        foreach (System.Diagnostics.Process process in System.Diagnostics.Process.GetProcessesByName(processName))
        {
            try
            {
                string runningPath = process.MainModule == null ? string.Empty : process.MainModule.FileName;
                if (!string.Equals(System.IO.Path.GetFullPath(runningPath), System.IO.Path.GetFullPath(exePath), System.StringComparison.OrdinalIgnoreCase)) continue;
                if (process.CloseMainWindow() && process.WaitForExit(2000)) continue;
                process.Kill();
                process.WaitForExit(3000);
            }
            catch { }
            finally { process.Dispose(); }
        }
    }

    public static void SelfTest()
    {
        const string distributionEnvironmentVariable = "APPICONCHANGER_DISTRIBUTION";
        string previousDistribution = System.Environment.GetEnvironmentVariable(distributionEnvironmentVariable, System.EnvironmentVariableTarget.Process);
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AppIconChanger-NativeExe-Test-" + System.Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(root);
        try
        {
            // Resource mutation tests exercise the desktop edition. Store blocking is
            // covered independently by NativeDistributionService.SelfTest().
            System.Environment.SetEnvironmentVariable(distributionEnvironmentVariable, "desktop", System.EnvironmentVariableTarget.Process);
            string sourceExe = System.Windows.Forms.Application.ExecutablePath;
            string testExe = System.IO.Path.Combine(root, "NativeExeFixture.exe");
            System.IO.File.Copy(sourceExe, testExe, true);
            string originalHash = HashFile(testExe);
            string seedImage = System.IO.Path.Combine(root, "seed.png");
            string image = System.IO.Path.Combine(root, "icon.png");
            using (System.Drawing.Bitmap bitmap = new System.Drawing.Bitmap(48, 48, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (System.Drawing.Graphics graphics = System.Drawing.Graphics.FromImage(bitmap))
            using (System.Drawing.SolidBrush brush = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(255, 105, 170, 235)))
            {
                graphics.Clear(System.Drawing.Color.Transparent);
                graphics.FillRectangle(brush, 7, 7, 34, 34);
                bitmap.Save(seedImage, System.Drawing.Imaging.ImageFormat.Png);
            }
            using (System.Drawing.Bitmap bitmap = new System.Drawing.Bitmap(80, 54, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (System.Drawing.Graphics graphics = System.Drawing.Graphics.FromImage(bitmap))
            using (System.Drawing.SolidBrush brush = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(255, 235, 135, 190)))
            {
                graphics.Clear(System.Drawing.Color.Transparent);
                graphics.FillEllipse(brush, 8, 4, 48, 48);
                bitmap.Save(image, System.Drawing.Imaging.ImageFormat.Png);
            }
            string rootIco = System.IO.Path.Combine(root, "EXAM.ICO");
            NativeShortcutService.CreateIconFile(seedImage, rootIco);
            string flutterDirectory = System.IO.Path.Combine(root, "data", "flutter_assets", "assets", "images");
            System.IO.Directory.CreateDirectory(flutterDirectory);
            string flutterPng = System.IO.Path.Combine(flutterDirectory, "icon.png");
            System.IO.File.Copy(seedImage, flutterPng, true);
            string originalIcoHash = HashFile(rootIco);
            string originalPngHash = HashFile(flutterPng);
            string plan = Plan(testExe, image, true, "Off");
            if (plan.IndexOf("[READY]", System.StringComparison.Ordinal) < 0 || plan.IndexOf(rootIco, System.StringComparison.OrdinalIgnoreCase) < 0 || plan.IndexOf(flutterPng, System.StringComparison.OrdinalIgnoreCase) < 0)
                throw new System.InvalidOperationException("Native EXE plan did not report ready runtime assets.");
            NativeExeIconResult apply = Apply(testExe, image, System.IO.Path.Combine(root, "icons"), false, true, "Off");
            string exeBackupInfo = System.IO.File.Exists(System.IO.Path.Combine(apply.BackupFolder, "backup-info.txt"))
                ? System.IO.File.ReadAllText(System.IO.Path.Combine(apply.BackupFolder, "backup-info.txt"))
                : string.Empty;
            if (HashFile(testExe) == originalHash ||
                exeBackupInfo.IndexOf("MechanismRule:", System.StringComparison.Ordinal) < 0 ||
                exeBackupInfo.IndexOf("MechanismStableStrategy:", System.StringComparison.Ordinal) < 0 ||
                exeBackupInfo.IndexOf("MechanismRollback:", System.StringComparison.Ordinal) < 0 ||
                exeBackupInfo.IndexOf("Schema: appiconchanger.backup.v2", System.StringComparison.Ordinal) < 0 ||
                exeBackupInfo.IndexOf("EXE SHA256 before:", System.StringComparison.Ordinal) < 0 ||
                exeBackupInfo.IndexOf("Signature status before:", System.StringComparison.Ordinal) < 0 ||
                exeBackupInfo.IndexOf("Apply verification: passed", System.StringComparison.Ordinal) < 0 ||
                apply.Output.IndexOf("Post-apply verification passed", System.StringComparison.Ordinal) < 0)
                throw new System.InvalidOperationException("Native EXE self-test did not patch and back up the fixture.");
            if (HashFile(rootIco) == originalIcoHash || HashFile(flutterPng) == originalPngHash || !System.IO.File.Exists(System.IO.Path.Combine(apply.BackupFolder, "runtime-assets-info.txt")))
                throw new System.InvalidOperationException("Native EXE self-test did not patch and back up runtime assets.");
            Restore(testExe, apply.BackupFolder, false);
            if (HashFile(testExe) != originalHash || HashFile(rootIco) != originalIcoHash || HashFile(flutterPng) != originalPngHash || ListBackupFolders(testExe).Length < 2)
                throw new System.InvalidOperationException("Native EXE self-test did not restore the exact fixture.");

            string windows = System.Environment.GetFolderPath(System.Environment.SpecialFolder.Windows);
            string system = System.Environment.GetFolderPath(System.Environment.SpecialFolder.System);
            string externalSignedFixture = System.Environment.GetEnvironmentVariable("APPICONCHANGER_SIGNED_FIXTURE");
            string[] signedCandidates = new string[]
            {
                externalSignedFixture,
                System.IO.Path.Combine(system, "cmd.exe"),
                System.IO.Path.Combine(windows, "regedit.exe"),
                System.IO.Path.Combine(system, "control.exe"),
                System.IO.Path.Combine(system, "notepad.exe"),
                System.IO.Path.Combine(windows, "explorer.exe")
            };
            bool signedFixtureVerified = false;
            for (int candidateIndex = 0; candidateIndex < signedCandidates.Length && !signedFixtureVerified; candidateIndex++)
            {
                string signedSystemExe = signedCandidates[candidateIndex];
                if (string.IsNullOrWhiteSpace(signedSystemExe)) continue;
                NativeAuthenticodeInfo signedSystemInfo = NativeAuthenticodeService.Probe(signedSystemExe);
                if (!System.IO.File.Exists(signedSystemExe) || !NativeAuthenticodeService.IsSignedStatus(signedSystemInfo.Status) || GetNumericResourceIds(signedSystemExe, 14).Length == 0) continue;

                string signedFixture = System.IO.Path.Combine(root, "SignedFixture-" + candidateIndex.ToString() + ".exe");
                System.IO.File.Copy(signedSystemExe, signedFixture, true);
                string signedOriginalHash = HashFile(signedFixture);
                NativeAuthenticodeInfo signedBefore = NativeAuthenticodeService.Probe(signedFixture);
                try
                {
                    string signedPlan = Plan(signedFixture, image, false, "Off");
                    if (signedPlan.IndexOf("Operation risk: elevated", System.StringComparison.OrdinalIgnoreCase) < 0 ||
                        signedPlan.IndexOf("embedded signature", System.StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        throw new System.InvalidOperationException("Signed EXE plan did not expose the signature risk.");
                    }
                    NativeExeIconResult signedApply = Apply(signedFixture, image, System.IO.Path.Combine(root, "signed-icons-" + candidateIndex.ToString()), false, false, "Off");
                    NativeAuthenticodeInfo signedAfter = NativeAuthenticodeService.Probe(signedFixture);
                    if (HashFile(signedFixture) == signedOriginalHash ||
                        string.Equals(signedAfter.Status, signedBefore.Status, System.StringComparison.OrdinalIgnoreCase) ||
                        signedApply.Output.IndexOf("Signature before:", System.StringComparison.Ordinal) < 0)
                    {
                        throw new System.InvalidOperationException("Signed EXE fixture was not patched with an observable signature transition.");
                    }
                    Restore(signedFixture, signedApply.BackupFolder, false);
                    NativeAuthenticodeInfo signedRestored = NativeAuthenticodeService.Probe(signedFixture);
                    if (HashFile(signedFixture) != signedOriginalHash || !string.Equals(signedRestored.Status, signedBefore.Status, System.StringComparison.OrdinalIgnoreCase))
                    {
                        throw new System.InvalidOperationException("Signed EXE rollback did not restore the original hash and signature state.");
                    }
                    signedFixtureVerified = true;
                }
                catch (System.InvalidOperationException ex)
                {
                    string detail = ex.ToString();
                    if (detail.IndexOf("不支持该请求", System.StringComparison.OrdinalIgnoreCase) < 0 &&
                        detail.IndexOf("not supported", System.StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        throw;
                    }
                }
            }
            // Windows system binaries commonly reject BeginUpdateResource even after being copied.
            // Full signed apply/rollback coverage is enabled by APPICONCHANGER_SIGNED_FIXTURE.

            string squirrelRoot = System.IO.Path.Combine(root, "Squirrel Demo");
            string squirrelAppDirectory = System.IO.Path.Combine(squirrelRoot, "app-2.0.0");
            System.IO.Directory.CreateDirectory(squirrelAppDirectory);
            string updateExe = System.IO.Path.Combine(squirrelRoot, "Update.exe");
            string squirrelExe = System.IO.Path.Combine(squirrelAppDirectory, "SquirrelDemo.exe");
            string squirrelRootIcon = System.IO.Path.Combine(squirrelRoot, "app.ico");
            string squirrelShortcut = System.IO.Path.Combine(root, "Squirrel Demo.lnk");
            System.IO.File.Copy(System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.System), "cmd.exe"), updateExe, true);
            System.IO.File.Copy(sourceExe, squirrelExe, true);
            NativeShortcutService.CreateIconFile(seedImage, squirrelRootIcon);
            CreateTestShortcut(squirrelShortcut, updateExe, "--processStart SquirrelDemo.exe", squirrelRoot, updateExe + ",0");
            string squirrelExeHash = HashFile(squirrelExe);
            string squirrelRootIconHash = HashFile(squirrelRootIcon);
            string updateExeHash = HashFile(updateExe);
            string squirrelShortcutIcon = NativeShortcutService.ReadShortcutIconLocationValue(squirrelShortcut);

            string squirrelPlan = Plan(squirrelShortcut, image, false, "Off");
            if (squirrelPlan.IndexOf("[INFO] App kind: squirrel", System.StringComparison.OrdinalIgnoreCase) < 0 ||
                squirrelPlan.IndexOf("[READY]", System.StringComparison.Ordinal) < 0)
            {
                throw new System.InvalidOperationException("Native EXE self-test did not produce a ready Squirrel plan.");
            }
            NativeExeIconResult squirrelApply = Apply(squirrelShortcut, image, System.IO.Path.Combine(root, "squirrel-icons"), false, false, "Off");
            string squirrelBackupInfo = System.IO.File.ReadAllText(System.IO.Path.Combine(squirrelApply.BackupFolder, "backup-info.txt"));
            if (HashFile(squirrelExe) == squirrelExeHash ||
                HashFile(squirrelRootIcon) == squirrelRootIconHash ||
                HashFile(updateExe) != updateExeHash ||
                NativeShortcutService.ReadShortcutIconLocationValue(squirrelShortcut).IndexOf(squirrelRootIcon, System.StringComparison.OrdinalIgnoreCase) < 0 ||
                squirrelBackupInfo.IndexOf("Backup type: squirrel", System.StringComparison.OrdinalIgnoreCase) < 0 ||
                squirrelBackupInfo.IndexOf("MechanismRule:", System.StringComparison.Ordinal) < 0 ||
                squirrelBackupInfo.IndexOf("MechanismUpdateRisk:", System.StringComparison.Ordinal) < 0)
            {
                throw new System.InvalidOperationException("Native EXE self-test did not patch the Squirrel app while preserving Update.exe.");
            }
            Restore(squirrelShortcut, squirrelApply.BackupFolder, false);
            if (HashFile(squirrelExe) != squirrelExeHash ||
                HashFile(squirrelRootIcon) != squirrelRootIconHash ||
                HashFile(updateExe) != updateExeHash ||
                !string.Equals(NativeShortcutService.ReadShortcutIconLocationValue(squirrelShortcut), squirrelShortcutIcon, System.StringComparison.OrdinalIgnoreCase) ||
                ListBackupFolders(squirrelShortcut).Length < 2)
            {
                throw new System.InvalidOperationException("Native EXE self-test did not exactly restore the Squirrel app, root icon and shortcut.");
            }

            string squirrelBackupRoot = System.IO.Path.Combine(squirrelRoot, "AppIconChanger_Backups");
            string badUpdateFolder = System.IO.Path.Combine(squirrelBackupRoot, "bad-squirrel-update-exe");
            System.IO.Directory.CreateDirectory(badUpdateFolder);
            System.IO.File.Copy(squirrelExe, System.IO.Path.Combine(badUpdateFolder, System.IO.Path.GetFileName(squirrelExe)), true);
            System.IO.File.Copy(updateExe, System.IO.Path.Combine(badUpdateFolder, "Update.exe"), true);
            System.IO.File.Copy(squirrelRootIcon, System.IO.Path.Combine(badUpdateFolder, "squirrel-root-app.ico"), true);
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(badUpdateFolder, "backup-info.txt"),
                "Schema: appiconchanger.backup.v1\r\n" +
                "Backup type: squirrel\r\n" +
                "App kind: squirrel\r\n" +
                "Input path: " + squirrelShortcut + "\r\n" +
                "Resolved EXE: " + squirrelExe + "\r\n" +
                "Backup file: " + System.IO.Path.Combine(badUpdateFolder, System.IO.Path.GetFileName(squirrelExe)) + "\r\n" +
                "Shortcut: " + squirrelShortcut + "\r\n" +
                "Squirrel root icon target: " + squirrelRootIcon + "\r\n" +
                "Squirrel root icon backup: " + System.IO.Path.Combine(badUpdateFolder, "squirrel-root-app.ico") + "\r\n" +
                "Rollback scope: exe, shortcut, squirrel-root-icon, runtime-assets\r\n",
                new System.Text.UTF8Encoding(false));
            string badTargetFolder = System.IO.Path.Combine(squirrelBackupRoot, "bad-squirrel-target-update");
            System.IO.Directory.CreateDirectory(badTargetFolder);
            System.IO.File.Copy(squirrelExe, System.IO.Path.Combine(badTargetFolder, System.IO.Path.GetFileName(squirrelExe)), true);
            System.IO.File.Copy(squirrelRootIcon, System.IO.Path.Combine(badTargetFolder, "squirrel-root-app.ico"), true);
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(badTargetFolder, "backup-info.txt"),
                "Schema: appiconchanger.backup.v1\r\n" +
                "Backup type: squirrel\r\n" +
                "App kind: squirrel\r\n" +
                "Input path: " + squirrelShortcut + "\r\n" +
                "Resolved EXE: " + squirrelExe + "\r\n" +
                "Backup file: " + System.IO.Path.Combine(badTargetFolder, System.IO.Path.GetFileName(squirrelExe)) + "\r\n" +
                "Shortcut: " + squirrelShortcut + "\r\n" +
                "Squirrel root icon target: " + updateExe + "\r\n" +
                "Squirrel root icon backup: " + System.IO.Path.Combine(badTargetFolder, "squirrel-root-app.ico") + "\r\n" +
                "Rollback scope: exe, shortcut, squirrel-root-icon, runtime-assets\r\n",
                new System.Text.UTF8Encoding(false));
            string[] squirrelBackups = ListBackupFolders(squirrelShortcut);
            if (ContainsPath(squirrelBackups, badUpdateFolder) || ContainsPath(squirrelBackups, badTargetFolder))
            {
                throw new System.InvalidOperationException("Native EXE self-test accepted an Update.exe-bearing Squirrel backup.");
            }
            bool rejectedBadUpdate = false;
            bool rejectedBadTarget = false;
            try { Restore(squirrelShortcut, badUpdateFolder, false); }
            catch (System.IO.InvalidDataException) { rejectedBadUpdate = true; }
            try { Restore(squirrelShortcut, badTargetFolder, false); }
            catch (System.IO.InvalidDataException) { rejectedBadTarget = true; }
            if (!rejectedBadUpdate || !rejectedBadTarget)
            {
                throw new System.InvalidOperationException("Native EXE self-test did not reject invalid Squirrel backup folders.");
            }
        }
        finally
        {
            System.Environment.SetEnvironmentVariable(distributionEnvironmentVariable, previousDistribution, System.EnvironmentVariableTarget.Process);
            TryDeleteDirectory(root);
        }
    }

    private static void CreateTestShortcut(string shortcutPath, string targetPath, string arguments, string workingDirectory, string iconLocation)
    {
        object shell = null;
        object shortcut = null;
        try
        {
            System.Type shellType = System.Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) throw new System.InvalidOperationException("Windows Shortcut COM service is unavailable.");
            shell = System.Activator.CreateInstance(shellType);
            shortcut = shellType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
            System.Type shortcutType = shortcut.GetType();
            shortcutType.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
            shortcutType.InvokeMember("Arguments", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { arguments ?? string.Empty });
            shortcutType.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { workingDirectory ?? string.Empty });
            shortcutType.InvokeMember("IconLocation", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { iconLocation ?? string.Empty });
            shortcutType.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, shortcut, null);
        }
        finally
        {
            if (shortcut != null && System.Runtime.InteropServices.Marshal.IsComObject(shortcut)) System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shortcut);
            if (shell != null && System.Runtime.InteropServices.Marshal.IsComObject(shell)) System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
        }
    }

    private static string HashFile(string path)
    {
        using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
            return System.Convert.ToBase64String(sha.ComputeHash(System.IO.File.ReadAllBytes(path)));
    }

    private static string ComputeSha256Hex(string path)
    {
        using (System.IO.FileStream stream = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.Read))
        using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(stream);
            System.Text.StringBuilder text = new System.Text.StringBuilder(hash.Length * 2);
            foreach (byte value in hash) text.Append(value.ToString("x2"));
            return text.ToString().ToUpperInvariant();
        }
    }

    private static void RequireFile(string path, string message)
    {
        if (string.IsNullOrWhiteSpace(path) || !System.IO.File.Exists(path)) throw new System.IO.FileNotFoundException(message, path);
    }

    private static string MakeSafeName(string value)
    {
        foreach (char invalid in System.IO.Path.GetInvalidFileNameChars()) value = value.Replace(invalid, '_');
        return string.IsNullOrWhiteSpace(value) ? "app" : value;
    }

    private static string EmptyToNone(string value) { return string.IsNullOrWhiteSpace(value) ? "<none>" : value; }
    private static string JoinInts(int[] values) { return values.Length == 0 ? "<none>" : string.Join(", ", System.Array.ConvertAll(values, delegate(int value) { return value.ToString(); })); }
    private static string JoinUShorts(ushort[] values) { return values.Length == 0 ? "<none>" : string.Join(", ", System.Array.ConvertAll(values, delegate(ushort value) { return value.ToString(); })); }
    private static void TryDeleteDirectory(string path) { try { if (!string.IsNullOrWhiteSpace(path) && System.IO.Directory.Exists(path)) System.IO.Directory.Delete(path, true); } catch { } }
}
