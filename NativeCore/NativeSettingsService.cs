internal static class NativeSettingsService
{
    internal const string ChineseLanguage = "zh-CN";
    internal const string EnglishLanguage = "en-US";
    private static readonly object SyncRoot = new object();

    public static string SettingsPath
    {
        get
        {
            string overrideRoot = System.Environment.GetEnvironmentVariable("APPICONCHANGER_SETTINGS_ROOT");
            string root = string.IsNullOrWhiteSpace(overrideRoot)
                ? System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData)
                : overrideRoot;
            if (string.IsNullOrWhiteSpace(root)) root = System.IO.Path.GetTempPath();
            return System.IO.Path.Combine(root, "AppIconChanger", "settings.json");
        }
    }

    public static bool TryReadLanguage(out string language)
    {
        language = string.Empty;
        try
        {
            string path = SettingsPath;
            if (!System.IO.File.Exists(path)) return false;
            string json = System.IO.File.ReadAllText(path, System.Text.Encoding.UTF8);
            System.Text.RegularExpressions.Match match = System.Text.RegularExpressions.Regex.Match(
                json ?? string.Empty,
                "\\\"language\\\"\\s*:\\s*\\\"(?<value>[^\\\"]+)\\\"",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!match.Success) return false;
            language = NormalizeLanguage(match.Groups["value"].Value);
            return language.Length > 0;
        }
        catch
        {
            language = string.Empty;
            return false;
        }
    }

    public static bool HasLanguageSetting()
    {
        string ignored;
        return TryReadLanguage(out ignored);
    }

    public static void SaveLanguage(string language)
    {
        string normalized = NormalizeLanguage(language);
        if (normalized.Length == 0) throw new System.ArgumentException("Unsupported UI language: " + (language ?? "<null>"));

        lock (SyncRoot)
        {
            string path = SettingsPath;
            string directory = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory)) System.IO.Directory.CreateDirectory(directory);
            string temporary = path + ".tmp-" + System.Guid.NewGuid().ToString("N");
            string json = "{\r\n" +
                "  \"schemaVersion\": 1,\r\n" +
                "  \"language\": \"" + normalized + "\"\r\n" +
                "}\r\n";
            try
            {
                System.IO.File.WriteAllText(temporary, json, new System.Text.UTF8Encoding(false));
                if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
                System.IO.File.Move(temporary, path);
            }
            finally
            {
                try { if (System.IO.File.Exists(temporary)) System.IO.File.Delete(temporary); }
                catch { }
            }
        }
    }

    public static string NormalizeLanguage(string language)
    {
        string value = (language ?? string.Empty).Trim().Replace('_', '-');
        if (value.Equals("zh", System.StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("zh-", System.StringComparison.OrdinalIgnoreCase) ||
            value.Equals("cn", System.StringComparison.OrdinalIgnoreCase) ||
            value.Equals("chinese", System.StringComparison.OrdinalIgnoreCase))
        {
            return ChineseLanguage;
        }
        if (value.Equals("en", System.StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("en-", System.StringComparison.OrdinalIgnoreCase) ||
            value.Equals("english", System.StringComparison.OrdinalIgnoreCase))
        {
            return EnglishLanguage;
        }
        return string.Empty;
    }

    public static string DetectSystemLanguage()
    {
        try
        {
            string name = System.Globalization.CultureInfo.CurrentUICulture.Name;
            if (!string.IsNullOrWhiteSpace(name) && name.StartsWith("zh", System.StringComparison.OrdinalIgnoreCase))
            {
                return ChineseLanguage;
            }
        }
        catch
        {
        }
        return EnglishLanguage;
    }

    internal static string FindLanguageArgument(string[] args)
    {
        string[] values = args ?? new string[0];
        for (int i = 0; i < values.Length; i++)
        {
            string value = values[i] ?? string.Empty;
            string[] prefixes = new string[] { "--language=", "-language=", "/language=", "--lang=", "/lang=" };
            foreach (string prefix in prefixes)
            {
                if (value.StartsWith(prefix, System.StringComparison.OrdinalIgnoreCase))
                {
                    return NormalizeLanguage(value.Substring(prefix.Length).Trim('"'));
                }
            }
            if ((value.Equals("--language", System.StringComparison.OrdinalIgnoreCase) ||
                 value.Equals("-Language", System.StringComparison.OrdinalIgnoreCase) ||
                 value.Equals("/language", System.StringComparison.OrdinalIgnoreCase)) && i + 1 < values.Length)
            {
                return NormalizeLanguage(values[i + 1]);
            }
        }
        return string.Empty;
    }

    public static void SelfTest()
    {
        string previous = System.Environment.GetEnvironmentVariable("APPICONCHANGER_SETTINGS_ROOT");
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AppIconChanger-Settings-Test-" + System.Guid.NewGuid().ToString("N"));
        try
        {
            System.Environment.SetEnvironmentVariable("APPICONCHANGER_SETTINGS_ROOT", root);
            if (HasLanguageSetting()) throw new System.InvalidOperationException("A new settings root unexpectedly contains a language setting.");
            SaveLanguage("zh");
            string language;
            if (!TryReadLanguage(out language) || language != ChineseLanguage) throw new System.InvalidOperationException("Chinese language setting did not round-trip.");
            SaveLanguage("en-US");
            if (!TryReadLanguage(out language) || language != EnglishLanguage) throw new System.InvalidOperationException("English language setting did not round-trip.");
            byte[] bytes = System.IO.File.ReadAllBytes(SettingsPath);
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) throw new System.InvalidOperationException("Settings JSON must be UTF-8 without BOM.");
        }
        finally
        {
            System.Environment.SetEnvironmentVariable("APPICONCHANGER_SETTINGS_ROOT", previous);
            try { if (System.IO.Directory.Exists(root)) System.IO.Directory.Delete(root, true); }
            catch { }
        }
    }
}
