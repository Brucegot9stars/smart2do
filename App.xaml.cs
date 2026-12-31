using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;

namespace DesktopMemo
{
    public partial class App : Application
    {
        private Mutex _mutex;

        protected override void OnStartup(StartupEventArgs e)
        {
            // 先加载用户配置（数据库工作目录 / 日志目录 / 字体字号等），后续日志与存储都按配置定位
            AppSettings.Load();
            // 把字体 / 字号配置写入应用资源，主窗口加载前生效
            Typography.Apply();

            // 未处理异常统一落盘，避免「闪退且查不到原因」
            DispatcherUnhandledException += (s, args) =>
            {
                LogCrash("DispatcherUnhandledException", args.Exception);
                // 主窗口还没起来就出错时不要吞掉（否则会变成无窗口僵尸进程），让它正常退出
                if (MainWindow != null && MainWindow.IsLoaded)
                {
                    args.Handled = true;   // 已记日志，界面异常不再直接把便签关掉
                }
            };
            AppDomain.CurrentDomain.UnhandledException += (s, args) =>
                LogCrash("AppDomainUnhandledException", args.ExceptionObject as Exception);

            // 自检模式：不需要单实例锁，也不显示窗口
            if (e.Args != null && Array.IndexOf(e.Args, "--selftest") >= 0)
            {
                base.OnStartup(e);
                int code = SelfTest.Run();
                Shutdown(code);
                return;
            }

            // 导出模式：把 SQLite 里的任务整表回写 任务看板.md（与看板/Watch 同步后退出，不显示窗口）
            if (e.Args != null && Array.IndexOf(e.Args, "--export-sqlite") >= 0)
            {
                base.OnStartup(e);
                int code = RunExport();
                Shutdown(code);
                return;
            }

            bool createdNew;
            _mutex = new Mutex(true, "Smart2ToDeskWidget_Single", out createdNew);
            if (!createdNew)
            {
                Shutdown();
                return;
            }

            // 应用明暗主题（跟随系统 / 浅色 / 深色）到全局资源，主窗口加载前生效
            ThemeManager.Apply(AppSettings.CurrentTheme);

            base.OnStartup(e);
        }

        private static int RunExport()
        {
            try
            {
                var board = new TaskBoard();
                var db = new SqliteStore();
                // 先同步一次（看板 → SQLite），再整表回写，保证两边一致
                db.SyncFromMarkdown(board.BoardPath, board.SourceLabel(), out _, out _);
                if (db.LastError != null)
                {
                    LogCrash("export-sync", new Exception(db.LastError));
                    return 1;
                }
                if (!db.ExportToBoard(board.BoardPath)) return 1;
                db.MarkExported(board.BoardPath);
                return 0;
            }
            catch (Exception ex)
            {
                LogCrash("export-sqlite", ex);
                return 1;
            }
        }

        private static void LogCrash(string source, Exception ex)
        {
            try
            {
                var dir = AppSettings.CurrentLogDir;
                Directory.CreateDirectory(dir);
                var log = Path.Combine(dir, "desk_widget_crash.log");
                var sb = new StringBuilder();
                sb.AppendLine($"===== {DateTime.Now:yyyy-MM-dd HH:mm:ss} {source}");
                sb.AppendLine(ex != null ? ex.ToString() : "(no exception object)");
                sb.AppendLine();
                File.AppendAllText(log, sb.ToString(), new UTF8Encoding(false));
            }
            catch { /* 日志失败不能再抛异常 */ }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { _mutex?.ReleaseMutex(); } catch { /* ignore */ }
            _mutex?.Dispose();
            base.OnExit(e);
        }
    }
}
