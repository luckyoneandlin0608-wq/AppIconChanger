internal sealed class NativeShortcutData
{
    public string TargetPath = string.Empty;
    public string Arguments = string.Empty;
    public string WorkingDirectory = string.Empty;
    public string IconLocation = string.Empty;
}

internal static class NativeAppDetectionService
{
    private static readonly string[] SystemHostNames = new string[]
    {
        "cmd.exe", "powershell.exe", "pwsh.exe", "wsl.exe", "wslhost.exe",
        "explorer.exe", "rundll32.exe", "conhost.exe", "wt.exe", "windowsterminal.exe"
    };

    public static bool TryDetect(string inputPath, string experimentalDepth, out DetectionInfo info, out string report)
    {
        info = null;
        report = string.Empty;
        try
        {
            string path = NormalizeExistingFile(inputPath);
            string extension = System.IO.Path.GetExtension(path).ToLowerInvariant();
            if (extension != ".lnk" && extension != ".exe")
            {
                return false;
            }

            NativeShortcutData shortcut = null;
            string resolvedExe = path;
            string executionKind = extension == ".lnk" ? "standard-lnk" : "standard-exe";
            string displayKind = executionKind;
            string reason = extension == ".lnk" ? "native shortcut target" : "native direct EXE";
            string backupRoot = string.Empty;
            string evidence = string.Empty;

            if (extension == ".lnk")
            {
                shortcut = ReadShortcut(path);
                string target = ExpandPath(shortcut.TargetPath);
                string targetName = GetSafeFileName(target);
                evidence = "Target=" + EmptyToNone(target) + "; Arguments=" + EmptyToNone(shortcut.Arguments) + "; IconLocation=" + EmptyToNone(shortcut.IconLocation);

                string browserKind;
                string pwaBackupRoot;
                if (TryResolvePwa(shortcut, out browserKind, out pwaBackupRoot))
                {
                    displayKind = browserKind;
                    executionKind = "chrome-pwa";
                    resolvedExe = target;
                    backupRoot = pwaBackupRoot;
                    reason = "browser proxy shortcut with --app-id and _crx_ icon source";
                }
                else
                {
                    string squirrelExe;
                    string squirrelRoot;
                    if (TryResolveSquirrel(shortcut, out squirrelExe, out squirrelRoot))
                    {
                        displayKind = "squirrel";
                        executionKind = "squirrel";
                        resolvedExe = squirrelExe;
                        backupRoot = System.IO.Path.Combine(squirrelRoot, "AppIconChanger_Backups");
                        reason = "Update.exe shortcut with --processStart and app-* executable";
                    }
                    else if (TryResolveMsixShortcut(shortcut))
                    {
                        displayKind = "msix-uwp";
                        executionKind = "msix-uwp";
                        resolvedExe = target;
                        backupRoot = GetLocalBackupRoot("MsixUwp", System.IO.Path.GetFileNameWithoutExtension(path));
                        reason = "shortcut launches a Store/MSIX app through shell:AppsFolder";
                    }
                    else if (IsSystemLauncherTarget(target))
                    {
                        displayKind = string.Equals(targetName, "wsl.exe", System.StringComparison.OrdinalIgnoreCase) &&
                            shortcut.Arguments.IndexOf("ollama", System.StringComparison.OrdinalIgnoreCase) >= 0
                            ? "wsl-ollama"
                            : "system-launcher";
                        executionKind = "system-launcher";
                        resolvedExe = target;
                        backupRoot = GetLocalBackupRoot("SystemLaunchers", System.IO.Path.GetFileNameWithoutExtension(path));
                        reason = "shortcut uses a shared Windows system host";
                    }
                    else if (!string.IsNullOrWhiteSpace(target) && System.IO.File.Exists(target) &&
                        string.Equals(System.IO.Path.GetExtension(target), ".exe", System.StringComparison.OrdinalIgnoreCase))
                    {
                        resolvedExe = ResolveNestedAppExe(target);
                    }
                    else if (!string.IsNullOrWhiteSpace(target) &&
                        string.Equals(System.IO.Path.GetExtension(target), ".exe", System.StringComparison.OrdinalIgnoreCase))
                    {
                        displayKind = "broken-lnk";
                        executionKind = "broken-lnk";
                        resolvedExe = target;
                        backupRoot = GetLocalBackupRoot("BrokenShortcuts", System.IO.Path.GetFileNameWithoutExtension(path));
                        reason = "shortcut target does not exist";
                        string relocatedCandidate = FindUniqueRelocatedExeCandidate(target, shortcut.WorkingDirectory);
                        if (!string.IsNullOrWhiteSpace(relocatedCandidate))
                        {
                            reason += "; unique relocated candidate found: " + relocatedCandidate;
                        }
                    }
                    else
                    {
                        return false;
                    }
                }
            }
            else if (IsProtectedSystemExe(path))
            {
                displayKind = "protected-system-exe";
                executionKind = "protected-system-exe";
                backupRoot = GetLocalBackupRoot("ProtectedSystemExe", System.IO.Path.GetFileNameWithoutExtension(path));
                reason = "direct EXE is under a protected Windows location";
            }

            if (string.IsNullOrWhiteSpace(backupRoot) && extension == ".lnk" && executionKind == "standard-lnk")
            {
                backupRoot = GetLocalBackupRoot("Shortcuts", System.IO.Path.GetFileNameWithoutExtension(path));
            }
            else if (string.IsNullOrWhiteSpace(backupRoot) && !string.IsNullOrWhiteSpace(resolvedExe))
            {
                string directory = System.IO.Path.GetDirectoryName(resolvedExe);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    backupRoot = System.IO.Path.Combine(directory, "AppIconChanger_Backups");
                }
            }

            if (displayKind == "standard-lnk" || displayKind == "standard-exe")
            {
                string assetKind = DetectAssetKind(resolvedExe, experimentalDepth);
                if (!string.IsNullOrWhiteSpace(assetKind))
                {
                    displayKind = assetKind;
                    reason += "; native icon asset whitelist matched";
                }
            }

            info = BuildProfile(displayKind, executionKind, resolvedExe, reason, backupRoot, extension == ".lnk");
            NativeAuthenticodeService.ApplyToDetection(info);
            report = BuildReport(path, info, evidence);
            return true;
        }
        catch
        {
            info = null;
            report = string.Empty;
            return false;
        }
    }

    private static DetectionInfo BuildProfile(string appKind, string executionKind, string resolvedExe, string reason, string backupRoot, bool hasShortcut)
    {
        DetectionInfo info = new DetectionInfo();
        info.AppKind = appKind;
        info.ExecutionKind = executionKind;
        info.Confidence = appKind == "generic-assets" || appKind == "flutter" ? "medium" : "high";
        info.RiskLevel = "normal";
        info.ResolvedExe = resolvedExe ?? string.Empty;
        info.Reason = reason ?? string.Empty;
        info.BackupRoot = backupRoot ?? string.Empty;

        if (appKind == "standard-lnk")
        {
            info.RiskLevel = "safe";
            info.RecommendedActions = "shortcut-icon, refresh-cache";
        }
        else if (appKind == "standard-exe")
        {
            info.RecommendedActions = "exe-resource, refresh-cache";
        }
        else if (appKind == "flutter" || appKind == "generic-assets")
        {
            info.RecommendedActions = (hasShortcut ? "shortcut-icon, " : string.Empty) + "exe-resource, runtime-assets, refresh-cache";
        }
        else if (appKind == "squirrel")
        {
            info.RecommendedActions = "exe-resource, shortcut-icon-source, runtime-assets, refresh-cache";
        }
        else if (appKind == "chrome-pwa" || appKind == "edge-pwa")
        {
            info.RecommendedActions = "pwa-icon-source, shortcut-icon, refresh-cache";
            info.DisabledActions = "host-exe-resource, runtime-assets, generic-named-assets, msix-visual-assets";
        }
        else if (appKind == "system-launcher" || appKind == "wsl-ollama")
        {
            info.RiskLevel = "safe";
            info.RecommendedActions = "shortcut-icon, refresh-cache";
            info.DisabledActions = "exe-resource, runtime-assets, system-exe-write";
        }
        else if (appKind == "protected-system-exe")
        {
            info.RiskLevel = "blocked";
            info.DisabledActions = "exe-resource, runtime-assets, system-exe-write";
        }
        else if (appKind == "broken-lnk")
        {
            info.RiskLevel = "blocked";
            info.RecommendedActions = "repair-shortcut-target";
            info.DisabledActions = "target-repair-required, exe-resource, runtime-assets";
        }
        else if (appKind == "msix-uwp")
        {
            info.RiskLevel = "blocked";
            info.DisabledActions = "shortcut-icon, exe-resource, runtime-assets, msix-visual-assets, system-exe-write";
        }
        PopulateMechanismDetails(info);
        return info;
    }

    internal static DetectionInfo CreateMechanismProfile(string appKind, string riskLevel)
    {
        DetectionInfo info = new DetectionInfo();
        info.AppKind = appKind ?? string.Empty;
        info.RiskLevel = riskLevel ?? string.Empty;
        PopulateMechanismDetails(info);
        return info;
    }

    private static void PopulateMechanismDetails(DetectionInfo info)
    {
        string appKind = info == null ? string.Empty : (info.AppKind ?? string.Empty).ToLowerInvariant();
        if (info == null) return;

        if (appKind == "standard-lnk")
        {
            info.MechanismRule = "standard-lnk: Windows shortcut IconLocation points to an external ICO file";
            info.MechanismStableStrategy = "shortcut-icon + refresh-cache";
            info.MechanismDisabledReason = "<none>";
            info.MechanismRollback = "shortcut-only backup restores the .lnk; target EXE is untouched";
            info.MechanismUpdateRisk = "low; launchers that rewrite shortcuts may reset IconLocation";
        }
        else if (appKind == "standard-exe")
        {
            info.MechanismRule = "standard-exe: direct EXE with a standard Windows group icon resource";
            info.MechanismStableStrategy = "exe-resource + refresh-cache";
            info.MechanismDisabledReason = "<none>";
            info.MechanismRollback = "native EXE backup restores the executable resource";
            info.MechanismUpdateRisk = "medium; EXE patching can invalidate signatures and app updates can overwrite it";
        }
        else if (appKind == "flutter")
        {
            info.MechanismRule = "flutter: EXE plus data\\flutter_assets\\assets\\images\\icon* runtime assets";
            info.MechanismStableStrategy = "exe-resource + runtime-assets + refresh-cache";
            info.MechanismDisabledReason = "<none>";
            info.MechanismRollback = "native EXE backup restores EXE, shortcut and runtime icon assets";
            info.MechanismUpdateRisk = "medium; Flutter app updates may replace bundled assets";
        }
        else if (appKind == "generic-assets")
        {
            info.MechanismRule = "generic-assets: EXE with whitelisted app/icon/logo/tray/window asset names";
            info.MechanismStableStrategy = "exe-resource + named-runtime-assets + refresh-cache";
            info.MechanismDisabledReason = "generic asset scanning is limited to icon-like names to avoid business images";
            info.MechanismRollback = "native EXE backup restores EXE, shortcut and whitelisted runtime assets";
            info.MechanismUpdateRisk = "medium-high; generic assets are app-specific and can be overwritten by updates";
        }
        else if (appKind == "squirrel")
        {
            info.MechanismRule = "squirrel: Update.exe shortcut with --processStart resolved to the real app-* EXE";
            info.MechanismStableStrategy = "patch app-* EXE + sync root app.ico + shortcut + refresh-cache";
            info.MechanismDisabledReason = "Update.exe is an updater host and must not be patched as the app icon";
            info.MechanismRollback = "squirrel typed backup restores app-* EXE, shortcut and root icon source";
            info.MechanismUpdateRisk = "high; Squirrel updates can create a new app-* folder and overwrite icon changes";
        }
        else if (appKind == "chrome-pwa" || appKind == "edge-pwa")
        {
            info.MechanismRule = "pwa: browser proxy shortcut with --app-id and _crx_ icon source";
            info.MechanismStableStrategy = "pwa-icon-source + md5 + shortcut-icon + refresh-cache";
            info.MechanismDisabledReason = "browser host EXE is shared by many apps and is never patched";
            info.MechanismRollback = "PWA backup restores icon source, .md5, desktop shortcut and internal shortcut";
            info.MechanismUpdateRisk = "medium; browser or web app refresh may regenerate PWA assets";
        }
        else if (appKind == "system-launcher" || appKind == "wsl-ollama")
        {
            info.MechanismRule = "system-launcher: shortcut target is a shared Windows host such as wsl.exe/cmd.exe";
            info.MechanismStableStrategy = "shortcut-icon + refresh-cache only";
            info.MechanismDisabledReason = "shared Windows host EXE and runtime assets are protected and must not be modified";
            info.MechanismRollback = "shortcut-only backup; legacy system EXE backups are migrated without copying EXE files";
            info.MechanismUpdateRisk = "medium; the launched app or Windows host may rewrite the shortcut or taskbar identity";
        }
        else if (appKind == "protected-system-exe")
        {
            info.MechanismRule = "protected-system-exe: direct target is under Windows or WindowsApps";
            info.MechanismStableStrategy = "diagnostics-only; select a shortcut when only the shortcut icon should change";
            info.MechanismDisabledReason = "system EXE writes are blocked to avoid modifying Windows protected files";
            info.MechanismRollback = "no EXE rollback is attempted; shortcut-only backups can be restored separately";
            info.MechanismUpdateRisk = "blocked; Windows protection, package integrity or system updates control this file";
        }
        else if (appKind == "broken-lnk")
        {
            info.MechanismRule = "broken-lnk: the shortcut exists but its target EXE is missing";
            info.MechanismStableStrategy = "repair or recreate the shortcut target before changing its icon";
            info.MechanismDisabledReason = "EXE and runtime-asset changes are blocked because the recorded target does not exist";
            info.MechanismRollback = "no files are modified; existing typed shortcut backups remain available";
            info.MechanismUpdateRisk = "blocked until the shortcut target is repaired and detected again";
        }
        else if (appKind == "msix-uwp")
        {
            info.MechanismRule = "msix-uwp: shortcut launches a packaged app through shell:AppsFolder";
            info.MechanismStableStrategy = "diagnostics-only by default; MSIX visual assets are experimental and require separate confirmation";
            info.MechanismDisabledReason = "packaged app visual assets are controlled by package integrity, permissions and app updates";
            info.MechanismRollback = "no EXE rollback is attempted; only typed shortcut-only backups may be restored if explicitly created";
            info.MechanismUpdateRisk = "high; Store/MSIX updates can regenerate visual assets and Windows may ignore shortcut icons";
        }
        else
        {
            info.MechanismRule = "unsupported: no stable Windows icon mechanism was identified";
            info.MechanismStableStrategy = "diagnostics-only or shortcut-icon when a .lnk is selected";
            info.MechanismDisabledReason = "unknown targets are not patched as EXE by default";
            info.MechanismRollback = "only restore typed backups that match the detected mechanism";
            info.MechanismUpdateRisk = "unknown";
        }
    }

    private static string BuildReport(string inputPath, DetectionInfo info, string evidence)
    {
        System.Text.StringBuilder text = new System.Text.StringBuilder();
        text.AppendLine("AppIconChanger Native Detection / 原生识别");
        text.AppendLine("============================================");
        text.AppendLine("Input: " + inputPath);
        text.AppendLine("Resolved EXE: " + EmptyToNone(info.ResolvedExe));
        text.AppendLine("Detection reason: " + EmptyToNone(info.Reason));
        text.AppendLine("AppKind: " + info.AppKind);
        text.AppendLine("ExecutionKind: " + info.ExecutionKind);
        text.AppendLine("Confidence: " + info.Confidence);
        text.AppendLine("RiskLevel: " + info.RiskLevel);
        text.AppendLine("OperationRisk: " + EmptyToNone(info.OperationRisk));
        text.AppendLine("SignatureStatus: " + EmptyToNone(info.SignatureStatus));
        text.AppendLine("SignerSubject: " + EmptyToNone(info.SignerSubject));
        text.AppendLine("SignatureStatusCode: " + EmptyToNone(info.SignatureStatusCode));
        text.AppendLine("ExpectedSignatureImpact: " + EmptyToNone(info.ExpectedSignatureImpact));
        text.AppendLine("RecommendedActions: " + EmptyToNone(info.RecommendedActions));
        text.AppendLine("DisabledActions: " + EmptyToNone(info.DisabledActions));
        text.AppendLine("MechanismRule: " + EmptyToNone(info.MechanismRule));
        text.AppendLine("MechanismStableStrategy: " + EmptyToNone(info.MechanismStableStrategy));
        text.AppendLine("MechanismDisabledReason: " + EmptyToNone(info.MechanismDisabledReason));
        text.AppendLine("MechanismRollback: " + EmptyToNone(info.MechanismRollback));
        text.AppendLine("MechanismUpdateRisk: " + EmptyToNone(info.MechanismUpdateRisk));
        text.AppendLine("Backup root: " + EmptyToNone(info.BackupRoot));
        text.AppendLine("Evidence: " + EmptyToNone(evidence));
        text.AppendLine("Backend: native-csharp");
        return text.ToString().Trim();
    }

    private static NativeShortcutData ReadShortcut(string shortcutPath)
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
            NativeShortcutData data = new NativeShortcutData();
            data.TargetPath = shortcutType.InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, shortcut, null) as string ?? string.Empty;
            data.Arguments = shortcutType.InvokeMember("Arguments", System.Reflection.BindingFlags.GetProperty, null, shortcut, null) as string ?? string.Empty;
            data.WorkingDirectory = shortcutType.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.GetProperty, null, shortcut, null) as string ?? string.Empty;
            data.IconLocation = shortcutType.InvokeMember("IconLocation", System.Reflection.BindingFlags.GetProperty, null, shortcut, null) as string ?? string.Empty;
            return data;
        }
        finally
        {
            ReleaseComObject(shortcut);
            ReleaseComObject(shell);
        }
    }

    private static bool TryResolvePwa(NativeShortcutData shortcut, out string appKind, out string backupRoot)
    {
        appKind = string.Empty;
        backupRoot = string.Empty;
        string target = ExpandPath(shortcut.TargetPath);
        string targetName = System.IO.Path.GetFileName(target);
        bool chrome = string.Equals(targetName, "chrome_proxy.exe", System.StringComparison.OrdinalIgnoreCase);
        bool edge = string.Equals(targetName, "msedge_proxy.exe", System.StringComparison.OrdinalIgnoreCase);
        if (!chrome && !edge)
        {
            return false;
        }

        string appId = ExtractSwitchValue(shortcut.Arguments, "--app-id");
        if (string.IsNullOrWhiteSpace(appId))
        {
            return false;
        }
        string iconPath = GetIconPathFromLocation(shortcut.IconLocation);
        if (string.IsNullOrWhiteSpace(iconPath) || !System.IO.File.Exists(iconPath))
        {
            return false;
        }
        string iconDirectory = System.IO.Path.GetDirectoryName(iconPath);
        if (!string.Equals(System.IO.Path.GetFileName(iconDirectory), "_crx_" + appId, System.StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        appKind = edge ? "edge-pwa" : "chrome-pwa";
        backupRoot = System.IO.Path.Combine(iconDirectory, "AppIconChanger_Backups");
        return true;
    }

    private static bool TryResolveSquirrel(NativeShortcutData shortcut, out string resolvedExe, out string rootDirectory)
    {
        resolvedExe = string.Empty;
        rootDirectory = string.Empty;
        string target = ExpandPath(shortcut.TargetPath);
        if (!string.Equals(System.IO.Path.GetFileName(target), "Update.exe", System.StringComparison.OrdinalIgnoreCase) || !System.IO.File.Exists(target))
        {
            return false;
        }
        string processName = ExtractSwitchValue(shortcut.Arguments, "--processStart");
        if (string.IsNullOrWhiteSpace(processName) || !string.Equals(System.IO.Path.GetExtension(processName), ".exe", System.StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        rootDirectory = System.IO.Path.GetDirectoryName(target);
        try
        {
            System.IO.DirectoryInfo[] appFolders = new System.IO.DirectoryInfo(rootDirectory).GetDirectories("app-*");
            System.Array.Sort(appFolders, delegate(System.IO.DirectoryInfo a, System.IO.DirectoryInfo b)
            {
                return string.Compare(b.Name, a.Name, System.StringComparison.OrdinalIgnoreCase);
            });
            foreach (System.IO.DirectoryInfo folder in appFolders)
            {
                string candidate = System.IO.Path.Combine(folder.FullName, processName);
                if (System.IO.File.Exists(candidate))
                {
                    resolvedExe = System.IO.Path.GetFullPath(candidate);
                    return true;
                }
            }
        }
        catch
        {
        }

        string workingDirectory = ExpandPath(shortcut.WorkingDirectory);
        if (!string.IsNullOrWhiteSpace(workingDirectory))
        {
            string candidate = System.IO.Path.Combine(workingDirectory, processName);
            if (System.IO.File.Exists(candidate))
            {
                resolvedExe = System.IO.Path.GetFullPath(candidate);
                return true;
            }
        }
        return false;
    }

    private static bool TryResolveMsixShortcut(NativeShortcutData shortcut)
    {
        string target = ExpandPath(shortcut.TargetPath);
        string arguments = shortcut.Arguments ?? string.Empty;
        string targetName = GetSafeFileName(target);
        bool explorerHost = string.Equals(targetName, "explorer.exe", System.StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith("shell:AppsFolder", System.StringComparison.OrdinalIgnoreCase);
        if (!explorerHost)
        {
            return false;
        }
        return ContainsAppsFolderLaunch(target) || ContainsAppsFolderLaunch(arguments);
    }

    private static bool ContainsAppsFolderLaunch(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }
        return value.IndexOf("shell:AppsFolder", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            value.IndexOf("shell:Appsfolder", System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string ExtractSwitchValue(string arguments, string switchName)
    {
        if (string.IsNullOrWhiteSpace(arguments))
        {
            return string.Empty;
        }
        int index = arguments.IndexOf(switchName, System.StringComparison.OrdinalIgnoreCase);
        if (index < 0)
        {
            return string.Empty;
        }
        int position = index + switchName.Length;
        while (position < arguments.Length && (char.IsWhiteSpace(arguments[position]) || arguments[position] == '='))
        {
            position++;
        }
        if (position >= arguments.Length)
        {
            return string.Empty;
        }
        if (arguments[position] == '"')
        {
            int endQuote = arguments.IndexOf('"', position + 1);
            return endQuote > position ? arguments.Substring(position + 1, endQuote - position - 1) : string.Empty;
        }
        int end = position;
        while (end < arguments.Length && !char.IsWhiteSpace(arguments[end]))
        {
            end++;
        }
        return arguments.Substring(position, end - position);
    }

    private static string GetIconPathFromLocation(string iconLocation)
    {
        if (string.IsNullOrWhiteSpace(iconLocation))
        {
            return string.Empty;
        }
        string value = iconLocation.Trim();
        int comma = value.LastIndexOf(',');
        if (comma > 0)
        {
            int index;
            if (int.TryParse(value.Substring(comma + 1).Trim(), out index))
            {
                value = value.Substring(0, comma);
            }
        }
        return ExpandPath(value.Trim().Trim('"'));
    }

    private static string DetectAssetKind(string exePath, string experimentalDepth)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !System.IO.File.Exists(exePath))
        {
            return string.Empty;
        }
        string exeDirectory = System.IO.Path.GetDirectoryName(exePath);
        string flutterDirectory = System.IO.Path.Combine(exeDirectory, "data", "flutter_assets", "assets", "images");
        if (DirectoryHasNamedIcon(flutterDirectory, false, 256))
        {
            return "flutter";
        }
        if (DirectoryHasNamedIcon(exeDirectory, false, 256))
        {
            return "generic-assets";
        }

        string depth = string.IsNullOrWhiteSpace(experimentalDepth) ? "Off" : experimentalDepth;
        if (string.Equals(depth, "Off", System.StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }
        string[] commonDirectories = new string[] { "resources", "assets", "public", "images", "img", "static" };
        foreach (string name in commonDirectories)
        {
            string directory = System.IO.Path.Combine(exeDirectory, name);
            bool recursive = string.Equals(depth, "Deep", System.StringComparison.OrdinalIgnoreCase);
            if (DirectoryHasNamedIcon(directory, recursive, 1000))
            {
                return "generic-assets";
            }
        }
        return string.Empty;
    }

    private static bool DirectoryHasNamedIcon(string directory, bool recursive, int limit)
    {
        if (string.IsNullOrWhiteSpace(directory) || !System.IO.Directory.Exists(directory))
        {
            return false;
        }
        try
        {
            System.IO.SearchOption option = recursive ? System.IO.SearchOption.AllDirectories : System.IO.SearchOption.TopDirectoryOnly;
            int visited = 0;
            foreach (string file in System.IO.Directory.EnumerateFiles(directory, "*", option))
            {
                visited++;
                if (visited > limit)
                {
                    return false;
                }
                if (IsNamedIconAsset(file))
                {
                    return true;
                }
            }
        }
        catch
        {
        }
        return false;
    }

    private static bool IsNamedIconAsset(string path)
    {
        string extension = System.IO.Path.GetExtension(path).ToLowerInvariant();
        if (extension != ".ico" && extension != ".png")
        {
            return false;
        }
        string name = System.IO.Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        return name == "app" || name == "appicon" || name == "application" || name == "icon" ||
            name.StartsWith("icon") || name.StartsWith("logo") || name.StartsWith("tray") || name.StartsWith("window");
    }

    private static bool IsSystemLauncherTarget(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }
        string name = System.IO.Path.GetFileName(path);
        foreach (string host in SystemHostNames)
        {
            if (string.Equals(name, host, System.StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return IsProtectedSystemExe(path);
    }

    private static string GetSafeFileName(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }
        try
        {
            return System.IO.Path.GetFileName(path);
        }
        catch
        {
            int slash = path.LastIndexOfAny(new char[] { '\\', '/' });
            return slash >= 0 && slash + 1 < path.Length ? path.Substring(slash + 1) : path;
        }
    }

    internal static bool IsProtectedSystemExe(string path)
    {
        string fullPath;
        try
        {
            fullPath = System.IO.Path.GetFullPath(path);
        }
        catch
        {
            return false;
        }
        string windows = System.Environment.GetFolderPath(System.Environment.SpecialFolder.Windows);
        if (IsUnderRoot(fullPath, windows))
        {
            return true;
        }
        string programFiles = System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFiles);
        return IsUnderRoot(fullPath, System.IO.Path.Combine(programFiles, "WindowsApps"));
    }

    private static bool IsUnderRoot(string path, string root)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(root))
        {
            return false;
        }
        string normalizedRoot = System.IO.Path.GetFullPath(root).TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar;
        string normalizedPath = System.IO.Path.GetFullPath(path);
        return normalizedPath.StartsWith(normalizedRoot, System.StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveNestedAppExe(string path)
    {
        string directory = System.IO.Path.GetDirectoryName(path);
        string nested = System.IO.Path.Combine(directory, "app", System.IO.Path.GetFileName(path));
        return System.IO.File.Exists(nested) ? System.IO.Path.GetFullPath(nested) : System.IO.Path.GetFullPath(path);
    }

    private static string FindUniqueRelocatedExeCandidate(string missingTarget, string workingDirectory)
    {
        string fileName = GetSafeFileName(missingTarget);
        string targetDirectory = System.IO.Path.GetDirectoryName(missingTarget);
        string targetLeaf = string.IsNullOrWhiteSpace(targetDirectory) ? string.Empty : new System.IO.DirectoryInfo(targetDirectory).Name;
        System.Collections.Generic.List<string> roots = new System.Collections.Generic.List<string>();
        AddCandidateRoot(roots, string.IsNullOrWhiteSpace(targetDirectory) ? string.Empty : System.IO.Path.GetDirectoryName(targetDirectory));
        string expandedWorkingDirectory = ExpandPath(workingDirectory);
        AddCandidateRoot(roots, string.IsNullOrWhiteSpace(expandedWorkingDirectory) ? string.Empty : System.IO.Path.GetDirectoryName(expandedWorkingDirectory));

        System.Collections.Generic.List<string> matches = new System.Collections.Generic.List<string>();
        foreach (string root in roots)
        {
            System.IO.DirectoryInfo[] children;
            try
            {
                children = new System.IO.DirectoryInfo(root).GetDirectories();
            }
            catch
            {
                continue;
            }

            foreach (System.IO.DirectoryInfo child in children)
            {
                AddExistingCandidate(matches, System.IO.Path.Combine(child.FullName, fileName));
                if (!string.IsNullOrWhiteSpace(targetLeaf))
                {
                    AddExistingCandidate(matches, System.IO.Path.Combine(child.FullName, targetLeaf, fileName));
                }
                if (matches.Count > 1)
                {
                    return string.Empty;
                }
            }
        }
        return matches.Count == 1 ? matches[0] : string.Empty;
    }

    private static void AddCandidateRoot(System.Collections.Generic.List<string> roots, string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !System.IO.Directory.Exists(root)) return;
        string full = System.IO.Path.GetFullPath(root);
        foreach (string existing in roots)
        {
            if (string.Equals(existing, full, System.StringComparison.OrdinalIgnoreCase)) return;
        }
        roots.Add(full);
    }

    private static void AddExistingCandidate(System.Collections.Generic.List<string> matches, string path)
    {
        if (!System.IO.File.Exists(path)) return;
        string full = System.IO.Path.GetFullPath(path);
        foreach (string existing in matches)
        {
            if (string.Equals(existing, full, System.StringComparison.OrdinalIgnoreCase)) return;
        }
        matches.Add(full);
    }

    public static void SelfTest()
    {
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AppIconChanger-NativeDetect-Test-" + System.Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(root);
        try
        {
            string systemExe = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.System), "cmd.exe");

            string standardExe = System.IO.Path.Combine(root, "Demo.exe");
            System.IO.File.Copy(systemExe, standardExe, true);
            AssertKind(standardExe, "standard-exe", "standard EXE");

            string standardShortcut = System.IO.Path.Combine(root, "Demo.lnk");
            CreateShortcut(standardShortcut, standardExe, string.Empty, string.Empty, string.Empty);
            AssertKind(standardShortcut, "standard-lnk", "standard shortcut");

            string oldVendorRoot = System.IO.Path.Combine(root, "OldVendor");
            string relocatedRoot = System.IO.Path.Combine(root, "NewVendor", "OldVendor");
            System.IO.Directory.CreateDirectory(oldVendorRoot);
            System.IO.Directory.CreateDirectory(relocatedRoot);
            string missingExe = System.IO.Path.Combine(oldVendorRoot, "MovedDemo.exe");
            string relocatedExe = System.IO.Path.Combine(relocatedRoot, "MovedDemo.exe");
            System.IO.File.Copy(systemExe, relocatedExe, true);
            string brokenShortcut = System.IO.Path.Combine(root, "Broken.lnk");
            CreateShortcut(brokenShortcut, missingExe, string.Empty, oldVendorRoot, string.Empty);
            AssertKind(brokenShortcut, "broken-lnk", "shortcut with a missing relocated target");
            DetectionInfo brokenInfo;
            string brokenReport;
            if (!TryDetect(brokenShortcut, "Off", out brokenInfo, out brokenReport) ||
                brokenInfo.RiskLevel != "blocked" ||
                brokenInfo.Reason.IndexOf(relocatedExe, System.StringComparison.OrdinalIgnoreCase) < 0 ||
                !brokenInfo.HasDisabledAction("target-repair-required"))
            {
                throw new System.InvalidOperationException("Native broken shortcut detection did not report the unique relocated candidate safely.");
            }

            string systemShortcut = System.IO.Path.Combine(root, "SystemHost.lnk");
            CreateShortcut(systemShortcut, systemExe, "/c exit", string.Empty, string.Empty);
            AssertKind(systemShortcut, "system-launcher", "system launcher");
            DetectionInfo systemInfo;
            string systemReport;
            if (!TryDetect(systemShortcut, "Off", out systemInfo, out systemReport) ||
                systemInfo.BackupRoot.IndexOf(System.IO.Path.Combine("AppIconChanger", "Backups", "SystemLaunchers", "SystemHost"), System.StringComparison.OrdinalIgnoreCase) < 0)
            {
                throw new System.InvalidOperationException("Native system launcher backup root does not match the stable backup contract.");
            }

            string explorerExe = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.Windows), "explorer.exe");
            string msixShortcut = System.IO.Path.Combine(root, "StoreApp.lnk");
            CreateShortcut(msixShortcut, explorerExe, "shell:AppsFolder\\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", string.Empty, string.Empty);
            AssertKind(msixShortcut, "msix-uwp", "MSIX/UWP AppsFolder shortcut");
            DetectionInfo msixInfo;
            string msixReport;
            if (!TryDetect(msixShortcut, "Off", out msixInfo, out msixReport) ||
                !msixInfo.HasDisabledAction("msix-visual-assets") ||
                !msixInfo.HasDisabledAction("system-exe-write") ||
                msixInfo.BackupRoot.IndexOf(System.IO.Path.Combine("AppIconChanger", "Backups", "MsixUwp", "StoreApp"), System.StringComparison.OrdinalIgnoreCase) < 0)
            {
                throw new System.InvalidOperationException("Native MSIX/UWP shortcut detection did not apply the diagnostics-only policy.");
            }

            string squirrelRoot = System.IO.Path.Combine(root, "Squirrel");
            string appFolder = System.IO.Path.Combine(squirrelRoot, "app-2.0.0");
            System.IO.Directory.CreateDirectory(appFolder);
            string updateExe = System.IO.Path.Combine(squirrelRoot, "Update.exe");
            string squirrelExe = System.IO.Path.Combine(appFolder, "Demo.exe");
            System.IO.File.Copy(systemExe, updateExe, true);
            System.IO.File.Copy(systemExe, squirrelExe, true);
            string squirrelShortcut = System.IO.Path.Combine(root, "Squirrel.lnk");
            CreateShortcut(squirrelShortcut, updateExe, "--processStart Demo.exe", squirrelRoot, string.Empty);
            AssertKind(squirrelShortcut, "squirrel", "Squirrel shortcut");

            string pwaRoot = System.IO.Path.Combine(root, "Pwa");
            string appId = "abcdefghijklmnopabcdefghijklmnop";
            string pwaIconDirectory = System.IO.Path.Combine(pwaRoot, "_crx_" + appId);
            System.IO.Directory.CreateDirectory(pwaIconDirectory);
            string proxyExe = System.IO.Path.Combine(pwaRoot, "chrome_proxy.exe");
            string pwaIcon = System.IO.Path.Combine(pwaIconDirectory, "app.ico");
            System.IO.File.Copy(systemExe, proxyExe, true);
            System.IO.File.WriteAllBytes(pwaIcon, new byte[] { 0, 0, 1, 0, 0, 0 });
            string pwaShortcut = System.IO.Path.Combine(root, "Pwa.lnk");
            CreateShortcut(pwaShortcut, proxyExe, "--app-id=" + appId, pwaRoot, pwaIcon + ",0");
            AssertKind(pwaShortcut, "chrome-pwa", "Chrome PWA shortcut");

            string flutterRoot = System.IO.Path.Combine(root, "Flutter");
            string flutterImages = System.IO.Path.Combine(flutterRoot, "data", "flutter_assets", "assets", "images");
            System.IO.Directory.CreateDirectory(flutterImages);
            string flutterExe = System.IO.Path.Combine(flutterRoot, "FlutterDemo.exe");
            System.IO.File.Copy(systemExe, flutterExe, true);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(flutterImages, "icon.png"), new byte[] { 1, 2, 3 });
            AssertKind(flutterExe, "flutter", "Flutter asset layout");
        }
        finally
        {
            try
            {
                if (System.IO.Directory.Exists(root))
                {
                    System.IO.Directory.Delete(root, true);
                }
            }
            catch
            {
            }
        }
    }

    private static void AssertKind(string inputPath, string expectedKind, string label)
    {
        DetectionInfo info;
        string report;
        if (!TryDetect(inputPath, "Off", out info, out report))
        {
            throw new System.InvalidOperationException("Native detection self-test could not identify " + label + ".");
        }
        if (!string.Equals(info.AppKind, expectedKind, System.StringComparison.OrdinalIgnoreCase))
        {
            throw new System.InvalidOperationException("Native detection self-test expected " + expectedKind + " for " + label + " but got " + info.AppKind + ".");
        }
        if (report.IndexOf("Backend: native-csharp", System.StringComparison.OrdinalIgnoreCase) < 0)
        {
            throw new System.InvalidOperationException("Native detection report did not identify the native backend.");
        }
        if (string.IsNullOrWhiteSpace(info.MechanismRule) ||
            string.IsNullOrWhiteSpace(info.MechanismStableStrategy) ||
            string.IsNullOrWhiteSpace(info.MechanismRollback) ||
            string.IsNullOrWhiteSpace(info.MechanismUpdateRisk) ||
            report.IndexOf("MechanismRule:", System.StringComparison.OrdinalIgnoreCase) < 0 ||
            report.IndexOf("MechanismStableStrategy:", System.StringComparison.OrdinalIgnoreCase) < 0 ||
            report.IndexOf("MechanismDisabledReason:", System.StringComparison.OrdinalIgnoreCase) < 0 ||
            report.IndexOf("MechanismRollback:", System.StringComparison.OrdinalIgnoreCase) < 0 ||
            report.IndexOf("MechanismUpdateRisk:", System.StringComparison.OrdinalIgnoreCase) < 0)
        {
            throw new System.InvalidOperationException("Native detection report did not include the mechanism catalog fields for " + label + ".");
        }
    }

    private static void CreateShortcut(string shortcutPath, string targetPath, string arguments, string workingDirectory, string iconLocation)
    {
        object shell = null;
        object shortcut = null;
        try
        {
            System.Type shellType = System.Type.GetTypeFromProgID("WScript.Shell");
            shell = System.Activator.CreateInstance(shellType);
            shortcut = shellType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
            System.Type shortcutType = shortcut.GetType();
            shortcutType.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
            if (!string.IsNullOrWhiteSpace(arguments))
            {
                shortcutType.InvokeMember("Arguments", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { arguments });
            }
            if (!string.IsNullOrWhiteSpace(workingDirectory))
            {
                shortcutType.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { workingDirectory });
            }
            if (!string.IsNullOrWhiteSpace(iconLocation))
            {
                shortcutType.InvokeMember("IconLocation", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { iconLocation });
            }
            shortcutType.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, shortcut, null);
        }
        finally
        {
            ReleaseComObject(shortcut);
            ReleaseComObject(shell);
        }
    }

    private static string NormalizeExistingFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new System.ArgumentException("Input path is empty.");
        }
        string fullPath = System.IO.Path.GetFullPath(path.Trim().Trim('"'));
        if (!System.IO.File.Exists(fullPath))
        {
            throw new System.IO.FileNotFoundException("Input path does not exist.", fullPath);
        }
        return fullPath;
    }

    private static string ExpandPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }
        string value = System.Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
        try
        {
            return System.IO.Path.GetFullPath(value);
        }
        catch
        {
            return value;
        }
    }

    private static string EmptyToNone(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? "<none>" : value;
    }

    private static string GetLocalBackupRoot(string category, string name)
    {
        string local = System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(local))
        {
            local = System.IO.Path.GetTempPath();
        }
        string safeName = string.IsNullOrWhiteSpace(name) ? "target" : name;
        foreach (char invalid in System.IO.Path.GetInvalidFileNameChars())
        {
            safeName = safeName.Replace(invalid, '_');
        }
        return System.IO.Path.Combine(local, "AppIconChanger", "Backups", category, safeName);
    }

    private static void ReleaseComObject(object value)
    {
        if (value != null && System.Runtime.InteropServices.Marshal.IsComObject(value))
        {
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(value);
        }
    }
}
