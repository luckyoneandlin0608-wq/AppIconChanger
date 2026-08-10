internal sealed class NativeFailureAnalysis
{
    public string PrimaryFindingId = string.Empty;
    public string[] FailureIds = new string[0];
    public string[] NextActions = new string[0];
    public string FailedOperation = string.Empty;
}

[System.Runtime.Serialization.DataContract]
internal sealed class NativeRegressionCaseData
{
    [System.Runtime.Serialization.DataMember(Name = "schema")]
    public string Schema = string.Empty;
    [System.Runtime.Serialization.DataMember(Name = "sourceIssueSchema")]
    public string SourceIssueSchema = string.Empty;
    [System.Runtime.Serialization.DataMember(Name = "appKind")]
    public string AppKind = string.Empty;
    [System.Runtime.Serialization.DataMember(Name = "riskLevel")]
    public string RiskLevel = string.Empty;
    [System.Runtime.Serialization.DataMember(Name = "inputExtension")]
    public string InputExtension = string.Empty;
    [System.Runtime.Serialization.DataMember(Name = "imageExtension")]
    public string ImageExtension = string.Empty;
    [System.Runtime.Serialization.DataMember(Name = "expectedPolicy")]
    public string ExpectedPolicy = string.Empty;
    [System.Runtime.Serialization.DataMember(Name = "expectedMechanismRule")]
    public string ExpectedMechanismRule = string.Empty;
    [System.Runtime.Serialization.DataMember(Name = "expectedMechanismStableStrategy")]
    public string ExpectedMechanismStableStrategy = string.Empty;
    [System.Runtime.Serialization.DataMember(Name = "failureIds")]
    public string[] FailureIds = new string[0];
    [System.Runtime.Serialization.DataMember(Name = "expectedNextActions")]
    public string[] ExpectedNextActions = new string[0];
    [System.Runtime.Serialization.DataMember(Name = "requiresBackup")]
    public bool RequiresBackup = false;
    [System.Runtime.Serialization.DataMember(Name = "containsRawPath")]
    public bool ContainsRawPath = false;
    [System.Runtime.Serialization.DataMember(Name = "containsUserFileContent")]
    public bool ContainsUserFileContent = false;
}

internal sealed class NativeRegressionReplaySummary
{
    public int Total;
    public int Passed;
    public int Failed;
    public string[] Failures = new string[0];
}

internal static class NativeIssueWorkflowService
{
    public static NativeFailureAnalysis Analyze(string applicationPath, string logText, DetectionInfo detection)
    {
        System.Collections.Generic.List<string> ids = new System.Collections.Generic.List<string>();
        string text = (logText ?? string.Empty).ToLowerInvariant();
        string appKind = detection == null ? string.Empty : (detection.AppKind ?? string.Empty).ToLowerInvariant();

        if (appKind == "protected-system-exe" || appKind == "system-launcher" || appKind == "wsl-ollama" || appKind == "msix-uwp" ||
            ContainsAny(text, "protected-system-exe", "system launcher", "wsl.exe", "shell:appsfolder", "msix", "uwp", "系统启动器"))
        {
            AddUnique(ids, "protected-host");
        }
        if (appKind == "broken-lnk" || ContainsAny(text, "shortcut target does not exist", "shortcut target exe is missing", "快捷方式目标不存在"))
        {
            AddUnique(ids, "shortcut-target-missing");
        }
        if (ContainsAny(text, "unauthorized", "access denied", "access to the path", "拒绝访问", "需要管理员", "permission", "uac"))
        {
            AddUnique(ids, "permission-required");
        }
        if (ContainsAny(text, "being used by another process", "sharing violation", "file is in use", "locked", "被占用", "另一个进程"))
        {
            AddUnique(ids, "file-in-use");
        }
        if (ContainsAny(text, "standard windows group icon", "standard icon resource", "group icon resource", "无标准图标资源"))
        {
            AddUnique(ids, "no-standard-icon-resource");
        }
        if (ContainsAny(text, "invalid image", "invalid ico", "image signature", "corrupt", "损坏", "伪装", "not a real ico"))
        {
            AddUnique(ids, "invalid-image");
        }
        if (ContainsAny(text, "could not find", "not found", "does not exist", "path is empty", "路径不存在", "找不到"))
        {
            AddUnique(ids, "path-missing");
        }
        if (ContainsAny(text, "taskbar", "icon cache", "explorer", "任务栏", "图标缓存", "旧图标"))
        {
            AddUnique(ids, "icon-cache-stale");
        }
        if (ids.Count == 0)
        {
            AddUnique(ids, "unclassified");
        }

        System.Collections.Generic.List<string> actions = new System.Collections.Generic.List<string>();
        foreach (string id in ids)
        {
            AddActions(id, actions);
        }

        NativeFailureAnalysis analysis = new NativeFailureAnalysis();
        analysis.PrimaryFindingId = ids[0];
        analysis.FailureIds = ids.ToArray();
        analysis.NextActions = actions.ToArray();
        analysis.FailedOperation = FindLastRelevantLogLine(logText);
        return analysis;
    }

    public static string BuildFailureSummaryJson(string applicationPath, string imagePath, DetectionInfo detection, NativeFailureAnalysis analysis)
    {
        System.Text.StringBuilder json = new System.Text.StringBuilder();
        json.AppendLine("{");
        AppendProperty(json, "schema", "appiconchanger.failure-summary.v1", true, 1);
        AppendProperty(json, "generated", System.DateTime.Now.ToString("o"), true, 1);
        AppendProperty(json, "primaryFindingId", analysis.PrimaryFindingId, true, 1);
        AppendArray(json, "failureIds", analysis.FailureIds, true, 1);
        AppendArray(json, "nextActions", analysis.NextActions, true, 1);
        AppendProperty(json, "failedOperation", analysis.FailedOperation, true, 1);
        AppendProperty(json, "appKind", detection == null ? "unsupported" : detection.AppKind, true, 1);
        AppendProperty(json, "riskLevel", detection == null ? "unknown" : detection.RiskLevel, true, 1);
        AppendProperty(json, "operationRisk", detection == null ? "unknown" : detection.OperationRisk, true, 1);
        AppendProperty(json, "signatureStatus", detection == null ? "unknown" : detection.SignatureStatus, true, 1);
        AppendProperty(json, "signerSubject", detection == null ? string.Empty : detection.SignerSubject, true, 1);
        AppendProperty(json, "expectedSignatureImpact", detection == null ? string.Empty : detection.ExpectedSignatureImpact, true, 1);
        AppendProperty(json, "mechanismRule", detection == null ? string.Empty : detection.MechanismRule, true, 1);
        AppendProperty(json, "mechanismStableStrategy", detection == null ? string.Empty : detection.MechanismStableStrategy, true, 1);
        AppendProperty(json, "mechanismDisabledReason", detection == null ? string.Empty : detection.MechanismDisabledReason, true, 1);
        AppendProperty(json, "mechanismRollback", detection == null ? string.Empty : detection.MechanismRollback, true, 1);
        AppendProperty(json, "mechanismUpdateRisk", detection == null ? string.Empty : detection.MechanismUpdateRisk, true, 1);
        AppendProperty(json, "targetPath", applicationPath, true, 1);
        AppendProperty(json, "imagePath", imagePath, true, 1);
        AppendBoolean(json, "administrator", IsAdministrator(), true, 1);
        AppendBoolean(json, "includesUserFileContent", false, false, 1);
        json.AppendLine("}");
        return json.ToString();
    }

    public static string BuildRegressionCaseJson(string applicationPath, string imagePath, DetectionInfo detection, NativeFailureAnalysis analysis)
    {
        string appKind = detection == null ? "unsupported" : detection.AppKind;
        string expectedPolicy = GetExpectedPolicy(appKind);

        System.Text.StringBuilder json = new System.Text.StringBuilder();
        json.AppendLine("{");
        AppendProperty(json, "schema", "appiconchanger.regression-case.v1", true, 1);
        AppendProperty(json, "generated", System.DateTime.Now.ToString("o"), true, 1);
        AppendProperty(json, "sourceIssueSchema", "appiconchanger.issue.v2", true, 1);
        AppendProperty(json, "appKind", appKind, true, 1);
        AppendProperty(json, "riskLevel", detection == null ? "unknown" : detection.RiskLevel, true, 1);
        AppendProperty(json, "operationRisk", detection == null ? "unknown" : detection.OperationRisk, true, 1);
        AppendProperty(json, "signatureStatus", detection == null ? "unknown" : detection.SignatureStatus, true, 1);
        AppendProperty(json, "inputExtension", SafeExtension(applicationPath), true, 1);
        AppendProperty(json, "imageExtension", SafeExtension(imagePath), true, 1);
        AppendProperty(json, "expectedPolicy", expectedPolicy, true, 1);
        AppendProperty(json, "expectedMechanismRule", detection == null ? string.Empty : detection.MechanismRule, true, 1);
        AppendProperty(json, "expectedMechanismStableStrategy", detection == null ? string.Empty : detection.MechanismStableStrategy, true, 1);
        AppendArray(json, "failureIds", analysis.FailureIds, true, 1);
        AppendArray(json, "expectedNextActions", analysis.NextActions, true, 1);
        AppendBoolean(json, "requiresBackup", RequiresBackupForPolicy(expectedPolicy), true, 1);
        AppendBoolean(json, "containsRawPath", false, true, 1);
        AppendBoolean(json, "containsUserFileContent", false, false, 1);
        json.AppendLine("}");
        return json.ToString();
    }

    public static string CreateRegressionCaseFromIssuePackage(string issuePackagePath, string outputRoot)
    {
        if (string.IsNullOrWhiteSpace(issuePackagePath) || !System.IO.File.Exists(issuePackagePath))
            throw new System.IO.FileNotFoundException("Issue package was not found.", issuePackagePath);
        if (string.IsNullOrWhiteSpace(outputRoot)) throw new System.ArgumentException("Regression output root is empty.");
        System.IO.Directory.CreateDirectory(outputRoot);

        string caseJson;
        using (System.IO.Compression.ZipArchive archive = System.IO.Compression.ZipFile.OpenRead(issuePackagePath))
        {
            System.IO.Compression.ZipArchiveEntry entry = archive.GetEntry("regression-case.json");
            if (entry == null) throw new System.InvalidOperationException("Issue package does not contain regression-case.json. Export a new native issue package first.");
            using (System.IO.Stream stream = entry.Open())
            using (System.IO.StreamReader reader = new System.IO.StreamReader(stream, System.Text.Encoding.UTF8, true))
            {
                caseJson = reader.ReadToEnd();
            }
        }
        if (caseJson.IndexOf("appiconchanger.regression-case.v1", System.StringComparison.Ordinal) < 0 ||
            caseJson.IndexOf("\"containsRawPath\": false", System.StringComparison.Ordinal) < 0 ||
            caseJson.IndexOf("\"containsUserFileContent\": false", System.StringComparison.Ordinal) < 0)
        {
            throw new System.InvalidOperationException("Regression case metadata is missing or unsafe.");
        }

        string folder = System.IO.Path.Combine(outputRoot, "AppIconChanger-RegressionCase-" + System.DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + System.Guid.NewGuid().ToString("N").Substring(0, 6));
        System.IO.Directory.CreateDirectory(folder);
        string casePath = System.IO.Path.Combine(folder, "case.json");
        System.IO.File.WriteAllText(casePath, caseJson, new System.Text.UTF8Encoding(false));
        System.IO.File.WriteAllText(
            System.IO.Path.Combine(folder, "README.txt"),
            "AppIconChanger regression fixture / 回归用例\r\n" +
            "This fixture contains classification metadata only. It does not contain the user's image, EXE, shortcut, raw path, or diagnostics log.\r\n" +
            "该用例只包含分类元数据，不包含用户图片、EXE、快捷方式、原始路径或诊断日志。\r\n",
            new System.Text.UTF8Encoding(false));
        return casePath;
    }

    public static NativeRegressionReplaySummary ReplayRegressionCases(string inputPath)
    {
        string[] casePaths = ResolveRegressionCasePaths(inputPath);
        System.Collections.Generic.List<string> failures = new System.Collections.Generic.List<string>();
        int passed = 0;
        foreach (string casePath in casePaths)
        {
            try
            {
                ReplayRegressionCase(casePath);
                passed++;
            }
            catch (System.Exception ex)
            {
                failures.Add(System.IO.Path.GetFileName(casePath) + ": " + ex.Message);
            }
        }

        NativeRegressionReplaySummary summary = new NativeRegressionReplaySummary();
        summary.Total = casePaths.Length;
        summary.Passed = passed;
        summary.Failed = failures.Count;
        summary.Failures = failures.ToArray();
        return summary;
    }

    public static void ReplayRegressionCase(string casePath)
    {
        if (string.IsNullOrWhiteSpace(casePath) || !System.IO.File.Exists(casePath))
            throw new System.IO.FileNotFoundException("Regression case was not found.", casePath);
        System.IO.FileInfo info = new System.IO.FileInfo(casePath);
        if (info.Length <= 0 || info.Length > 262144)
            throw new System.InvalidOperationException("Regression case must be between 1 byte and 256 KB.");

        string json = System.IO.File.ReadAllText(casePath, System.Text.Encoding.UTF8);
        if (json.IndexOf("\"containsRawPath\": false", System.StringComparison.Ordinal) < 0 ||
            json.IndexOf("\"containsUserFileContent\": false", System.StringComparison.Ordinal) < 0 ||
            json.IndexOf("\"targetPath\"", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            json.IndexOf("\"imagePath\"", System.StringComparison.OrdinalIgnoreCase) >= 0)
        {
            throw new System.InvalidOperationException("Regression case privacy metadata is missing or unsafe.");
        }

        NativeRegressionCaseData data;
        byte[] bytes = new System.Text.UTF8Encoding(false).GetBytes(json);
        using (System.IO.MemoryStream stream = new System.IO.MemoryStream(bytes, false))
        {
            System.Runtime.Serialization.Json.DataContractJsonSerializer serializer =
                new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(NativeRegressionCaseData));
            data = serializer.ReadObject(stream) as NativeRegressionCaseData;
        }
        if (data == null || !string.Equals(data.Schema, "appiconchanger.regression-case.v1", System.StringComparison.Ordinal) ||
            !string.Equals(data.SourceIssueSchema, "appiconchanger.issue.v2", System.StringComparison.Ordinal))
        {
            throw new System.InvalidOperationException("Regression case schema is unsupported.");
        }
        if (data.ContainsRawPath || data.ContainsUserFileContent)
            throw new System.InvalidOperationException("Regression case declares unsafe private content.");
        if (string.IsNullOrWhiteSpace(data.AppKind) || string.IsNullOrWhiteSpace(data.RiskLevel))
            throw new System.InvalidOperationException("Regression case classification is incomplete.");
        ValidateSafeExtension(data.InputExtension, "inputExtension");
        ValidateSafeExtension(data.ImageExtension, "imageExtension");

        string currentPolicy = GetExpectedPolicy(data.AppKind);
        if (!string.Equals(data.ExpectedPolicy, currentPolicy, System.StringComparison.Ordinal))
            throw new System.InvalidOperationException("Expected policy no longer matches current classification policy.");
        DetectionInfo currentMechanism = NativeAppDetectionService.CreateMechanismProfile(data.AppKind, data.RiskLevel);
        if (!string.IsNullOrWhiteSpace(data.ExpectedMechanismRule) &&
            !string.Equals(data.ExpectedMechanismRule, currentMechanism.MechanismRule, System.StringComparison.Ordinal))
            throw new System.InvalidOperationException("Expected mechanism rule no longer matches current classification policy.");
        if (!string.IsNullOrWhiteSpace(data.ExpectedMechanismStableStrategy) &&
            !string.Equals(data.ExpectedMechanismStableStrategy, currentMechanism.MechanismStableStrategy, System.StringComparison.Ordinal))
            throw new System.InvalidOperationException("Expected mechanism strategy no longer matches current classification policy.");
        if (data.RequiresBackup != RequiresBackupForPolicy(currentPolicy))
            throw new System.InvalidOperationException("Backup expectation no longer matches current policy.");
        if (data.FailureIds == null || data.FailureIds.Length == 0)
            throw new System.InvalidOperationException("Regression case has no failure IDs.");

        System.Collections.Generic.List<string> currentActions = new System.Collections.Generic.List<string>();
        foreach (string id in data.FailureIds)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new System.InvalidOperationException("Regression case contains an empty failure ID.");
            AddActions(id, currentActions);
        }
        if (!ArraysEqual(currentActions.ToArray(), data.ExpectedNextActions))
            throw new System.InvalidOperationException("Expected recommendations no longer match the current failure classifier.");
    }

    public static void SelfTest()
    {
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AppIconChanger-NativeIssueWorkflow-Test-" + System.Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(root);
        try
        {
            DetectionInfo detection = NativeAppDetectionService.CreateMechanismProfile("system-launcher", "blocked");
            NativeFailureAnalysis analysis = Analyze("C:\\Windows\\System32\\wsl.exe", "[ERROR] Access denied. Taskbar still shows old icon.", detection);
            if (!ContainsValue(analysis.FailureIds, "protected-host") || !ContainsValue(analysis.FailureIds, "permission-required") || !ContainsValue(analysis.FailureIds, "icon-cache-stale"))
                throw new System.InvalidOperationException("Native failure classifier did not return the expected findings.");

            string issue = System.IO.Path.Combine(root, "issue.zip");
            NativeDiagnosticsService.ExportIssuePackage("C:\\Windows\\System32\\wsl.exe", string.Empty, "[ERROR] Access denied. Taskbar still shows old icon.", issue, "Off");
            using (System.IO.Compression.ZipArchive archive = System.IO.Compression.ZipFile.OpenRead(issue))
            {
                if (archive.GetEntry("failure-summary.json") == null || archive.GetEntry("regression-case.json") == null || archive.GetEntry("recent-log.txt") == null)
                    throw new System.InvalidOperationException("Native issue package is missing workflow entries.");
            }
            string casePath = CreateRegressionCaseFromIssuePackage(issue, System.IO.Path.Combine(root, "cases"));
            string caseText = System.IO.File.ReadAllText(casePath);
            if (caseText.IndexOf("C:\\Windows", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                caseText.IndexOf("containsRawPath\": false", System.StringComparison.Ordinal) < 0 ||
                caseText.IndexOf("expectedMechanismRule", System.StringComparison.Ordinal) < 0 ||
                (caseText.IndexOf("system-launcher", System.StringComparison.OrdinalIgnoreCase) < 0 &&
                 caseText.IndexOf("protected-system-exe", System.StringComparison.OrdinalIgnoreCase) < 0))
                throw new System.InvalidOperationException("Generated regression case contains unsafe path data.");

            DetectionInfo standardDetection = NativeAppDetectionService.CreateMechanismProfile("standard-exe", "medium");
            NativeFailureAnalysis standardAnalysis = Analyze("C:\\Apps\\Demo.exe", "[ERROR] This EXE has no standard Windows group icon resource.", standardDetection);
            string secondFolder = System.IO.Path.Combine(root, "cases", "standard-exe");
            System.IO.Directory.CreateDirectory(secondFolder);
            string secondCase = System.IO.Path.Combine(secondFolder, "case.json");
            System.IO.File.WriteAllText(secondCase, BuildRegressionCaseJson("C:\\Apps\\Demo.exe", "C:\\Images\\icon.png", standardDetection, standardAnalysis), new System.Text.UTF8Encoding(false));

            NativeRegressionReplaySummary summary = ReplayRegressionCases(System.IO.Path.Combine(root, "cases"));
            if (summary.Total != 2 || summary.Passed != 2 || summary.Failed != 0)
                throw new System.InvalidOperationException("Native regression replay did not pass both generated fixtures.");

            string alteredCase = System.IO.Path.Combine(root, "altered-case.json");
            System.IO.File.WriteAllText(alteredCase, caseText.Replace("\"expectedPolicy\": \"shortcut-only\"", "\"expectedPolicy\": \"transactional-backup-and-restore\""), new System.Text.UTF8Encoding(false));
            NativeRegressionReplaySummary altered = ReplayRegressionCases(alteredCase);
            if (altered.Total != 1 || altered.Failed != 1)
                throw new System.InvalidOperationException("Native regression replay accepted an intentionally altered expectation.");
        }
        finally
        {
            try { if (System.IO.Directory.Exists(root)) System.IO.Directory.Delete(root, true); } catch { }
        }
    }

    private static void AddActions(string id, System.Collections.Generic.List<string> actions)
    {
        if (id == "protected-host") AddUnique(actions, "只修改快捷方式；不要修改 Windows、WSL 或浏览器共享宿主。 / Use shortcut-only; do not patch Windows, WSL, or shared browser hosts.");
        else if (id == "permission-required")
        {
            AddUnique(actions, NativeDistributionService.IsStoreMode
                ? "Microsoft Store 安全模式不会申请 UAC；请改用用户可写位置中的快捷方式或 PWA。 / Microsoft Store safe mode does not request UAC; use a shortcut or PWA in a user-writable location."
                : "关闭目标应用并重试；仅在提示时同意一次原生 UAC。 / Close the target and approve one native UAC prompt when requested.");
        }
        else if (id == "file-in-use") AddUnique(actions, "完全退出目标应用和托盘进程后重试。 / Exit the target app and tray process before retrying.");
        else if (id == "no-standard-icon-resource") AddUnique(actions, "改用快捷方式图标或已识别的运行时图标资产。 / Use shortcut-only or a detected runtime icon asset.");
        else if (id == "invalid-image") AddUnique(actions, "重新选择真实 PNG、JPG 或 ICO，不要只改扩展名。 / Select a real PNG, JPG, or ICO; do not rename the extension.");
        else if (id == "path-missing") AddUnique(actions, "重新浏览或拖入仍然存在的目标路径。 / Browse or drag an existing target path again.");
        else if (id == "shortcut-target-missing") AddUnique(actions, "修复或重新创建快捷方式目标；工具只报告唯一迁移候选，不会自动改写目标。 / Repair or recreate the shortcut target; the tool reports a unique relocated candidate but never rewrites the target automatically.");
        else if (id == "icon-cache-stale") AddUnique(actions, "刷新缓存后取消固定并重新固定任务栏图标，必要时重新登录。 / Refresh the cache, unpin and re-pin, then sign in again if needed.");
        else AddUnique(actions, "先运行预检查，再导出新的问题包并保留原始错误文本。 / Run Plan first, then export a new issue package with the original error text.");
    }

    private static string GetExpectedPolicy(string appKind)
    {
        string value = (appKind ?? string.Empty).ToLowerInvariant();
        if (value == "protected-system-exe" || value == "system-launcher" || value == "wsl-ollama") return "shortcut-only";
        if (value == "msix-uwp" || value == "broken-lnk") return "diagnostics-only";
        if (value == "chrome-pwa" || value == "edge-pwa") return "pwa-source-and-shortcuts";
        if (value == "unsupported" || value.Length == 0) return "diagnose-and-recommend";
        return "transactional-backup-and-restore";
    }

    private static bool RequiresBackupForPolicy(string policy)
    {
        string value = (policy ?? string.Empty).ToLowerInvariant();
        return value != "diagnose-and-recommend" && value != "diagnostics-only";
    }

    private static string[] ResolveRegressionCasePaths(string inputPath)
    {
        if (string.IsNullOrWhiteSpace(inputPath)) throw new System.ArgumentException("Regression case path is empty.");
        string full = System.IO.Path.GetFullPath(inputPath);
        if (System.IO.File.Exists(full)) return new string[] { full };
        if (!System.IO.Directory.Exists(full)) throw new System.IO.DirectoryNotFoundException("Regression case directory was not found: " + full);

        string[] paths = System.IO.Directory.GetFiles(full, "case.json", System.IO.SearchOption.AllDirectories);
        if (paths.Length == 0) throw new System.InvalidOperationException("No case.json regression fixtures were found.");
        if (paths.Length > 500) throw new System.InvalidOperationException("Regression replay is limited to 500 case.json files per run.");
        System.Array.Sort(paths, System.StringComparer.OrdinalIgnoreCase);
        return paths;
    }

    private static void ValidateSafeExtension(string value, string fieldName)
    {
        string extension = value ?? string.Empty;
        if (extension.Length == 0) return;
        if (extension.Length > 24 || extension[0] != '.' || extension.IndexOf('\\') >= 0 || extension.IndexOf('/') >= 0 || extension.IndexOf(':') >= 0)
            throw new System.InvalidOperationException(fieldName + " is not a sanitized extension.");
    }

    private static bool ArraysEqual(string[] expected, string[] actual)
    {
        if (expected == null || actual == null || expected.Length != actual.Length) return false;
        for (int index = 0; index < expected.Length; index++)
        {
            if (!string.Equals(expected[index], actual[index], System.StringComparison.Ordinal)) return false;
        }
        return true;
    }

    private static string FindLastRelevantLogLine(string logText)
    {
        string[] lines = (logText ?? string.Empty).Replace("\r", string.Empty).Split('\n');
        for (int index = lines.Length - 1; index >= 0; index--)
        {
            string value = lines[index].Trim();
            if (value.Length > 0) return value.Length > 500 ? value.Substring(0, 500) : value;
        }
        return "<none>";
    }

    private static bool ContainsAny(string text, params string[] values)
    {
        foreach (string value in values)
        {
            if (text.IndexOf(value.ToLowerInvariant(), System.StringComparison.Ordinal) >= 0) return true;
        }
        return false;
    }

    private static void AddUnique(System.Collections.Generic.List<string> values, string value)
    {
        if (!values.Contains(value)) values.Add(value);
    }

    private static bool ContainsValue(string[] values, string expected)
    {
        foreach (string value in values) if (string.Equals(value, expected, System.StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static string SafeExtension(string path)
    {
        try { return string.IsNullOrWhiteSpace(path) ? string.Empty : System.IO.Path.GetExtension(path).ToLowerInvariant(); }
        catch { return string.Empty; }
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
        json.Append(new string(' ', indent * 2)).Append('"').Append(JsonEscape(name)).Append("\": \"").Append(JsonEscape(value)).Append('"');
        if (comma) json.Append(',');
        json.AppendLine();
    }

    private static void AppendBoolean(System.Text.StringBuilder json, string name, bool value, bool comma, int indent)
    {
        json.Append(new string(' ', indent * 2)).Append('"').Append(JsonEscape(name)).Append("\": ").Append(value ? "true" : "false");
        if (comma) json.Append(',');
        json.AppendLine();
    }

    private static void AppendArray(System.Text.StringBuilder json, string name, string[] values, bool comma, int indent)
    {
        json.Append(new string(' ', indent * 2)).Append('"').Append(JsonEscape(name)).Append("\": [");
        for (int index = 0; index < values.Length; index++)
        {
            if (index > 0) json.Append(", ");
            json.Append('"').Append(JsonEscape(values[index])).Append('"');
        }
        json.Append(']');
        if (comma) json.Append(',');
        json.AppendLine();
    }

    private static string JsonEscape(string value)
    {
        return (value ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
    }
}
