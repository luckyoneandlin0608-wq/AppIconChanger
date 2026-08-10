internal sealed class NativeShellLinkData
{
    public string TargetPath = string.Empty;
    public string Arguments = string.Empty;
    public string WorkingDirectory = string.Empty;
    public string Description = string.Empty;
    public string IconLocation = string.Empty;
}

internal static class NativeShellLinkService
{
    private const int BufferLength = 32768;
    private const uint SlgpRawPath = 0x00000004;
    private static readonly System.Guid ShellLinkClassId = new System.Guid("00021401-0000-0000-C000-000000000046");

    public static NativeShellLinkData Read(string shortcutPath)
    {
        string path = NormalizeExistingPath(shortcutPath);
        IShellLinkW link = null;
        try
        {
            link = CreateLink();
            Load(link, path);

            System.Text.StringBuilder target = new System.Text.StringBuilder(BufferLength);
            System.Text.StringBuilder arguments = new System.Text.StringBuilder(BufferLength);
            System.Text.StringBuilder workingDirectory = new System.Text.StringBuilder(BufferLength);
            System.Text.StringBuilder description = new System.Text.StringBuilder(BufferLength);
            System.Text.StringBuilder iconPath = new System.Text.StringBuilder(BufferLength);
            int iconIndex;

            ThrowIfFailed(link.GetPath(target, target.Capacity, System.IntPtr.Zero, SlgpRawPath), "read target", path);
            ThrowIfFailed(link.GetArguments(arguments, arguments.Capacity), "read arguments", path);
            ThrowIfFailed(link.GetWorkingDirectory(workingDirectory, workingDirectory.Capacity), "read working directory", path);
            ThrowIfFailed(link.GetDescription(description, description.Capacity), "read description", path);
            ThrowIfFailed(link.GetIconLocation(iconPath, iconPath.Capacity, out iconIndex), "read icon location", path);

            NativeShellLinkData data = new NativeShellLinkData();
            data.TargetPath = target.ToString();
            data.Arguments = arguments.ToString();
            data.WorkingDirectory = workingDirectory.ToString();
            data.Description = description.ToString();
            data.IconLocation = FormatIconLocation(iconPath.ToString(), iconIndex);
            return data;
        }
        finally
        {
            Release(link);
        }
    }

    public static void CreateOrReplace(
        string shortcutPath,
        string targetPath,
        string arguments,
        string workingDirectory,
        string description,
        string iconLocation)
    {
        string path = NormalizeOutputPath(shortcutPath);
        string parent = System.IO.Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(parent))
        {
            System.IO.Directory.CreateDirectory(parent);
        }

        IShellLinkW link = null;
        try
        {
            link = CreateLink();
            SetLinkValues(link, path, targetPath, arguments, workingDirectory, description, iconLocation);
            Save(link, path);
        }
        finally
        {
            Release(link);
        }
    }

    public static string SetIconLocation(string shortcutPath, string iconLocation)
    {
        string path = NormalizeExistingPath(shortcutPath);
        IShellLinkW link = null;
        try
        {
            link = CreateLink();
            Load(link, path);

            System.Text.StringBuilder previousPath = new System.Text.StringBuilder(BufferLength);
            int previousIndex;
            ThrowIfFailed(link.GetIconLocation(previousPath, previousPath.Capacity, out previousIndex), "read icon location", path);

            string parsedPath;
            int parsedIndex;
            ParseIconLocation(iconLocation, out parsedPath, out parsedIndex);
            ThrowIfFailed(link.SetIconLocation(parsedPath, parsedIndex), "set icon location", path);
            Save(link, path);
            return FormatIconLocation(previousPath.ToString(), previousIndex);
        }
        finally
        {
            Release(link);
        }
    }

    public static void SetTargetAndIconLocation(string shortcutPath, string targetPath, string iconLocation)
    {
        string path = NormalizeExistingPath(shortcutPath);
        IShellLinkW link = null;
        try
        {
            link = CreateLink();
            Load(link, path);
            ThrowIfFailed(link.SetPath(targetPath ?? string.Empty), "set target", path);

            string parsedPath;
            int parsedIndex;
            ParseIconLocation(iconLocation, out parsedPath, out parsedIndex);
            ThrowIfFailed(link.SetIconLocation(parsedPath, parsedIndex), "set icon location", path);
            Save(link, path);
        }
        finally
        {
            Release(link);
        }
    }

    private static void SetLinkValues(
        IShellLinkW link,
        string shortcutPath,
        string targetPath,
        string arguments,
        string workingDirectory,
        string description,
        string iconLocation)
    {
        ThrowIfFailed(link.SetPath(targetPath ?? string.Empty), "set target", shortcutPath);
        ThrowIfFailed(link.SetArguments(arguments ?? string.Empty), "set arguments", shortcutPath);
        ThrowIfFailed(link.SetWorkingDirectory(workingDirectory ?? string.Empty), "set working directory", shortcutPath);
        ThrowIfFailed(link.SetDescription(description ?? string.Empty), "set description", shortcutPath);

        string parsedPath;
        int parsedIndex;
        ParseIconLocation(iconLocation, out parsedPath, out parsedIndex);
        ThrowIfFailed(link.SetIconLocation(parsedPath, parsedIndex), "set icon location", shortcutPath);
    }

    private static IShellLinkW CreateLink()
    {
        System.Type type = System.Type.GetTypeFromCLSID(ShellLinkClassId, true);
        return (IShellLinkW)System.Activator.CreateInstance(type);
    }

    private static void Load(IShellLinkW link, string path)
    {
        System.Runtime.InteropServices.ComTypes.IPersistFile file = (System.Runtime.InteropServices.ComTypes.IPersistFile)link;
        file.Load(path, 0);
    }

    private static void Save(IShellLinkW link, string path)
    {
        System.Runtime.InteropServices.ComTypes.IPersistFile file = (System.Runtime.InteropServices.ComTypes.IPersistFile)link;
        file.Save(path, true);
    }

    private static string NormalizeExistingPath(string path)
    {
        string fullPath = NormalizeOutputPath(path);
        if (!System.IO.File.Exists(fullPath))
        {
            throw new System.IO.FileNotFoundException("Shortcut does not exist.", fullPath);
        }
        return fullPath;
    }

    private static string NormalizeOutputPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new System.ArgumentException("Shortcut path is required.", "path");
        }
        return System.IO.Path.GetFullPath(path);
    }

    private static string FormatIconLocation(string path, int index)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }
        return path + "," + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static void ParseIconLocation(string iconLocation, out string path, out int index)
    {
        path = iconLocation == null ? string.Empty : iconLocation.Trim();
        index = 0;
        int comma = path.LastIndexOf(',');
        if (comma <= 0)
        {
            return;
        }

        int parsed;
        if (int.TryParse(path.Substring(comma + 1).Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out parsed))
        {
            index = parsed;
            path = path.Substring(0, comma).Trim().Trim('"');
        }
    }

    private static void ThrowIfFailed(int result, string operation, string shortcutPath)
    {
        if (result < 0)
        {
            throw new System.Runtime.InteropServices.COMException(
                "Unable to " + operation + " for shortcut: " + shortcutPath,
                result);
        }
    }

    private static void Release(object value)
    {
        if (value != null && System.Runtime.InteropServices.Marshal.IsComObject(value))
        {
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(value);
        }
    }

    [System.Runtime.InteropServices.ComImport]
    [System.Runtime.InteropServices.Guid("000214F9-0000-0000-C000-000000000046")]
    [System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        [System.Runtime.InteropServices.PreserveSig]
        int GetPath(
            [System.Runtime.InteropServices.Out, System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] System.Text.StringBuilder file,
            int maximumPath,
            System.IntPtr findData,
            uint flags);

        [System.Runtime.InteropServices.PreserveSig]
        int GetIDList(out System.IntPtr itemIdList);

        [System.Runtime.InteropServices.PreserveSig]
        int SetIDList(System.IntPtr itemIdList);

        [System.Runtime.InteropServices.PreserveSig]
        int GetDescription(
            [System.Runtime.InteropServices.Out, System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] System.Text.StringBuilder name,
            int maximumName);

        [System.Runtime.InteropServices.PreserveSig]
        int SetDescription([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string name);

        [System.Runtime.InteropServices.PreserveSig]
        int GetWorkingDirectory(
            [System.Runtime.InteropServices.Out, System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] System.Text.StringBuilder directory,
            int maximumPath);

        [System.Runtime.InteropServices.PreserveSig]
        int SetWorkingDirectory([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string directory);

        [System.Runtime.InteropServices.PreserveSig]
        int GetArguments(
            [System.Runtime.InteropServices.Out, System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] System.Text.StringBuilder arguments,
            int maximumArguments);

        [System.Runtime.InteropServices.PreserveSig]
        int SetArguments([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string arguments);

        [System.Runtime.InteropServices.PreserveSig]
        int GetHotkey(out short hotkey);

        [System.Runtime.InteropServices.PreserveSig]
        int SetHotkey(short hotkey);

        [System.Runtime.InteropServices.PreserveSig]
        int GetShowCmd(out int showCommand);

        [System.Runtime.InteropServices.PreserveSig]
        int SetShowCmd(int showCommand);

        [System.Runtime.InteropServices.PreserveSig]
        int GetIconLocation(
            [System.Runtime.InteropServices.Out, System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] System.Text.StringBuilder iconPath,
            int maximumPath,
            out int iconIndex);

        [System.Runtime.InteropServices.PreserveSig]
        int SetIconLocation(
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string iconPath,
            int iconIndex);

        [System.Runtime.InteropServices.PreserveSig]
        int SetRelativePath(
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string relativePath,
            uint reserved);

        [System.Runtime.InteropServices.PreserveSig]
        int Resolve(System.IntPtr windowHandle, uint flags);

        [System.Runtime.InteropServices.PreserveSig]
        int SetPath([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string file);
    }
}
