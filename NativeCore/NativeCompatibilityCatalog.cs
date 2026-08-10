internal sealed class NativeCompatibilityRule
{
    public readonly string AppKind;
    public readonly string DisplayName;
    public readonly string SupportLevel;
    public readonly string UpdateIdentity;
    public readonly string ReapplyScope;
    public readonly bool CanTrack;
    public readonly bool CanReapply;
    public readonly bool ShortcutOnlySafe;

    public NativeCompatibilityRule(
        string appKind,
        string displayName,
        string supportLevel,
        string updateIdentity,
        string reapplyScope,
        bool canTrack,
        bool canReapply,
        bool shortcutOnlySafe)
    {
        AppKind = appKind ?? string.Empty;
        DisplayName = displayName ?? string.Empty;
        SupportLevel = supportLevel ?? string.Empty;
        UpdateIdentity = updateIdentity ?? string.Empty;
        ReapplyScope = reapplyScope ?? string.Empty;
        CanTrack = canTrack;
        CanReapply = canReapply;
        ShortcutOnlySafe = shortcutOnlySafe;
    }
}

internal static class NativeCompatibilityCatalog
{
    private static readonly NativeCompatibilityRule[] Rules = new NativeCompatibilityRule[]
    {
        new NativeCompatibilityRule("standard-lnk", "普通快捷方式 / Standard shortcut", "stable", "shortcut path + target", "shortcut-icon + refresh-cache", true, true, true),
        new NativeCompatibilityRule("standard-exe", "标准 EXE / Standard EXE", "stable", "input path + executable fingerprint", "exe-resource + refresh-cache", true, true, false),
        new NativeCompatibilityRule("flutter", "Flutter", "stable", "shortcut + executable + flutter asset set", "exe-resource + runtime-assets + refresh-cache", true, true, false),
        new NativeCompatibilityRule("generic-assets", "通用运行时资产 / Generic runtime assets", "experimental", "shortcut + executable + named asset set", "exe-resource + named-runtime-assets + refresh-cache", true, true, false),
        new NativeCompatibilityRule("squirrel", "Squirrel / Electron", "stable", "shortcut + Update.exe root + processStart name", "latest app-* EXE + root icon + shortcut + refresh-cache", true, true, false),
        new NativeCompatibilityRule("chrome-pwa", "Chrome PWA", "stable", "shortcut + browser kind + app-id", "PWA icon source + MD5 + shortcuts + refresh-cache", true, true, true),
        new NativeCompatibilityRule("edge-pwa", "Edge PWA", "stable", "shortcut + browser kind + app-id", "PWA icon source + MD5 + shortcuts + refresh-cache", true, true, true),
        new NativeCompatibilityRule("system-launcher", "系统启动器快捷方式 / System launcher shortcut", "stable-limited", "shortcut path + arguments", "shortcut-icon + refresh-cache", true, true, true),
        new NativeCompatibilityRule("wsl-ollama", "WSL / Ollama 启动器", "stable-limited", "shortcut path + WSL arguments", "shortcut-icon + refresh-cache", true, true, true),
        new NativeCompatibilityRule("broken-lnk", "失效快捷方式 / Broken shortcut", "blocked", "shortcut path", "repair target first", true, false, false),
        new NativeCompatibilityRule("protected-system-exe", "受保护系统 EXE / Protected system EXE", "diagnostics-only", "protected path", "diagnostics only", false, false, false),
        new NativeCompatibilityRule("msix-uwp", "MSIX / UWP", "diagnostics-only", "package identity", "diagnostics only", false, false, false)
    };

    public static NativeCompatibilityRule GetRule(string appKind)
    {
        string value = appKind ?? string.Empty;
        for (int i = 0; i < Rules.Length; i++)
        {
            if (string.Equals(Rules[i].AppKind, value, System.StringComparison.OrdinalIgnoreCase))
            {
                return Rules[i];
            }
        }
        return new NativeCompatibilityRule(value, "未知目标 / Unknown target", "unsupported", "unknown", "diagnostics only", false, false, false);
    }

    public static NativeCompatibilityRule[] GetRules()
    {
        NativeCompatibilityRule[] copy = new NativeCompatibilityRule[Rules.Length];
        System.Array.Copy(Rules, copy, Rules.Length);
        return copy;
    }

    public static string BuildReport()
    {
        System.Text.StringBuilder text = new System.Text.StringBuilder();
        text.AppendLine("AppIconChanger Compatibility Catalog / 兼容目录");
        text.AppendLine("================================================");
        for (int i = 0; i < Rules.Length; i++)
        {
            NativeCompatibilityRule rule = Rules[i];
            text.AppendLine(
                rule.AppKind + " | " + rule.SupportLevel +
                " | track=" + rule.CanTrack.ToString().ToLowerInvariant() +
                " | reapply=" + rule.CanReapply.ToString().ToLowerInvariant() +
                " | identity=" + rule.UpdateIdentity +
                " | scope=" + rule.ReapplyScope);
        }
        return text.ToString().TrimEnd();
    }

    public static void SelfTest()
    {
        if (Rules.Length < 12)
        {
            throw new System.InvalidOperationException("Compatibility catalog is incomplete.");
        }
        if (!GetRule("flutter").CanReapply || !GetRule("chrome-pwa").CanTrack)
        {
            throw new System.InvalidOperationException("Stable compatibility rules are missing managed-app support.");
        }
        if (GetRule("msix-uwp").CanReapply || GetRule("protected-system-exe").CanTrack)
        {
            throw new System.InvalidOperationException("Protected targets must remain diagnostics-only.");
        }
        if (GetRule("unsupported-value").CanReapply)
        {
            throw new System.InvalidOperationException("Unknown targets must not be re-applied.");
        }
    }
}
