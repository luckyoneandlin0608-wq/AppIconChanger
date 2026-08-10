internal sealed class NativeManagedAppReapplyResult
{
    public NativeManagedAppProfile Profile;
    public string BackupFolder = string.Empty;
    public string Output = string.Empty;
}

internal static class NativeManagedAppReapplyService
{
    public static NativeManagedAppReapplyResult Reapply(NativeManagedAppProfile profile)
    {
        return Reapply(profile, null, null);
    }

    internal static NativeManagedAppReapplyResult Reapply(NativeManagedAppProfile profile, string profileRootOverride, string backupRootOverride)
    {
        if (profile == null)
        {
            throw new System.ArgumentNullException("profile");
        }
        NativeManagedAppStatus status = NativeManagedAppDriftService.Scan(profile);
        if (!status.CanReapply)
        {
            throw new System.InvalidOperationException("Managed app cannot be re-applied safely: " + status.DisplayStatus + ". " + status.Detail);
        }
        if (string.IsNullOrWhiteSpace(profile.ManagedImagePath) || !System.IO.File.Exists(profile.ManagedImagePath))
        {
            throw new System.IO.FileNotFoundException("The managed icon source is missing.", profile.ManagedImagePath);
        }

        DetectionInfo detection = status.Detection;
        string report;
        if (detection == null && !NativeAppDetectionService.TryDetect(profile.InputPath, profile.ScanDepth, out detection, out report))
        {
            throw new System.InvalidOperationException("Native Core could not classify the managed target before reapply.");
        }
        NativeCompatibilityRule rule = NativeCompatibilityCatalog.GetRule(detection.AppKind);
        if (!rule.CanReapply)
        {
            throw new System.InvalidOperationException("Compatibility policy blocks reapply for " + detection.AppKind + ".");
        }

        string output;
        string backupFolder;
        if (string.Equals(detection.AppKind, "chrome-pwa", System.StringComparison.OrdinalIgnoreCase) ||
            string.Equals(detection.AppKind, "edge-pwa", System.StringComparison.OrdinalIgnoreCase))
        {
            NativePwaResult result = NativePwaService.Apply(profile.InputPath, profile.ManagedImagePath, profile.IconStore, true);
            output = result.Output;
            backupFolder = result.BackupFolder;
        }
        else if (profile.PatchExe)
        {
            NativeExeIconResult result = NativeExeIconService.Apply(
                profile.InputPath,
                profile.ManagedImagePath,
                profile.IconStore,
                true,
                profile.PatchRuntimeAssets,
                profile.ScanDepth);
            output = result.Output;
            backupFolder = result.BackupFolder;
        }
        else
        {
            if (!string.Equals(System.IO.Path.GetExtension(profile.InputPath), ".lnk", System.StringComparison.OrdinalIgnoreCase))
            {
                throw new System.InvalidOperationException("Shortcut-only reapply requires a .lnk input.");
            }
            string backupRoot = string.IsNullOrWhiteSpace(backupRootOverride) ? detection.BackupRoot : backupRootOverride;
            NativeShortcutApplyResult result = NativeShortcutService.Apply(
                profile.InputPath,
                profile.ManagedImagePath,
                profile.IconStore,
                true,
                backupRoot,
                detection.AppKind,
                detection.RiskLevel);
            output = result.Output;
            backupFolder = result.BackupFolder;
        }

        DetectionInfo refreshed;
        if (!NativeAppDetectionService.TryDetect(profile.InputPath, profile.ScanDepth, out refreshed, out report))
        {
            throw new System.InvalidOperationException("Reapply succeeded, but the target could not be classified for the new baseline.");
        }
        NativeManagedAppProfile updated = NativeManagedAppProfileService.RecordSuccessfulApply(
            profile.InputPath,
            profile.ManagedImagePath,
            profile.IconStore,
            profile.PatchExe,
            profile.PatchRuntimeAssets,
            profile.ExperimentalAssets,
            profile.ScanDepth,
            true,
            backupFolder,
            refreshed,
            profileRootOverride);

        NativeManagedAppReapplyResult managedResult = new NativeManagedAppReapplyResult();
        managedResult.Profile = updated;
        managedResult.BackupFolder = backupFolder;
        managedResult.Output = output + "\r\n[OK] Managed-app baseline updated after reapply. / 重应用后已更新管理基线。";
        return managedResult;
    }

    public static void SelfTest()
    {
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AppIconChanger managed reapply test " + System.Guid.NewGuid().ToString("N"));
        string fixture = System.IO.Path.Combine(root, "fixture");
        string profiles = System.IO.Path.Combine(root, "profiles");
        string icons = System.IO.Path.Combine(root, "icons");
        string backups = System.IO.Path.Combine(root, "backups");
        System.IO.Directory.CreateDirectory(fixture);
        try
        {
            string shortcut = System.IO.Path.Combine(fixture, "Managed shortcut.lnk");
            string command = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.System), "cmd.exe");
            string image = System.IO.Path.Combine(fixture, "source.png");
            CreateTestShortcut(shortcut, command);
            using (System.Drawing.Bitmap bitmap = new System.Drawing.Bitmap(64, 64, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (System.Drawing.Graphics graphics = System.Drawing.Graphics.FromImage(bitmap))
            using (System.Drawing.SolidBrush brush = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(255, 236, 138, 190)))
            {
                graphics.Clear(System.Drawing.Color.Transparent);
                graphics.FillEllipse(brush, 6, 6, 52, 52);
                bitmap.Save(image, System.Drawing.Imaging.ImageFormat.Png);
            }

            NativeShortcutApplyResult initial = NativeShortcutService.Apply(shortcut, image, icons, false, backups, "system-launcher", "safe");
            DetectionInfo detection;
            string report;
            if (!NativeAppDetectionService.TryDetect(shortcut, "Off", out detection, out report))
            {
                throw new System.InvalidOperationException("Managed reapply shortcut was not detected.");
            }
            NativeManagedAppProfile profile = NativeManagedAppProfileService.RecordSuccessfulApply(shortcut, image, icons, false, false, false, "Off", true, initial.BackupFolder, detection, profiles);
            NativeShortcutService.SetShortcutIconLocationRaw(shortcut, command + ",0");
            NativeManagedAppStatus reset = NativeManagedAppDriftService.Scan(profile);
            if (reset.Code != NativeManagedAppDriftService.IconReset || !reset.NeedsReapply)
            {
                throw new System.InvalidOperationException("Managed reapply self-test did not detect shortcut reset.");
            }
            NativeManagedAppReapplyResult reapplied = Reapply(profile, profiles, backups);
            if (string.IsNullOrWhiteSpace(reapplied.BackupFolder) || NativeManagedAppDriftService.Scan(reapplied.Profile).Code != NativeManagedAppDriftService.Current)
            {
                throw new System.InvalidOperationException("Managed reapply self-test did not restore and re-baseline the shortcut.");
            }
        }
        finally
        {
            try { if (System.IO.Directory.Exists(root)) System.IO.Directory.Delete(root, true); } catch { }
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
            shortcut.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
            shortcut.GetType().InvokeMember("IconLocation", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { targetPath + ",0" });
            shortcut.GetType().InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, shortcut, null);
        }
        finally
        {
            ReleaseComObject(shortcut);
            ReleaseComObject(shell);
        }
    }

    private static void ReleaseComObject(object value)
    {
        if (value != null && System.Runtime.InteropServices.Marshal.IsComObject(value))
        {
            try { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(value); } catch { }
        }
    }
}
