using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace PstModManager;

public partial class App : Application
{
    public static string ManagerDir =>
        Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 无界面自检：PSTModManagerWPF.exe --selftest [游戏目录]
        if (e.Args.Any(a => a.Equals("--selftest", StringComparison.OrdinalIgnoreCase)))
        {
            var code = SelfTest.Run(e.Args);
            Shutdown(code);
            return;
        }

        // SDK 自检：PSTModManagerWPF.exe --sdktest —— 资产 API 全链路（解析/回退/覆盖/打包）
        if (e.Args.Any(a => a.Equals("--sdktest", StringComparison.OrdinalIgnoreCase)))
        {
            var code = SdkSelfTest.Run(e.Args);
            Shutdown(code);
            return;
        }

        DispatcherUnhandledException += OnUnhandled;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            CrashLog(args.ExceptionObject as Exception);
        try
        {
            // 只在有控制台时设置（WinExe 默认没有，设置会抛 IOException）
            if (Console.Out != null) Console.OutputEncoding = Encoding.UTF8;
        }
        catch
        {
            // 没有控制台就忽略
        }
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        CrashLog(e.Exception);
        MessageBox.Show("程序遇到未处理的错误，已写入 Data\\crash.log：\n\n" + e.Exception.Message,
            "MOD 管理器", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }

    private static void CrashLog(Exception? ex)
    {
        try
        {
            var dir = Path.Combine(ManagerDir, "Data");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "crash.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch
        {
            // 连日志都写不了就放弃，避免二次崩溃
        }
    }
}