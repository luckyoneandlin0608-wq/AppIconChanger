internal static class NativeDiagnosticsService
{
    public static string ExportDiagnostics(string applicationPath, string imagePath, string logText, string outputPath, string scanDepth)
    {
        if (string.IsNullOrWhiteSpace(outputPath)) throw new System.ArgumentException("Diagnostics output path is empty.");
        string parent = System.IO.Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(parent)) System.IO.Directory.CreateDirectory(parent);

        DetectionInfo detection = null;
        string detectionReport = string.Empty;
        if (!string.IsNullOrWhiteSpace(applicationPath))
        {
            NativeAppDetectionService.TryDetect(applicationPath, scanDepth, out detection, out detectionReport);
        }
        NativeDpiRuntimeInfo dpi = NativeDpiService.Capture(System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle);
        System.Text.StringBuilder text = new System.Text.StringBuilder();
        text.AppendLine("AppIconChanger Native Diagnostics / 原生诊断");
        text.AppendLine("================================================");
        text.AppendLine("Generated: " + System.DateTime.Now.ToString("o"));
        text.AppendLine("Tool version: 0.3.2-beta-localization-v1");
        text.AppendLine("UI language: " + NativeLocalizationService.CurrentLanguageCode);
        text.AppendLine("UI language source: " + (NativeLocalizationService.HasExplicitLanguageArgument ? "command-line" : (NativeSettingsService.HasLanguageSetting() ? "settings.json" : "Windows display language")));
        text.AppendLine("UI settings path: " + NativeSettingsService.SettingsPath);
        text.AppendLine("Runtime backend: Native C# Core");
        text.AppendLine("PowerShell process required: no");
        text.AppendLine("PowerShell role: legacy script diagnostics only; the production GUI/Core does not use it as a backend.");
        text.AppendLine("Distribution mode: " + NativeDistributionService.Mode);
        text.AppendLine("Distribution configuration source: " + NativeDistributionService.ConfigurationSource);
        text.AppendLine("Packaged process: " + NativeDistributionService.IsPackaged.ToString());
        text.AppendLine("Package full name: " + EmptyToNone(NativeDistributionService.PackageFullName));
        text.AppendLine("Elevation allowed: " + (!NativeDistributionService.IsStoreMode).ToString());
        text.AppendLine();
        text.AppendLine("Environment / 环境");
        text.AppendLine("--------------------");
        text.AppendLine("Windows product: " + GetWindowsProductName());
        text.AppendLine("OS version: " + System.Environment.OSVersion.VersionString);
        text.AppendLine("64-bit OS: " + System.Environment.Is64BitOperatingSystem.ToString());
        text.AppendLine("64-bit process: " + System.Environment.Is64BitProcess.ToString());
        text.AppendLine("User: " + System.Environment.UserName);
        text.AppendLine("Administrator: " + IsAdministrator().ToString());
        text.AppendLine(".NET runtime: " + System.Environment.Version.ToString());
        text.AppendLine("Executable: " + System.Windows.Forms.Application.ExecutablePath);
        text.AppendLine("DPI awareness: " + dpi.Awareness);
        text.AppendLine("Window DPI: " + dpi.WindowDpi.ToString());
        text.AppendLine("System DPI: " + dpi.SystemDpi.ToString());
        text.AppendLine("Scale percent: " + dpi.ScalePercent.ToString() + "%");
        text.AppendLine("Monitor: " + dpi.MonitorName);
        text.AppendLine("DPI configuration source: " + dpi.ConfigurationSource);
        text.AppendLine("Windows PowerShell (legacy diagnostics only): " + DescribeExecutable(System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe")));
        text.AppendLine("PowerShell 7 (legacy diagnostics only): " + DescribeExecutable(System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFiles), "PowerShell", "7", "pwsh.exe")));
        text.AppendLine();
        text.AppendLine("Inputs / 输入");
        text.AppendLine("---------------");
        text.AppendLine("Application path: " + EmptyToNone(applicationPath));
        text.AppendLine("Application exists: " + FileExists(applicationPath).ToString());
        text.AppendLine("Image path: " + EmptyToNone(imagePath));
        text.AppendLine("Image exists: " + FileExists(imagePath).ToString());
        text.AppendLine("Image signature: " + DetectImageSignature(imagePath));
        text.AppendLine("Scan depth: " + EmptyToNone(scanDepth));
        text.AppendLine();
        text.AppendLine("Native detection / 原生识别");
        text.AppendLine("-----------------------------");
        if (detection == null)
        {
            text.AppendLine("Classification: unsupported or input missing");
        }
        else
        {
            text.AppendLine("App kind: " + detection.AppKind);
            text.AppendLine("Execution kind: " + detection.ExecutionKind);
            text.AppendLine("Confidence: " + detection.Confidence);
            text.AppendLine("Risk level: " + detection.RiskLevel);
            text.AppendLine("Operation risk: " + EmptyToNone(detection.OperationRisk));
            text.AppendLine("Signature status: " + EmptyToNone(detection.SignatureStatus));
            text.AppendLine("Signer subject: " + EmptyToNone(detection.SignerSubject));
            text.AppendLine("Signature status code: " + EmptyToNone(detection.SignatureStatusCode));
            text.AppendLine("Expected signature impact: " + EmptyToNone(detection.ExpectedSignatureImpact));
            text.AppendLine("Resolved EXE: " + EmptyToNone(detection.ResolvedExe));
            text.AppendLine("Reason: " + EmptyToNone(detection.Reason));
            text.AppendLine("Recommended actions: " + EmptyToNone(detection.RecommendedActions));
            text.AppendLine("Disabled actions: " + EmptyToNone(detection.DisabledActions));
            text.AppendLine("MechanismRule: " + EmptyToNone(detection.MechanismRule));
            text.AppendLine("MechanismStableStrategy: " + EmptyToNone(detection.MechanismStableStrategy));
            text.AppendLine("MechanismDisabledReason: " + EmptyToNone(detection.MechanismDisabledReason));
            text.AppendLine("MechanismRollback: " + EmptyToNone(detection.MechanismRollback));
            text.AppendLine("MechanismUpdateRisk: " + EmptyToNone(detection.MechanismUpdateRisk));
            text.AppendLine("Backup root: " + EmptyToNone(detection.BackupRoot));
            string[] runtimeAssets = SafeRuntimeAssets(detection.ResolvedExe, scanDepth);
            text.AppendLine("Runtime asset candidates: " + JoinValues(runtimeAssets));
            string[] backups = SafeBackupList(applicationPath, detection);
            text.AppendLine("Backup count: " + backups.Length.ToString());
            text.AppendLine("Backup folders: " + JoinValues(backups));
            text.AppendLine("Distribution policy:");
            text.AppendLine(NativeDistributionService.BuildPolicyReport(applicationPath, detection.ResolvedExe, detection.HasRecommendedAction("exe-resource")));
        }
        text.AppendLine();
        text.AppendLine("Detection report / 识别明细");
        text.AppendLine("------------------------------");
        text.AppendLine(string.IsNullOrWhiteSpace(detectionReport) ? "<none>" : detectionReport.Trim());
        text.AppendLine();
        text.AppendLine("Compatibility and managed apps / 兼容目录与已管理应用");
        text.AppendLine("--------------------------------------------------------");
        text.AppendLine(NativeCompatibilityCatalog.BuildReport());
        text.AppendLine();
        try
        {
            text.AppendLine(NativeManagedAppDriftService.BuildReport(NativeManagedAppDriftService.ScanAll()));
        }
        catch (System.Exception ex)
        {
            text.AppendLine("Managed app scan unavailable: " + ex.Message);
        }
        text.AppendLine();
        text.AppendLine("Current GUI log / 当前日志");
        text.AppendLine("----------------------------");
        text.AppendLine(string.IsNullOrWhiteSpace(logText) ? "<empty>" : logText.Trim());
        text.AppendLine();
        text.AppendLine("Privacy: no user image contents or application file contents are included.");
        System.IO.File.WriteAllText(outputPath, text.ToString(), new System.Text.UTF8Encoding(false));
        return System.IO.Path.GetFullPath(outputPath);
    }

    public static string ExportIssuePackage(string applicationPath, string imagePath, string logText, string outputPath, string scanDepth)
    {
        if (string.IsNullOrWhiteSpace(outputPath)) throw new System.ArgumentException("Issue package output path is empty.");
        string parent = System.IO.Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(parent)) System.IO.Directory.CreateDirectory(parent);
        string temp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AppIconChanger-NativeIssue-" + System.Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(temp);
        try
        {
            string diagnosticsPath = System.IO.Path.Combine(temp, "diagnostics.txt");
            ExportDiagnostics(applicationPath, imagePath, logText, diagnosticsPath, scanDepth);
            DetectionInfo detection = null;
            string ignoredDetectionReport;
            if (!string.IsNullOrWhiteSpace(applicationPath))
            {
                NativeAppDetectionService.TryDetect(applicationPath, scanDepth, out detection, out ignoredDetectionReport);
            }
            NativeFailureAnalysis analysis = NativeIssueWorkflowService.Analyze(applicationPath, logText, detection);
            string failureSummaryPath = System.IO.Path.Combine(temp, "failure-summary.json");
            string regressionCasePath = System.IO.Path.Combine(temp, "regression-case.json");
            string recentLogPath = System.IO.Path.Combine(temp, "recent-log.txt");
            System.IO.File.WriteAllText(failureSummaryPath, NativeIssueWorkflowService.BuildFailureSummaryJson(applicationPath, imagePath, detection, analysis), new System.Text.UTF8Encoding(false));
            System.IO.File.WriteAllText(regressionCasePath, NativeIssueWorkflowService.BuildRegressionCaseJson(applicationPath, imagePath, detection, analysis), new System.Text.UTF8Encoding(false));
            System.IO.File.WriteAllText(recentLogPath, string.IsNullOrWhiteSpace(logText) ? "<empty>\r\n" : logText.Trim() + "\r\n", new System.Text.UTF8Encoding(false));
            string manifestPath = System.IO.Path.Combine(temp, "manifest.json");
            string manifest = "{\r\n" +
                "  \"schema\": \"appiconchanger.issue.v2\",\r\n" +
                "  \"generated\": \"" + JsonEscape(System.DateTime.Now.ToString("o")) + "\",\r\n" +
                "  \"backend\": \"native-csharp\",\r\n" +
                "  \"applicationPath\": \"" + JsonEscape(applicationPath) + "\",\r\n" +
                "  \"imagePath\": \"" + JsonEscape(imagePath) + "\",\r\n" +
                "  \"failureSummarySchema\": \"appiconchanger.failure-summary.v1\",\r\n" +
                "  \"regressionCaseSchema\": \"appiconchanger.regression-case.v1\",\r\n" +
                "  \"includesUserImageContent\": false\r\n" +
                "}\r\n";
            System.IO.File.WriteAllText(manifestPath, manifest, new System.Text.UTF8Encoding(false));
            if (System.IO.File.Exists(outputPath)) System.IO.File.Delete(outputPath);
            using (System.IO.FileStream stream = new System.IO.FileStream(outputPath, System.IO.FileMode.CreateNew, System.IO.FileAccess.ReadWrite, System.IO.FileShare.None))
            using (System.IO.Compression.ZipArchive archive = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create))
            {
                AddZipEntry(archive, diagnosticsPath, "diagnostics.txt");
                AddZipEntry(archive, manifestPath, "manifest.json");
                AddZipEntry(archive, failureSummaryPath, "failure-summary.json");
                AddZipEntry(archive, regressionCasePath, "regression-case.json");
                AddZipEntry(archive, recentLogPath, "recent-log.txt");
            }
            ValidateIssuePackage(outputPath);
            string fullPath = System.IO.Path.GetFullPath(outputPath);
            if (!IsUnderTempDirectory(fullPath)) WriteIssuePackageReceipt(fullPath);
            return fullPath;
        }
        finally
        {
            TryDeleteDirectory(temp);
        }
    }

    private static void AddZipEntry(System.IO.Compression.ZipArchive archive, string path, string entryName)
    {
        System.IO.Compression.ZipArchiveEntry entry = archive.CreateEntry(entryName, System.IO.Compression.CompressionLevel.Optimal);
        using (System.IO.Stream destination = entry.Open())
        using (System.IO.FileStream source = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.Read))
        {
            source.CopyTo(destination);
        }
    }

    internal static string ComputeFileSha256(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !System.IO.File.Exists(path)) return "<unavailable>";
        using (System.IO.FileStream stream = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.Read))
        using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(stream);
            System.Text.StringBuilder text = new System.Text.StringBuilder(hash.Length * 2);
            foreach (byte value in hash) text.Append(value.ToString("x2"));
            return text.ToString().ToUpperInvariant();
        }
    }

    internal static void ValidateIssuePackage(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !System.IO.File.Exists(path) || new System.IO.FileInfo(path).Length <= 0)
        {
            throw new System.IO.InvalidDataException("Issue package was not created or is empty.");
        }

        string[] required = new string[] { "diagnostics.txt", "manifest.json", "failure-summary.json", "regression-case.json", "recent-log.txt" };
        using (System.IO.Compression.ZipArchive archive = System.IO.Compression.ZipFile.OpenRead(path))
        {
            foreach (string name in required)
            {
                System.IO.Compression.ZipArchiveEntry entry = archive.GetEntry(name);
                if (entry == null || entry.Length <= 0)
                {
                    throw new System.IO.InvalidDataException("Issue package entry is missing or empty: " + name);
                }
            }
            System.IO.Compression.ZipArchiveEntry manifest = archive.GetEntry("manifest.json");
            using (System.IO.StreamReader reader = new System.IO.StreamReader(manifest.Open(), System.Text.Encoding.UTF8, true))
            {
                string manifestText = reader.ReadToEnd();
                if (manifestText.IndexOf("appiconchanger.issue.v2", System.StringComparison.Ordinal) < 0 ||
                    manifestText.IndexOf("\"includesUserImageContent\": false", System.StringComparison.Ordinal) < 0)
                {
                    throw new System.IO.InvalidDataException("Issue package manifest contract is invalid.");
                }
            }
        }
    }

    private static void WriteIssuePackageReceipt(string outputPath)
    {
        string receiptPath = GetIssuePackageReceiptPath();
        if (string.IsNullOrWhiteSpace(receiptPath)) return;
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(receiptPath));
        System.IO.FileInfo file = new System.IO.FileInfo(outputPath);
        string receipt = "{\r\n" +
            "  \"schema\": \"appiconchanger.issue-receipt.v1\",\r\n" +
            "  \"exportedAt\": \"" + JsonEscape(System.DateTime.Now.ToString("o")) + "\",\r\n" +
            "  \"path\": \"" + JsonEscape(outputPath) + "\",\r\n" +
            "  \"bytes\": " + file.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\r\n" +
            "  \"sha256\": \"" + ComputeFileSha256(outputPath) + "\",\r\n" +
            "  \"verified\": true\r\n" +
            "}\r\n";
        System.IO.File.WriteAllText(receiptPath, receipt, new System.Text.UTF8Encoding(false));
    }

    private static string GetIssuePackageReceiptPath()
    {
        string local = System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrWhiteSpace(local) ? string.Empty : System.IO.Path.Combine(local, "AppIconChanger", "LastIssuePackageReceipt.json");
    }

    private static bool IsUnderTempDirectory(string path)
    {
        try
        {
            string temp = System.IO.Path.GetFullPath(System.IO.Path.GetTempPath()).TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar;
            string full = System.IO.Path.GetFullPath(path);
            return full.StartsWith(temp, System.StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string[] SafeRuntimeAssets(string exePath, string scanDepth)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(exePath) || !System.IO.File.Exists(exePath)) return new string[0];
            return NativeExeIconService.ListRuntimeAssetPaths(exePath, scanDepth);
        }
        catch { return new string[0]; }
    }

    private static string[] SafeBackupList(string applicationPath, DetectionInfo info)
    {
        try
        {
            if (info.AppKind == "chrome-pwa" || info.AppKind == "edge-pwa") return NativePwaService.ListBackupFolders(applicationPath);
            if (info.AppKind == "standard-lnk" || info.AppKind == "system-launcher" || info.AppKind == "wsl-ollama" || info.AppKind == "msix-uwp")
                return NativeShortcutService.ListBackupFolders(info.BackupRoot, applicationPath);
            if (info.AppKind != "protected-system-exe") return NativeExeIconService.ListBackupFolders(applicationPath);
        }
        catch { }
        return new string[0];
    }

    private static string DetectImageSignature(string path)
    {
        if (!FileExists(path)) return "<unavailable>";
        try
        {
            byte[] bytes = new byte[12];
            int count;
            using (System.IO.FileStream stream = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite)) count = stream.Read(bytes, 0, bytes.Length);
            if (count >= 4 && bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 1 && bytes[3] == 0) return "ICO";
            if (count >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4e && bytes[3] == 0x47) return "PNG";
            if (count >= 3 && bytes[0] == 0xff && bytes[1] == 0xd8 && bytes[2] == 0xff) return "JPEG";
            if (count >= 6 && bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46) return "GIF";
            if (count >= 2 && bytes[0] == 0x42 && bytes[1] == 0x4d) return "BMP";
            return "unknown";
        }
        catch (System.Exception ex) { return "read-error: " + ex.Message; }
    }

    private static string DescribeExecutable(string path)
    {
        if (!System.IO.File.Exists(path)) return "not found";
        try
        {
            System.Diagnostics.FileVersionInfo version = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
            return path + " | " + EmptyToNone(version.FileVersion);
        }
        catch { return path + " | version unavailable"; }
    }

    private static string GetWindowsProductName()
    {
        try
        {
            object value = Microsoft.Win32.Registry.GetValue("HKEY_LOCAL_MACHINE\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion", "ProductName", null);
            return value == null ? "<unknown>" : value.ToString();
        }
        catch { return "<unknown>"; }
    }

    private static bool IsAdministrator()
    {
        try
        {
            System.Security.Principal.WindowsIdentity identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    public static void SelfTest()
    {
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AppIconChanger-NativeDiagnostics-Test-" + System.Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(root);
        string receiptPath = GetIssuePackageReceiptPath();
        bool hadReceipt = !string.IsNullOrWhiteSpace(receiptPath) && System.IO.File.Exists(receiptPath);
        byte[] previousReceipt = hadReceipt ? System.IO.File.ReadAllBytes(receiptPath) : null;
        try
        {
            string diagnostics = System.IO.Path.Combine(root, "diagnostics.txt");
            string issue = System.IO.Path.Combine(root, "issue.zip");
            ExportDiagnostics(System.Windows.Forms.Application.ExecutablePath, string.Empty, "[INFO] self-test", diagnostics, "Off");
            string diagnosticsText = System.IO.File.Exists(diagnostics) ? System.IO.File.ReadAllText(diagnostics) : string.Empty;
            if (diagnosticsText.IndexOf("PowerShell process required: no", System.StringComparison.Ordinal) < 0 ||
                diagnosticsText.IndexOf("legacy script diagnostics only", System.StringComparison.Ordinal) < 0 ||
                diagnosticsText.IndexOf("DPI awareness:", System.StringComparison.Ordinal) < 0 ||
                diagnosticsText.IndexOf("Window DPI:", System.StringComparison.Ordinal) < 0 ||
                diagnosticsText.IndexOf("Scale percent:", System.StringComparison.Ordinal) < 0 ||
                diagnosticsText.IndexOf("DPI configuration source:", System.StringComparison.Ordinal) < 0 ||
                diagnosticsText.IndexOf("MechanismRule:", System.StringComparison.Ordinal) < 0 ||
                diagnosticsText.IndexOf("MechanismStableStrategy:", System.StringComparison.Ordinal) < 0 ||
                diagnosticsText.IndexOf("MechanismRollback:", System.StringComparison.Ordinal) < 0 ||
                diagnosticsText.IndexOf("Signature status:", System.StringComparison.Ordinal) < 0 ||
                diagnosticsText.IndexOf("Operation risk:", System.StringComparison.Ordinal) < 0 ||
                diagnosticsText.IndexOf("Compatibility Catalog", System.StringComparison.Ordinal) < 0 ||
                diagnosticsText.IndexOf("Managed app update scan", System.StringComparison.Ordinal) < 0)
                throw new System.InvalidOperationException("Native diagnostics self-test failed.");
            ExportIssuePackage(System.Windows.Forms.Application.ExecutablePath, string.Empty, "[ERROR] sample", issue, "Off");
            ValidateIssuePackage(issue);
            if (ComputeFileSha256(issue).Length != 64) throw new System.InvalidOperationException("Native issue package SHA256 self-test failed.");
            using (System.IO.Compression.ZipArchive archive = System.IO.Compression.ZipFile.OpenRead(issue))
            {
                if (archive.GetEntry("diagnostics.txt") == null || archive.GetEntry("manifest.json") == null ||
                    archive.GetEntry("failure-summary.json") == null || archive.GetEntry("regression-case.json") == null ||
                    archive.GetEntry("recent-log.txt") == null)
                    throw new System.InvalidOperationException("Native issue package self-test failed.");
            }
            WriteIssuePackageReceipt(issue);
            string receiptText = !string.IsNullOrWhiteSpace(receiptPath) && System.IO.File.Exists(receiptPath)
                ? System.IO.File.ReadAllText(receiptPath, System.Text.Encoding.UTF8)
                : string.Empty;
            if (receiptText.IndexOf("appiconchanger.issue-receipt.v1", System.StringComparison.Ordinal) < 0 ||
                receiptText.IndexOf(ComputeFileSha256(issue), System.StringComparison.OrdinalIgnoreCase) < 0 ||
                receiptText.IndexOf("\"verified\": true", System.StringComparison.Ordinal) < 0)
            {
                throw new System.InvalidOperationException("Native issue package receipt self-test failed.");
            }
        }
        finally
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(receiptPath))
                {
                    if (hadReceipt) System.IO.File.WriteAllBytes(receiptPath, previousReceipt);
                    else if (System.IO.File.Exists(receiptPath)) System.IO.File.Delete(receiptPath);
                }
            }
            catch { }
            TryDeleteDirectory(root);
        }
    }

    private static bool FileExists(string path) { return !string.IsNullOrWhiteSpace(path) && System.IO.File.Exists(path); }
    private static string EmptyToNone(string value) { return string.IsNullOrWhiteSpace(value) ? "<none>" : value; }
    private static string JoinValues(string[] values) { return values == null || values.Length == 0 ? "<none>" : string.Join("; ", values); }
    private static string JsonEscape(string value) { return (value ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n"); }
    private static void TryDeleteDirectory(string path) { try { if (System.IO.Directory.Exists(path)) System.IO.Directory.Delete(path, true); } catch { } }
}
