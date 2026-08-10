internal sealed class NativeManagedAppStatus
{
    public NativeManagedAppProfile Profile;
    public DetectionInfo Detection;
    public string Code = string.Empty;
    public string DisplayStatus = string.Empty;
    public string Detail = string.Empty;
    public bool NeedsReapply;
    public bool CanReapply;
}

internal static class NativeManagedAppDriftService
{
    public const string Current = "current";
    public const string UpdateDetected = "update-detected";
    public const string IconReset = "icon-reset";
    public const string TargetMissing = "target-missing";
    public const string SourceMissing = "source-missing";
    public const string Unsupported = "unsupported";
    public const string NeedsReview = "needs-review";

    public static NativeManagedAppStatus Scan(NativeManagedAppProfile profile)
    {
        if (profile == null)
        {
            throw new System.ArgumentNullException("profile");
        }

        NativeCompatibilityRule rule = NativeCompatibilityCatalog.GetRule(profile.AppKind);
        if (!rule.CanTrack || !rule.CanReapply)
        {
            return Build(profile, null, Unsupported, "不支持自动重应用 / Automatic reapply is not supported", "Compatibility policy is diagnostics-only for " + EmptyToNone(profile.AppKind), false, false);
        }
        if (string.IsNullOrWhiteSpace(profile.ManagedImagePath) || !System.IO.File.Exists(profile.ManagedImagePath))
        {
            return Build(profile, null, SourceMissing, "图标源缺失 / Managed icon source is missing", "The private managed image copy could not be found.", false, false);
        }
        if (string.IsNullOrWhiteSpace(profile.InputPath) || !System.IO.File.Exists(profile.InputPath))
        {
            return Build(profile, null, TargetMissing, "目标已移动或删除 / Target moved or was removed", "The recorded .lnk or EXE no longer exists.", false, false);
        }

        DetectionInfo detection;
        string report;
        if (!NativeAppDetectionService.TryDetect(profile.InputPath, profile.ScanDepth, out detection, out report) || detection == null)
        {
            return Build(profile, null, NeedsReview, "需要人工确认 / Manual review required", "Native Core can no longer classify the recorded target safely.", false, false);
        }

        NativeCompatibilityRule currentRule = NativeCompatibilityCatalog.GetRule(detection.AppKind);
        if (!currentRule.CanReapply)
        {
            return Build(profile, detection, Unsupported, "当前类型禁止重应用 / Current target is not re-applicable", "The target is now classified as " + EmptyToNone(detection.AppKind) + ".", false, false);
        }
        if (!IsCompatibleClassificationTransition(profile.AppKind, detection.AppKind))
        {
            return Build(
                profile,
                detection,
                NeedsReview,
                "应用机制已改变 / Application mechanism changed",
                "Classification changed from " + EmptyToNone(profile.AppKind) + " to " + EmptyToNone(detection.AppKind) + "; automatic reapply is blocked until reviewed.",
                false,
                false);
        }

        if (profile.PatchExe)
        {
            if (string.IsNullOrWhiteSpace(detection.ResolvedExe) || !System.IO.File.Exists(detection.ResolvedExe))
            {
                return Build(profile, detection, TargetMissing, "真实 EXE 不存在 / Resolved EXE is missing", "The application executable could not be found.", false, false);
            }
            if (!NativeManagedAppProfileService.PathsEqual(profile.ResolvedExe, detection.ResolvedExe))
            {
                return Build(profile, detection, UpdateDetected, "检测到应用更新 / Application update detected", "Resolved EXE changed from " + EmptyToNone(profile.ResolvedExe) + " to " + detection.ResolvedExe + ".", true, true);
            }

            System.IO.FileInfo executable = new System.IO.FileInfo(detection.ResolvedExe);
            string currentVersion = ReadFileVersion(executable.FullName);
            bool stampChanged = executable.Length != profile.BaselineExeLength ||
                executable.LastWriteTimeUtc.Ticks != profile.BaselineExeLastWriteUtcTicks ||
                !string.Equals(currentVersion, profile.BaselineExeVersion ?? string.Empty, System.StringComparison.OrdinalIgnoreCase);
            if (stampChanged)
            {
                string currentHash = ComputeHashSafe(executable.FullName);
                if (string.IsNullOrWhiteSpace(currentHash) || string.IsNullOrWhiteSpace(profile.BaselineExeSha256))
                {
                    return Build(profile, detection, NeedsReview, "EXE 已变化，哈希无法确认 / EXE changed; hash unavailable", "The executable timestamp or size changed, but a complete hash comparison was not possible.", false, false);
                }
                if (!string.Equals(currentHash, profile.BaselineExeSha256, System.StringComparison.OrdinalIgnoreCase))
                {
                    return Build(profile, detection, UpdateDetected, "检测到应用更新 / Application update detected", "The executable SHA256 differs from the post-apply baseline.", true, true);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(profile.ShortcutPath) && System.IO.File.Exists(profile.ShortcutPath))
        {
            string currentIcon = string.Empty;
            try { currentIcon = NativeShortcutService.ReadShortcutIconLocationValue(profile.ShortcutPath); }
            catch (System.Exception ex)
            {
                return Build(profile, detection, NeedsReview, "快捷方式读取失败 / Shortcut could not be read", ex.Message, false, false);
            }
            if (!string.Equals(currentIcon ?? string.Empty, profile.BaselineShortcutIconLocation ?? string.Empty, System.StringComparison.OrdinalIgnoreCase))
            {
                return Build(profile, detection, IconReset, "快捷方式图标被重置 / Shortcut icon was reset", "IconLocation changed from the post-apply baseline.", true, true);
            }
        }

        System.Collections.Generic.List<NativeManagedAssetSnapshot> assets = profile.Assets ?? new System.Collections.Generic.List<NativeManagedAssetSnapshot>();
        for (int i = 0; i < assets.Count; i++)
        {
            NativeManagedAssetSnapshot asset = assets[i];
            if (asset == null || string.IsNullOrWhiteSpace(asset.Path))
            {
                continue;
            }
            if (!System.IO.File.Exists(asset.Path))
            {
                return Build(profile, detection, IconReset, "运行时图标资产缺失 / Runtime icon asset is missing", asset.Path, true, true);
            }
            string hash = ComputeHashSafe(asset.Path);
            if (string.IsNullOrWhiteSpace(hash) || !string.Equals(hash, asset.Sha256, System.StringComparison.OrdinalIgnoreCase))
            {
                return Build(profile, detection, IconReset, "运行时图标资产被覆盖 / Runtime icon asset was replaced", asset.Path, true, true);
            }
        }

        return Build(profile, detection, Current, "当前有效 / Current", "No update or icon reset was detected.", false, true);
    }

    public static NativeManagedAppStatus[] ScanAll()
    {
        return ScanAll(null);
    }

    internal static NativeManagedAppStatus[] ScanAll(string rootOverride)
    {
        NativeManagedAppProfile[] profiles = NativeManagedAppProfileService.ListProfiles(rootOverride);
        NativeManagedAppStatus[] statuses = new NativeManagedAppStatus[profiles.Length];
        for (int i = 0; i < profiles.Length; i++)
        {
            try
            {
                statuses[i] = Scan(profiles[i]);
            }
            catch (System.Exception ex)
            {
                statuses[i] = Build(profiles[i], null, NeedsReview, "扫描失败 / Scan failed", ex.Message, false, false);
            }
        }
        return statuses;
    }

    public static string BuildReport(NativeManagedAppStatus[] statuses)
    {
        NativeManagedAppStatus[] values = statuses ?? new NativeManagedAppStatus[0];
        int reapply = 0;
        System.Text.StringBuilder text = new System.Text.StringBuilder();
        text.AppendLine("Managed app update scan / 已管理应用更新扫描");
        text.AppendLine("================================================");
        for (int i = 0; i < values.Length; i++)
        {
            NativeManagedAppStatus status = values[i];
            if (status == null) continue;
            if (status.NeedsReapply) reapply++;
            text.AppendLine("- " + status.Profile.DisplayName + " | " + status.Profile.AppKind + " | " + status.Code + " | " + status.Detail);
        }
        text.AppendLine("Profiles: " + values.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        text.AppendLine("Reapply suggested: " + reapply.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return text.ToString().TrimEnd();
    }

    public static void SelfTest()
    {
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AppIconChanger managed drift test " + System.Guid.NewGuid().ToString("N"));
        string fixture = System.IO.Path.Combine(root, "fixture");
        string store = System.IO.Path.Combine(root, "profiles");
        System.IO.Directory.CreateDirectory(fixture);
        try
        {
            string exe = System.IO.Path.Combine(fixture, "Managed Drift Demo.exe");
            string source = System.IO.Path.Combine(fixture, "source.png");
            System.IO.File.Copy(System.Windows.Forms.Application.ExecutablePath, exe, true);
            System.IO.File.WriteAllBytes(source, System.Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVQIHWP4z8DwHwAFgAI/ScL4WQAAAABJRU5ErkJggg=="));
            DetectionInfo detection;
            string report;
            if (!NativeAppDetectionService.TryDetect(exe, "Off", out detection, out report))
            {
                throw new System.InvalidOperationException("Managed drift fixture was not detected.");
            }
            NativeManagedAppProfile profile = NativeManagedAppProfileService.RecordSuccessfulApply(exe, source, System.IO.Path.Combine(root, "icons"), true, false, false, "Off", true, string.Empty, detection, store);
            NativeManagedAppStatus current = Scan(profile);
            if (current.Code != Current || current.NeedsReapply)
            {
                throw new System.InvalidOperationException("Managed drift self-test did not recognize the current baseline.");
            }
            string originalKind = profile.AppKind;
            profile.AppKind = "chrome-pwa";
            NativeManagedAppStatus mechanismChanged = Scan(profile);
            profile.AppKind = originalKind;
            if (mechanismChanged.Code != NeedsReview || mechanismChanged.CanReapply)
            {
                throw new System.InvalidOperationException("Managed drift self-test did not block an incompatible mechanism transition.");
            }

            string assetPath = System.IO.Path.Combine(fixture, "icon.png");
            System.IO.File.WriteAllBytes(assetPath, new byte[] { 1, 2, 3, 4 });
            System.IO.FileInfo assetFile = new System.IO.FileInfo(assetPath);
            NativeManagedAssetSnapshot asset = new NativeManagedAssetSnapshot();
            asset.Path = assetFile.FullName;
            asset.Length = assetFile.Length;
            asset.LastWriteUtcTicks = assetFile.LastWriteTimeUtc.Ticks;
            asset.Sha256 = NativeDiagnosticsService.ComputeFileSha256(assetPath);
            profile.Assets.Add(asset);
            System.IO.File.WriteAllBytes(assetPath, new byte[] { 4, 3, 2, 1 });
            System.IO.File.SetLastWriteTimeUtc(assetPath, new System.DateTime(asset.LastWriteUtcTicks, System.DateTimeKind.Utc));
            NativeManagedAppStatus assetChanged = Scan(profile);
            if (assetChanged.Code != IconReset || !assetChanged.NeedsReapply)
            {
                throw new System.InvalidOperationException("Managed drift self-test did not detect a same-size runtime asset rewrite.");
            }
            System.IO.File.WriteAllBytes(assetPath, new byte[] { 1, 2, 3, 4 });
            System.IO.File.SetLastWriteTimeUtc(assetPath, new System.DateTime(asset.LastWriteUtcTicks, System.DateTimeKind.Utc));
            using (System.IO.FileStream stream = new System.IO.FileStream(exe, System.IO.FileMode.Append, System.IO.FileAccess.Write, System.IO.FileShare.None))
            {
                stream.WriteByte(0x2A);
            }
            NativeManagedAppStatus changed = Scan(profile);
            if (changed.Code != UpdateDetected || !changed.NeedsReapply || !changed.CanReapply)
            {
                throw new System.InvalidOperationException("Managed drift self-test did not detect an executable update.");
            }
        }
        finally
        {
            try { if (System.IO.Directory.Exists(root)) System.IO.Directory.Delete(root, true); } catch { }
        }
    }

    private static NativeManagedAppStatus Build(NativeManagedAppProfile profile, DetectionInfo detection, string code, string display, string detail, bool needsReapply, bool canReapply)
    {
        NativeManagedAppStatus status = new NativeManagedAppStatus();
        status.Profile = profile;
        status.Detection = detection;
        status.Code = code;
        status.DisplayStatus = display;
        status.Detail = detail ?? string.Empty;
        status.NeedsReapply = needsReapply;
        status.CanReapply = canReapply;
        return status;
    }

    private static string ComputeHashSafe(string path)
    {
        try { return NativeDiagnosticsService.ComputeFileSha256(path); }
        catch { return string.Empty; }
    }

    private static string ReadFileVersion(string path)
    {
        try { return System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileVersion ?? string.Empty; }
        catch { return string.Empty; }
    }

    private static bool IsCompatibleClassificationTransition(string recorded, string current)
    {
        if (string.Equals(recorded, current, System.StringComparison.OrdinalIgnoreCase)) return true;
        return IsStandardFamily(recorded) && IsStandardFamily(current);
    }

    private static bool IsStandardFamily(string value)
    {
        return string.Equals(value, "standard-lnk", System.StringComparison.OrdinalIgnoreCase) ||
            string.Equals(value, "standard-exe", System.StringComparison.OrdinalIgnoreCase) ||
            string.Equals(value, "flutter", System.StringComparison.OrdinalIgnoreCase) ||
            string.Equals(value, "generic-assets", System.StringComparison.OrdinalIgnoreCase);
    }

    private static string EmptyToNone(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? "<none>" : value;
    }
}
