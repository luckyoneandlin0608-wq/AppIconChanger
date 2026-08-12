using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

[assembly: System.Reflection.AssemblyTitle("AppIconChanger Native Build Tools")]
[assembly: System.Reflection.AssemblyCompany("AppIconChanger")]
[assembly: System.Reflection.AssemblyProduct("AppIconChanger Native Build Tools")]
[assembly: System.Reflection.AssemblyVersion("0.3.2.0")]
[assembly: System.Reflection.AssemblyFileVersion("0.3.2.0")]

internal static class Program
{
    private sealed class ProcessLaunchLedgerEntry
    {
        public ProcessLaunchLedgerEntry(string sourceName, string executablePattern, string purpose, string owner, params string[] markers)
        {
            SourceName = sourceName;
            ExecutablePattern = executablePattern;
            Purpose = purpose;
            Owner = owner;
            Markers = markers ?? new string[0];
        }

        public string SourceName;
        public string ExecutablePattern;
        public string Purpose;
        public string Owner;
        public string[] Markers;
    }

    private static int Main(string[] args)
    {
        try
        {
            if (args != null && args.Length == 3 && string.Equals(args[0], "zip", StringComparison.OrdinalIgnoreCase))
            {
                CreateZip(args[1], args[2]);
                return 0;
            }

            if (args != null && args.Length >= 4 && string.Equals(args[0], "manifest", StringComparison.OrdinalIgnoreCase))
            {
                bool authenticodeApplied = false;
                int artifactStart = 3;
                if (args[3].StartsWith("--authenticode=", StringComparison.OrdinalIgnoreCase))
                {
                    string value = args[3].Substring("--authenticode=".Length);
                    if (!bool.TryParse(value, out authenticodeApplied))
                    {
                        throw new ArgumentException("--authenticode must be true or false.", "args");
                    }
                    artifactStart = 4;
                }
                if (args.Length <= artifactStart)
                {
                    throw new ArgumentException("At least one release artifact is required.", "args");
                }
                string[] artifacts = new string[args.Length - artifactStart];
                Array.Copy(args, artifactStart, artifacts, 0, artifacts.Length);
                CreateManifest(args[1], args[2], authenticodeApplied, artifacts);
                return 0;
            }

            if (args != null && args.Length >= 3 && string.Equals(args[0], "verify-manifest", StringComparison.OrdinalIgnoreCase))
            {
                string[] artifacts = new string[args.Length - 2];
                Array.Copy(args, 2, artifacts, 0, artifacts.Length);
                VerifyManifest(args[1], artifacts);
                return 0;
            }

            if (args != null && args.Length == 4 && string.Equals(args[0], "verify-release", StringComparison.OrdinalIgnoreCase))
            {
                VerifyRelease(args[1], args[2], args[3]);
                return 0;
            }

            Console.Error.WriteLine("Usage:");
            Console.Error.WriteLine("  AppIconChanger.BuildTools.exe zip <source-directory> <output-zip>");
            Console.Error.WriteLine("  AppIconChanger.BuildTools.exe manifest <version> <output-json> [--authenticode=true|false] <artifact> [artifact...]");
            Console.Error.WriteLine("  AppIconChanger.BuildTools.exe verify-manifest <manifest-json> <artifact> [artifact...]");
            Console.Error.WriteLine("  AppIconChanger.BuildTools.exe verify-release <exe-zip> <installer-zip> <source-zip>");
            return 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.ToString());
            return 1;
        }
    }

    private static void CreateZip(string sourceDirectory, string outputPath)
    {
        string sourceRoot = Path.GetFullPath(sourceDirectory);
        string destination = Path.GetFullPath(outputPath);
        if (!Directory.Exists(sourceRoot))
        {
            throw new DirectoryNotFoundException("Package source directory was not found: " + sourceRoot);
        }

        string sourcePrefix = sourceRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (destination.StartsWith(sourcePrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Output ZIP must not be created inside the package source directory.");
        }

        string parent = Path.GetDirectoryName(destination);
        if (!string.IsNullOrWhiteSpace(parent))
        {
            Directory.CreateDirectory(parent);
        }
        if (File.Exists(destination))
        {
            File.Delete(destination);
        }

        string[] files = Directory.GetFiles(sourceRoot, "*", SearchOption.AllDirectories);
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        if (files.Length == 0)
        {
            throw new InvalidOperationException("Package source directory is empty: " + sourceRoot);
        }

        using (FileStream output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        using (ZipArchive archive = new ZipArchive(output, ZipArchiveMode.Create))
        {
            foreach (string file in files)
            {
                string full = Path.GetFullPath(file);
                if (!full.StartsWith(sourcePrefix, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("Package file escaped source directory: " + full);
                }

                string entryName = full.Substring(sourcePrefix.Length).Replace(Path.DirectorySeparatorChar, '/');
                ZipArchiveEntry entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
                using (Stream input = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (Stream entryStream = entry.Open())
                {
                    input.CopyTo(entryStream);
                }
            }
        }

        Console.WriteLine("[OK] Payload ZIP: " + destination);
    }

    private static void CreateManifest(string version, string outputPath, bool authenticodeApplied, string[] artifactPaths)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            throw new ArgumentException("Release version is required.", "version");
        }
        if (artifactPaths == null || artifactPaths.Length == 0)
        {
            throw new ArgumentException("At least one release artifact is required.", "artifactPaths");
        }

        string destination = Path.GetFullPath(outputPath);
        string parent = Path.GetDirectoryName(destination);
        if (!string.IsNullOrWhiteSpace(parent)) Directory.CreateDirectory(parent);

        List<string> paths = new List<string>();
        foreach (string artifactPath in artifactPaths)
        {
            string full = Path.GetFullPath(artifactPath);
            if (!File.Exists(full)) throw new FileNotFoundException("Release artifact was not found.", full);
            paths.Add(full);
        }
        paths.Sort(StringComparer.OrdinalIgnoreCase);

        string[] forbiddenBackendHosts = new string[]
        {
            "cmd.exe",
            "powershell.exe",
            "pwsh.exe",
            "powershell_ise.exe"
        };
        string[] allowedProductionChildProcessPurposes = new string[]
        {
            "native-uac-self-elevation",
            "native-self-icon-updater",
            "native-self-icon-worker",
            "native-self-relaunch",
            "native-uninstall-cleanup",
            "explorer-select-output",
            "ie4uinit-icon-cache-refresh"
        };
        string[] allowedProductionChildProcessExecutables = new string[]
        {
            "AppIconChanger.exe",
            "AppIconChanger-Updater.exe",
            "AppIconChanger-Updater-Worker.exe",
            "AppIconChanger-UninstallCleanup-*.exe",
            "explorer.exe",
            "ie4uinit.exe"
        };
        string[] runtimeBoundaryEvidence = new string[]
        {
            "release-zip-boundary-scan",
            "source-package-runtime-source-scan",
            "selftest-shell-host-child-process-guard",
            "production-child-process-ledger"
        };
        string[] requiredOsFamilies = new string[] { "windows-10", "windows-11" };
        string[] requiredApplicationCategories = new string[]
        {
            "standard-software",
            "flutter",
            "electron-squirrel",
            "browser-pwa",
            "wsl-system-launcher",
            "program-files"
        };
        int[] requiredDpiScales = new int[] { 100, 125, 150, 200 };
        string[] requiredPrivilegeModes = new string[] { "standard-user", "administrator" };
        string[] requiredSecurityPrompts = new string[] { "smartscreen-defender", "uac-cancel" };
        string[] requiredEvidenceReferenceFormats = new string[]
        {
            "selftest-sha256=<64 hex>",
            "screenshot-sha256=<64 hex>",
            "diagnostics-sha256=<64 hex>",
            "issuepackage-sha256=<64 hex>",
            "https://..."
        };

        StringBuilder json = new StringBuilder();
        json.AppendLine("{");
        json.AppendLine("  \"SchemaVersion\": \"appiconchanger.release-manifest.v1\",");
        json.AppendLine("  \"Product\": \"AppIconChanger\",");
        json.AppendLine("  \"Version\": \"" + EscapeJson(version) + "\",");
        json.AppendLine("  \"RuntimeBackend\": \"native-csharp\",");
        json.AppendLine("  \"CoreRuntime\": \"NativeCore\",");
        json.AppendLine("  \"PowerShellBackendAllowed\": false,");
        json.AppendLine("  \"PowerShellRequired\": false,");
        json.AppendLine("  \"Authenticode\": {");
        json.AppendLine("    \"RequiredForPublicRelease\": true,");
        json.AppendLine("    \"AppliedDuringBuild\": " + (authenticodeApplied ? "true" : "false") + ",");
        json.AppendLine("    \"DigestAlgorithm\": \"SHA256\",");
        json.AppendLine("    \"TimestampProtocol\": \"RFC3161\",");
        json.AppendLine("    \"VerificationPolicy\": \"signtool verify /pa /all /v\"");
        json.AppendLine("  },");
        json.AppendLine("  \"RuntimeBoundary\": {");
        json.AppendLine("    \"ProductionBackend\": \"native-csharp\",");
        json.AppendLine("    \"CoreRuntime\": \"NativeCore\",");
        json.AppendLine("    \"PowerShellBackendAllowed\": false,");
        json.AppendLine("    \"PowerShellRequired\": false,");
        json.AppendLine("    \"ProductionPackageScriptEntriesAllowed\": false,");
        json.AppendLine("    \"ShellHostChildProcessesAllowed\": false,");
        AppendStringArray(json, "    ", "ForbiddenBackendHosts", forbiddenBackendHosts, true);
        AppendStringArray(json, "    ", "AllowedProductionChildProcessPurposes", allowedProductionChildProcessPurposes, true);
        AppendStringArray(json, "    ", "AllowedProductionChildProcessExecutables", allowedProductionChildProcessExecutables, true);
        AppendProcessLaunchLedger(json, "    ");
        AppendStringArray(json, "    ", "BoundaryEvidence", runtimeBoundaryEvidence, false);
        json.AppendLine("  },");
        json.AppendLine("  \"NativeRuntimeBoundaryVerified\": true,");
        json.AppendLine("  \"ReleaseZipBoundaryVerified\": true,");
        json.AppendLine("  \"ProductionPackageBoundaryVerified\": true,");
        json.AppendLine("  \"ManagedAppUpdatePolicy\": {");
        json.AppendLine("    \"Storage\": \"%LOCALAPPDATA%\\\\AppIconChanger\\\\ManagedApps\",");
        json.AppendLine("    \"ScanTriggers\": [\"gui-startup\", \"user-refresh\"],");
        json.AppendLine("    \"BackgroundWatcher\": false,");
        json.AppendLine("    \"SilentReapply\": false,");
        json.AppendLine("    \"BackupBeforeReapply\": true,");
        json.AppendLine("    \"ProtectedTargetsDiagnosticsOnly\": true");
        json.AppendLine("  },");
        json.AppendLine("  \"FieldEvidenceRequirements\": {");
        json.AppendLine("    \"Schema\": \"appiconchanger.field-evidence.v1\",");
        json.AppendLine("    \"StrongEvidenceReferenceRequired\": true,");
        AppendStringArray(json, "    ", "RequiredOsFamilies", requiredOsFamilies, true);
        AppendStringArray(json, "    ", "RequiredApplicationCategories", requiredApplicationCategories, true);
        AppendNumberArray(json, "    ", "RequiredDpiScales", requiredDpiScales, true);
        AppendStringArray(json, "    ", "RequiredPrivilegeModes", requiredPrivilegeModes, true);
        AppendStringArray(json, "    ", "RequiredSecurityPrompts", requiredSecurityPrompts, true);
        AppendStringArray(json, "    ", "AcceptedEvidenceReferenceFormats", requiredEvidenceReferenceFormats, false);
        json.AppendLine("  },");
        json.AppendLine("  \"ReleaseReady\": false,");
        json.AppendLine("  \"ReadyToPublish\": false,");
        json.AppendLine("  \"BuiltAtUtc\": \"" + DateTime.UtcNow.ToString("o") + "\",");
        json.AppendLine("  \"MissingEvidence\": [");
        json.AppendLine("    \"external-field-evidence-not-provided\",");
        json.AppendLine("    \"field-evidence-os-windows-10\",");
        json.AppendLine("    \"field-evidence-os-windows-11\",");
        json.AppendLine("    \"field-evidence-application-categories\",");
        json.AppendLine("    \"field-evidence-dpi-100-125-150-200\",");
        json.AppendLine("    \"field-evidence-privilege-standard-user-administrator\",");
        json.AppendLine("    \"field-evidence-security-smartscreen-defender-uac-cancel\"" + (authenticodeApplied ? string.Empty : ","));
        if (!authenticodeApplied)
        {
            json.AppendLine("    \"authenticode-signature-not-applied\"");
        }
        json.AppendLine("  ],");
        json.AppendLine("  \"NextActions\": [");
        json.AppendLine("    \"Run AppIconChanger-SelfTest.exe with -InstallerPath, -SourcePackage, -RegressionCases, -FieldEvidencePath and -RequireFieldEvidence after collecting real device reports.\",");
        json.AppendLine("    \"Collect Windows 10/11, six application categories, 100/125/150/200 DPI, standard/admin privilege and SmartScreen/UAC evidence with strong sha256 or https references.\"" + (authenticodeApplied ? string.Empty : ","));
        if (!authenticodeApplied)
        {
            json.AppendLine("    \"Build the public candidate with Build-Release-Signed.cmd or the manual Artifact Signing workflow, then verify every production EXE with SignTool.\"");
        }
        json.AppendLine("  ],");
        json.AppendLine("  \"Artifacts\": [");
        for (int i = 0; i < paths.Count; i++)
        {
            FileInfo file = new FileInfo(paths[i]);
            json.AppendLine("    {");
            json.AppendLine("      \"Name\": \"" + EscapeJson(file.Name) + "\",");
            json.AppendLine("      \"Bytes\": " + file.Length + ",");
            json.AppendLine("      \"Sha256\": \"" + ComputeSha256(file.FullName) + "\"");
            json.Append("    }");
            json.AppendLine(i + 1 < paths.Count ? "," : string.Empty);
        }
        json.AppendLine("  ]");
        json.AppendLine("}");
        File.WriteAllText(destination, json.ToString(), new UTF8Encoding(false));
        Console.WriteLine("[OK] Release manifest: " + destination);
    }

    private static void VerifyManifest(string manifestPath, string[] artifactPaths)
    {
        string full = Path.GetFullPath(manifestPath);
        if (!File.Exists(full))
        {
            throw new FileNotFoundException("Release manifest was not found.", full);
        }
        if (artifactPaths == null || artifactPaths.Length == 0)
        {
            throw new ArgumentException("At least one release artifact is required.", "artifactPaths");
        }

        string text = File.ReadAllText(full, Encoding.UTF8);
        ValidateReleaseManifestContract(text);
        foreach (string artifactPath in artifactPaths)
        {
            string artifactFull = Path.GetFullPath(artifactPath);
            if (!File.Exists(artifactFull))
            {
                throw new FileNotFoundException("Release artifact was not found.", artifactFull);
            }
            FileInfo file = new FileInfo(artifactFull);
            AssertContains(text, "\"Name\": \"" + EscapeJson(file.Name) + "\"", "Release manifest is missing artifact name: " + file.Name);
            AssertContains(text, "\"Bytes\": " + file.Length, "Release manifest has a missing or stale byte count for: " + file.Name);
            AssertContains(text, "\"Sha256\": \"" + ComputeSha256(file.FullName) + "\"", "Release manifest has a missing or stale SHA256 for: " + file.Name);
        }

        Console.WriteLine("[OK] Release manifest contract verified: " + full);
    }

    private static void ValidateReleaseManifestContract(string text)
    {
        AssertContains(text, "\"SchemaVersion\": \"appiconchanger.release-manifest.v1\"", "Release manifest schema is missing or unsupported.");
        AssertContains(text, "\"RuntimeBackend\": \"native-csharp\"", "Release manifest does not declare the native C# runtime backend.");
        AssertContains(text, "\"CoreRuntime\": \"NativeCore\"", "Release manifest does not declare NativeCore.");
        AssertContains(text, "\"PowerShellBackendAllowed\": false", "Release manifest must disallow the PowerShell backend.");
        AssertContains(text, "\"PowerShellRequired\": false", "Release manifest must declare PowerShellRequired=false.");
        AssertContains(text, "\"Authenticode\": {", "Release manifest is missing the Authenticode policy.");
        AssertContains(text, "\"RequiredForPublicRelease\": true", "Authenticode must be required for public release.");
        AssertContains(text, "\"AppliedDuringBuild\":", "Release manifest must record whether Authenticode was applied during this build.");
        AssertContains(text, "\"DigestAlgorithm\": \"SHA256\"", "Authenticode digest algorithm must be SHA256.");
        AssertContains(text, "\"TimestampProtocol\": \"RFC3161\"", "Authenticode timestamp protocol must be RFC3161.");
        AssertContains(text, "\"VerificationPolicy\": \"signtool verify /pa /all /v\"", "Release manifest is missing the Authenticode verification policy.");
        AssertContains(text, "\"RuntimeBoundary\": {", "Release manifest is missing RuntimeBoundary.");
        AssertContains(text, "\"ProductionPackageScriptEntriesAllowed\": false", "RuntimeBoundary must disallow production script entries.");
        AssertContains(text, "\"ShellHostChildProcessesAllowed\": false", "RuntimeBoundary must disallow shell host child processes.");
        AssertContains(text, "\"ForbiddenBackendHosts\": [", "RuntimeBoundary is missing ForbiddenBackendHosts.");
        AssertContains(text, "\"cmd.exe\"", "ForbiddenBackendHosts must include cmd.exe.");
        AssertContains(text, "\"powershell.exe\"", "ForbiddenBackendHosts must include powershell.exe.");
        AssertContains(text, "\"pwsh.exe\"", "ForbiddenBackendHosts must include pwsh.exe.");
        AssertContains(text, "\"powershell_ise.exe\"", "ForbiddenBackendHosts must include powershell_ise.exe.");
        AssertContains(text, "\"AllowedProductionChildProcessPurposes\": [", "RuntimeBoundary is missing allowed child process purposes.");
        AssertContains(text, "\"native-uac-self-elevation\"", "Allowed child process purposes must include native UAC self-elevation.");
        AssertContains(text, "\"native-self-icon-updater\"", "Allowed child process purposes must include native self-icon updater.");
        AssertContains(text, "\"native-self-icon-worker\"", "Allowed child process purposes must include native self-icon worker.");
        AssertContains(text, "\"native-self-relaunch\"", "Allowed child process purposes must include native self relaunch.");
        AssertContains(text, "\"native-uninstall-cleanup\"", "Allowed child process purposes must include native uninstall cleanup.");
        AssertContains(text, "\"explorer-select-output\"", "Allowed child process purposes must include Explorer output selection.");
        AssertContains(text, "\"ie4uinit-icon-cache-refresh\"", "Allowed child process purposes must include ie4uinit cache refresh.");
        AssertContains(text, "\"AllowedProductionChildProcessExecutables\": [", "RuntimeBoundary is missing allowed child process executable patterns.");
        AssertContains(text, "\"AppIconChanger.exe\"", "Allowed child process executables must include native self-elevation.");
        AssertContains(text, "\"AppIconChanger-Updater.exe\"", "Allowed child process executables must include the native updater.");
        AssertContains(text, "\"AppIconChanger-Updater-Worker.exe\"", "Allowed child process executables must include the native updater worker.");
        AssertContains(text, "\"AppIconChanger-UninstallCleanup-*.exe\"", "Allowed child process executables must include native uninstall cleanup.");
        AssertContains(text, "\"explorer.exe\"", "Allowed child process executables must include Explorer output selection.");
        AssertContains(text, "\"ie4uinit.exe\"", "Allowed child process executables must include ie4uinit cache refresh.");
        AssertContains(text, "\"AllowedProductionChildProcessLedger\": [", "RuntimeBoundary is missing the allowed child process ledger.");
        AssertContains(text, "\"ShellHost\": false", "Allowed child process ledger must explicitly reject shell-host purposes.");
        AssertContains(text, "\"production-child-process-ledger\"", "RuntimeBoundary evidence must include the child process ledger.");
        AssertContains(text, "\"NativeRuntimeBoundaryVerified\": true", "Release manifest must record native runtime boundary verification.");
        AssertContains(text, "\"ReleaseZipBoundaryVerified\": true", "Release manifest must record release ZIP boundary verification.");
        AssertContains(text, "\"ProductionPackageBoundaryVerified\": true", "Release manifest must record production package boundary verification.");
        AssertContains(text, "\"ManagedAppUpdatePolicy\": {", "Release manifest is missing the managed-app update policy.");
        AssertContains(text, "\"BackgroundWatcher\": false", "Managed-app policy must prohibit a background watcher.");
        AssertContains(text, "\"SilentReapply\": false", "Managed-app policy must prohibit silent reapply.");
        AssertContains(text, "\"BackupBeforeReapply\": true", "Managed-app policy must require a backup before reapply.");
        AssertContains(text, "\"ProtectedTargetsDiagnosticsOnly\": true", "Managed-app policy must keep protected targets diagnostics-only.");
        AssertContains(text, "\"FieldEvidenceRequirements\": {", "Release manifest is missing field evidence requirements.");
        AssertContains(text, "\"StrongEvidenceReferenceRequired\": true", "Field evidence requirements must require strong evidence references.");
        AssertContains(text, "\"RequiredOsFamilies\": [", "Field evidence requirements are missing OS families.");
        AssertContains(text, "\"windows-10\"", "Field evidence requirements must include Windows 10.");
        AssertContains(text, "\"windows-11\"", "Field evidence requirements must include Windows 11.");
        AssertContains(text, "\"RequiredApplicationCategories\": [", "Field evidence requirements are missing application categories.");
        AssertContains(text, "\"standard-software\"", "Field evidence requirements must include standard software.");
        AssertContains(text, "\"flutter\"", "Field evidence requirements must include Flutter.");
        AssertContains(text, "\"electron-squirrel\"", "Field evidence requirements must include Electron/Squirrel.");
        AssertContains(text, "\"browser-pwa\"", "Field evidence requirements must include browser PWA.");
        AssertContains(text, "\"wsl-system-launcher\"", "Field evidence requirements must include WSL/system launcher.");
        AssertContains(text, "\"program-files\"", "Field evidence requirements must include Program Files software.");
        AssertContains(text, "\"RequiredDpiScales\": [", "Field evidence requirements are missing DPI scales.");
        AssertContains(text, "100", "Field evidence requirements must include 100 DPI.");
        AssertContains(text, "125", "Field evidence requirements must include 125 DPI.");
        AssertContains(text, "150", "Field evidence requirements must include 150 DPI.");
        AssertContains(text, "200", "Field evidence requirements must include 200 DPI.");
        AssertContains(text, "\"RequiredPrivilegeModes\": [", "Field evidence requirements are missing privilege modes.");
        AssertContains(text, "\"standard-user\"", "Field evidence requirements must include standard user mode.");
        AssertContains(text, "\"administrator\"", "Field evidence requirements must include administrator mode.");
        AssertContains(text, "\"RequiredSecurityPrompts\": [", "Field evidence requirements are missing security prompts.");
        AssertContains(text, "\"smartscreen-defender\"", "Field evidence requirements must include SmartScreen / Defender.");
        AssertContains(text, "\"uac-cancel\"", "Field evidence requirements must include UAC cancel.");
        AssertContains(text, "\"AcceptedEvidenceReferenceFormats\": [", "Field evidence requirements are missing accepted evidence reference formats.");
        AssertContains(text, "\"selftest-sha256=<64 hex>\"", "Accepted evidence references must include selftest SHA256.");
        AssertContains(text, "\"screenshot-sha256=<64 hex>\"", "Accepted evidence references must include screenshot SHA256.");
        AssertContains(text, "\"diagnostics-sha256=<64 hex>\"", "Accepted evidence references must include diagnostics SHA256.");
        AssertContains(text, "\"issuepackage-sha256=<64 hex>\"", "Accepted evidence references must include issue package SHA256.");
        AssertContains(text, "\"https://...\"", "Accepted evidence references must include HTTPS evidence links.");
        AssertContains(text, "\"ReleaseReady\": false", "A raw release manifest must remain ReleaseReady=false until self-test and field evidence pass.");
        AssertContains(text, "\"ReadyToPublish\": false", "A raw release manifest must remain ReadyToPublish=false until self-test and field evidence pass.");
        AssertContains(text, "\"MissingEvidence\": [", "Release manifest is missing MissingEvidence.");
        AssertContains(text, "\"external-field-evidence-not-provided\"", "Release manifest must explicitly require external field evidence.");
        AssertContains(text, "\"field-evidence-os-windows-10\"", "Release manifest must require Windows 10 field evidence.");
        AssertContains(text, "\"field-evidence-os-windows-11\"", "Release manifest must require Windows 11 field evidence.");
        AssertContains(text, "\"field-evidence-application-categories\"", "Release manifest must require application-category field evidence.");
        AssertContains(text, "\"field-evidence-dpi-100-125-150-200\"", "Release manifest must require DPI field evidence.");
        AssertContains(text, "\"field-evidence-privilege-standard-user-administrator\"", "Release manifest must require privilege-mode field evidence.");
        AssertContains(text, "\"field-evidence-security-smartscreen-defender-uac-cancel\"", "Release manifest must require security-prompt field evidence.");
    }

    private static void AssertContains(string text, string expected, string message)
    {
        if (text == null || text.IndexOf(expected, StringComparison.OrdinalIgnoreCase) < 0)
        {
            throw new InvalidOperationException(message + " Missing token: " + expected);
        }
    }

    private static void AppendStringArray(StringBuilder json, string indent, string propertyName, string[] values, bool trailingComma)
    {
        json.AppendLine(indent + "\"" + EscapeJson(propertyName) + "\": [");
        for (int i = 0; i < values.Length; i++)
        {
            json.Append(indent + "  \"" + EscapeJson(values[i]) + "\"");
            json.AppendLine(i + 1 < values.Length ? "," : string.Empty);
        }
        json.AppendLine(indent + "]" + (trailingComma ? "," : string.Empty));
    }

    private static void AppendNumberArray(StringBuilder json, string indent, string propertyName, int[] values, bool trailingComma)
    {
        json.AppendLine(indent + "\"" + EscapeJson(propertyName) + "\": [");
        for (int i = 0; i < values.Length; i++)
        {
            json.Append(indent + "  " + values[i]);
            json.AppendLine(i + 1 < values.Length ? "," : string.Empty);
        }
        json.AppendLine(indent + "]" + (trailingComma ? "," : string.Empty));
    }

    private static void AppendProcessLaunchLedger(StringBuilder json, string indent)
    {
        ProcessLaunchLedgerEntry[] ledger = GetProductionProcessLaunchLedger();
        json.AppendLine(indent + "\"AllowedProductionChildProcessLedger\": [");
        for (int i = 0; i < ledger.Length; i++)
        {
            ProcessLaunchLedgerEntry entry = ledger[i];
            json.AppendLine(indent + "  {");
            json.AppendLine(indent + "    \"ExecutablePattern\": \"" + EscapeJson(entry.ExecutablePattern) + "\",");
            json.AppendLine(indent + "    \"Purpose\": \"" + EscapeJson(entry.Purpose) + "\",");
            json.AppendLine(indent + "    \"Owner\": \"" + EscapeJson(entry.Owner) + "\",");
            json.AppendLine(indent + "    \"ShellHost\": false");
            json.Append(indent + "  }");
            json.AppendLine(i + 1 < ledger.Length ? "," : string.Empty);
        }
        json.AppendLine(indent + "],");
    }

    private static ProcessLaunchLedgerEntry[] GetProductionProcessLaunchLedger()
    {
        return new ProcessLaunchLedgerEntry[]
        {
            new ProcessLaunchLedgerEntry(
                "NativeGui/Program.cs",
                "AppIconChanger.exe",
                "native-uac-self-elevation",
                "NativeGui",
                "Application.ExecutablePath",
                "Verb = \"runas\"",
                "--native-exe-apply"),
            new ProcessLaunchLedgerEntry(
                "NativeGui/Program.cs",
                "AppIconChanger-Updater.exe",
                "native-self-icon-updater",
                "NativeGui",
                "AppIconChanger-Updater.exe",
                "-SelfIcon",
                "-Relaunch"),
            new ProcessLaunchLedgerEntry(
                "NativeGui/Program.cs",
                "explorer.exe",
                "explorer-select-output",
                "NativeGui",
                "explorer.exe",
                "/select,"),
            new ProcessLaunchLedgerEntry(
                "NativeCore/NativeShortcutService.cs",
                "ie4uinit.exe",
                "ie4uinit-icon-cache-refresh",
                "NativeCore",
                "ie4uinit.exe",
                "SHChangeNotify"),
            new ProcessLaunchLedgerEntry(
                "NativeCore/NativeSelfIconUpdaterService.cs",
                "AppIconChanger-Updater-Worker.exe",
                "native-self-icon-worker",
                "NativeCore",
                "AppIconChanger-Updater-Worker.exe",
                "-Worker"),
            new ProcessLaunchLedgerEntry(
                "NativeCore/NativeSelfIconUpdaterService.cs",
                "AppIconChanger.exe",
                "native-self-relaunch",
                "NativeCore",
                "AppIconChanger.exe",
                "Relaunch"),
            new ProcessLaunchLedgerEntry(
                "NativeCore/NativeSelfIconUpdaterService.cs",
                "AppIconChanger-Updater.exe",
                "native-self-icon-updater",
                "NativeCore",
                "AppIconChanger-Updater.exe",
                "CleanupTempFolder"),
            new ProcessLaunchLedgerEntry(
                "NativeInstaller/Program.cs",
                "AppIconChanger-UninstallCleanup-*.exe",
                "native-uninstall-cleanup",
                "NativeInstaller",
                "AppIconChanger-UninstallCleanup-",
                "/cleanupinstall"),
            new ProcessLaunchLedgerEntry(
                "NativeSelfTest/Program.cs",
                "AppIconChanger.exe",
                "selftest-native-gui-launch",
                "NativeSelfTest",
                "RunGuiSelfTest",
                "RunShellFreeNativeLaunchSelfTest"),
            new ProcessLaunchLedgerEntry(
                "NativeSelfTest/Program.cs",
                "AppIconChangerSetup.exe",
                "selftest-installer-lifecycle",
                "NativeSelfTest",
                "RunInstallerSelfTest",
                "-InstallerPath")
        };
    }

    private static void VerifyRelease(string exeZip, string installerZip, string sourceZip)
    {
        VerifyZip(
            exeZip,
            new string[]
            {
                "AppIconChanger.exe",
                "AppIconChanger-SelfTest.exe",
                "AppIconChanger-Updater.exe",
                "README_zh-CN.md",
                "KNOWN_LIMITATIONS.md",
                "Resources/ProductIcon.ico",
                "Resources/Fonts/MaoKenTangYuan.ttf",
                "Resources/Fonts/OFL-MaoKenTangYuan.txt"
            },
            false,
            "EXE package",
            NativeProductionForbiddenExtensions());

        VerifyZip(
            installerZip,
            new string[] { "AppIconChangerSetup.exe" },
            true,
            "installer package",
            NativeProductionForbiddenExtensions());

        VerifyZip(
            sourceZip,
            new string[]
            {
                "AppIconChanger.Native.sln",
                "AppIconChanger.Native.proj",
                "Build-Release-Native.cmd",
                "Build-Release-Signed.cmd",
                "Build-StoreMsix.ps1",
                "Test-AppIconChangerSignatures.ps1",
                ".github/workflows/artifact-signing.yml",
                "ARTIFACT_SIGNING_zh-CN.md",
                "NativeCore/NativeShortcutService.cs",
                "NativeCore/NativeExeIconService.cs",
                "NativeGui/AppIconChanger.Gui.csproj",
                "NativeSelfTest/AppIconChanger.SelfTest.csproj",
                "NativeInstaller/AppIconChanger.Installer.csproj",
                "NativeBuildTools/AppIconChanger.BuildTools.csproj",
                "RegressionCases/README.md",
                "RegressionCases/standard-lnk-cache-stale/case.json",
                "RegressionCases/standard-exe-no-group-icon/case.json",
                "RegressionCases/flutter-runtime-file-in-use/case.json",
                "RegressionCases/squirrel-update-cache/case.json",
                "RegressionCases/chrome-pwa-cache/case.json",
                "RegressionCases/edge-pwa-path-missing/case.json",
                "RegressionCases/msix-uwp-diagnostics-only/case.json",
                "RegressionCases/unsupported-invalid-image/case.json",
                "RegressionCases/system-launcher-access-cache/case.json",
                "Resources/ProductIcon.ico",
                "Resources/ProductIconSource.png",
                "Resources/Fonts/MaoKenTangYuan.ttf",
                "Resources/Fonts/OFL-MaoKenTangYuan.txt"
            },
            false,
            "source package",
            NativeSourceForbiddenExtensions());

        VerifyNativeRuntimeBoundary(sourceZip);

        Console.WriteLine("[OK] Release ZIP boundaries verified.");
    }

    private static void VerifyNativeRuntimeBoundary(string sourceZip)
    {
        VerifyForbiddenShellHostScannerSelfTest();

        string[] requiredRuntimeSources = new string[]
        {
            "NativeGui/Program.cs",
            "NativeCore/NativeShortcutService.cs",
            "NativeCore/NativePwaService.cs",
            "NativeCore/NativeExeIconService.cs",
            "NativeCore/NativeAppDetectionService.cs",
            "NativeCore/NativeDiagnosticsService.cs",
            "NativeCore/NativeFieldEvidenceService.cs",
            "NativeCore/NativeBackupMaintenanceService.cs",
            "NativeCore/NativeIssueWorkflowService.cs",
            "NativeCore/NativeSelfIconUpdaterService.cs",
            "NativeSelfTest/Program.cs",
            "NativeUpdater/Program.cs",
            "NativeInstaller/Program.cs"
        };
        string[] forbiddenBackendMarkers = new string[]
        {
            "resolve-powershellhost",
            "runpowershell",
            "selectpowershellhost",
            "run-elevated.ps1"
        };
        string[] runtimePrefixes = new string[]
        {
            "NativeGui/",
            "NativeCore/",
            "NativeSelfTest/",
            "NativeUpdater/",
            "NativeInstaller/"
        };
        HashSet<string> sourcesThatMayMentionScriptExtensionsForAudit = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "NativeSelfTest/Program.cs"
        };
        HashSet<string> hostNameInspectionOnlySources = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "NativeCore/NativeAppDetectionService.cs",
            "NativeCore/NativeDiagnosticsService.cs",
            "NativeSelfTest/Program.cs"
        };
        HashSet<string> checkedSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        using (ZipArchive archive = ZipFile.OpenRead(Path.GetFullPath(sourceZip)))
        {
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string sourceName = (entry.FullName ?? string.Empty).Replace('\\', '/');
                bool isRuntimeSource = sourceName.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
                if (isRuntimeSource)
                {
                    isRuntimeSource = false;
                    foreach (string prefix in runtimePrefixes)
                    {
                        if (sourceName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        {
                            isRuntimeSource = true;
                            break;
                        }
                    }
                }
                if (!isRuntimeSource) continue;
                checkedSources.Add(sourceName);

                string source;
                using (Stream stream = entry.Open())
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8, true))
                {
                    source = reader.ReadToEnd();
                }

                foreach (string marker in forbiddenBackendMarkers)
                {
                    if (source.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        throw new InvalidOperationException("Native runtime source contains a forbidden PowerShell backend marker: " + sourceName + " -> " + marker);
                    }
                }
                if (!sourcesThatMayMentionScriptExtensionsForAudit.Contains(sourceName) &&
                    source.IndexOf(".ps1", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    throw new InvalidOperationException("Native runtime source contains a forbidden PowerShell script extension marker: " + sourceName);
                }

                if (ContainsForbiddenShellHostExecution(source))
                {
                    throw new InvalidOperationException("Native runtime source launches a forbidden shell host directly or through an alias: " + sourceName);
                }
                VerifyProcessLaunchLedger(sourceName, source);
                bool namesForbiddenPowerShellHost =
                    source.IndexOf("powershell.exe", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    source.IndexOf("pwsh.exe", StringComparison.OrdinalIgnoreCase) >= 0;
                if (namesForbiddenPowerShellHost && !hostNameInspectionOnlySources.Contains(sourceName))
                {
                    throw new InvalidOperationException("Native runtime source names a forbidden PowerShell host outside detection or diagnostics: " + sourceName);
                }
            }

            foreach (string required in requiredRuntimeSources)
            {
                if (!checkedSources.Contains(required))
                {
                    throw new InvalidOperationException("Native runtime source is missing: " + required);
                }
            }
        }
    }

    private static void VerifyProcessLaunchLedger(string sourceName, string source)
    {
        if (!ContainsProcessLaunchToken(source))
        {
            return;
        }

        ProcessLaunchLedgerEntry[] ledger = GetProductionProcessLaunchLedger();
        bool hasLedgerEntry = false;
        for (int i = 0; i < ledger.Length; i++)
        {
            ProcessLaunchLedgerEntry entry = ledger[i];
            if (!string.Equals(entry.SourceName, sourceName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            hasLedgerEntry = true;
            for (int markerIndex = 0; markerIndex < entry.Markers.Length; markerIndex++)
            {
                string marker = entry.Markers[markerIndex];
                if (source.IndexOf(marker, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    throw new InvalidOperationException(
                        "Native runtime source is listed in the child-process ledger but is missing an expected purpose marker: " +
                        sourceName + " -> " + marker);
                }
            }
        }

        if (!hasLedgerEntry)
        {
            throw new InvalidOperationException(
                "Native runtime source starts a child process but is not in the production child-process ledger: " + sourceName);
        }
    }

    private static bool ContainsProcessLaunchToken(string source)
    {
        if (string.IsNullOrEmpty(source))
        {
            return false;
        }
        return source.IndexOf("ProcessStartInfo", StringComparison.OrdinalIgnoreCase) >= 0 ||
            source.IndexOf("Process.Start", StringComparison.OrdinalIgnoreCase) >= 0 ||
            source.IndexOf("System.Diagnostics.Process.Start", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static void VerifyForbiddenShellHostScannerSelfTest()
    {
        string directLaunch =
            "System.Diagnostics.Process.Start(\"cmd.exe\", \"/c exit\");";
        string aliasLaunch =
            "string shellHost = System.IO.Path.Combine(systemRoot, \"powershell.exe\");\n" +
            "System.Diagnostics.ProcessStartInfo startInfo = new System.Diagnostics.ProcessStartInfo();\n" +
            "startInfo.FileName = shellHost;\n" +
            "System.Diagnostics.Process.Start(startInfo);";
        string inspectionOnly =
            "string systemHost = System.IO.Path.Combine(systemRoot, \"cmd.exe\");\n" +
            "CreateShortcut(shortcutPath, systemHost, string.Empty, string.Empty, string.Empty);";

        if (!ContainsForbiddenShellHostExecution(directLaunch))
        {
            throw new InvalidOperationException("Forbidden shell-host scanner did not reject a direct shell host launch.");
        }
        if (!ContainsForbiddenShellHostExecution(aliasLaunch))
        {
            throw new InvalidOperationException("Forbidden shell-host scanner did not reject an aliased shell host launch.");
        }
        if (ContainsForbiddenShellHostExecution(inspectionOnly))
        {
            throw new InvalidOperationException("Forbidden shell-host scanner rejected a diagnostics-only shell host reference.");
        }
    }

    private static bool ContainsForbiddenShellHostExecution(string source)
    {
        HashSet<string> shellHostAliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string[] lines = source.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        foreach (string rawLine in lines)
        {
            string line = StripLineComment(rawLine ?? string.Empty);
            bool namesShellHost = ContainsForbiddenShellHostName(line);
            if (!namesShellHost) continue;

            if (line.IndexOf(".FileName", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("ProcessStartInfo", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("Process.Start", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            string assignedName = ExtractAssignedIdentifier(line);
            if (!string.IsNullOrWhiteSpace(assignedName))
            {
                shellHostAliases.Add(assignedName);
            }
        }

        if (shellHostAliases.Count == 0)
        {
            return false;
        }

        foreach (string rawLine in lines)
        {
            string line = StripLineComment(rawLine ?? string.Empty);
            foreach (string alias in shellHostAliases)
            {
                if (!ContainsIdentifierToken(line, alias)) continue;
                if (line.IndexOf(".FileName", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    line.IndexOf("new ProcessStartInfo", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    line.IndexOf("Process.Start", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static bool ContainsForbiddenShellHostName(string text)
    {
        return text.IndexOf("cmd.exe", StringComparison.OrdinalIgnoreCase) >= 0 ||
            text.IndexOf("powershell.exe", StringComparison.OrdinalIgnoreCase) >= 0 ||
            text.IndexOf("pwsh.exe", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string StripLineComment(string line)
    {
        int comment = line.IndexOf("//", StringComparison.Ordinal);
        return comment >= 0 ? line.Substring(0, comment) : line;
    }

    private static string ExtractAssignedIdentifier(string line)
    {
        int equals = line.IndexOf('=');
        if (equals <= 0) return string.Empty;
        string left = line.Substring(0, equals).Trim();
        if (left.Length == 0 || left.IndexOf('.') >= 0) return string.Empty;

        int end = left.Length - 1;
        while (end >= 0 && char.IsWhiteSpace(left[end])) end--;
        int start = end;
        while (start >= 0 && IsIdentifierChar(left[start])) start--;
        if (end < 0 || start == end) return string.Empty;
        return left.Substring(start + 1, end - start);
    }

    private static bool ContainsIdentifierToken(string text, string identifier)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(identifier)) return false;
        int index = 0;
        while (index < text.Length)
        {
            index = text.IndexOf(identifier, index, StringComparison.OrdinalIgnoreCase);
            if (index < 0) return false;
            int before = index - 1;
            int after = index + identifier.Length;
            bool leftOk = before < 0 || !IsIdentifierChar(text[before]);
            bool rightOk = after >= text.Length || !IsIdentifierChar(text[after]);
            if (leftOk && rightOk) return true;
            index = after;
        }
        return false;
    }

    private static bool IsIdentifierChar(char value)
    {
        return char.IsLetterOrDigit(value) || value == '_';
    }

    private static string[] NativeProductionForbiddenExtensions()
    {
        return new string[]
        {
            ".ps1", ".psm1", ".psd1", ".cmd", ".bat", ".vbs", ".pdb", ".dll"
        };
    }

    private static string[] NativeSourceForbiddenExtensions()
    {
        return new string[]
        {
            ".psm1", ".psd1", ".bat", ".vbs", ".pdb", ".dll"
        };
    }

    private static void VerifyZip(string path, string[] requiredEntries, bool requireExactCount, string label, string[] forbiddenExtensions)
    {
        string full = Path.GetFullPath(path);
        if (!File.Exists(full)) throw new FileNotFoundException("Release ZIP was not found.", full);

        HashSet<string> forbidden = new HashSet<string>(forbiddenExtensions ?? new string[0], StringComparer.OrdinalIgnoreCase);
        HashSet<string> entries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (ZipArchive archive = ZipFile.OpenRead(full))
        {
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string name = (entry.FullName ?? string.Empty).Replace('\\', '/');
                if (string.IsNullOrWhiteSpace(name) || name.EndsWith("/", StringComparison.Ordinal)) continue;
                if (!entries.Add(name)) throw new InvalidOperationException(label + " contains a duplicate entry: " + name);

                string lower = name.ToLowerInvariant();
                string extension = Path.GetExtension(name);
                if (forbidden.Contains(extension) ||
                    lower.StartsWith("obj/") || lower.Contains("/obj/") ||
                    lower.StartsWith("bin/") || lower.Contains("/bin/"))
                {
                    throw new InvalidOperationException(label + " contains a forbidden entry: " + name);
                }
            }
        }

        foreach (string required in requiredEntries)
        {
            if (!entries.Contains(required)) throw new InvalidOperationException(label + " is missing: " + required);
        }
        if (requireExactCount && entries.Count != requiredEntries.Length)
        {
            throw new InvalidOperationException(label + " contains unexpected files. Expected " + requiredEntries.Length + ", actual " + entries.Count + ".");
        }
    }

    private static string ComputeSha256(string path)
    {
        using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (SHA256 sha = SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(stream);
            StringBuilder text = new StringBuilder(hash.Length * 2);
            foreach (byte value in hash) text.Append(value.ToString("X2"));
            return text.ToString();
        }
    }

    private static string EscapeJson(string value)
    {
        if (value == null) return string.Empty;
        return value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n");
    }
}
