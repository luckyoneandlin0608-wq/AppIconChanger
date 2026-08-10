using System;
using System.Reflection;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;

[assembly: AssemblyTitle("App Icon Changer Native Updater / 原生更新器")]
[assembly: AssemblyDescription("Native self icon updater for App Icon Changer")]
[assembly: AssemblyCompany("AppIconChanger")]
[assembly: AssemblyProduct("App Icon Changer / 应用图标更换器")]
[assembly: AssemblyVersion("0.3.2.0")]
[assembly: AssemblyFileVersion("0.3.2.0")]



internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            NativeLocalizationService.Initialize(args);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            return NativeSelfIconUpdaterService.Run(args);
        }
        catch (Exception ex)
        {
            bool quiet = HasArg(args, "-Quiet");
            NativeSelfIconUpdaterService.WriteFailureLog(args, ex.ToString());
            string message = BuildFailureDialogText(ex, args);
            Console.Error.WriteLine(ex.ToString());
            if (!quiet)
            {
                MessageBox.Show(
                    message,
                    NativeLocalizationService.Text("应用图标更换器原生更新器", "App Icon Changer Native Updater"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
            return 1;
        }
    }

    private static string BuildFailureDialogText(Exception ex, string[] args)
    {
        bool isAdmin = false;
        try
        {
            WindowsIdentity identity = WindowsIdentity.GetCurrent();
            WindowsPrincipal principal = new WindowsPrincipal(identity);
            isAdmin = principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
        }

        string target = GetArgValue(args, "-InstallDir");
        if (string.IsNullOrWhiteSpace(target))
        {
            target = Assembly.GetExecutingAssembly().Location;
        }
        string reason = ex == null || string.IsNullOrWhiteSpace(ex.Message)
            ? NativeLocalizationService.Text("未知更新错误。", "Unknown updater error.")
            : ex.Message;
        StringBuilder message = new StringBuilder();
        message.AppendLine(NativeLocalizationService.Text("本工具图标更新失败", "Tool icon update failed"));
        message.AppendLine("========================================");
        message.AppendLine(NativeLocalizationService.Text("失败对象：", "Target: ") + target);
        message.AppendLine(NativeLocalizationService.Text("是否管理员：", "Administrator: ") + (isAdmin ? NativeLocalizationService.Text("是", "Yes") : NativeLocalizationService.Text("否", "No")));
        message.AppendLine(NativeLocalizationService.Text("失败原因：", "Reason:"));
        message.AppendLine(NativeLocalizationService.LocalizeDisplayText(reason));
        message.AppendLine();
        message.AppendLine(NativeLocalizationService.Text("建议下一步：", "Suggested next steps:"));
        message.AppendLine(NativeLocalizationService.Text("1. 关闭 AppIconChanger 后重试。", "1. Close AppIconChanger and try again."));
        message.AppendLine(NativeLocalizationService.Text("2. 确认安装目录未被安全软件锁定。", "2. Confirm that security software is not locking the install folder."));
        message.AppendLine(NativeLocalizationService.Text("3. 若目录受保护，请允许原生 UAC 请求。", "3. Allow the native UAC request if the folder is protected."));
        return message.ToString().TrimEnd();
    }

    private static bool HasArg(string[] args, string expected)
    {
        foreach (string arg in args ?? new string[0])
        {
            if (string.Equals(arg, expected, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static string GetArgValue(string[] args, string expected)
    {
        for (int i = 0; i < (args == null ? 0 : args.Length - 1); i++)
        {
            if (string.Equals(args[i], expected, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1] ?? string.Empty;
            }
        }
        return string.Empty;
    }
}
