using System;
using System.IO;
using System.Text;

namespace DesktopMemo
{
    /// <summary>轻量诊断日志：只记录拖动/缩放的关键事件，写入日志目录（默认 %USERPROFILE%\.smart2do\desk_widget_drag.log，可在配置中修改）。</summary>
    internal static class Diag
    {
        private static readonly object Gate = new object();

        public static void Log(string message)
        {
            try
            {
                var dir = AppSettings.CurrentLogDir;
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, "desk_widget_drag.log");
                lock (Gate)
                {
                    var fi = new FileInfo(path);
                    if (fi.Exists && fi.Length > 256 * 1024)
                    {
                        try { fi.Delete(); } catch { }
                    }
                    File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} {message}\r\n", new UTF8Encoding(false));
                }
            }
            catch { /* 日志失败不能影响主功能 */ }
        }
    }
}
