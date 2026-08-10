internal enum NativeUiLanguage
{
    Chinese,
    English
}

internal static class NativeLocalizationService
{
    private static NativeUiLanguage currentLanguage = NativeUiLanguage.English;
    private static bool initialized;
    private static string explicitLanguage = string.Empty;

    public static NativeUiLanguage CurrentLanguage { get { EnsureInitialized(); return currentLanguage; } }
    public static bool IsChinese { get { return CurrentLanguage == NativeUiLanguage.Chinese; } }
    public static string CurrentLanguageCode { get { return IsChinese ? NativeSettingsService.ChineseLanguage : NativeSettingsService.EnglishLanguage; } }
    public static bool HasExplicitLanguageArgument { get { return explicitLanguage.Length > 0; } }
    public static string ProductName { get { return Text("应用图标更换器", "App Icon Changer"); } }
    public static string ProductTitle { get { return "App Icon Changer"; } }

    public static void Initialize(string[] args)
    {
        explicitLanguage = NativeSettingsService.FindLanguageArgument(args);
        string selected = explicitLanguage;
        if (selected.Length == 0) NativeSettingsService.TryReadLanguage(out selected);
        if (selected.Length == 0) selected = NativeSettingsService.DetectSystemLanguage();
        currentLanguage = selected == NativeSettingsService.ChineseLanguage ? NativeUiLanguage.Chinese : NativeUiLanguage.English;
        initialized = true;
    }

    private static void EnsureInitialized()
    {
        if (!initialized) Initialize(new string[0]);
    }

    public static void SetLanguage(string language, bool persist)
    {
        string normalized = NativeSettingsService.NormalizeLanguage(language);
        if (normalized.Length == 0) throw new System.ArgumentException("Unsupported UI language: " + (language ?? "<null>"));
        currentLanguage = normalized == NativeSettingsService.ChineseLanguage ? NativeUiLanguage.Chinese : NativeUiLanguage.English;
        initialized = true;
        if (persist) NativeSettingsService.SaveLanguage(normalized);
    }

    public static string Text(string chinese, string english)
    {
        EnsureInitialized();
        return IsChinese ? (chinese ?? string.Empty) : (english ?? string.Empty);
    }

    public static string Known(string source)
    {
        if (string.IsNullOrEmpty(source)) return source ?? string.Empty;
        string english;
        if (KnownEnglish.TryGetValue(source, out english)) return Text(source, english);
        return LocalizeDisplayText(source);
    }

    public static string LocalizeDisplayText(string source)
    {
        if (string.IsNullOrWhiteSpace(source)) return source ?? string.Empty;
        string exact;
        if (KnownEnglish.TryGetValue(source, out exact)) return Text(source, exact);

        string normalized = source.Replace("\r\n", "\n").Replace('\r', '\n');
        string[] paragraphs = normalized.Split(new string[] { "\n\n" }, System.StringSplitOptions.None);
        if (paragraphs.Length >= 2 && paragraphs.Length % 2 == 0)
        {
            int half = paragraphs.Length / 2;
            bool firstChinese = ScoreChinese(paragraphs, 0, half) > half / 2;
            bool secondChinese = ScoreChinese(paragraphs, half, paragraphs.Length) > half / 2;
            if (firstChinese != secondChinese)
            {
                int start = (IsChinese == firstChinese) ? 0 : half;
                return string.Join("\r\n\r\n", Slice(paragraphs, start, half));
            }
        }

        string[] lines = normalized.Split('\n');
        if (lines.Length == 2 && ContainsCjk(lines[0]) != ContainsCjk(lines[1]))
        {
            return IsChinese == ContainsCjk(lines[0]) ? lines[0] : lines[1];
        }

        for (int i = 0; i < lines.Length; i++) lines[i] = LocalizeLine(lines[i]);
        return string.Join("\r\n", lines);
    }

    private static string LocalizeLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return line;
        string exact;
        if (KnownEnglish.TryGetValue(line, out exact)) return Text(line, exact);

        string[] delimiters = new string[] { "  /  ", " / " };
        foreach (string delimiter in delimiters)
        {
            int search = 0;
            while (search < line.Length)
            {
                int index = line.IndexOf(delimiter, search, System.StringComparison.Ordinal);
                if (index < 0) break;
                string left = line.Substring(0, index).Trim();
                string right = line.Substring(index + delimiter.Length).Trim();
                bool leftChinese = ContainsCjk(left);
                bool rightChinese = ContainsCjk(right);
                if (leftChinese != rightChinese)
                {
                    string selected = IsChinese == leftChinese ? left : right;
                    string other = IsChinese == leftChinese ? right : left;

                    // Most dynamic messages keep the variable portion after the
                    // English label, for example "已导出 / Exported: C:\\...".
                    // Preserve that suffix when the Chinese label is selected.
                    if (selected.IndexOf(':') < 0)
                    {
                        int suffixIndex = other.IndexOf(':');
                        if (suffixIndex >= 0 && suffixIndex + 1 < other.Length)
                        {
                            selected += other.Substring(suffixIndex);
                        }
                    }
                    return selected;
                }
                search = index + delimiter.Length;
            }
        }
        return line;
    }

    public static void LocalizeControlTree(System.Windows.Forms.Control root)
    {
        if (root == null) return;
        if (!(root is System.Windows.Forms.TextBox)) root.Text = Known(root.Text);
        System.Windows.Forms.ComboBox combo = root as System.Windows.Forms.ComboBox;
        if (combo != null)
        {
            int selected = combo.SelectedIndex;
            for (int i = 0; i < combo.Items.Count; i++)
            {
                string item = combo.Items[i] as string;
                if (item != null) combo.Items[i] = Known(item);
            }
            if (selected >= 0 && selected < combo.Items.Count) combo.SelectedIndex = selected;
        }
        foreach (System.Windows.Forms.Control child in root.Controls) LocalizeControlTree(child);
    }

    public static bool PromptAndSaveLanguage(System.Windows.Forms.IWin32Window owner, bool installerMode)
    {
        EnsureInitialized();
        using (NativeLanguageSelectionDialog dialog = new NativeLanguageSelectionDialog(installerMode, CurrentLanguageCode))
        {
            System.Windows.Forms.DialogResult result = owner == null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
            if (result != System.Windows.Forms.DialogResult.OK) return false;
            SetLanguage(dialog.SelectedLanguageCode, true);
            return true;
        }
    }

    public static void SelfTest()
    {
        NativeUiLanguage previous = currentLanguage;
        bool wasInitialized = initialized;
        try
        {
            currentLanguage = NativeUiLanguage.Chinese;
            initialized = true;
            if (Text("中文", "English") != "中文") throw new System.InvalidOperationException("Chinese localization selection failed.");
            if (LocalizeDisplayText("已导出 / Exported: C:\\Temp\\report.txt") != "已导出: C:\\Temp\\report.txt") throw new System.InvalidOperationException("Localized dynamic suffix was not preserved.");
            currentLanguage = NativeUiLanguage.English;
            if (Text("中文", "English") != "English") throw new System.InvalidOperationException("English localization selection failed.");
            if (LocalizeDisplayText("执行  /  Apply") != "Apply") throw new System.InvalidOperationException("Bilingual label localization failed.");
            if (LocalizeDisplayText("中文说明\r\nEnglish description") != "English description") throw new System.InvalidOperationException("Bilingual paragraph localization failed.");
            if (LocalizeDisplayText("已导出 / Exported: C:\\Temp\\report.txt") != "Exported: C:\\Temp\\report.txt") throw new System.InvalidOperationException("English dynamic suffix selection failed.");
            if (NativeSettingsService.NormalizeLanguage("zh-Hans") != NativeSettingsService.ChineseLanguage || NativeSettingsService.NormalizeLanguage("en") != NativeSettingsService.EnglishLanguage)
            {
                throw new System.InvalidOperationException("Language normalization failed.");
            }
        }
        finally
        {
            currentLanguage = previous;
            initialized = wasInitialized;
        }
    }

    private static int ScoreChinese(string[] values, int start, int end)
    {
        int score = 0;
        for (int i = start; i < end; i++) if (ContainsCjk(values[i])) score++;
        return score;
    }

    private static string[] Slice(string[] values, int start, int count)
    {
        string[] result = new string[count];
        System.Array.Copy(values, start, result, 0, count);
        return result;
    }

    private static bool ContainsCjk(string value)
    {
        foreach (char ch in value ?? string.Empty)
        {
            if ((ch >= '\u3400' && ch <= '\u9fff') || (ch >= '\uf900' && ch <= '\ufaff')) return true;
        }
        return false;
    }

    private static readonly System.Collections.Generic.Dictionary<string, string> KnownEnglish =
        new System.Collections.Generic.Dictionary<string, string>(System.StringComparer.Ordinal)
        {
            { "浏览", "Browse" }, { "应用方案", "Apply" }, { "预检查", "Plan" }, { "回滚最近", "Restore latest" },
            { "导出诊断", "Export diagnostics" }, { "问题包", "Issue package" }, { "本工具图标", "Tool icon" },
            { "打开 EXE 文件夹", "Open EXE folder" }, { "打开 Icons 文件夹", "Open Icons folder" }, { "备份管理", "Backups" },
            { "隐藏备份", "Hide backups" }, { "问题包→回归", "Issue to regression" }, { "现场验收", "Field evidence" },
            { "附加证据", "Attach evidence" }, { "合并证据", "Merge evidence" }, { "校验证据", "Validate evidence" },
            { "已管理应用", "Managed apps" }, { "刷新列表", "Refresh" }, { "回滚选中", "Restore selected" },
            { "预览清理", "Preview cleanup" }, { "清理旧备份", "Clean old backups" }, { "复制完整日志", "Copy full log" },
            { "附加", "Attach" }, { "取消", "Cancel" }, { "关闭", "Close" }, { "扫描更新", "Scan" },
            { "重应用选中", "Reapply selected" }, { "停止管理", "Stop managing" }, { "语言", "Language" },
            { "一键全选", "Select all" }, { "同步 EXE 图标资源（任务栏）", "Sync EXE icon resource (taskbar)" },
            { "同步运行时资产（托盘）", "Sync runtime assets (tray)" },
            { "刷新 Windows 图标缓存（增强必选）", "Refresh Windows icon cache (required)" },
            { "实验覆盖：更多资产", "Experimental coverage: more assets" }, { "MSIX/UWP 高风险实验项", "MSIX/UWP high-risk experiment" },
            { "浅 / Shallow：命名白名单", "Shallow: name allowlist" }, { "中 / Medium：常见资源目录", "Medium: common resource folders" },
            { "深 / Deep：递归扫描（高风险）", "Deep: recursive scan (high risk)" },
            { "全部 / All", "All" }, { "EXE 图标资源 / EXE", "EXE icon resource" }, { "仅快捷方式 / Shortcut-only", "Shortcut only" },
            { "PWA 图标源 / PWA", "PWA icon source" }, { "包含运行时资产 / Runtime assets", "Includes runtime assets" },
            { "就绪 / Ready", "Ready" }, { "等待输入 / Input required", "Input required" }, { "失败 / Failed", "Failed" },
            { "当前目标不支持 / Target unsupported", "Target unsupported" }, { "完整日志已复制 / Full log copied", "Full log copied" }
        };
}

internal sealed class NativeLanguageSelectionDialog : System.Windows.Forms.Form
{
    private readonly System.Windows.Forms.RadioButton chinese;
    private readonly System.Windows.Forms.RadioButton english;
    public string SelectedLanguageCode { get; private set; }

    public NativeLanguageSelectionDialog(bool installerMode, string selectedLanguage)
    {
        AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
        AutoScaleMode = System.Windows.Forms.AutoScaleMode.Dpi;
        Font = new System.Drawing.Font("Microsoft YaHei UI", 9.5F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point);
        Text = installerMode ? "选择安装语言 / Choose setup language" : "选择界面语言 / Choose interface language";
        StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
        FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = installerMode;
        ClientSize = new System.Drawing.Size(470, 255);
        BackColor = System.Drawing.Color.FromArgb(255, 248, 252);

        System.Windows.Forms.TableLayoutPanel root = new System.Windows.Forms.TableLayoutPanel();
        root.Dock = System.Windows.Forms.DockStyle.Fill;
        root.Padding = new System.Windows.Forms.Padding(24);
        root.ColumnCount = 1;
        root.RowCount = 5;
        root.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
        root.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        root.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        root.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        root.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
        root.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        Controls.Add(root);

        System.Windows.Forms.Label title = new System.Windows.Forms.Label();
        title.Text = installerMode ? "选择安装语言\r\nChoose setup language" : "选择界面语言\r\nChoose interface language";
        title.AutoSize = true;
        title.Font = new System.Drawing.Font(Font.FontFamily, 14F, System.Drawing.FontStyle.Bold);
        title.Margin = new System.Windows.Forms.Padding(0, 0, 0, 14);
        root.Controls.Add(title, 0, 0);

        chinese = new System.Windows.Forms.RadioButton();
        chinese.Text = "简体中文";
        chinese.AutoSize = true;
        chinese.Margin = new System.Windows.Forms.Padding(2, 4, 0, 10);
        root.Controls.Add(chinese, 0, 1);

        english = new System.Windows.Forms.RadioButton();
        english.Text = "English";
        english.AutoSize = true;
        english.Margin = new System.Windows.Forms.Padding(2, 0, 0, 10);
        root.Controls.Add(english, 0, 2);

        if (NativeSettingsService.NormalizeLanguage(selectedLanguage) == NativeSettingsService.ChineseLanguage) chinese.Checked = true;
        else english.Checked = true;

        System.Windows.Forms.FlowLayoutPanel actions = new System.Windows.Forms.FlowLayoutPanel();
        actions.AutoSize = true;
        actions.Dock = System.Windows.Forms.DockStyle.Fill;
        actions.FlowDirection = System.Windows.Forms.FlowDirection.RightToLeft;
        actions.WrapContents = false;
        System.Windows.Forms.Button ok = new System.Windows.Forms.Button();
        ok.Text = "确定 / OK";
        ok.DialogResult = System.Windows.Forms.DialogResult.OK;
        ok.MinimumSize = new System.Drawing.Size(105, 34);
        System.Windows.Forms.Button cancel = new System.Windows.Forms.Button();
        cancel.Text = "取消 / Cancel";
        cancel.DialogResult = System.Windows.Forms.DialogResult.Cancel;
        cancel.MinimumSize = new System.Drawing.Size(105, 34);
        actions.Controls.Add(ok);
        actions.Controls.Add(cancel);
        root.Controls.Add(actions, 0, 4);
        AcceptButton = ok;
        CancelButton = cancel;
        FormClosing += delegate
        {
            SelectedLanguageCode = chinese.Checked ? NativeSettingsService.ChineseLanguage : NativeSettingsService.EnglishLanguage;
        };
    }
}
