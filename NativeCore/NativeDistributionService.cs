internal static class NativeDistributionService
{
    private const int ErrorInsufficientBuffer = 122;
    private const int AppModelErrorNoPackage = 15700;
    private const string DistributionEnvironmentVariable = "APPICONCHANGER_DISTRIBUTION";

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, System.Text.StringBuilder packageFullName);

    public static bool IsPackaged
    {
        get
        {
            string unused;
            return TryGetPackageFullName(out unused);
        }
    }

    public static bool IsStoreMode
    {
        get
        {
            string value = (System.Environment.GetEnvironmentVariable(DistributionEnvironmentVariable) ?? string.Empty).Trim();
            if (string.Equals(value, "desktop", System.StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "unpackaged", System.StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (string.Equals(value, "store", System.StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "msix", System.StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "packaged", System.StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return IsPackaged;
        }
    }

    public static string Mode
    {
        get { return IsStoreMode ? "store-msix-safe" : "desktop-full"; }
    }

    public static string ConfigurationSource
    {
        get
        {
            string value = (System.Environment.GetEnvironmentVariable(DistributionEnvironmentVariable) ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(value)) return "environment:" + value;
            return IsPackaged ? "package-identity" : "unpackaged-process";
        }
    }

    public static string PackageFullName
    {
        get
        {
            string value;
            return TryGetPackageFullName(out value) ? value : string.Empty;
        }
    }

    public static void EnsureElevationAllowed()
    {
        if (IsStoreMode)
        {
            throw new System.InvalidOperationException(
                "Microsoft Store 安全模式禁止申请管理员权限。请选择用户可写位置中的快捷方式、PWA 或未签名便携程序。 / " +
                "Microsoft Store safe mode never requests administrator permission. Choose a shortcut, PWA, or unsigned portable app in a user-writable location.");
        }
    }

    public static void EnsureStorePathAllowed(string path, string operation)
    {
        if (!IsStoreMode) return;
        string fullPath = NormalizePath(path);
        if (string.IsNullOrWhiteSpace(fullPath))
        {
            throw new System.ArgumentException("Store safety check received an empty path.");
        }
        if (IsProtectedLocation(fullPath))
        {
            throw new System.UnauthorizedAccessException(
                "Microsoft Store 安全模式不能" + LocalizeOperation(operation) + "受保护位置：" + fullPath + "。不会申请 UAC，也未修改文件。 / " +
                "Microsoft Store safe mode cannot " + NormalizeOperation(operation) + " a protected location: " + fullPath + ". No UAC was requested and no file was changed.");
        }
    }

    public static void EnsureStoreExecutablePatchAllowed(string exePath)
    {
        if (!IsStoreMode) return;
        EnsureStorePathAllowed(exePath, "modify");
        NativeAuthenticodeInfo signature = NativeAuthenticodeService.Probe(exePath);
        if (signature.HasEmbeddedSignature || NativeAuthenticodeService.IsSignedStatus(signature.Status))
        {
            throw new System.InvalidOperationException(
                "Microsoft Store 安全模式不会修改带数字签名的 EXE，因为资源写入会破坏第三方签名。可改用仅快捷方式图标。 / " +
                "Microsoft Store safe mode does not patch signed executables because resource changes invalidate third-party signatures. Use shortcut-only mode instead.");
        }
    }

    public static bool IsProtectedLocation(string path)
    {
        string fullPath = NormalizePath(path);
        if (string.IsNullOrWhiteSpace(fullPath)) return true;

        string[] roots = new string[]
        {
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.Windows),
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.System),
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFiles),
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFilesX86),
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.CommonApplicationData),
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.CommonDesktopDirectory),
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.CommonStartMenu),
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.CommonPrograms)
        };
        for (int i = 0; i < roots.Length; i++)
        {
            if (IsSameOrUnder(fullPath, roots[i])) return true;
        }

        if (IsPackaged)
        {
            string executable = System.Windows.Forms.Application.ExecutablePath;
            string packageRoot = string.IsNullOrWhiteSpace(executable) ? string.Empty : System.IO.Path.GetDirectoryName(executable);
            if (IsSameOrUnder(fullPath, packageRoot)) return true;
        }
        return false;
    }

    public static string BuildPolicyReport(string inputPath, string resolvedExe, bool patchesExe)
    {
        System.Text.StringBuilder report = new System.Text.StringBuilder();
        report.AppendLine("Distribution mode: " + Mode);
        report.AppendLine("Distribution source: " + ConfigurationSource);
        report.AppendLine("Package identity: " + (string.IsNullOrWhiteSpace(PackageFullName) ? "<none>" : PackageFullName));
        if (!IsStoreMode)
        {
            report.AppendLine("Store safety policy: not active");
            return report.ToString().TrimEnd();
        }

        bool inputProtected = !string.IsNullOrWhiteSpace(inputPath) && IsProtectedLocation(inputPath);
        bool exeProtected = !string.IsNullOrWhiteSpace(resolvedExe) && IsProtectedLocation(resolvedExe);
        NativeAuthenticodeInfo signature = string.IsNullOrWhiteSpace(resolvedExe)
            ? null
            : NativeAuthenticodeService.Probe(resolvedExe);
        bool signed = signature != null && (signature.HasEmbeddedSignature || NativeAuthenticodeService.IsSignedStatus(signature.Status));
        report.AppendLine("Store safety policy: active; elevation is disabled");
        report.AppendLine("Input protected: " + inputProtected.ToString());
        report.AppendLine("Resolved EXE protected: " + exeProtected.ToString());
        report.AppendLine("Resolved EXE signed: " + signed.ToString());
        if (inputProtected)
        {
            report.AppendLine("[BLOCKED] The selected input is in a protected or shared location.");
        }
        else if (patchesExe && (exeProtected || signed))
        {
            report.AppendLine("[BLOCKED] Store mode cannot patch this EXE; shortcut-only mode may still be available.");
        }
        else
        {
            report.AppendLine("[READY] The selected operation stays within the Store safe-mode boundary.");
        }
        return report.ToString().TrimEnd();
    }

    public static void SelfTest()
    {
        string previous = System.Environment.GetEnvironmentVariable(DistributionEnvironmentVariable, System.EnvironmentVariableTarget.Process);
        string signedFixtureRoot = null;
        try
        {
            System.Environment.SetEnvironmentVariable(DistributionEnvironmentVariable, "store", System.EnvironmentVariableTarget.Process);
            if (!IsStoreMode || !string.Equals(Mode, "store-msix-safe", System.StringComparison.Ordinal))
            {
                throw new System.InvalidOperationException("Store distribution override was not detected.");
            }
            bool elevationBlocked = false;
            try { EnsureElevationAllowed(); }
            catch (System.InvalidOperationException) { elevationBlocked = true; }
            if (!elevationBlocked) throw new System.InvalidOperationException("Store mode did not block elevation.");

            string programFiles = System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFiles);
            if (!string.IsNullOrWhiteSpace(programFiles) && !IsProtectedLocation(System.IO.Path.Combine(programFiles, "AppIconChanger-Test", "demo.exe")))
            {
                throw new System.InvalidOperationException("Program Files was not classified as protected.");
            }
            string local = System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(local) && IsProtectedLocation(System.IO.Path.Combine(local, "AppIconChanger-Test", "demo.exe")))
            {
                throw new System.InvalidOperationException("A normal LocalAppData path was incorrectly classified as protected.");
            }

            string systemDirectory = System.Environment.GetFolderPath(System.Environment.SpecialFolder.System);
            string[] signedSources = new string[]
            {
                System.IO.Path.Combine(systemDirectory, "MpSigStub.exe"),
                System.IO.Path.Combine(systemDirectory, "MRT.exe"),
                System.IO.Path.Combine(systemDirectory, "regedit.exe"),
                System.IO.Path.Combine(systemDirectory, "notepad.exe"),
                System.IO.Path.Combine(systemDirectory, "cmd.exe")
            };
            signedFixtureRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AppIconChanger-StorePolicy-Test-" + System.Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(signedFixtureRoot);
            for (int signedIndex = 0; signedIndex < signedSources.Length; signedIndex++)
            {
                string signedSource = signedSources[signedIndex];
                if (!System.IO.File.Exists(signedSource)) continue;
                string signedFixture = System.IO.Path.Combine(signedFixtureRoot, "signed-fixture-" + signedIndex.ToString() + ".exe");
                System.IO.File.Copy(signedSource, signedFixture, true);
                NativeAuthenticodeInfo copiedSignature = NativeAuthenticodeService.Probe(signedFixture);
                if (!copiedSignature.HasEmbeddedSignature && !NativeAuthenticodeService.IsSignedStatus(copiedSignature.Status))
                {
                    System.IO.File.Delete(signedFixture);
                    continue;
                }
                bool signedExecutableBlocked = false;
                try { EnsureStoreExecutablePatchAllowed(signedFixture); }
                catch (System.InvalidOperationException) { signedExecutableBlocked = true; }
                if (!signedExecutableBlocked) throw new System.InvalidOperationException("Store mode did not block a signed executable in a user-writable test location.");
                break;
            }

            System.Environment.SetEnvironmentVariable(DistributionEnvironmentVariable, "desktop", System.EnvironmentVariableTarget.Process);
            if (IsStoreMode) throw new System.InvalidOperationException("Desktop distribution override was ignored.");
        }
        finally
        {
            System.Environment.SetEnvironmentVariable(DistributionEnvironmentVariable, previous, System.EnvironmentVariableTarget.Process);
            if (!string.IsNullOrWhiteSpace(signedFixtureRoot))
            {
                try { System.IO.Directory.Delete(signedFixtureRoot, true); }
                catch { }
            }
        }
    }

    private static bool TryGetPackageFullName(out string packageFullName)
    {
        packageFullName = string.Empty;
        try
        {
            int length = 0;
            int result = GetCurrentPackageFullName(ref length, null);
            if (result == AppModelErrorNoPackage) return false;
            if (result != ErrorInsufficientBuffer || length <= 0) return false;
            System.Text.StringBuilder value = new System.Text.StringBuilder(length);
            result = GetCurrentPackageFullName(ref length, value);
            if (result != 0) return false;
            packageFullName = value.ToString();
            return !string.IsNullOrWhiteSpace(packageFullName);
        }
        catch (System.EntryPointNotFoundException)
        {
            return false;
        }
        catch (System.DllNotFoundException)
        {
            return false;
        }
    }

    private static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        try
        {
            return System.IO.Path.GetFullPath(System.Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')))
                .TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
        }
        catch
        {
            return string.Empty;
        }
    }

    private static bool IsSameOrUnder(string path, string root)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(root)) return false;
        string normalizedPath = NormalizePath(path);
        string normalizedRoot = NormalizePath(root);
        if (string.IsNullOrWhiteSpace(normalizedPath) || string.IsNullOrWhiteSpace(normalizedRoot)) return false;
        if (string.Equals(normalizedPath, normalizedRoot, System.StringComparison.OrdinalIgnoreCase)) return true;
        return normalizedPath.StartsWith(normalizedRoot + System.IO.Path.DirectorySeparatorChar, System.StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeOperation(string operation)
    {
        if (string.Equals(operation, "restore", System.StringComparison.OrdinalIgnoreCase)) return "restore";
        if (string.Equals(operation, "write", System.StringComparison.OrdinalIgnoreCase)) return "write to";
        return "modify";
    }

    private static string LocalizeOperation(string operation)
    {
        if (string.Equals(operation, "restore", System.StringComparison.OrdinalIgnoreCase)) return "回滚";
        if (string.Equals(operation, "write", System.StringComparison.OrdinalIgnoreCase)) return "写入";
        return "修改";
    }
}
