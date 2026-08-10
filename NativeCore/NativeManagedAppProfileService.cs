[System.Runtime.Serialization.DataContract]
internal sealed class NativeManagedAssetSnapshot
{
    [System.Runtime.Serialization.DataMember(Order = 1)]
    public string Path = string.Empty;

    [System.Runtime.Serialization.DataMember(Order = 2)]
    public long Length;

    [System.Runtime.Serialization.DataMember(Order = 3)]
    public long LastWriteUtcTicks;

    [System.Runtime.Serialization.DataMember(Order = 4)]
    public string Sha256 = string.Empty;
}

[System.Runtime.Serialization.DataContract]
internal sealed class NativeManagedAppProfile
{
    [System.Runtime.Serialization.DataMember(Order = 1)]
    public int SchemaVersion = 1;

    [System.Runtime.Serialization.DataMember(Order = 2)]
    public string Id = string.Empty;

    [System.Runtime.Serialization.DataMember(Order = 3)]
    public string DisplayName = string.Empty;

    [System.Runtime.Serialization.DataMember(Order = 4)]
    public string AppKind = string.Empty;

    [System.Runtime.Serialization.DataMember(Order = 5)]
    public string InputPath = string.Empty;

    [System.Runtime.Serialization.DataMember(Order = 6)]
    public string ShortcutPath = string.Empty;

    [System.Runtime.Serialization.DataMember(Order = 7)]
    public string ManagedImagePath = string.Empty;

    [System.Runtime.Serialization.DataMember(Order = 8)]
    public string OriginalImagePath = string.Empty;

    [System.Runtime.Serialization.DataMember(Order = 9)]
    public string IconStore = string.Empty;

    [System.Runtime.Serialization.DataMember(Order = 10)]
    public bool PatchExe;

    [System.Runtime.Serialization.DataMember(Order = 11)]
    public bool PatchRuntimeAssets;

    [System.Runtime.Serialization.DataMember(Order = 12)]
    public bool ExperimentalAssets;

    [System.Runtime.Serialization.DataMember(Order = 13)]
    public string ScanDepth = "Off";

    [System.Runtime.Serialization.DataMember(Order = 14)]
    public bool RefreshCache = true;

    [System.Runtime.Serialization.DataMember(Order = 15)]
    public string LastBackupFolder = string.Empty;

    [System.Runtime.Serialization.DataMember(Order = 16)]
    public string ResolvedExe = string.Empty;

    [System.Runtime.Serialization.DataMember(Order = 17)]
    public long BaselineExeLength;

    [System.Runtime.Serialization.DataMember(Order = 18)]
    public long BaselineExeLastWriteUtcTicks;

    [System.Runtime.Serialization.DataMember(Order = 19)]
    public string BaselineExeSha256 = string.Empty;

    [System.Runtime.Serialization.DataMember(Order = 20)]
    public string BaselineExeVersion = string.Empty;

    [System.Runtime.Serialization.DataMember(Order = 21)]
    public string BaselineSignatureStatus = string.Empty;

    [System.Runtime.Serialization.DataMember(Order = 22)]
    public string BaselineShortcutIconLocation = string.Empty;

    [System.Runtime.Serialization.DataMember(Order = 23)]
    public System.Collections.Generic.List<NativeManagedAssetSnapshot> Assets = new System.Collections.Generic.List<NativeManagedAssetSnapshot>();

    [System.Runtime.Serialization.DataMember(Order = 24)]
    public string CreatedUtc = string.Empty;

    [System.Runtime.Serialization.DataMember(Order = 25)]
    public string UpdatedUtc = string.Empty;

    [System.Runtime.Serialization.DataMember(Order = 26)]
    public string LastAppliedUtc = string.Empty;

    [System.Runtime.Serialization.DataMember(Order = 27)]
    public string CompatibilityLevel = string.Empty;

    [System.Runtime.Serialization.DataMember(Order = 28)]
    public string ReapplyScope = string.Empty;

    [System.Runtime.Serialization.IgnoreDataMember]
    public string StorageDirectory = string.Empty;
}

internal static class NativeManagedAppProfileService
{
    private const string ProfileFileName = "profile.json";

    public static string GetDefaultRoot()
    {
        string local = System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData);
        return System.IO.Path.Combine(local, "AppIconChanger", "ManagedApps");
    }

    public static NativeManagedAppProfile RecordSuccessfulApply(
        string inputPath,
        string imagePath,
        string iconStore,
        bool patchExe,
        bool patchRuntimeAssets,
        bool experimentalAssets,
        string scanDepth,
        bool refreshCache,
        string backupFolder,
        DetectionInfo detection)
    {
        return RecordSuccessfulApply(
            inputPath,
            imagePath,
            iconStore,
            patchExe,
            patchRuntimeAssets,
            experimentalAssets,
            scanDepth,
            refreshCache,
            backupFolder,
            detection,
            null);
    }

    internal static NativeManagedAppProfile RecordSuccessfulApply(
        string inputPath,
        string imagePath,
        string iconStore,
        bool patchExe,
        bool patchRuntimeAssets,
        bool experimentalAssets,
        string scanDepth,
        bool refreshCache,
        string backupFolder,
        DetectionInfo detection,
        string rootOverride)
    {
        string input = RequireExistingTarget(inputPath);
        string image = RequireExistingFile(imagePath, "Managed source image does not exist.");
        string root = NormalizeRoot(rootOverride);

        DetectionInfo current = detection;
        string report;
        if (current == null && !NativeAppDetectionService.TryDetect(input, NormalizeScanDepth(scanDepth), out current, out report))
        {
            throw new System.InvalidOperationException("Native Core could not classify the managed target.");
        }

        NativeCompatibilityRule rule = NativeCompatibilityCatalog.GetRule(current.AppKind);
        if (!rule.CanTrack || !rule.CanReapply)
        {
            throw new System.InvalidOperationException("This target is diagnostics-only and cannot be added to managed apps: " + current.AppKind);
        }

        System.IO.Directory.CreateDirectory(root);
        NativeManagedAppProfile profile = FindByInputPath(root, input);
        bool isNew = profile == null;
        if (isNew)
        {
            profile = new NativeManagedAppProfile();
            profile.Id = System.Guid.NewGuid().ToString("N");
            profile.CreatedUtc = UtcNow();
        }

        string profileDirectory = GetProfileDirectory(root, profile.Id);
        System.IO.Directory.CreateDirectory(profileDirectory);
        profile.StorageDirectory = profileDirectory;
        string managedImage = CopyManagedImage(image, profileDirectory);

        profile.SchemaVersion = 1;
        profile.DisplayName = GetDisplayName(input);
        profile.AppKind = current.AppKind ?? string.Empty;
        profile.InputPath = input;
        profile.ShortcutPath = string.Equals(System.IO.Path.GetExtension(input), ".lnk", System.StringComparison.OrdinalIgnoreCase) ? input : string.Empty;
        profile.ManagedImagePath = managedImage;
        profile.OriginalImagePath = image;
        profile.IconStore = string.IsNullOrWhiteSpace(iconStore)
            ? System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "AppIconChanger", "Icons")
            : System.IO.Path.GetFullPath(iconStore);
        profile.PatchExe = patchExe;
        profile.PatchRuntimeAssets = patchRuntimeAssets;
        profile.ExperimentalAssets = experimentalAssets;
        profile.ScanDepth = NormalizeScanDepth(scanDepth);
        profile.RefreshCache = refreshCache;
        profile.LastBackupFolder = NormalizeOptionalPath(backupFolder);
        profile.CompatibilityLevel = rule.SupportLevel;
        profile.ReapplyScope = patchExe
            ? "exe-resource" + (patchRuntimeAssets ? " + runtime-assets" : string.Empty) + (string.IsNullOrWhiteSpace(profile.ShortcutPath) ? string.Empty : " + shortcut-icon") + " + refresh-cache"
            : rule.ReapplyScope;
        profile.LastAppliedUtc = UtcNow();
        profile.UpdatedUtc = profile.LastAppliedUtc;

        CaptureBaseline(profile, current);
        SaveProfile(profile, root);
        AppendManagedBackupMetadata(profile);
        return profile;
    }

    public static NativeManagedAppProfile[] ListProfiles()
    {
        return ListProfiles(null);
    }

    internal static NativeManagedAppProfile[] ListProfiles(string rootOverride)
    {
        string root = NormalizeRoot(rootOverride);
        if (!System.IO.Directory.Exists(root))
        {
            return new NativeManagedAppProfile[0];
        }

        System.Collections.Generic.List<NativeManagedAppProfile> profiles = new System.Collections.Generic.List<NativeManagedAppProfile>();
        foreach (string directory in System.IO.Directory.GetDirectories(root))
        {
            string profilePath = System.IO.Path.Combine(directory, ProfileFileName);
            if (!System.IO.File.Exists(profilePath))
            {
                continue;
            }
            try
            {
                NativeManagedAppProfile profile = ReadProfile(profilePath);
                if (profile != null && profile.SchemaVersion == 1 && IsSafeId(profile.Id) && PathsEqual(directory, GetProfileDirectory(root, profile.Id)))
                {
                    profile.StorageDirectory = directory;
                    if (profile.Assets == null)
                    {
                        profile.Assets = new System.Collections.Generic.List<NativeManagedAssetSnapshot>();
                    }
                    profiles.Add(profile);
                }
            }
            catch
            {
                // A corrupt profile is ignored; diagnostics reports the unreadable count separately.
            }
        }
        profiles.Sort(delegate(NativeManagedAppProfile a, NativeManagedAppProfile b)
        {
            return string.Compare(a.DisplayName, b.DisplayName, System.StringComparison.CurrentCultureIgnoreCase);
        });
        return profiles.ToArray();
    }

    public static NativeManagedAppProfile FindById(string id)
    {
        return FindById(id, null);
    }

    internal static NativeManagedAppProfile FindById(string id, string rootOverride)
    {
        if (!IsSafeId(id))
        {
            return null;
        }
        string root = NormalizeRoot(rootOverride);
        string path = System.IO.Path.Combine(GetProfileDirectory(root, id), ProfileFileName);
        if (!System.IO.File.Exists(path))
        {
            return null;
        }
        NativeManagedAppProfile profile = ReadProfile(path);
        profile.StorageDirectory = System.IO.Path.GetDirectoryName(path);
        if (profile.Assets == null)
        {
            profile.Assets = new System.Collections.Generic.List<NativeManagedAssetSnapshot>();
        }
        return profile;
    }

    public static void StopManaging(string id)
    {
        StopManaging(id, null);
    }

    internal static void StopManaging(string id, string rootOverride)
    {
        if (!IsSafeId(id))
        {
            throw new System.ArgumentException("Managed app profile id is invalid.");
        }
        string root = NormalizeRoot(rootOverride);
        string directory = GetProfileDirectory(root, id);
        EnsureChildPath(root, directory);
        if (System.IO.Directory.Exists(directory))
        {
            System.IO.Directory.Delete(directory, true);
        }
    }

    public static string BuildSummary()
    {
        NativeManagedAppProfile[] profiles = ListProfiles();
        System.Text.StringBuilder text = new System.Text.StringBuilder();
        text.AppendLine("Managed apps / 已管理应用: " + profiles.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        for (int i = 0; i < profiles.Length; i++)
        {
            NativeManagedAppProfile profile = profiles[i];
            text.AppendLine("- " + profile.DisplayName + " | " + profile.AppKind + " | " + profile.CompatibilityLevel + " | lastApplied=" + EmptyToNone(profile.LastAppliedUtc));
        }
        return text.ToString().TrimEnd();
    }

    internal static void CaptureBaseline(NativeManagedAppProfile profile, DetectionInfo detection)
    {
        profile.ResolvedExe = detection == null ? string.Empty : NormalizeOptionalPath(detection.ResolvedExe);
        profile.BaselineExeLength = 0;
        profile.BaselineExeLastWriteUtcTicks = 0;
        profile.BaselineExeSha256 = string.Empty;
        profile.BaselineExeVersion = string.Empty;
        profile.BaselineSignatureStatus = string.Empty;
        if (!string.IsNullOrWhiteSpace(profile.ResolvedExe) && System.IO.File.Exists(profile.ResolvedExe))
        {
            System.IO.FileInfo file = new System.IO.FileInfo(profile.ResolvedExe);
            profile.BaselineExeLength = file.Length;
            profile.BaselineExeLastWriteUtcTicks = file.LastWriteTimeUtc.Ticks;
            profile.BaselineExeSha256 = NativeDiagnosticsService.ComputeFileSha256(profile.ResolvedExe);
            try
            {
                profile.BaselineExeVersion = System.Diagnostics.FileVersionInfo.GetVersionInfo(profile.ResolvedExe).FileVersion ?? string.Empty;
            }
            catch
            {
            }
            profile.BaselineSignatureStatus = NativeAuthenticodeService.Probe(profile.ResolvedExe).Status;
        }

        profile.BaselineShortcutIconLocation = string.Empty;
        if (!string.IsNullOrWhiteSpace(profile.ShortcutPath) && System.IO.File.Exists(profile.ShortcutPath))
        {
            profile.BaselineShortcutIconLocation = NativeShortcutService.ReadShortcutIconLocationValue(profile.ShortcutPath);
        }

        profile.Assets = CaptureAssets(profile, detection);
    }

    internal static void SaveProfile(NativeManagedAppProfile profile, string rootOverride)
    {
        if (profile == null || !IsSafeId(profile.Id))
        {
            throw new System.ArgumentException("Managed app profile is invalid.");
        }
        string root = NormalizeRoot(rootOverride);
        string directory = GetProfileDirectory(root, profile.Id);
        EnsureChildPath(root, directory);
        System.IO.Directory.CreateDirectory(directory);
        profile.StorageDirectory = directory;
        string target = System.IO.Path.Combine(directory, ProfileFileName);
        string temporary = target + ".tmp-" + System.Guid.NewGuid().ToString("N");
        string backup = target + ".bak";
        try
        {
            using (System.IO.FileStream stream = new System.IO.FileStream(temporary, System.IO.FileMode.CreateNew, System.IO.FileAccess.Write, System.IO.FileShare.None))
            {
                System.Runtime.Serialization.Json.DataContractJsonSerializer serializer =
                    new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(NativeManagedAppProfile));
                serializer.WriteObject(stream, profile);
                stream.Flush(true);
            }
            if (System.IO.File.Exists(target))
            {
                try
                {
                    System.IO.File.Replace(temporary, target, backup, true);
                }
                catch
                {
                    System.IO.File.Copy(target, backup, true);
                    System.IO.File.Copy(temporary, target, true);
                    System.IO.File.Delete(temporary);
                }
            }
            else
            {
                System.IO.File.Move(temporary, target);
            }
        }
        finally
        {
            TryDeleteFile(temporary);
        }
    }

    public static void SelfTest()
    {
        NativeCompatibilityCatalog.SelfTest();
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AppIconChanger managed profile test " + System.Guid.NewGuid().ToString("N"));
        string fixture = System.IO.Path.Combine(root, "fixture");
        string store = System.IO.Path.Combine(root, "profiles");
        System.IO.Directory.CreateDirectory(fixture);
        try
        {
            string exe = System.IO.Path.Combine(fixture, "Managed Demo.exe");
            string source = System.IO.Path.Combine(fixture, "source image.png");
            System.IO.File.Copy(System.Windows.Forms.Application.ExecutablePath, exe, true);
            System.IO.File.WriteAllBytes(source, System.Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVQIHWP4z8DwHwAFgAI/ScL4WQAAAABJRU5ErkJggg=="));
            DetectionInfo detection;
            string report;
            if (!NativeAppDetectionService.TryDetect(exe, "Off", out detection, out report))
            {
                throw new System.InvalidOperationException("Managed profile self-test target was not detected.");
            }
            NativeManagedAppProfile profile = RecordSuccessfulApply(exe, source, System.IO.Path.Combine(root, "icons"), true, false, false, "Off", true, string.Empty, detection, store);
            if (ListProfiles(store).Length != 1 || !System.IO.File.Exists(profile.ManagedImagePath) || string.IsNullOrWhiteSpace(profile.BaselineExeSha256))
            {
                throw new System.InvalidOperationException("Managed profile self-test did not persist a complete profile.");
            }
            NativeManagedAppProfile loaded = FindById(profile.Id, store);
            if (loaded == null || !PathsEqual(loaded.InputPath, exe))
            {
                throw new System.InvalidOperationException("Managed profile self-test could not reload its profile.");
            }
            StopManaging(profile.Id, store);
            if (ListProfiles(store).Length != 0 || System.IO.Directory.Exists(profile.StorageDirectory))
            {
                throw new System.InvalidOperationException("Managed profile self-test did not remove only the selected profile.");
            }
        }
        finally
        {
            TryDeleteDirectory(root);
        }
    }

    private static System.Collections.Generic.List<NativeManagedAssetSnapshot> CaptureAssets(NativeManagedAppProfile profile, DetectionInfo detection)
    {
        System.Collections.Generic.List<string> paths = new System.Collections.Generic.List<string>();
        NativePwaInfo pwa;
        if ((string.Equals(profile.AppKind, "chrome-pwa", System.StringComparison.OrdinalIgnoreCase) ||
             string.Equals(profile.AppKind, "edge-pwa", System.StringComparison.OrdinalIgnoreCase)) &&
            NativePwaService.TryResolve(profile.InputPath, out pwa))
        {
            AddUniquePath(paths, pwa.IconPath);
            AddUniquePath(paths, pwa.Md5Path);
            AddUniquePath(paths, pwa.InternalShortcutPath);
        }

        if (profile.PatchRuntimeAssets && !string.IsNullOrWhiteSpace(profile.ResolvedExe) && System.IO.File.Exists(profile.ResolvedExe))
        {
            string[] runtime = NativeExeIconService.ListRuntimeAssetPaths(profile.ResolvedExe, profile.ScanDepth);
            for (int i = 0; i < runtime.Length; i++)
            {
                AddUniquePath(paths, runtime[i]);
            }
        }

        if (string.Equals(profile.AppKind, "squirrel", System.StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(profile.ResolvedExe))
        {
            string exeDirectory = System.IO.Path.GetDirectoryName(profile.ResolvedExe);
            System.IO.DirectoryInfo appDirectory = string.IsNullOrWhiteSpace(exeDirectory) ? null : new System.IO.DirectoryInfo(exeDirectory);
            if (appDirectory != null && appDirectory.Parent != null)
            {
                AddUniquePath(paths, System.IO.Path.Combine(appDirectory.Parent.FullName, "app.ico"));
            }
        }

        System.Collections.Generic.List<NativeManagedAssetSnapshot> snapshots = new System.Collections.Generic.List<NativeManagedAssetSnapshot>();
        for (int i = 0; i < paths.Count; i++)
        {
            if (!System.IO.File.Exists(paths[i]))
            {
                continue;
            }
            System.IO.FileInfo file = new System.IO.FileInfo(paths[i]);
            NativeManagedAssetSnapshot snapshot = new NativeManagedAssetSnapshot();
            snapshot.Path = file.FullName;
            snapshot.Length = file.Length;
            snapshot.LastWriteUtcTicks = file.LastWriteTimeUtc.Ticks;
            snapshot.Sha256 = NativeDiagnosticsService.ComputeFileSha256(file.FullName);
            snapshots.Add(snapshot);
        }
        return snapshots;
    }

    private static NativeManagedAppProfile FindByInputPath(string root, string inputPath)
    {
        NativeManagedAppProfile[] profiles = ListProfiles(root);
        for (int i = 0; i < profiles.Length; i++)
        {
            if (PathsEqual(profiles[i].InputPath, inputPath))
            {
                return profiles[i];
            }
        }
        return null;
    }

    private static NativeManagedAppProfile ReadProfile(string path)
    {
        using (System.IO.FileStream stream = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.Read))
        {
            System.Runtime.Serialization.Json.DataContractJsonSerializer serializer =
                new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(NativeManagedAppProfile));
            return serializer.ReadObject(stream) as NativeManagedAppProfile;
        }
    }

    private static void AppendManagedBackupMetadata(NativeManagedAppProfile profile)
    {
        if (profile == null || string.IsNullOrWhiteSpace(profile.LastBackupFolder) || !System.IO.Directory.Exists(profile.LastBackupFolder))
        {
            return;
        }
        string infoPath = System.IO.Path.Combine(profile.LastBackupFolder, "backup-info.txt");
        if (!System.IO.File.Exists(infoPath))
        {
            return;
        }
        try
        {
            string text = System.IO.File.ReadAllText(infoPath, System.Text.Encoding.UTF8);
            if (text.IndexOf("Managed profile ID:", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return;
            }
            System.Text.StringBuilder metadata = new System.Text.StringBuilder();
            if (!text.EndsWith("\r\n", System.StringComparison.Ordinal)) metadata.AppendLine();
            metadata.AppendLine("Managed profile ID: " + profile.Id);
            metadata.AppendLine("Managed reapply: enabled");
            metadata.AppendLine("Compatibility level: " + profile.CompatibilityLevel);
            metadata.AppendLine("Reapply scope: " + profile.ReapplyScope);
            System.IO.File.AppendAllText(infoPath, metadata.ToString(), new System.Text.UTF8Encoding(false));
        }
        catch
        {
            // The profile remains valid when a protected backup directory cannot be annotated.
        }
    }

    private static string CopyManagedImage(string source, string profileDirectory)
    {
        string extension = System.IO.Path.GetExtension(source);
        if (string.IsNullOrWhiteSpace(extension) || extension.Length > 12)
        {
            extension = ".img";
        }
        string destination = System.IO.Path.Combine(profileDirectory, "source-image" + extension.ToLowerInvariant());
        if (!PathsEqual(source, destination))
        {
            string temporary = destination + ".tmp-" + System.Guid.NewGuid().ToString("N");
            try
            {
                System.IO.File.Copy(source, temporary, true);
                System.IO.File.Copy(temporary, destination, true);
            }
            finally
            {
                TryDeleteFile(temporary);
            }
        }
        foreach (string old in System.IO.Directory.GetFiles(profileDirectory, "source-image.*"))
        {
            if (!PathsEqual(old, destination))
            {
                TryDeleteFile(old);
            }
        }
        return destination;
    }

    private static string GetDisplayName(string input)
    {
        string name = System.IO.Path.GetFileNameWithoutExtension(input);
        return string.IsNullOrWhiteSpace(name) ? input : name;
    }

    private static string GetProfileDirectory(string root, string id)
    {
        if (!IsSafeId(id))
        {
            throw new System.ArgumentException("Managed app profile id is invalid.");
        }
        string directory = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, id));
        EnsureChildPath(root, directory);
        return directory;
    }

    private static string NormalizeRoot(string rootOverride)
    {
        string root = string.IsNullOrWhiteSpace(rootOverride) ? GetDefaultRoot() : rootOverride;
        return System.IO.Path.GetFullPath(root.Trim().Trim('"'));
    }

    private static string NormalizeScanDepth(string value)
    {
        string depth = (value ?? string.Empty).Trim();
        if (depth.Equals("Shallow", System.StringComparison.OrdinalIgnoreCase)) return "Shallow";
        if (depth.Equals("Medium", System.StringComparison.OrdinalIgnoreCase)) return "Medium";
        if (depth.Equals("Deep", System.StringComparison.OrdinalIgnoreCase)) return "Deep";
        return "Off";
    }

    private static string NormalizeOptionalPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        try { return System.IO.Path.GetFullPath(path.Trim().Trim('"')); }
        catch { return path.Trim().Trim('"'); }
    }

    private static string RequireExistingTarget(string path)
    {
        string full = RequireExistingFile(path, "Managed target does not exist.");
        string extension = System.IO.Path.GetExtension(full);
        if (!extension.Equals(".lnk", System.StringComparison.OrdinalIgnoreCase) && !extension.Equals(".exe", System.StringComparison.OrdinalIgnoreCase))
        {
            throw new System.InvalidOperationException("Managed target must be a .lnk or .exe file.");
        }
        return full;
    }

    private static string RequireExistingFile(string path, string message)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new System.ArgumentException(message);
        string full = System.IO.Path.GetFullPath(path.Trim().Trim('"'));
        if (!System.IO.File.Exists(full)) throw new System.IO.FileNotFoundException(message, full);
        return full;
    }

    private static void AddUniquePath(System.Collections.Generic.List<string> paths, string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        string full;
        try { full = System.IO.Path.GetFullPath(path); }
        catch { return; }
        for (int i = 0; i < paths.Count; i++)
        {
            if (PathsEqual(paths[i], full)) return;
        }
        paths.Add(full);
    }

    internal static bool PathsEqual(string left, string right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right)) return false;
        try
        {
            return string.Equals(System.IO.Path.GetFullPath(left).TrimEnd('\\'), System.IO.Path.GetFullPath(right).TrimEnd('\\'), System.StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsSafeId(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length != 32) return false;
        System.Guid parsed;
        return System.Guid.TryParseExact(id, "N", out parsed);
    }

    private static void EnsureChildPath(string root, string child)
    {
        string rootPrefix = System.IO.Path.GetFullPath(root).TrimEnd('\\') + "\\";
        string fullChild = System.IO.Path.GetFullPath(child);
        if (!fullChild.StartsWith(rootPrefix, System.StringComparison.OrdinalIgnoreCase))
        {
            throw new System.InvalidOperationException("Managed profile path escaped its data root.");
        }
    }

    private static string UtcNow()
    {
        return System.DateTime.UtcNow.ToString("o", System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string EmptyToNone(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? "<none>" : value;
    }

    private static void TryDeleteFile(string path)
    {
        try { if (!string.IsNullOrWhiteSpace(path) && System.IO.File.Exists(path)) System.IO.File.Delete(path); }
        catch { }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (!string.IsNullOrWhiteSpace(path) && System.IO.Directory.Exists(path)) System.IO.Directory.Delete(path, true); }
        catch { }
    }
}
