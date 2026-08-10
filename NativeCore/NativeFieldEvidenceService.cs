internal static class NativeFieldEvidenceService
{
    private static readonly string[] CategoryIds = new string[]
    {
        "standard-software",
        "flutter",
        "electron-squirrel",
        "browser-pwa",
        "wsl-system-launcher",
        "program-files"
    };

    private static readonly string[] CategoryNames = new string[]
    {
        "普通软件 / Standard software",
        "Flutter 应用 / Flutter application",
        "Electron 或 Squirrel / Electron or Squirrel",
        "Chrome 或 Edge PWA / Chrome or Edge PWA",
        "WSL 或系统启动器 / WSL or system launcher",
        "Program Files 软件 / Program Files application"
    };

    private static readonly string[] OsFamilyIds = new string[]
    {
        "windows-10",
        "windows-11"
    };

    private static readonly string[] OsFamilyNames = new string[]
    {
        "Windows 10",
        "Windows 11"
    };

    private static readonly string[] PrivilegeIds = new string[]
    {
        "standard-user",
        "administrator"
    };

    private static readonly string[] PrivilegeNames = new string[]
    {
        "普通用户权限 / Standard user",
        "管理员权限 / Administrator"
    };

    private static readonly string[] SecurityPromptIds = new string[]
    {
        "smartscreen-defender",
        "uac-cancel"
    };

    private static readonly string[] SecurityPromptNames = new string[]
    {
        "SmartScreen / Defender 安全提示",
        "取消 UAC 后停止修改 / UAC cancellation stops changes"
    };

    public static string Export(string applicationPath, string outputJsonPath, string scanDepth)
    {
        if (string.IsNullOrWhiteSpace(outputJsonPath)) throw new System.ArgumentException("Field evidence output path is empty.");
        string parent = System.IO.Path.GetDirectoryName(outputJsonPath);
        if (!string.IsNullOrWhiteSpace(parent)) System.IO.Directory.CreateDirectory(parent);

        string existingJson = System.IO.File.Exists(outputJsonPath) ? System.IO.File.ReadAllText(outputJsonPath) : string.Empty;
        DetectionInfo detection = null;
        string report;
        if (!string.IsNullOrWhiteSpace(applicationPath))
        {
            NativeAppDetectionService.TryDetect(applicationPath, scanDepth, out detection, out report);
        }

        string os = GetOsDescription();
        string osFamily = GetWindowsFamily(os);
        string targetName = SafeFileName(applicationPath);
        string targetFingerprint = FingerprintPath(applicationPath);
        string resolvedExe = detection == null ? string.Empty : detection.ResolvedExe;
        string appKind = detection == null ? "unclassified" : detection.AppKind;
        string risk = detection == null ? "unknown" : detection.RiskLevel;
        string generated = System.DateTime.Now.ToString("o");
        bool administrator = IsAdministrator();

        System.Text.StringBuilder json = new System.Text.StringBuilder();
        json.AppendLine("{");
        AppendProperty(json, "schema", "appiconchanger.field-evidence.v1", true, 1);
        AppendProperty(json, "generated", generated, true, 1);
        AppendProperty(json, "toolVersion", "0.3.2-beta-localization-v1", true, 1);
        AppendProperty(json, "deviceId", GetDeviceId(), true, 1);
        AppendProperty(json, "os", os, true, 1);
        AppendBoolean(json, "is64BitOperatingSystem", System.Environment.Is64BitOperatingSystem, true, 1);
        AppendBoolean(json, "is64BitProcess", System.Environment.Is64BitProcess, true, 1);
        AppendBoolean(json, "administrator", administrator, true, 1);
        AppendBoolean(json, "powerShellRequired", false, true, 1);
        AppendProperty(json, "packageSha256", ComputeFileSha256(System.Windows.Forms.Application.ExecutablePath), true, 1);
        json.AppendLine("  \"evidenceQualityPolicy\": {");
        AppendProperty(json, "releaseEvidence", "observed rows must include an artifact SHA256 or http/https evidence reference; auto-detection-only rows are not enough", true, 2);
        AppendProperty(json, "acceptedEvidence", "Use selftest-sha256=<64 hex>, screenshot-sha256=<64 hex>, diagnostics-sha256=<64 hex>, issuepackage-sha256=<64 hex>, or an http/https URL.", true, 2);
        AppendProperty(json, "rejectedEvidence", "Do not use raw local Windows paths, placeholder text, synthetic/sample/example/mock values, or notes such as 已截图 / 待填写.", false, 2);
        json.AppendLine("  },");
        json.AppendLine("  \"deviceMatrix\": [");
        int observedOs = 0;
        bool[] observedOsFlags = new bool[OsFamilyIds.Length];
        for (int index = 0; index < OsFamilyIds.Length; index++)
        {
            bool matched = string.Equals(osFamily, OsFamilyIds[index], System.StringComparison.OrdinalIgnoreCase);
            bool osObserved = matched || WasOsObserved(existingJson, OsFamilyIds[index]);
            observedOsFlags[index] = osObserved;
            if (osObserved) observedOs++;
            string priorEvidence = ExtractOsEvidence(existingJson, OsFamilyIds[index]);
            string osEvidence = matched ? "device=" + GetDeviceId() + ";os=" + os : priorEvidence;
            json.AppendLine("    {");
            AppendProperty(json, "osFamilyId", OsFamilyIds[index], true, 3);
            AppendProperty(json, "osFamily", OsFamilyNames[index], true, 3);
            AppendProperty(json, "status", osObserved ? "observed" : "pending", true, 3);
            AppendProperty(json, "evidence", osEvidence, false, 3);
            json.Append("    }").AppendLine(index + 1 < OsFamilyIds.Length ? "," : string.Empty);
        }
        json.AppendLine("  ],");
        json.AppendLine("  \"privilegeMatrix\": [");
        int observedPrivilege = 0;
        bool[] observedPrivilegeFlags = new bool[PrivilegeIds.Length];
        for (int index = 0; index < PrivilegeIds.Length; index++)
        {
            bool matched = (administrator && PrivilegeIds[index] == "administrator") ||
                (!administrator && PrivilegeIds[index] == "standard-user");
            bool privilegeObserved = matched || WasPrivilegeObserved(existingJson, PrivilegeIds[index]);
            observedPrivilegeFlags[index] = privilegeObserved;
            if (privilegeObserved) observedPrivilege++;
            string priorEvidence = ExtractPrivilegeEvidence(existingJson, PrivilegeIds[index]);
            string privilegeEvidence = matched ? "device=" + GetDeviceId() + ";administrator=" + administrator.ToString().ToLowerInvariant() : priorEvidence;
            json.AppendLine("    {");
            AppendProperty(json, "privilegeId", PrivilegeIds[index], true, 3);
            AppendProperty(json, "privilege", PrivilegeNames[index], true, 3);
            AppendProperty(json, "status", privilegeObserved ? "observed" : "pending", true, 3);
            AppendProperty(json, "evidence", privilegeEvidence, false, 3);
            json.Append("    }").AppendLine(index + 1 < PrivilegeIds.Length ? "," : string.Empty);
        }
        json.AppendLine("  ],");
        json.AppendLine("  \"currentTarget\": {");
        AppendBoolean(json, "provided", detection != null, true, 2);
        AppendProperty(json, "name", targetName, true, 2);
        AppendProperty(json, "pathFingerprint", targetFingerprint, true, 2);
        AppendProperty(json, "appKind", appKind, true, 2);
        AppendProperty(json, "riskLevel", risk, false, 2);
        json.AppendLine("  },");
        json.AppendLine("  \"applicationMatrix\": [");
        int observed = 0;
        bool[] observedCategoryFlags = new bool[CategoryIds.Length];
        for (int index = 0; index < CategoryIds.Length; index++)
        {
            bool matched = MatchesCategory(CategoryIds[index], appKind, resolvedExe);
            bool categoryObserved = matched || WasCategoryObserved(existingJson, CategoryIds[index]);
            observedCategoryFlags[index] = categoryObserved;
            if (categoryObserved) observed++;
            string priorEvidence = ExtractCategoryEvidence(existingJson, CategoryIds[index]);
            string categoryEvidence = matched ? "kind=" + appKind + ";target=" + targetFingerprint + ";risk=" + risk : priorEvidence;
            json.AppendLine("    {");
            AppendProperty(json, "categoryId", CategoryIds[index], true, 3);
            AppendProperty(json, "category", CategoryNames[index], true, 3);
            AppendProperty(json, "status", categoryObserved ? "observed" : "pending", true, 3);
            AppendProperty(json, "evidence", categoryEvidence, true, 3);
            AppendProperty(json, "notes", string.Empty, false, 3);
            json.Append("    }").AppendLine(index + 1 < CategoryIds.Length ? "," : string.Empty);
        }
        json.AppendLine("  ],");
        json.AppendLine("  \"dpiMatrix\": [");
        int[] dpiValues = new int[] { 100, 125, 150, 200 };
        int currentDpi = GetCurrentDpiScale();
        int observedDpi = 0;
        bool[] observedDpiFlags = new bool[dpiValues.Length];
        for (int index = 0; index < dpiValues.Length; index++)
        {
            bool dpiObserved = currentDpi == dpiValues[index] || WasDpiObserved(existingJson, dpiValues[index]);
            observedDpiFlags[index] = dpiObserved;
            if (dpiObserved) observedDpi++;
            json.AppendLine("    {");
            AppendInteger(json, "scalePercent", dpiValues[index], true, 3);
            AppendProperty(json, "status", dpiObserved ? "observed" : "pending", true, 3);
            AppendProperty(json, "evidence", currentDpi == dpiValues[index] ? "runtime-dpi=" + currentDpi : ExtractDpiEvidence(existingJson, dpiValues[index]), false, 3);
            json.Append("    }").AppendLine(index + 1 < dpiValues.Length ? "," : string.Empty);
        }
        json.AppendLine("  ],");
        json.AppendLine("  \"securityPromptMatrix\": [");
        int observedSecurityPrompts = 0;
        bool[] observedSecurityPromptFlags = new bool[SecurityPromptIds.Length];
        for (int index = 0; index < SecurityPromptIds.Length; index++)
        {
            bool securityObserved = WasSecurityPromptObserved(existingJson, SecurityPromptIds[index]);
            observedSecurityPromptFlags[index] = securityObserved;
            if (securityObserved) observedSecurityPrompts++;
            json.AppendLine("    {");
            AppendProperty(json, "securityPromptId", SecurityPromptIds[index], true, 3);
            AppendProperty(json, "securityPrompt", SecurityPromptNames[index], true, 3);
            AppendProperty(json, "status", securityObserved ? "observed" : "pending", true, 3);
            AppendProperty(json, "evidence", ExtractSecurityPromptEvidence(existingJson, SecurityPromptIds[index]), false, 3);
            json.Append("    }").AppendLine(index + 1 < SecurityPromptIds.Length ? "," : string.Empty);
        }
        json.AppendLine("  ],");
        json.AppendLine("  \"completion\": {");
        AppendInteger(json, "observedOsFamilies", observedOs, true, 2);
        AppendInteger(json, "requiredOsFamilies", OsFamilyIds.Length, true, 2);
        AppendInteger(json, "observedApplicationCategories", observed, true, 2);
        AppendInteger(json, "requiredApplicationCategories", CategoryIds.Length, true, 2);
        AppendInteger(json, "observedDpiScales", observedDpi, true, 2);
        AppendInteger(json, "requiredDpiScales", dpiValues.Length, true, 2);
        AppendInteger(json, "observedPrivilegeModes", observedPrivilege, true, 2);
        AppendInteger(json, "requiredPrivilegeModes", PrivilegeIds.Length, true, 2);
        AppendInteger(json, "observedSecurityPrompts", observedSecurityPrompts, true, 2);
        AppendInteger(json, "requiredSecurityPrompts", SecurityPromptIds.Length, true, 2);
        AppendBoolean(json, "releaseReady", observedOs == OsFamilyIds.Length && observed == CategoryIds.Length && observedDpi == dpiValues.Length && observedPrivilege == PrivilegeIds.Length && observedSecurityPrompts == SecurityPromptIds.Length, true, 2);
        AppendMissingEvidenceObject(json, observedOsFlags, observedCategoryFlags, observedDpiFlags, observedPrivilegeFlags, observedSecurityPromptFlags, dpiValues, false, 2);
        json.AppendLine("  }");
        json.AppendLine("}");
        System.IO.File.WriteAllText(outputJsonPath, json.ToString(), new System.Text.UTF8Encoding(false));

        string markdownPath = System.IO.Path.ChangeExtension(outputJsonPath, ".md");
        System.Text.StringBuilder markdown = new System.Text.StringBuilder();
        markdown.AppendLine("# AppIconChanger 现场验收 / Field Evidence");
        markdown.AppendLine();
        markdown.AppendLine("- Generated: `" + generated + "`");
        markdown.AppendLine("- Device ID: `" + GetDeviceId() + "`");
        markdown.AppendLine("- OS: `" + os + "`");
        markdown.AppendLine("- PowerShell required: `false`");
        markdown.AppendLine("- Current target: `" + (targetName.Length == 0 ? "<none>" : targetName) + "`");
        markdown.AppendLine("- Detection: `" + appKind + "`, risk `" + risk + "`");
        markdown.AppendLine();
        AppendEvidenceInstructions(markdown);
        AppendMissingEvidenceMarkdown(markdown, observedOsFlags, observedCategoryFlags, observedDpiFlags, observedPrivilegeFlags, observedSecurityPromptFlags, dpiValues);
        markdown.AppendLine("## Device Matrix / 设备矩阵");
        markdown.AppendLine();
        for (int index = 0; index < OsFamilyIds.Length; index++)
        {
            bool osObserved = string.Equals(osFamily, OsFamilyIds[index], System.StringComparison.OrdinalIgnoreCase) || WasOsObserved(existingJson, OsFamilyIds[index]);
            string evidence = osObserved
                ? FirstNonEmpty(ExtractOsEvidence(existingJson, OsFamilyIds[index]), string.Equals(osFamily, OsFamilyIds[index], System.StringComparison.OrdinalIgnoreCase) ? "device=" + GetDeviceId() : string.Empty)
                : string.Empty;
            markdown.AppendLine("- [" + (osObserved ? "x" : " ") + "] " + OsFamilyNames[index] + " (`" + OsFamilyIds[index] + "`)" + (osObserved ? " - observed" : "") + EvidenceSuffix(evidence));
        }
        markdown.AppendLine();
        markdown.AppendLine("## Privilege Matrix / 权限矩阵");
        markdown.AppendLine();
        for (int index = 0; index < PrivilegeIds.Length; index++)
        {
            bool matched = (administrator && PrivilegeIds[index] == "administrator") ||
                (!administrator && PrivilegeIds[index] == "standard-user");
            bool privilegeObserved = matched || WasPrivilegeObserved(existingJson, PrivilegeIds[index]);
            string evidence = privilegeObserved
                ? FirstNonEmpty(ExtractPrivilegeEvidence(existingJson, PrivilegeIds[index]), matched ? "device=" + GetDeviceId() + ";administrator=" + administrator.ToString().ToLowerInvariant() : string.Empty)
                : string.Empty;
            markdown.AppendLine("- [" + (privilegeObserved ? "x" : " ") + "] " + PrivilegeNames[index] + " (`" + PrivilegeIds[index] + "`)" + (privilegeObserved ? " - observed" : "") + EvidenceSuffix(evidence));
        }
        markdown.AppendLine();
        markdown.AppendLine("## Application Matrix / 应用矩阵");
        markdown.AppendLine();
        for (int index = 0; index < CategoryIds.Length; index++)
        {
            bool categoryObserved = MatchesCategory(CategoryIds[index], appKind, resolvedExe) || WasCategoryObserved(existingJson, CategoryIds[index]);
            string evidence = categoryObserved
                ? FirstNonEmpty(ExtractCategoryEvidence(existingJson, CategoryIds[index]), MatchesCategory(CategoryIds[index], appKind, resolvedExe) ? "kind=" + appKind + ";target=" + targetFingerprint : string.Empty)
                : string.Empty;
            markdown.AppendLine("- [" + (categoryObserved ? "x" : " ") + "] " + CategoryNames[index] + " (`" + CategoryIds[index] + "`)" + (categoryObserved ? " - observed" : "") + EvidenceSuffix(evidence));
        }
        markdown.AppendLine();
        markdown.AppendLine("## DPI Matrix / DPI 矩阵");
        markdown.AppendLine();
        foreach (int dpi in dpiValues)
        {
            bool dpiObserved = currentDpi == dpi || WasDpiObserved(existingJson, dpi);
            string evidence = dpiObserved
                ? FirstNonEmpty(ExtractDpiEvidence(existingJson, dpi), currentDpi == dpi ? "runtime-dpi=" + currentDpi.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty)
                : string.Empty;
            markdown.AppendLine("- [" + (dpiObserved ? "x" : " ") + "] " + dpi + "% - screenshot/evidence:" + EvidenceSuffix(evidence));
        }
        markdown.AppendLine();
        markdown.AppendLine("## Security Prompt Matrix / 安全提示矩阵");
        markdown.AppendLine();
        for (int index = 0; index < SecurityPromptIds.Length; index++)
        {
            bool securityObserved = WasSecurityPromptObserved(existingJson, SecurityPromptIds[index]);
            string evidence = securityObserved ? ExtractSecurityPromptEvidence(existingJson, SecurityPromptIds[index]) : string.Empty;
            markdown.AppendLine("- [" + (securityObserved ? "x" : " ") + "] " + SecurityPromptNames[index] + " (`" + SecurityPromptIds[index] + "`)" + (securityObserved ? " - observed" : "") + EvidenceSuffix(evidence));
        }
        System.IO.File.WriteAllText(markdownPath, markdown.ToString(), new System.Text.UTF8Encoding(false));
        return System.IO.Path.GetFullPath(outputJsonPath);
    }

    public static string Merge(string inputSpec, string outputJsonPath)
    {
        if (string.IsNullOrWhiteSpace(inputSpec)) throw new System.ArgumentException("Field evidence input path is empty.");
        if (string.IsNullOrWhiteSpace(outputJsonPath)) throw new System.ArgumentException("Merged field evidence output path is empty.");

        string[] files = ExpandEvidenceInputs(inputSpec);
        bool[] observedOs = new bool[OsFamilyIds.Length];
        string[] osEvidence = new string[OsFamilyIds.Length];
        bool[] observedPrivilege = new bool[PrivilegeIds.Length];
        string[] privilegeEvidence = new string[PrivilegeIds.Length];
        bool[] observedCategories = new bool[CategoryIds.Length];
        string[] categoryEvidence = new string[CategoryIds.Length];
        int[] dpiValues = new int[] { 100, 125, 150, 200 };
        bool[] observedDpi = new bool[dpiValues.Length];
        string[] dpiEvidence = new string[dpiValues.Length];
        bool[] observedSecurityPrompts = new bool[SecurityPromptIds.Length];
        string[] securityPromptEvidence = new string[SecurityPromptIds.Length];
        int validFiles = 0;

        foreach (string file in files)
        {
            string json;
            if (!TryReadSupportedEvidenceFile(file, out json)) continue;
            validFiles++;

            for (int index = 0; index < OsFamilyIds.Length; index++)
            {
                bool observed = WasOsObserved(json, OsFamilyIds[index]);
                if (!observed)
                {
                    string family = GetWindowsFamily(ExtractStringProperty(json, "os"));
                    observed = string.Equals(family, OsFamilyIds[index], System.StringComparison.OrdinalIgnoreCase);
                }
                if (observed)
                {
                    observedOs[index] = true;
                    if (string.IsNullOrWhiteSpace(osEvidence[index]))
                    {
                        osEvidence[index] = FirstNonEmpty(ExtractOsEvidence(json, OsFamilyIds[index]), "source=" + SafeFileName(file));
                    }
                }
            }

            for (int index = 0; index < PrivilegeIds.Length; index++)
            {
                if (WasPrivilegeObserved(json, PrivilegeIds[index]))
                {
                    observedPrivilege[index] = true;
                    if (string.IsNullOrWhiteSpace(privilegeEvidence[index]))
                    {
                        privilegeEvidence[index] = FirstNonEmpty(ExtractPrivilegeEvidence(json, PrivilegeIds[index]), "source=" + SafeFileName(file));
                    }
                }
            }

            for (int index = 0; index < CategoryIds.Length; index++)
            {
                if (WasCategoryObserved(json, CategoryIds[index]))
                {
                    observedCategories[index] = true;
                    if (string.IsNullOrWhiteSpace(categoryEvidence[index]))
                    {
                        categoryEvidence[index] = FirstNonEmpty(ExtractCategoryEvidence(json, CategoryIds[index]), "source=" + SafeFileName(file));
                    }
                }
            }

            for (int index = 0; index < dpiValues.Length; index++)
            {
                if (WasDpiObserved(json, dpiValues[index]))
                {
                    observedDpi[index] = true;
                    if (string.IsNullOrWhiteSpace(dpiEvidence[index]))
                    {
                        dpiEvidence[index] = FirstNonEmpty(ExtractDpiEvidence(json, dpiValues[index]), "source=" + SafeFileName(file));
                    }
                }
            }

            for (int index = 0; index < SecurityPromptIds.Length; index++)
            {
                if (WasSecurityPromptObserved(json, SecurityPromptIds[index]))
                {
                    observedSecurityPrompts[index] = true;
                    if (string.IsNullOrWhiteSpace(securityPromptEvidence[index]))
                    {
                        securityPromptEvidence[index] = FirstNonEmpty(ExtractSecurityPromptEvidence(json, SecurityPromptIds[index]), "source=" + SafeFileName(file));
                    }
                }
            }
        }

        if (validFiles == 0) throw new System.InvalidOperationException("No supported field evidence JSON files were found.");

        int osCount = CountTrue(observedOs);
        int privilegeCount = CountTrue(observedPrivilege);
        int categoryCount = CountTrue(observedCategories);
        int dpiCount = CountTrue(observedDpi);
        int securityPromptCount = CountTrue(observedSecurityPrompts);
        string parent = System.IO.Path.GetDirectoryName(outputJsonPath);
        if (!string.IsNullOrWhiteSpace(parent)) System.IO.Directory.CreateDirectory(parent);
        string generated = System.DateTime.Now.ToString("o");

        System.Text.StringBuilder jsonOut = new System.Text.StringBuilder();
        jsonOut.AppendLine("{");
        AppendProperty(jsonOut, "schema", "appiconchanger.field-evidence.v1", true, 1);
        AppendProperty(jsonOut, "generated", generated, true, 1);
        AppendProperty(jsonOut, "toolVersion", "0.3.2-beta-localization-v1", true, 1);
        AppendProperty(jsonOut, "deviceId", "merged-" + FingerprintText(inputSpec).Substring(0, 8), true, 1);
        AppendProperty(jsonOut, "os", "merged field evidence", true, 1);
        AppendBoolean(jsonOut, "is64BitOperatingSystem", System.Environment.Is64BitOperatingSystem, true, 1);
        AppendBoolean(jsonOut, "is64BitProcess", System.Environment.Is64BitProcess, true, 1);
        AppendBoolean(jsonOut, "administrator", IsAdministrator(), true, 1);
        AppendBoolean(jsonOut, "powerShellRequired", false, true, 1);
        AppendProperty(jsonOut, "packageSha256", ComputeFileSha256(System.Windows.Forms.Application.ExecutablePath), true, 1);
        jsonOut.AppendLine("  \"evidenceQualityPolicy\": {");
        AppendProperty(jsonOut, "releaseEvidence", "observed rows must include an artifact SHA256 or http/https evidence reference; auto-detection-only rows are not enough", true, 2);
        AppendProperty(jsonOut, "acceptedEvidence", "Use selftest-sha256=<64 hex>, screenshot-sha256=<64 hex>, diagnostics-sha256=<64 hex>, issuepackage-sha256=<64 hex>, or an http/https URL.", true, 2);
        AppendProperty(jsonOut, "rejectedEvidence", "Do not use raw local Windows paths, placeholder text, synthetic/sample/example/mock values, or notes such as 已截图 / 待填写.", false, 2);
        jsonOut.AppendLine("  },");
        jsonOut.AppendLine("  \"mergeSummary\": {");
        AppendInteger(jsonOut, "inputFiles", validFiles, false, 2);
        jsonOut.AppendLine("  },");
        jsonOut.AppendLine("  \"deviceMatrix\": [");
        for (int index = 0; index < OsFamilyIds.Length; index++)
        {
            jsonOut.AppendLine("    {");
            AppendProperty(jsonOut, "osFamilyId", OsFamilyIds[index], true, 3);
            AppendProperty(jsonOut, "osFamily", OsFamilyNames[index], true, 3);
            AppendProperty(jsonOut, "status", observedOs[index] ? "observed" : "pending", true, 3);
            AppendProperty(jsonOut, "evidence", osEvidence[index], false, 3);
            jsonOut.Append("    }").AppendLine(index + 1 < OsFamilyIds.Length ? "," : string.Empty);
        }
        jsonOut.AppendLine("  ],");
        jsonOut.AppendLine("  \"privilegeMatrix\": [");
        for (int index = 0; index < PrivilegeIds.Length; index++)
        {
            jsonOut.AppendLine("    {");
            AppendProperty(jsonOut, "privilegeId", PrivilegeIds[index], true, 3);
            AppendProperty(jsonOut, "privilege", PrivilegeNames[index], true, 3);
            AppendProperty(jsonOut, "status", observedPrivilege[index] ? "observed" : "pending", true, 3);
            AppendProperty(jsonOut, "evidence", privilegeEvidence[index], false, 3);
            jsonOut.Append("    }").AppendLine(index + 1 < PrivilegeIds.Length ? "," : string.Empty);
        }
        jsonOut.AppendLine("  ],");
        jsonOut.AppendLine("  \"currentTarget\": {");
        AppendBoolean(jsonOut, "provided", false, true, 2);
        AppendProperty(jsonOut, "name", string.Empty, true, 2);
        AppendProperty(jsonOut, "pathFingerprint", string.Empty, true, 2);
        AppendProperty(jsonOut, "appKind", "merged", true, 2);
        AppendProperty(jsonOut, "riskLevel", "unknown", false, 2);
        jsonOut.AppendLine("  },");
        jsonOut.AppendLine("  \"applicationMatrix\": [");
        for (int index = 0; index < CategoryIds.Length; index++)
        {
            jsonOut.AppendLine("    {");
            AppendProperty(jsonOut, "categoryId", CategoryIds[index], true, 3);
            AppendProperty(jsonOut, "category", CategoryNames[index], true, 3);
            AppendProperty(jsonOut, "status", observedCategories[index] ? "observed" : "pending", true, 3);
            AppendProperty(jsonOut, "evidence", categoryEvidence[index], true, 3);
            AppendProperty(jsonOut, "notes", string.Empty, false, 3);
            jsonOut.Append("    }").AppendLine(index + 1 < CategoryIds.Length ? "," : string.Empty);
        }
        jsonOut.AppendLine("  ],");
        jsonOut.AppendLine("  \"dpiMatrix\": [");
        for (int index = 0; index < dpiValues.Length; index++)
        {
            jsonOut.AppendLine("    {");
            AppendInteger(jsonOut, "scalePercent", dpiValues[index], true, 3);
            AppendProperty(jsonOut, "status", observedDpi[index] ? "observed" : "pending", true, 3);
            AppendProperty(jsonOut, "evidence", dpiEvidence[index], false, 3);
            jsonOut.Append("    }").AppendLine(index + 1 < dpiValues.Length ? "," : string.Empty);
        }
        jsonOut.AppendLine("  ],");
        jsonOut.AppendLine("  \"securityPromptMatrix\": [");
        for (int index = 0; index < SecurityPromptIds.Length; index++)
        {
            jsonOut.AppendLine("    {");
            AppendProperty(jsonOut, "securityPromptId", SecurityPromptIds[index], true, 3);
            AppendProperty(jsonOut, "securityPrompt", SecurityPromptNames[index], true, 3);
            AppendProperty(jsonOut, "status", observedSecurityPrompts[index] ? "observed" : "pending", true, 3);
            AppendProperty(jsonOut, "evidence", securityPromptEvidence[index], false, 3);
            jsonOut.Append("    }").AppendLine(index + 1 < SecurityPromptIds.Length ? "," : string.Empty);
        }
        jsonOut.AppendLine("  ],");
        jsonOut.AppendLine("  \"completion\": {");
        AppendInteger(jsonOut, "observedOsFamilies", osCount, true, 2);
        AppendInteger(jsonOut, "requiredOsFamilies", OsFamilyIds.Length, true, 2);
        AppendInteger(jsonOut, "observedApplicationCategories", categoryCount, true, 2);
        AppendInteger(jsonOut, "requiredApplicationCategories", CategoryIds.Length, true, 2);
        AppendInteger(jsonOut, "observedDpiScales", dpiCount, true, 2);
        AppendInteger(jsonOut, "requiredDpiScales", dpiValues.Length, true, 2);
        AppendInteger(jsonOut, "observedPrivilegeModes", privilegeCount, true, 2);
        AppendInteger(jsonOut, "requiredPrivilegeModes", PrivilegeIds.Length, true, 2);
        AppendInteger(jsonOut, "observedSecurityPrompts", securityPromptCount, true, 2);
        AppendInteger(jsonOut, "requiredSecurityPrompts", SecurityPromptIds.Length, true, 2);
        AppendBoolean(jsonOut, "releaseReady", osCount == OsFamilyIds.Length && categoryCount == CategoryIds.Length && dpiCount == dpiValues.Length && privilegeCount == PrivilegeIds.Length && securityPromptCount == SecurityPromptIds.Length, true, 2);
        AppendMissingEvidenceObject(jsonOut, observedOs, observedCategories, observedDpi, observedPrivilege, observedSecurityPrompts, dpiValues, false, 2);
        jsonOut.AppendLine("  }");
        jsonOut.AppendLine("}");
        System.IO.File.WriteAllText(outputJsonPath, jsonOut.ToString(), new System.Text.UTF8Encoding(false));
        WriteMarkdownSummary(outputJsonPath, generated, observedOs, observedCategories, observedDpi, observedPrivilege, observedSecurityPrompts, osEvidence, categoryEvidence, dpiEvidence, privilegeEvidence, securityPromptEvidence, dpiValues);
        return System.IO.Path.GetFullPath(outputJsonPath);
    }

    public static bool TryValidateReleaseEvidence(string path, out string reason)
    {
        reason = string.Empty;
        if (string.IsNullOrWhiteSpace(path))
        {
            reason = "no field evidence path was provided";
            return false;
        }
        if (!System.IO.File.Exists(path))
        {
            reason = "field evidence file does not exist";
            return false;
        }
        System.IO.FileInfo file = new System.IO.FileInfo(path);
        if (file.Length > 4 * 1024 * 1024)
        {
            reason = "field evidence file exceeds 4 MB";
            return false;
        }
        string json = System.IO.File.ReadAllText(path, System.Text.Encoding.UTF8);
        string quote = ((char)34).ToString();
        if (json.IndexOf(quote + "schema" + quote + ": " + quote + "appiconchanger.field-evidence.v1" + quote, System.StringComparison.Ordinal) < 0)
        {
            reason = "field evidence schema is missing or unsupported";
            return false;
        }
        if (json.IndexOf(quote + "powerShellRequired" + quote + ": false", System.StringComparison.Ordinal) < 0)
        {
            reason = "field evidence does not confirm the native runtime boundary";
            return false;
        }
        if (!HasIntegerProperty(json, "requiredOsFamilies", 2) ||
            !HasIntegerProperty(json, "requiredApplicationCategories", 6) ||
            !HasIntegerProperty(json, "requiredDpiScales", 4) ||
            !HasIntegerProperty(json, "requiredPrivilegeModes", 2) ||
            !HasIntegerProperty(json, "requiredSecurityPrompts", 2))
        {
            reason = "field evidence matrix requirements are incomplete";
            return false;
        }
        if (!HasBooleanProperty(json, "releaseReady", true))
        {
            reason = BuildMissingFieldEvidenceReason(json);
            return false;
        }
        if (!HasReleaseEvidenceQuality(json, out reason))
        {
            return false;
        }
        reason = "ready";
        return true;
    }

    public static void AppendMissingEvidenceDetailsJson(System.Text.StringBuilder json, string fieldEvidencePath, bool comma, int indent)
    {
        AppendMissingEvidenceDetailsJson(json, "FieldEvidenceMissingDetails", fieldEvidencePath, comma, indent);
    }

    public static void AppendMissingEvidenceDetailsJson(System.Text.StringBuilder json, string propertyName, string fieldEvidencePath, bool comma, int indent)
    {
        string evidenceJson = string.Empty;
        if (!string.IsNullOrWhiteSpace(fieldEvidencePath) && System.IO.File.Exists(fieldEvidencePath))
        {
            System.IO.FileInfo file = new System.IO.FileInfo(fieldEvidencePath);
            if (file.Length <= 4 * 1024 * 1024)
            {
                evidenceJson = System.IO.File.ReadAllText(fieldEvidencePath, System.Text.Encoding.UTF8);
            }
        }

        int[] dpiValues = new int[] { 100, 125, 150, 200 };
        bool[] observedOs = new bool[OsFamilyIds.Length];
        bool[] observedCategories = new bool[CategoryIds.Length];
        bool[] observedDpi = new bool[dpiValues.Length];
        bool[] observedPrivilege = new bool[PrivilegeIds.Length];
        bool[] observedSecurityPrompts = new bool[SecurityPromptIds.Length];

        for (int index = 0; index < OsFamilyIds.Length; index++)
        {
            observedOs[index] = WasOsObserved(evidenceJson, OsFamilyIds[index]);
        }
        for (int index = 0; index < CategoryIds.Length; index++)
        {
            observedCategories[index] = WasCategoryObserved(evidenceJson, CategoryIds[index]);
        }
        for (int index = 0; index < dpiValues.Length; index++)
        {
            observedDpi[index] = WasDpiObserved(evidenceJson, dpiValues[index]);
        }
        for (int index = 0; index < PrivilegeIds.Length; index++)
        {
            observedPrivilege[index] = WasPrivilegeObserved(evidenceJson, PrivilegeIds[index]);
        }
        for (int index = 0; index < SecurityPromptIds.Length; index++)
        {
            observedSecurityPrompts[index] = WasSecurityPromptObserved(evidenceJson, SecurityPromptIds[index]);
        }

        AppendMissingEvidenceObject(json, propertyName, observedOs, observedCategories, observedDpi, observedPrivilege, observedSecurityPrompts, dpiValues, comma, indent);
    }

    public static string AttachEvidence(string inputJsonPath, string matrix, string itemId, string artifactOrUrl, string outputJsonPath)
    {
        if (string.IsNullOrWhiteSpace(inputJsonPath)) throw new System.ArgumentException("Field evidence JSON path is empty.");
        if (string.IsNullOrWhiteSpace(matrix)) throw new System.ArgumentException("Field evidence matrix is empty.");
        if (string.IsNullOrWhiteSpace(itemId)) throw new System.ArgumentException("Field evidence item id is empty.");
        if (string.IsNullOrWhiteSpace(artifactOrUrl)) throw new System.ArgumentException("Evidence artifact or URL is empty.");
        if (!System.IO.File.Exists(inputJsonPath)) throw new System.IO.FileNotFoundException("Field evidence JSON was not found.", inputJsonPath);

        string json = System.IO.File.ReadAllText(inputJsonPath, System.Text.Encoding.UTF8);
        if (json.IndexOf("\"schema\": \"appiconchanger.field-evidence.v1\"", System.StringComparison.Ordinal) < 0)
            throw new System.InvalidOperationException("Field evidence schema is missing or unsupported.");

        string normalizedMatrix = matrix.Trim().ToLowerInvariant();
        string normalizedItem = itemId.Trim();
        int objectStart;
        int objectEnd;
        if (normalizedMatrix == "os" || normalizedMatrix == "device" || normalizedMatrix == "devicematrix")
        {
            if (!FindObjectBlockRange(json, "osFamilyId", normalizedItem, out objectStart, out objectEnd))
                throw new System.InvalidOperationException("OS field evidence item was not found: " + normalizedItem);
        }
        else if (normalizedMatrix == "privilege" || normalizedMatrix == "privilegematrix" || normalizedMatrix == "permission")
        {
            if (!FindObjectBlockRange(json, "privilegeId", normalizedItem, out objectStart, out objectEnd))
                throw new System.InvalidOperationException("Privilege field evidence item was not found: " + normalizedItem);
        }
        else if (normalizedMatrix == "app" || normalizedMatrix == "application" || normalizedMatrix == "applicationmatrix" || normalizedMatrix == "category")
        {
            if (!FindObjectBlockRange(json, "categoryId", normalizedItem, out objectStart, out objectEnd))
                throw new System.InvalidOperationException("Application field evidence item was not found: " + normalizedItem);
        }
        else if (normalizedMatrix == "dpi" || normalizedMatrix == "dpimatrix")
        {
            int dpi;
            if (!System.Int32.TryParse(normalizedItem.TrimEnd('%'), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out dpi))
                throw new System.InvalidOperationException("DPI field evidence item must be 100, 125, 150 or 200.");
            if (!FindNumericObjectBlockRange(json, "scalePercent", dpi, out objectStart, out objectEnd))
                throw new System.InvalidOperationException("DPI field evidence item was not found: " + normalizedItem);
        }
        else if (normalizedMatrix == "security" || normalizedMatrix == "securityprompt" || normalizedMatrix == "securitypromptmatrix")
        {
            if (!FindObjectBlockRange(json, "securityPromptId", normalizedItem, out objectStart, out objectEnd))
                throw new System.InvalidOperationException("Security prompt field evidence item was not found: " + normalizedItem);
        }
        else
        {
            throw new System.InvalidOperationException("Unsupported field evidence matrix: " + matrix + ". Use os, privilege, app, dpi or security.");
        }

        string block = json.Substring(objectStart, objectEnd - objectStart + 1);
        string existingEvidence = ExtractStringProperty(block, "evidence");
        string reference = BuildEvidenceReference(artifactOrUrl);
        string combinedEvidence = (IsWeakEvidence(existingEvidence) || IsPlaceholderEvidence(existingEvidence))
            ? reference
            : existingEvidence + ";" + reference;
        block = ReplaceStringProperty(block, "status", "observed");
        block = ReplaceStringProperty(block, "evidence", combinedEvidence);

        string updated = json.Substring(0, objectStart) + block + json.Substring(objectEnd + 1);
        updated = RecomputeCompletion(updated);
        string output = string.IsNullOrWhiteSpace(outputJsonPath) ? inputJsonPath : outputJsonPath;
        string parent = System.IO.Path.GetDirectoryName(output);
        if (!string.IsNullOrWhiteSpace(parent)) System.IO.Directory.CreateDirectory(parent);
        System.IO.File.WriteAllText(output, updated, new System.Text.UTF8Encoding(false));
        WriteMarkdownSummaryFromJson(output, updated);
        return System.IO.Path.GetFullPath(output);
    }

    public static string GetDeviceId()
    {
        return FingerprintText(System.Environment.MachineName + "|" + GetOsDescription()).Substring(0, 12);
    }

    public static void SelfTest()
    {
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AppIconChanger-NativeFieldEvidence-Test-" + System.Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(root);
        try
        {
            string path = System.IO.Path.Combine(root, "field.json");
            string flutterRoot = System.IO.Path.Combine(root, "Flutter Demo");
            string flutterExe = System.IO.Path.Combine(flutterRoot, "Demo.exe");
            string flutterAssets = System.IO.Path.Combine(flutterRoot, "data", "flutter_assets", "assets", "images");
            System.IO.Directory.CreateDirectory(flutterAssets);
            System.IO.File.Copy(System.Windows.Forms.Application.ExecutablePath, flutterExe);
            using (System.Drawing.Bitmap bitmap = new System.Drawing.Bitmap(16, 16))
            {
                bitmap.Save(System.IO.Path.Combine(flutterAssets, "icon.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
            Export(flutterExe, path, "Off");
            Export(System.Windows.Forms.Application.ExecutablePath, path, "Off");
            string text = System.IO.File.ReadAllText(path);
            if (text.IndexOf("appiconchanger.field-evidence.v1", System.StringComparison.Ordinal) < 0 ||
                text.IndexOf("\"powerShellRequired\": false", System.StringComparison.Ordinal) < 0 ||
                text.IndexOf("\"requiredOsFamilies\": 2", System.StringComparison.Ordinal) < 0 ||
                text.IndexOf("\"requiredApplicationCategories\": 6", System.StringComparison.Ordinal) < 0 ||
                text.IndexOf("\"requiredDpiScales\": 4", System.StringComparison.Ordinal) < 0 ||
                text.IndexOf("\"missingEvidence\": {", System.StringComparison.Ordinal) < 0 ||
                text.IndexOf("\"app\": [", System.StringComparison.Ordinal) < 0 ||
                text.IndexOf("\"observedApplicationCategories\": 2", System.StringComparison.Ordinal) < 0 ||
                text.IndexOf(System.Windows.Forms.Application.ExecutablePath, System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                throw new System.InvalidOperationException("Native field evidence JSON is incomplete, does not preserve cumulative categories, or exposes the raw target path.");
            }
            if (!System.IO.File.Exists(System.IO.Path.ChangeExtension(path, ".md")))
                throw new System.InvalidOperationException("Native field evidence Markdown was not created.");
            string markdownText = System.IO.File.ReadAllText(System.IO.Path.ChangeExtension(path, ".md"));
            if (markdownText.IndexOf("Strong Evidence Format", System.StringComparison.Ordinal) < 0 ||
                markdownText.IndexOf("Missing Evidence IDs", System.StringComparison.Ordinal) < 0 ||
                markdownText.IndexOf("Use GUI `附加证据`", System.StringComparison.Ordinal) < 0 ||
                markdownText.IndexOf("screenshot-sha256=<64 hex>", System.StringComparison.Ordinal) < 0 ||
                markdownText.IndexOf("Raw Windows paths are rejected", System.StringComparison.Ordinal) < 0)
            {
                throw new System.InvalidOperationException("Native field evidence Markdown does not explain release evidence quality requirements.");
            }

            System.Text.StringBuilder missingDetails = new System.Text.StringBuilder();
            AppendMissingEvidenceDetailsJson(missingDetails, null, false, 0);
            string missingDetailsText = missingDetails.ToString();
            if (missingDetailsText.IndexOf("\"FieldEvidenceMissingDetails\": {", System.StringComparison.Ordinal) < 0 ||
                missingDetailsText.IndexOf("\"windows-10\"", System.StringComparison.Ordinal) < 0 ||
                missingDetailsText.IndexOf("\"standard-software\"", System.StringComparison.Ordinal) < 0 ||
                missingDetailsText.IndexOf("\"100\"", System.StringComparison.Ordinal) < 0 ||
                missingDetailsText.IndexOf("\"standard-user\"", System.StringComparison.Ordinal) < 0 ||
                missingDetailsText.IndexOf("\"smartscreen-defender\"", System.StringComparison.Ordinal) < 0)
            {
                throw new System.InvalidOperationException("Native field evidence missing-details JSON does not expose machine-readable release gaps.");
            }

            string syntheticRoot = System.IO.Path.Combine(root, "synthetic");
            System.IO.Directory.CreateDirectory(syntheticRoot);
            WriteSyntheticEvidence(System.IO.Path.Combine(syntheticRoot, "win10.json"), "windows-10", new int[] { 0, 1, 2 }, new int[] { 100, 125 }, 0, new int[] { 0 });
            WriteSyntheticEvidence(System.IO.Path.Combine(syntheticRoot, "win11.json"), "windows-11", new int[] { 3, 4, 5 }, new int[] { 150, 200 }, 1, new int[] { 1 });
            string merged = System.IO.Path.Combine(root, "merged.json");
            Merge(syntheticRoot, merged);
            string reason;
            if (!TryValidateReleaseEvidence(merged, out reason))
                throw new System.InvalidOperationException("Native field evidence merge did not produce release-ready evidence: " + reason);
            string mergedText = System.IO.File.ReadAllText(merged);
            if (mergedText.IndexOf("\"packageSha256\"", System.StringComparison.Ordinal) < 0 ||
                mergedText.IndexOf("C:\\", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                throw new System.InvalidOperationException("Native field evidence merge is missing package identity or exposes a raw path.");
            }
            string weak = System.IO.Path.Combine(root, "weak-evidence.json");
            string evidenceToken = "\"evidence\": \"";
            int evidenceIndex = mergedText.IndexOf(evidenceToken, System.StringComparison.Ordinal);
            if (evidenceIndex < 0) throw new System.InvalidOperationException("Native field evidence self-test could not build a weak evidence fixture.");
            int evidenceValueStart = evidenceIndex + evidenceToken.Length;
            int evidenceValueEnd = mergedText.IndexOf('"', evidenceValueStart);
            if (evidenceValueEnd < 0) throw new System.InvalidOperationException("Native field evidence self-test could not locate the weak evidence value.");
            string weakText = mergedText.Substring(0, evidenceValueStart) + mergedText.Substring(evidenceValueEnd);
            System.IO.File.WriteAllText(weak, weakText, new System.Text.UTF8Encoding(false));
            if (TryValidateReleaseEvidence(weak, out reason) ||
                reason.IndexOf("quality", System.StringComparison.OrdinalIgnoreCase) < 0)
            {
                throw new System.InvalidOperationException("Native field evidence validation accepted releaseReady=true with missing evidence detail.");
            }

            string placeholder = System.IO.Path.Combine(root, "placeholder-evidence.json");
            string placeholderText = mergedText.Substring(0, evidenceValueStart) + "synthetic" + mergedText.Substring(evidenceValueEnd);
            System.IO.File.WriteAllText(placeholder, placeholderText, new System.Text.UTF8Encoding(false));
            if (TryValidateReleaseEvidence(placeholder, out reason) ||
                reason.IndexOf("placeholder", System.StringComparison.OrdinalIgnoreCase) < 0)
            {
                throw new System.InvalidOperationException("Native field evidence validation accepted placeholder evidence.");
            }

            string incomplete = System.IO.Path.Combine(root, "incomplete.json");
            WriteSyntheticEvidence(incomplete, "windows-10", new int[] { 0, 1, 2 }, new int[] { 100, 125 }, 0, new int[] { 0 });
            if (TryValidateReleaseEvidence(incomplete, out reason) ||
                reason.IndexOf("Windows 11", System.StringComparison.OrdinalIgnoreCase) < 0 ||
                reason.IndexOf("browser-pwa", System.StringComparison.OrdinalIgnoreCase) < 0 ||
                reason.IndexOf("150%", System.StringComparison.OrdinalIgnoreCase) < 0 ||
                reason.IndexOf("administrator", System.StringComparison.OrdinalIgnoreCase) < 0 ||
                reason.IndexOf("uac-cancel", System.StringComparison.OrdinalIgnoreCase) < 0)
            {
                throw new System.InvalidOperationException("Native field evidence validation did not explain missing OS, app category, DPI, privilege and security evidence.");
            }

            string attachArtifact = System.IO.Path.Combine(root, "real screenshot.png");
            using (System.Drawing.Bitmap bitmap = new System.Drawing.Bitmap(8, 8))
            {
                bitmap.Save(attachArtifact, System.Drawing.Imaging.ImageFormat.Png);
            }
            AttachEvidence(incomplete, "app", "browser-pwa", attachArtifact, string.Empty);
            AttachEvidence(incomplete, "privilege", "administrator", attachArtifact, string.Empty);
            AttachEvidence(incomplete, "security", "uac-cancel", attachArtifact, string.Empty);
            string attachedText = System.IO.File.ReadAllText(incomplete);
            if (attachedText.IndexOf("screenshot-sha256=", System.StringComparison.OrdinalIgnoreCase) < 0 ||
                attachedText.IndexOf(attachArtifact, System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                !WasCategoryObserved(attachedText, "browser-pwa") ||
                !WasPrivilegeObserved(attachedText, "administrator") ||
                !WasSecurityPromptObserved(attachedText, "uac-cancel"))
            {
                throw new System.InvalidOperationException("Native field evidence attach did not add privacy-safe strong evidence.");
            }
        }
        finally
        {
            try { if (System.IO.Directory.Exists(root)) System.IO.Directory.Delete(root, true); } catch { }
        }
    }

    private static bool MatchesCategory(string category, string appKind, string resolvedExe)
    {
        if (category == "flutter") return appKind == "flutter";
        if (category == "electron-squirrel") return appKind == "squirrel";
        if (category == "browser-pwa") return appKind == "chrome-pwa" || appKind == "edge-pwa";
        if (category == "wsl-system-launcher") return appKind == "wsl-ollama" || appKind == "system-launcher" || appKind == "protected-system-exe";
        bool programFiles = IsUnderProgramFiles(resolvedExe);
        if (category == "program-files") return programFiles;
        if (category == "standard-software") return (appKind == "standard-lnk" || appKind == "standard-exe" || appKind == "generic-assets") && !programFiles;
        return false;
    }

    private static bool WasCategoryObserved(string json, string categoryId)
    {
        string block = FindObjectBlock(json, "categoryId", categoryId);
        return string.Equals(ExtractStringProperty(block, "status"), "observed", System.StringComparison.OrdinalIgnoreCase);
    }

    private static bool WasOsObserved(string json, string osFamilyId)
    {
        string block = FindObjectBlock(json, "osFamilyId", osFamilyId);
        return string.Equals(ExtractStringProperty(block, "status"), "observed", System.StringComparison.OrdinalIgnoreCase);
    }

    private static string ExtractOsEvidence(string json, string osFamilyId)
    {
        return ExtractStringProperty(FindObjectBlock(json, "osFamilyId", osFamilyId), "evidence");
    }

    private static string ExtractCategoryEvidence(string json, string categoryId)
    {
        return ExtractStringProperty(FindObjectBlock(json, "categoryId", categoryId), "evidence");
    }

    private static bool WasDpiObserved(string json, int dpi)
    {
        string block = FindNumericObjectBlock(json, "scalePercent", dpi);
        return string.Equals(ExtractStringProperty(block, "status"), "observed", System.StringComparison.OrdinalIgnoreCase);
    }

    private static string ExtractDpiEvidence(string json, int dpi)
    {
        return ExtractStringProperty(FindNumericObjectBlock(json, "scalePercent", dpi), "evidence");
    }

    private static bool WasPrivilegeObserved(string json, string privilegeId)
    {
        string block = FindObjectBlock(json, "privilegeId", privilegeId);
        return string.Equals(ExtractStringProperty(block, "status"), "observed", System.StringComparison.OrdinalIgnoreCase);
    }

    private static string ExtractPrivilegeEvidence(string json, string privilegeId)
    {
        return ExtractStringProperty(FindObjectBlock(json, "privilegeId", privilegeId), "evidence");
    }

    private static bool WasSecurityPromptObserved(string json, string securityPromptId)
    {
        string block = FindObjectBlock(json, "securityPromptId", securityPromptId);
        return string.Equals(ExtractStringProperty(block, "status"), "observed", System.StringComparison.OrdinalIgnoreCase);
    }

    private static string ExtractSecurityPromptEvidence(string json, string securityPromptId)
    {
        return ExtractStringProperty(FindObjectBlock(json, "securityPromptId", securityPromptId), "evidence");
    }

    private static string BuildMissingFieldEvidenceReason(string json)
    {
        System.Collections.Generic.List<string> missingOs = new System.Collections.Generic.List<string>();
        for (int index = 0; index < OsFamilyIds.Length; index++)
        {
            if (!WasOsObserved(json, OsFamilyIds[index]))
            {
                missingOs.Add(OsFamilyNames[index] + " (" + OsFamilyIds[index] + ")");
            }
        }

        System.Collections.Generic.List<string> missingCategories = new System.Collections.Generic.List<string>();
        for (int index = 0; index < CategoryIds.Length; index++)
        {
            if (!WasCategoryObserved(json, CategoryIds[index]))
            {
                missingCategories.Add(CategoryNames[index] + " (" + CategoryIds[index] + ")");
            }
        }

        System.Collections.Generic.List<string> missingPrivilege = new System.Collections.Generic.List<string>();
        for (int index = 0; index < PrivilegeIds.Length; index++)
        {
            if (!WasPrivilegeObserved(json, PrivilegeIds[index]))
            {
                missingPrivilege.Add(PrivilegeNames[index] + " (" + PrivilegeIds[index] + ")");
            }
        }

        int[] dpiValues = new int[] { 100, 125, 150, 200 };
        System.Collections.Generic.List<string> missingDpi = new System.Collections.Generic.List<string>();
        foreach (int dpi in dpiValues)
        {
            if (!WasDpiObserved(json, dpi))
            {
                missingDpi.Add(dpi.ToString(System.Globalization.CultureInfo.InvariantCulture) + "%");
            }
        }

        System.Collections.Generic.List<string> missingSecurityPrompts = new System.Collections.Generic.List<string>();
        for (int index = 0; index < SecurityPromptIds.Length; index++)
        {
            if (!WasSecurityPromptObserved(json, SecurityPromptIds[index]))
            {
                missingSecurityPrompts.Add(SecurityPromptNames[index] + " (" + SecurityPromptIds[index] + ")");
            }
        }

        System.Collections.Generic.List<string> parts = new System.Collections.Generic.List<string>();
        if (missingOs.Count > 0) parts.Add("missing OS: " + JoinText(missingOs));
        if (missingCategories.Count > 0) parts.Add("missing application categories: " + JoinText(missingCategories));
        if (missingDpi.Count > 0) parts.Add("missing DPI: " + JoinText(missingDpi));
        if (missingPrivilege.Count > 0) parts.Add("missing privilege modes: " + JoinText(missingPrivilege));
        if (missingSecurityPrompts.Count > 0) parts.Add("missing security prompts: " + JoinText(missingSecurityPrompts));
        return parts.Count == 0
            ? "field evidence is marked not release-ready"
            : JoinText(parts);
    }

    private static bool HasReleaseEvidenceQuality(string json, out string reason)
    {
        System.Collections.Generic.List<string> problems = new System.Collections.Generic.List<string>();
        string packageSha = ExtractStringProperty(json, "packageSha256");
        if (!IsSha256Hex(packageSha))
        {
            problems.Add("missing package SHA256");
        }
        if (ContainsRawPath(json))
        {
            problems.Add("raw Windows path found");
        }

        for (int index = 0; index < OsFamilyIds.Length; index++)
        {
            if (WasOsObserved(json, OsFamilyIds[index]))
            {
                AddEvidenceQualityProblem(problems, "OS evidence: " + OsFamilyNames[index], ExtractOsEvidence(json, OsFamilyIds[index]));
            }
        }

        for (int index = 0; index < CategoryIds.Length; index++)
        {
            if (WasCategoryObserved(json, CategoryIds[index]))
            {
                AddEvidenceQualityProblem(problems, "app evidence: " + CategoryIds[index], ExtractCategoryEvidence(json, CategoryIds[index]));
            }
        }

        for (int index = 0; index < PrivilegeIds.Length; index++)
        {
            if (WasPrivilegeObserved(json, PrivilegeIds[index]))
            {
                AddEvidenceQualityProblem(problems, "privilege evidence: " + PrivilegeIds[index], ExtractPrivilegeEvidence(json, PrivilegeIds[index]));
            }
        }

        int[] dpiValues = new int[] { 100, 125, 150, 200 };
        foreach (int dpi in dpiValues)
        {
            if (WasDpiObserved(json, dpi))
            {
                AddEvidenceQualityProblem(problems, "DPI evidence: " + dpi.ToString(System.Globalization.CultureInfo.InvariantCulture) + "%", ExtractDpiEvidence(json, dpi));
            }
        }

        for (int index = 0; index < SecurityPromptIds.Length; index++)
        {
            if (WasSecurityPromptObserved(json, SecurityPromptIds[index]))
            {
                AddEvidenceQualityProblem(problems, "security prompt evidence: " + SecurityPromptIds[index], ExtractSecurityPromptEvidence(json, SecurityPromptIds[index]));
            }
        }

        reason = problems.Count == 0
            ? "ready"
            : "field evidence quality is incomplete: " + JoinText(problems);
        return problems.Count == 0;
    }

    private static void AddEvidenceQualityProblem(System.Collections.Generic.List<string> problems, string label, string evidence)
    {
        if (IsWeakEvidence(evidence))
        {
            problems.Add("missing " + label);
            return;
        }
        if (IsPlaceholderEvidence(evidence))
        {
            problems.Add("placeholder " + label);
            return;
        }
        if (!HasStrongEvidenceReference(evidence))
        {
            problems.Add(label + " lacks artifact SHA256 or URL");
        }
    }

    private static bool IsWeakEvidence(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;
        string text = value.Trim();
        return string.Equals(text, "<none>", System.StringComparison.OrdinalIgnoreCase) ||
            string.Equals(text, "pending", System.StringComparison.OrdinalIgnoreCase) ||
            string.Equals(text, "unavailable", System.StringComparison.OrdinalIgnoreCase) ||
            string.Equals(text, "n/a", System.StringComparison.OrdinalIgnoreCase) ||
            string.Equals(text, "na", System.StringComparison.OrdinalIgnoreCase) ||
            string.Equals(text, "todo", System.StringComparison.OrdinalIgnoreCase) ||
            string.Equals(text, "tbd", System.StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPlaceholderEvidence(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;
        string text = value.Trim().ToLowerInvariant();
        string[] tokens = new string[]
        {
            "synthetic",
            "sample",
            "example",
            "mock",
            "placeholder",
            "fill me",
            "todo",
            "tbd",
            "pending",
            "待记录",
            "待填写",
            "填入",
            "已测试",
            "已截图",
            "见桌面"
        };
        foreach (string token in tokens)
        {
            if (text == token || text.IndexOf(token, System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
        }
        return false;
    }

    private static bool HasStrongEvidenceReference(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        string text = value.Trim();
        if (System.Text.RegularExpressions.Regex.IsMatch(text, @"(?i)\bhttps?://\S+")) return true;
        if (System.Text.RegularExpressions.Regex.IsMatch(text, @"(?i)\b[a-z0-9_.-]*sha256\s*[:=]\s*[a-f0-9]{64}\b")) return true;
        return false;
    }

    private static bool IsSha256Hex(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        return System.Text.RegularExpressions.Regex.IsMatch(value.Trim(), @"(?i)^[a-f0-9]{64}$");
    }

    private static bool ContainsRawPath(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        return System.Text.RegularExpressions.Regex.IsMatch(value, @"(?i)(^|[^A-Z])[A-Z]:\\\\|(^|[^\\])\\\\\\\\[^\\]+\\\\");
    }


    private static string JoinText(System.Collections.Generic.List<string> values)
    {
        if (values == null || values.Count == 0) return string.Empty;
        System.Text.StringBuilder text = new System.Text.StringBuilder();
        for (int index = 0; index < values.Count; index++)
        {
            if (index > 0) text.Append("; ");
            text.Append(values[index]);
        }
        return text.ToString();
    }

    private static bool HasIntegerProperty(string json, string name, int expected)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        string pattern = "\"" + System.Text.RegularExpressions.Regex.Escape(name) + "\"\\s*:\\s*" + expected.ToString(System.Globalization.CultureInfo.InvariantCulture) + "(\\D|$)";
        return System.Text.RegularExpressions.Regex.IsMatch(json, pattern);
    }

    private static bool HasBooleanProperty(string json, string name, bool expected)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        string pattern = "\"" + System.Text.RegularExpressions.Regex.Escape(name) + "\"\\s*:\\s*" + (expected ? "true" : "false") + "(\\W|$)";
        return System.Text.RegularExpressions.Regex.IsMatch(json, pattern);
    }

    private static string[] ExpandEvidenceInputs(string inputSpec)
    {
        System.Collections.Generic.List<string> files = new System.Collections.Generic.List<string>();
        string[] parts = inputSpec.Split(new char[] { ';' }, System.StringSplitOptions.RemoveEmptyEntries);
        foreach (string raw in parts)
        {
            string item = raw.Trim().Trim('"');
            if (item.Length == 0) continue;
            if (System.IO.Directory.Exists(item))
            {
                foreach (string path in System.IO.Directory.GetFiles(item, "*.json", System.IO.SearchOption.AllDirectories))
                {
                    files.Add(path);
                }
            }
            else if (System.IO.File.Exists(item))
            {
                files.Add(item);
            }
        }
        return files.ToArray();
    }

    private static bool TryReadSupportedEvidenceFile(string path, out string json)
    {
        json = string.Empty;
        try
        {
            System.IO.FileInfo file = new System.IO.FileInfo(path);
            if (file.Length > 4 * 1024 * 1024) return false;
            string text = System.IO.File.ReadAllText(path, System.Text.Encoding.UTF8);
            if (text.IndexOf("\"schema\": \"appiconchanger.field-evidence.v1\"", System.StringComparison.Ordinal) < 0) return false;
            if (text.IndexOf("\"powerShellRequired\": false", System.StringComparison.Ordinal) < 0) return false;
            json = text;
            return true;
        }
        catch { return false; }
    }

    private static int CountTrue(bool[] values)
    {
        int count = 0;
        foreach (bool value in values) if (value) count++;
        return count;
    }

    private static string FirstNonEmpty(string first, string fallback)
    {
        return string.IsNullOrWhiteSpace(first) ? (fallback ?? string.Empty) : first;
    }

    private static void WriteMarkdownSummary(
        string outputJsonPath,
        string generated,
        bool[] observedOs,
        bool[] observedCategories,
        bool[] observedDpi,
        bool[] observedPrivilege,
        bool[] observedSecurityPrompts,
        string[] osEvidence,
        string[] categoryEvidence,
        string[] dpiEvidence,
        string[] privilegeEvidence,
        string[] securityPromptEvidence,
        int[] dpiValues)
    {
        string markdownPath = System.IO.Path.ChangeExtension(outputJsonPath, ".md");
        System.Text.StringBuilder markdown = new System.Text.StringBuilder();
        markdown.AppendLine("# AppIconChanger 合并现场验收 / Merged Field Evidence");
        markdown.AppendLine();
        markdown.AppendLine("- Generated: `" + generated + "`");
        markdown.AppendLine("- PowerShell required: `false`");
        markdown.AppendLine();
        AppendEvidenceInstructions(markdown);
        AppendMissingEvidenceMarkdown(markdown, observedOs, observedCategories, observedDpi, observedPrivilege, observedSecurityPrompts, dpiValues);
        markdown.AppendLine("## Device Matrix / 设备矩阵");
        markdown.AppendLine();
        for (int index = 0; index < OsFamilyIds.Length; index++)
        {
            markdown.AppendLine("- [" + (observedOs[index] ? "x" : " ") + "] " + OsFamilyNames[index] + " (`" + OsFamilyIds[index] + "`) - " + FirstNonEmpty(osEvidence[index], "pending") + EvidenceSuffix(osEvidence[index]));
        }
        markdown.AppendLine();
        markdown.AppendLine("## Privilege Matrix / 权限矩阵");
        markdown.AppendLine();
        for (int index = 0; index < PrivilegeIds.Length; index++)
        {
            markdown.AppendLine("- [" + (observedPrivilege[index] ? "x" : " ") + "] " + PrivilegeNames[index] + " (`" + PrivilegeIds[index] + "`) - " + FirstNonEmpty(privilegeEvidence[index], "pending") + EvidenceSuffix(privilegeEvidence[index]));
        }
        markdown.AppendLine();
        markdown.AppendLine("## Application Matrix / 应用矩阵");
        markdown.AppendLine();
        for (int index = 0; index < CategoryIds.Length; index++)
        {
            markdown.AppendLine("- [" + (observedCategories[index] ? "x" : " ") + "] " + CategoryNames[index] + " (`" + CategoryIds[index] + "`) - " + FirstNonEmpty(categoryEvidence[index], "pending") + EvidenceSuffix(categoryEvidence[index]));
        }
        markdown.AppendLine();
        markdown.AppendLine("## DPI Matrix / DPI 矩阵");
        markdown.AppendLine();
        for (int index = 0; index < dpiValues.Length; index++)
        {
            markdown.AppendLine("- [" + (observedDpi[index] ? "x" : " ") + "] " + dpiValues[index] + "% - " + FirstNonEmpty(dpiEvidence[index], "pending") + EvidenceSuffix(dpiEvidence[index]));
        }
        markdown.AppendLine();
        markdown.AppendLine("## Security Prompt Matrix / 安全提示矩阵");
        markdown.AppendLine();
        for (int index = 0; index < SecurityPromptIds.Length; index++)
        {
            markdown.AppendLine("- [" + (observedSecurityPrompts[index] ? "x" : " ") + "] " + SecurityPromptNames[index] + " (`" + SecurityPromptIds[index] + "`) - " + FirstNonEmpty(securityPromptEvidence[index], "pending") + EvidenceSuffix(securityPromptEvidence[index]));
        }
        System.IO.File.WriteAllText(markdownPath, markdown.ToString(), new System.Text.UTF8Encoding(false));
    }

    private static void AppendEvidenceInstructions(System.Text.StringBuilder markdown)
    {
        markdown.AppendLine("## Strong Evidence Format / 强证据格式");
        markdown.AppendLine();
        markdown.AppendLine("- Accepted / 可通过: `selftest-sha256=<64 hex>`, `screenshot-sha256=<64 hex>`, `diagnostics-sha256=<64 hex>`, `issuepackage-sha256=<64 hex>`, or `https://...`.");
        markdown.AppendLine("- Rejected / 会被拒绝: raw `C:\\...` paths, `synthetic`, `sample`, `example`, `mock`, `placeholder`, `待填写`, `已截图`, or similar notes.");
        markdown.AppendLine("- For every checked row, save the supporting artifact first, then paste its SHA256 or shareable URL into that row's JSON `evidence` field before merging.");
        markdown.AppendLine("- 每个已勾选项都要先保存对应截图、自检 JSON、诊断或问题包，再把 SHA256 或可访问 URL 填回该项的 JSON `evidence` 字段。");
        markdown.AppendLine("- Raw Windows paths are rejected because they can expose private user names or local folders.");
        markdown.AppendLine();
    }

    private static void AppendMissingEvidenceMarkdown(
        System.Text.StringBuilder markdown,
        bool[] observedOs,
        bool[] observedCategories,
        bool[] observedDpi,
        bool[] observedPrivilege,
        bool[] observedSecurityPrompts,
        int[] dpiValues)
    {
        string missingOs = JoinArray(MissingValues(OsFamilyIds, observedOs));
        string missingCategories = JoinArray(MissingValues(CategoryIds, observedCategories));
        string missingDpi = JoinArray(MissingDpiValues(dpiValues, observedDpi));
        string missingPrivilege = JoinArray(MissingValues(PrivilegeIds, observedPrivilege));
        string missingSecurity = JoinArray(MissingValues(SecurityPromptIds, observedSecurityPrompts));

        markdown.AppendLine("## Missing Evidence IDs / 待补证据 ID");
        markdown.AppendLine();
        markdown.AppendLine("- `os`: " + FirstNonEmpty(missingOs, "none"));
        markdown.AppendLine("- `app`: " + FirstNonEmpty(missingCategories, "none"));
        markdown.AppendLine("- `dpi`: " + FirstNonEmpty(missingDpi, "none"));
        markdown.AppendLine("- `privilege`: " + FirstNonEmpty(missingPrivilege, "none"));
        markdown.AppendLine("- `security`: " + FirstNonEmpty(missingSecurity, "none"));
        markdown.AppendLine();
        markdown.AppendLine("Use GUI `附加证据` / `Attach evidence` with the matrix name and item ID above, then choose a screenshot, self-test JSON, diagnostics file, issue package, or HTTPS URL.");
        markdown.AppendLine("在 GUI 点击 `附加证据`，按上面的矩阵名和 ID 选择截图、自检 JSON、诊断、问题包或 HTTPS 链接。");
        markdown.AppendLine();
    }

    private static void AppendMissingEvidenceObject(
        System.Text.StringBuilder json,
        bool[] observedOs,
        bool[] observedCategories,
        bool[] observedDpi,
        bool[] observedPrivilege,
        bool[] observedSecurityPrompts,
        int[] dpiValues,
        bool comma,
        int indent)
    {
        AppendMissingEvidenceObject(json, "missingEvidence", observedOs, observedCategories, observedDpi, observedPrivilege, observedSecurityPrompts, dpiValues, comma, indent);
    }

    private static void AppendMissingEvidenceObject(
        System.Text.StringBuilder json,
        string propertyName,
        bool[] observedOs,
        bool[] observedCategories,
        bool[] observedDpi,
        bool[] observedPrivilege,
        bool[] observedSecurityPrompts,
        int[] dpiValues,
        bool comma,
        int indent)
    {
        json.Append(new string(' ', indent * 2)).Append('"').Append(Escape(propertyName)).AppendLine("\": {");
        AppendStringArray(json, "os", MissingValues(OsFamilyIds, observedOs), true, indent + 1);
        AppendStringArray(json, "app", MissingValues(CategoryIds, observedCategories), true, indent + 1);
        AppendStringArray(json, "dpi", MissingDpiValues(dpiValues, observedDpi), true, indent + 1);
        AppendStringArray(json, "privilege", MissingValues(PrivilegeIds, observedPrivilege), true, indent + 1);
        AppendStringArray(json, "security", MissingValues(SecurityPromptIds, observedSecurityPrompts), false, indent + 1);
        json.Append(new string(' ', indent * 2)).Append('}');
        if (comma) json.Append(',');
        json.AppendLine();
    }

    private static string[] MissingValues(string[] ids, bool[] observed)
    {
        System.Collections.Generic.List<string> missing = new System.Collections.Generic.List<string>();
        if (ids == null) return missing.ToArray();
        for (int index = 0; index < ids.Length; index++)
        {
            bool isObserved = observed != null && index < observed.Length && observed[index];
            if (!isObserved) missing.Add(ids[index]);
        }
        return missing.ToArray();
    }

    private static string[] MissingDpiValues(int[] dpiValues, bool[] observed)
    {
        System.Collections.Generic.List<string> missing = new System.Collections.Generic.List<string>();
        if (dpiValues == null) return missing.ToArray();
        for (int index = 0; index < dpiValues.Length; index++)
        {
            bool isObserved = observed != null && index < observed.Length && observed[index];
            if (!isObserved) missing.Add(dpiValues[index].ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        return missing.ToArray();
    }

    private static string JoinArray(string[] values)
    {
        if (values == null || values.Length == 0) return string.Empty;
        return string.Join(", ", values);
    }

    private static string EvidenceSuffix(string evidence)
    {
        if (string.IsNullOrWhiteSpace(evidence)) return " | required evidence: <add *-sha256=<64 hex> or https://...>";
        if (HasStrongEvidenceReference(evidence)) return " | evidence: `" + evidence + "`";
        return " | current auto evidence: `" + evidence + "` | required: replace/add `*-sha256=<64 hex>` or `https://...`";
    }

    private static void WriteSyntheticEvidence(string path, string osFamilyId, int[] categoryIndexes, int[] dpiValues, int privilegeIndex, int[] securityPromptIndexes)
    {
        bool[] categories = new bool[CategoryIds.Length];
        foreach (int index in categoryIndexes) categories[index] = true;
        int[] supportedDpi = new int[] { 100, 125, 150, 200 };
        bool[] dpi = new bool[supportedDpi.Length];
        foreach (int value in dpiValues)
        {
            for (int index = 0; index < supportedDpi.Length; index++)
            {
                if (supportedDpi[index] == value) dpi[index] = true;
            }
        }
        bool[] privilege = new bool[PrivilegeIds.Length];
        if (privilegeIndex >= 0 && privilegeIndex < privilege.Length) privilege[privilegeIndex] = true;
        bool[] securityPrompts = new bool[SecurityPromptIds.Length];
        foreach (int index in securityPromptIndexes) if (index >= 0 && index < securityPrompts.Length) securityPrompts[index] = true;
        System.Text.StringBuilder json = new System.Text.StringBuilder();
        json.AppendLine("{");
        AppendProperty(json, "schema", "appiconchanger.field-evidence.v1", true, 1);
        AppendProperty(json, "generated", System.DateTime.Now.ToString("o"), true, 1);
        AppendProperty(json, "toolVersion", "selftest", true, 1);
        AppendProperty(json, "deviceId", "synthetic-" + osFamilyId, true, 1);
        AppendProperty(json, "os", osFamilyId == "windows-11" ? "Windows 11 (10.0.22631)" : "Windows 10 (10.0.19045)", true, 1);
        AppendBoolean(json, "powerShellRequired", false, true, 1);
        json.AppendLine("  \"deviceMatrix\": [");
        for (int index = 0; index < OsFamilyIds.Length; index++)
        {
            json.AppendLine("    {");
            AppendProperty(json, "osFamilyId", OsFamilyIds[index], true, 3);
            AppendProperty(json, "osFamily", OsFamilyNames[index], true, 3);
            AppendProperty(json, "status", OsFamilyIds[index] == osFamilyId ? "observed" : "pending", true, 3);
            AppendProperty(json, "evidence", OsFamilyIds[index] == osFamilyId ? SelfTestEvidence("selftest", osFamilyId) + ";os=" + osFamilyId : string.Empty, false, 3);
            json.Append("    }").AppendLine(index + 1 < OsFamilyIds.Length ? "," : string.Empty);
        }
        json.AppendLine("  ],");
        json.AppendLine("  \"privilegeMatrix\": [");
        for (int index = 0; index < PrivilegeIds.Length; index++)
        {
            json.AppendLine("    {");
            AppendProperty(json, "privilegeId", PrivilegeIds[index], true, 3);
            AppendProperty(json, "privilege", PrivilegeNames[index], true, 3);
            AppendProperty(json, "status", privilege[index] ? "observed" : "pending", true, 3);
            AppendProperty(json, "evidence", privilege[index] ? SelfTestEvidence("selftest", PrivilegeIds[index]) + ";privilege=" + PrivilegeIds[index] : string.Empty, false, 3);
            json.Append("    }").AppendLine(index + 1 < PrivilegeIds.Length ? "," : string.Empty);
        }
        json.AppendLine("  ],");
        json.AppendLine("  \"applicationMatrix\": [");
        for (int index = 0; index < CategoryIds.Length; index++)
        {
            json.AppendLine("    {");
            AppendProperty(json, "categoryId", CategoryIds[index], true, 3);
            AppendProperty(json, "category", CategoryNames[index], true, 3);
            AppendProperty(json, "status", categories[index] ? "observed" : "pending", true, 3);
            AppendProperty(json, "evidence", categories[index] ? SelfTestEvidence("diagnostics", CategoryIds[index]) + ";category=" + CategoryIds[index] : string.Empty, true, 3);
            AppendProperty(json, "notes", string.Empty, false, 3);
            json.Append("    }").AppendLine(index + 1 < CategoryIds.Length ? "," : string.Empty);
        }
        json.AppendLine("  ],");
        json.AppendLine("  \"dpiMatrix\": [");
        for (int index = 0; index < supportedDpi.Length; index++)
        {
            json.AppendLine("    {");
            AppendInteger(json, "scalePercent", supportedDpi[index], true, 3);
            AppendProperty(json, "status", dpi[index] ? "observed" : "pending", true, 3);
            AppendProperty(json, "evidence", dpi[index] ? SelfTestEvidence("screenshot", supportedDpi[index].ToString(System.Globalization.CultureInfo.InvariantCulture)) + ";scale=" + supportedDpi[index].ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty, false, 3);
            json.Append("    }").AppendLine(index + 1 < supportedDpi.Length ? "," : string.Empty);
        }
        json.AppendLine("  ],");
        json.AppendLine("  \"securityPromptMatrix\": [");
        for (int index = 0; index < SecurityPromptIds.Length; index++)
        {
            json.AppendLine("    {");
            AppendProperty(json, "securityPromptId", SecurityPromptIds[index], true, 3);
            AppendProperty(json, "securityPrompt", SecurityPromptNames[index], true, 3);
            AppendProperty(json, "status", securityPrompts[index] ? "observed" : "pending", true, 3);
            AppendProperty(json, "evidence", securityPrompts[index] ? SelfTestEvidence("screenshot", SecurityPromptIds[index]) + ";security=" + SecurityPromptIds[index] : string.Empty, false, 3);
            json.Append("    }").AppendLine(index + 1 < SecurityPromptIds.Length ? "," : string.Empty);
        }
        json.AppendLine("  ],");
        json.AppendLine("  \"completion\": {");
        AppendInteger(json, "observedOsFamilies", 1, true, 2);
        AppendInteger(json, "requiredOsFamilies", OsFamilyIds.Length, true, 2);
        AppendInteger(json, "observedApplicationCategories", categoryIndexes.Length, true, 2);
        AppendInteger(json, "requiredApplicationCategories", CategoryIds.Length, true, 2);
        AppendInteger(json, "observedDpiScales", dpiValues.Length, true, 2);
        AppendInteger(json, "requiredDpiScales", supportedDpi.Length, true, 2);
        AppendInteger(json, "observedPrivilegeModes", CountTrue(privilege), true, 2);
        AppendInteger(json, "requiredPrivilegeModes", PrivilegeIds.Length, true, 2);
        AppendInteger(json, "observedSecurityPrompts", CountTrue(securityPrompts), true, 2);
        AppendInteger(json, "requiredSecurityPrompts", SecurityPromptIds.Length, true, 2);
        AppendBoolean(json, "releaseReady", false, false, 2);
        json.AppendLine("  }");
        json.AppendLine("}");
        System.IO.File.WriteAllText(path, json.ToString(), new System.Text.UTF8Encoding(false));
    }

    private static string SelfTestEvidence(string kind, string seed)
    {
        return kind + "-sha256=" + FingerprintText("field-evidence-selftest|" + kind + "|" + seed);
    }

    private static string FindObjectBlock(string json, string propertyName, string propertyValue)
    {
        int start;
        int end;
        return FindObjectBlockRange(json, propertyName, propertyValue, out start, out end)
            ? json.Substring(start, end - start + 1)
            : string.Empty;
    }

    private static bool FindObjectBlockRange(string json, string propertyName, string propertyValue, out int objectStart, out int objectEnd)
    {
        objectStart = -1;
        objectEnd = -1;
        if (string.IsNullOrWhiteSpace(json)) return false;
        string token = "\"" + propertyName + "\"";
        int search = 0;
        while (search < json.Length)
        {
            int property = json.IndexOf(token, search, System.StringComparison.Ordinal);
            if (property < 0) return false;
            int value = json.IndexOf("\"" + propertyValue + "\"", property + token.Length, System.StringComparison.Ordinal);
            int end = json.IndexOf('}', property);
            if (value >= 0 && end >= value)
            {
                int start = json.LastIndexOf('{', property);
                if (start >= 0)
                {
                    objectStart = start;
                    objectEnd = end;
                    return true;
                }
                return false;
            }
            search = property + token.Length;
        }
        return false;
    }

    private static string FindNumericObjectBlock(string json, string propertyName, int propertyValue)
    {
        int start;
        int end;
        return FindNumericObjectBlockRange(json, propertyName, propertyValue, out start, out end)
            ? json.Substring(start, end - start + 1)
            : string.Empty;
    }

    private static bool FindNumericObjectBlockRange(string json, string propertyName, int propertyValue, out int objectStart, out int objectEnd)
    {
        objectStart = -1;
        objectEnd = -1;
        if (string.IsNullOrWhiteSpace(json)) return false;
        string token = "\"" + propertyName + "\"";
        int search = 0;
        while (search < json.Length)
        {
            int property = json.IndexOf(token, search, System.StringComparison.Ordinal);
            if (property < 0) return false;
            int colon = json.IndexOf(':', property + token.Length);
            int end = json.IndexOf('}', property);
            if (colon >= 0 && end > colon)
            {
                string number = json.Substring(colon + 1, end - colon - 1).TrimStart();
                if (number.StartsWith(propertyValue.ToString(), System.StringComparison.Ordinal))
                {
                    int start = json.LastIndexOf('{', property);
                    if (start >= 0)
                    {
                        objectStart = start;
                        objectEnd = end;
                        return true;
                    }
                    return false;
                }
            }
            search = property + token.Length;
        }
        return false;
    }

    private static string BuildEvidenceReference(string artifactOrUrl)
    {
        string value = (artifactOrUrl ?? string.Empty).Trim();
        if (System.Text.RegularExpressions.Regex.IsMatch(value, @"(?i)^https?://\S+$")) return value;
        if (!System.IO.File.Exists(value)) throw new System.IO.FileNotFoundException("Evidence artifact was not found.", value);
        string kind = EvidenceKindFromPath(value);
        string hash = ComputeFileSha256(value);
        if (!IsSha256Hex(hash)) throw new System.InvalidOperationException("Unable to hash evidence artifact: " + SafeFileName(value));
        return kind + "-sha256=" + hash + ";artifact=" + SafeFileName(value);
    }

    private static string EvidenceKindFromPath(string path)
    {
        string extension = string.Empty;
        string name = SafeFileName(path).ToLowerInvariant();
        try { extension = System.IO.Path.GetExtension(path).ToLowerInvariant(); } catch { }
        if (extension == ".png" || extension == ".jpg" || extension == ".jpeg" || extension == ".webp" || extension == ".bmp") return "screenshot";
        if (extension == ".zip" || extension == ".7z") return "issuepackage";
        if (extension == ".json" && name.IndexOf("selftest", System.StringComparison.OrdinalIgnoreCase) >= 0) return "selftest";
        if (extension == ".json" || extension == ".txt" || extension == ".log") return "diagnostics";
        return "artifact";
    }

    private static string ReplaceStringProperty(string objectJson, string propertyName, string newValue)
    {
        if (string.IsNullOrWhiteSpace(objectJson)) throw new System.InvalidOperationException("Cannot update an empty JSON object.");
        string token = "\"" + propertyName + "\"";
        int property = objectJson.IndexOf(token, System.StringComparison.Ordinal);
        if (property < 0) throw new System.InvalidOperationException("JSON property was not found: " + propertyName);
        int colon = objectJson.IndexOf(':', property + token.Length);
        int firstQuote = colon < 0 ? -1 : objectJson.IndexOf('"', colon + 1);
        if (firstQuote < 0) throw new System.InvalidOperationException("JSON property is not a string: " + propertyName);
        int secondQuote = FindStringEnd(objectJson, firstQuote + 1);
        if (secondQuote < 0) throw new System.InvalidOperationException("JSON property string is incomplete: " + propertyName);
        return objectJson.Substring(0, firstQuote + 1) + Escape(newValue) + objectJson.Substring(secondQuote);
    }

    private static int FindStringEnd(string text, int start)
    {
        bool escape = false;
        for (int index = start; index < text.Length; index++)
        {
            char ch = text[index];
            if (escape)
            {
                escape = false;
                continue;
            }
            if (ch == '\\')
            {
                escape = true;
                continue;
            }
            if (ch == '"') return index;
        }
        return -1;
    }

    private static string RecomputeCompletion(string json)
    {
        int osCount = 0;
        for (int index = 0; index < OsFamilyIds.Length; index++) if (WasOsObserved(json, OsFamilyIds[index])) osCount++;
        int categoryCount = 0;
        for (int index = 0; index < CategoryIds.Length; index++) if (WasCategoryObserved(json, CategoryIds[index])) categoryCount++;
        int privilegeCount = 0;
        for (int index = 0; index < PrivilegeIds.Length; index++) if (WasPrivilegeObserved(json, PrivilegeIds[index])) privilegeCount++;
        int[] dpiValues = new int[] { 100, 125, 150, 200 };
        int dpiCount = 0;
        foreach (int dpi in dpiValues) if (WasDpiObserved(json, dpi)) dpiCount++;
        int securityPromptCount = 0;
        for (int index = 0; index < SecurityPromptIds.Length; index++) if (WasSecurityPromptObserved(json, SecurityPromptIds[index])) securityPromptCount++;
        json = ReplaceIntegerProperty(json, "observedOsFamilies", osCount);
        json = ReplaceIntegerProperty(json, "observedApplicationCategories", categoryCount);
        json = ReplaceIntegerProperty(json, "observedDpiScales", dpiCount);
        json = ReplaceIntegerProperty(json, "observedPrivilegeModes", privilegeCount);
        json = ReplaceIntegerProperty(json, "observedSecurityPrompts", securityPromptCount);
        return ReplaceBooleanProperty(json, "releaseReady", osCount == OsFamilyIds.Length && categoryCount == CategoryIds.Length && dpiCount == dpiValues.Length && privilegeCount == PrivilegeIds.Length && securityPromptCount == SecurityPromptIds.Length);
    }

    private static string ReplaceIntegerProperty(string json, string name, int value)
    {
        string pattern = "(\"" + System.Text.RegularExpressions.Regex.Escape(name) + "\"\\s*:\\s*)\\d+";
        return System.Text.RegularExpressions.Regex.Replace(
            json,
            pattern,
            delegate(System.Text.RegularExpressions.Match match)
            {
                return match.Groups[1].Value + value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            },
            System.Text.RegularExpressions.RegexOptions.None);
    }

    private static string ReplaceBooleanProperty(string json, string name, bool value)
    {
        string pattern = "(\"" + System.Text.RegularExpressions.Regex.Escape(name) + "\"\\s*:\\s*)(true|false)";
        return System.Text.RegularExpressions.Regex.Replace(
            json,
            pattern,
            delegate(System.Text.RegularExpressions.Match match)
            {
                return match.Groups[1].Value + (value ? "true" : "false");
            },
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    private static void WriteMarkdownSummaryFromJson(string outputJsonPath, string json)
    {
        bool[] observedOs = new bool[OsFamilyIds.Length];
        string[] osEvidence = new string[OsFamilyIds.Length];
        for (int index = 0; index < OsFamilyIds.Length; index++)
        {
            observedOs[index] = WasOsObserved(json, OsFamilyIds[index]);
            osEvidence[index] = ExtractOsEvidence(json, OsFamilyIds[index]);
        }
        bool[] observedCategories = new bool[CategoryIds.Length];
        string[] categoryEvidence = new string[CategoryIds.Length];
        for (int index = 0; index < CategoryIds.Length; index++)
        {
            observedCategories[index] = WasCategoryObserved(json, CategoryIds[index]);
            categoryEvidence[index] = ExtractCategoryEvidence(json, CategoryIds[index]);
        }
        bool[] observedPrivilege = new bool[PrivilegeIds.Length];
        string[] privilegeEvidence = new string[PrivilegeIds.Length];
        for (int index = 0; index < PrivilegeIds.Length; index++)
        {
            observedPrivilege[index] = WasPrivilegeObserved(json, PrivilegeIds[index]);
            privilegeEvidence[index] = ExtractPrivilegeEvidence(json, PrivilegeIds[index]);
        }
        int[] dpiValues = new int[] { 100, 125, 150, 200 };
        bool[] observedDpi = new bool[dpiValues.Length];
        string[] dpiEvidence = new string[dpiValues.Length];
        for (int index = 0; index < dpiValues.Length; index++)
        {
            observedDpi[index] = WasDpiObserved(json, dpiValues[index]);
            dpiEvidence[index] = ExtractDpiEvidence(json, dpiValues[index]);
        }
        bool[] observedSecurityPrompts = new bool[SecurityPromptIds.Length];
        string[] securityPromptEvidence = new string[SecurityPromptIds.Length];
        for (int index = 0; index < SecurityPromptIds.Length; index++)
        {
            observedSecurityPrompts[index] = WasSecurityPromptObserved(json, SecurityPromptIds[index]);
            securityPromptEvidence[index] = ExtractSecurityPromptEvidence(json, SecurityPromptIds[index]);
        }
        WriteMarkdownSummary(outputJsonPath, System.DateTime.Now.ToString("o"), observedOs, observedCategories, observedDpi, observedPrivilege, observedSecurityPrompts, osEvidence, categoryEvidence, dpiEvidence, privilegeEvidence, securityPromptEvidence, dpiValues);
    }

    private static string ExtractStringProperty(string objectJson, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(objectJson)) return string.Empty;
        string token = "\"" + propertyName + "\"";
        int property = objectJson.IndexOf(token, System.StringComparison.Ordinal);
        if (property < 0) return string.Empty;
        int colon = objectJson.IndexOf(':', property + token.Length);
        int firstQuote = colon < 0 ? -1 : objectJson.IndexOf('"', colon + 1);
        if (firstQuote < 0) return string.Empty;
        int secondQuote = objectJson.IndexOf('"', firstQuote + 1);
        if (secondQuote < 0) return string.Empty;
        return objectJson.Substring(firstQuote + 1, secondQuote - firstQuote - 1).Replace("\\\"", "\"").Replace("\\\\", "\\");
    }

    private static int GetCurrentDpiScale()
    {
        try
        {
            using (System.Drawing.Graphics graphics = System.Drawing.Graphics.FromHwnd(System.IntPtr.Zero))
            {
                int actual = (int)System.Math.Round(graphics.DpiX * 100.0 / 96.0);
                int[] supported = new int[] { 100, 125, 150, 200 };
                int best = supported[0];
                int distance = System.Math.Abs(actual - best);
                foreach (int value in supported)
                {
                    int candidateDistance = System.Math.Abs(actual - value);
                    if (candidateDistance < distance)
                    {
                        best = value;
                        distance = candidateDistance;
                    }
                }
                return distance <= 10 ? best : 0;
            }
        }
        catch { return 0; }
    }

    private static bool IsUnderProgramFiles(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string full;
        try { full = System.IO.Path.GetFullPath(path); } catch { return false; }
        string[] roots = new string[]
        {
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFiles),
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFilesX86)
        };
        foreach (string root in roots)
        {
            if (!string.IsNullOrWhiteSpace(root) && full.StartsWith(System.IO.Path.GetFullPath(root).TrimEnd('\\') + "\\", System.StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static string SafeFileName(string path)
    {
        try { return string.IsNullOrWhiteSpace(path) ? string.Empty : System.IO.Path.GetFileName(path); }
        catch { return string.Empty; }
    }

    private static string FingerprintPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        try { return FingerprintText(System.IO.Path.GetFullPath(path).ToLowerInvariant()).Substring(0, 16); }
        catch { return FingerprintText(path).Substring(0, 16); }
    }

    private static string FingerprintText(string value)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(value ?? string.Empty);
        using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(bytes);
            System.Text.StringBuilder text = new System.Text.StringBuilder(hash.Length * 2);
            foreach (byte item in hash) text.Append(item.ToString("X2"));
            return text.ToString();
        }
    }

    private static string ComputeFileSha256(string path)
    {
        try
        {
            using (System.IO.FileStream stream = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite))
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(stream);
                System.Text.StringBuilder text = new System.Text.StringBuilder(hash.Length * 2);
                foreach (byte item in hash) text.Append(item.ToString("X2"));
                return text.ToString();
            }
        }
        catch { return "unavailable"; }
    }

    private static string GetOsDescription()
    {
        try
        {
            const string key = "HKEY_LOCAL_MACHINE\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion";
            object product = Microsoft.Win32.Registry.GetValue(key, "ProductName", "Windows");
            object display = Microsoft.Win32.Registry.GetValue(key, "DisplayVersion", "");
            object build = Microsoft.Win32.Registry.GetValue(key, "CurrentBuildNumber", "");
            object ubr = Microsoft.Win32.Registry.GetValue(key, "UBR", "");
            return product + " " + display + " (" + build + (ubr == null || ubr.ToString().Length == 0 ? "" : "." + ubr) + ")";
        }
        catch { return System.Environment.OSVersion.VersionString; }
    }

    private static string GetWindowsFamily(string os)
    {
        string text = os ?? string.Empty;
        try
        {
            System.Text.RegularExpressions.Match match = System.Text.RegularExpressions.Regex.Match(text, @"\((\d{5})");
            if (match.Success)
            {
                int build = System.Int32.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                if (build >= 22000) return "windows-11";
                if (build >= 10240) return "windows-10";
            }
        }
        catch { }
        if (text.IndexOf("Windows 11", System.StringComparison.OrdinalIgnoreCase) >= 0) return "windows-11";
        if (text.IndexOf("Windows 10", System.StringComparison.OrdinalIgnoreCase) >= 0) return "windows-10";
        if (text.IndexOf("10.0.2", System.StringComparison.OrdinalIgnoreCase) >= 0) return "windows-11";
        if (text.IndexOf("10.0.1", System.StringComparison.OrdinalIgnoreCase) >= 0) return "windows-10";
        return string.Empty;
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

    private static void AppendProperty(System.Text.StringBuilder json, string name, string value, bool comma, int indent)
    {
        json.Append(new string(' ', indent * 2)).Append('"').Append(Escape(name)).Append("\": \"").Append(Escape(value)).Append('"');
        if (comma) json.Append(',');
        json.AppendLine();
    }

    private static void AppendBoolean(System.Text.StringBuilder json, string name, bool value, bool comma, int indent)
    {
        json.Append(new string(' ', indent * 2)).Append('"').Append(Escape(name)).Append("\": ").Append(value ? "true" : "false");
        if (comma) json.Append(',');
        json.AppendLine();
    }

    private static void AppendInteger(System.Text.StringBuilder json, string name, int value, bool comma, int indent)
    {
        json.Append(new string(' ', indent * 2)).Append('"').Append(Escape(name)).Append("\": ").Append(value);
        if (comma) json.Append(',');
        json.AppendLine();
    }

    private static void AppendStringArray(System.Text.StringBuilder json, string name, string[] values, bool comma, int indent)
    {
        json.Append(new string(' ', indent * 2)).Append('"').Append(Escape(name)).Append("\": [");
        if (values != null)
        {
            for (int index = 0; index < values.Length; index++)
            {
                if (index > 0) json.Append(", ");
                json.Append('"').Append(Escape(values[index])).Append('"');
            }
        }
        json.Append(']');
        if (comma) json.Append(',');
        json.AppendLine();
    }

    private static string Escape(string value)
    {
        return (value ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
    }
}
