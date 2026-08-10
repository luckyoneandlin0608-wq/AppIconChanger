internal sealed class NativeDpiRuntimeInfo
{
    public string Awareness;
    public int WindowDpi;
    public int SystemDpi;
    public int ScalePercent;
    public string MonitorName;
    public string ConfigurationSource;
    public bool IsPerMonitorV2;
}

internal static class NativeDpiService
{
    private enum ProcessDpiAwareness
    {
        Unaware = 0,
        SystemAware = 1,
        PerMonitorAware = 2
    }

    private static readonly System.IntPtr DpiUnaware = new System.IntPtr(-1);
    private static readonly System.IntPtr DpiSystemAware = new System.IntPtr(-2);
    private static readonly System.IntPtr DpiPerMonitorAware = new System.IntPtr(-3);
    private static readonly System.IntPtr DpiPerMonitorAwareV2 = new System.IntPtr(-4);
    private static readonly System.IntPtr DpiUnawareGdiScaled = new System.IntPtr(-5);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern System.IntPtr GetThreadDpiAwarenessContext();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool AreDpiAwarenessContextsEqual(System.IntPtr dpiContextA, System.IntPtr dpiContextB);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(System.IntPtr hwnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [System.Runtime.InteropServices.DllImport("shcore.dll")]
    private static extern int GetProcessDpiAwareness(System.IntPtr processHandle, out ProcessDpiAwareness awareness);

    public static NativeDpiRuntimeInfo Capture(System.IntPtr windowHandle)
    {
        string awareness = GetAwarenessName();
        int systemDpi = GetSystemDpiSafe();
        int windowDpi = GetWindowDpiSafe(windowHandle, systemDpi);
        System.Windows.Forms.Screen screen = windowHandle == System.IntPtr.Zero
            ? System.Windows.Forms.Screen.PrimaryScreen
            : System.Windows.Forms.Screen.FromHandle(windowHandle);

        NativeDpiRuntimeInfo info = new NativeDpiRuntimeInfo();
        info.Awareness = awareness;
        info.WindowDpi = windowDpi;
        info.SystemDpi = systemDpi;
        info.ScalePercent = (int)System.Math.Round(windowDpi * 100D / 96D);
        info.MonitorName = screen == null ? "<unknown>" : screen.DeviceName;
        info.ConfigurationSource = GetConfigurationSource();
        info.IsPerMonitorV2 = string.Equals(awareness, "PerMonitorV2", System.StringComparison.Ordinal);
        return info;
    }

    public static int ScaleLogical(System.Windows.Forms.Control control, int logicalValue)
    {
        int dpi = 96;
        try
        {
            if (control != null && control.IsHandleCreated)
            {
                dpi = control.DeviceDpi;
            }
            else
            {
                dpi = GetSystemDpiSafe();
            }
        }
        catch
        {
            dpi = 96;
        }
        return System.Math.Max(1, (int)System.Math.Round(logicalValue * dpi / 96D));
    }

    public static void AssertPerMonitorV2(bool requireConfigurationFile)
    {
        NativeDpiRuntimeInfo info = Capture(System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle);
        if (!info.IsPerMonitorV2)
        {
            throw new System.InvalidOperationException("High-DPI self-test failed: expected PerMonitorV2 but found " + info.Awareness + ".");
        }

        if (requireConfigurationFile)
        {
            AssertConfigurationFile();
        }
    }

    public static void AssertConfigurationFile()
    {
        string configPath = System.Windows.Forms.Application.ExecutablePath + ".config";
        if (!System.IO.File.Exists(configPath))
        {
            throw new System.IO.FileNotFoundException("High-DPI self-test failed: executable configuration is missing.", configPath);
        }
        string text = System.IO.File.ReadAllText(configPath);
        if (text.IndexOf("DpiAwareness", System.StringComparison.OrdinalIgnoreCase) < 0 ||
            text.IndexOf("PerMonitorV2", System.StringComparison.OrdinalIgnoreCase) < 0 ||
            text.IndexOf("EnableWindowsFormsHighDpiAutoResizing", System.StringComparison.OrdinalIgnoreCase) < 0)
        {
            throw new System.InvalidOperationException("High-DPI self-test failed: the executable configuration does not declare the complete PerMonitorV2 contract.");
        }
    }

    public static void SelfTest()
    {
        NativeDpiRuntimeInfo info = Capture(System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle);
        if (string.IsNullOrWhiteSpace(info.Awareness) || info.WindowDpi <= 0 || info.SystemDpi <= 0 || info.ScalePercent <= 0)
        {
            throw new System.InvalidOperationException("Native DPI service self-test failed.");
        }
    }

    private static string GetAwarenessName()
    {
        try
        {
            System.IntPtr context = GetThreadDpiAwarenessContext();
            if (AreDpiAwarenessContextsEqual(context, DpiPerMonitorAwareV2)) return "PerMonitorV2";
            if (AreDpiAwarenessContextsEqual(context, DpiPerMonitorAware)) return "PerMonitor";
            if (AreDpiAwarenessContextsEqual(context, DpiSystemAware)) return "SystemAware";
            if (AreDpiAwarenessContextsEqual(context, DpiUnawareGdiScaled)) return "UnawareGdiScaled";
            if (AreDpiAwarenessContextsEqual(context, DpiUnaware)) return "Unaware";
        }
        catch
        {
        }

        try
        {
            ProcessDpiAwareness awareness;
            if (GetProcessDpiAwareness(System.Diagnostics.Process.GetCurrentProcess().Handle, out awareness) == 0)
            {
                if (awareness == ProcessDpiAwareness.PerMonitorAware) return "PerMonitor";
                if (awareness == ProcessDpiAwareness.SystemAware) return "SystemAware";
                return "Unaware";
            }
        }
        catch
        {
        }
        return "Unknown";
    }

    private static int GetWindowDpiSafe(System.IntPtr windowHandle, int fallback)
    {
        if (windowHandle != System.IntPtr.Zero)
        {
            try
            {
                uint value = GetDpiForWindow(windowHandle);
                if (value > 0) return (int)value;
            }
            catch
            {
            }
        }
        return fallback > 0 ? fallback : 96;
    }

    private static int GetSystemDpiSafe()
    {
        try
        {
            uint value = GetDpiForSystem();
            if (value > 0) return (int)value;
        }
        catch
        {
        }

        try
        {
            using (System.Drawing.Graphics graphics = System.Drawing.Graphics.FromHwnd(System.IntPtr.Zero))
            {
                return (int)System.Math.Round(graphics.DpiX);
            }
        }
        catch
        {
            return 96;
        }
    }

    private static string GetConfigurationSource()
    {
        string configPath = System.Windows.Forms.Application.ExecutablePath + ".config";
        if (System.IO.File.Exists(configPath)) return "app.config: " + configPath;
        string name = System.IO.Path.GetFileName(System.Windows.Forms.Application.ExecutablePath);
        if (name.StartsWith("AppIconChangerSetup", System.StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Uninstall-AppIconChanger", System.StringComparison.OrdinalIgnoreCase))
        {
            return "embedded installer manifest";
        }
        return "missing app.config";
    }
}
