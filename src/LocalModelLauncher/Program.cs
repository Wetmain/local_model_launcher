using System.Text;

namespace LocalModelLauncher;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => HandleUiException(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception exception)
                CrashLog.Write(exception, "未处理的异常");
        };

        try
        {
            Application.Run(new MainForm());
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex, "程序启动失败");
            MessageBox.Show(
                "启动器无法继续运行：\n\n" + ex.Message + "\n\n崩溃信息已保存到本机日志。",
                "本地模型启动器",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private static void HandleUiException(Exception exception)
    {
        CrashLog.Write(exception, "界面异常");
        try
        {
            MessageBox.Show(
                "程序遇到了一个意外错误：\n\n" + exception.Message + "\n\n错误信息已写入本机日志，你可以继续使用。",
                "本地模型启动器",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
        catch
        {
            // Keep the UI exception handler itself safe.
        }
    }
}

internal static class CrashLog
{
    public static void Write(Exception exception, string context)
    {
        try
        {
            var dir = Environment.GetEnvironmentVariable("LOCAL_MODEL_LAUNCHER_DATA_DIR");
            if (string.IsNullOrWhiteSpace(dir))
            {
                dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "LocalModelLauncher");
            }
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "launcher.log");
            var entry = new StringBuilder();
            entry.Append('[').Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz")).Append("] ").AppendLine(context);
            entry.AppendLine(exception.ToString());
            entry.AppendLine(new string('-', 72));
            File.AppendAllText(path, entry.ToString(), new UTF8Encoding(false));
        }
        catch
        {
            // Logging must never crash the application.
        }
    }
}
