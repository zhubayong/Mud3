using System;
using System.IO;
using System.Text;

namespace Client.Envir
{
    /// <summary>
    /// 客户端诊断日志：写到 &lt;客户端目录&gt;\DiagLogs\client-yyyyMMdd.log。
    /// 目的：出错时能收集完整堆栈，而不是只在弹窗里显示一行。
    /// </summary>
    public static class DiagnosticLog
    {
        static readonly object Sync = new object();

        public static string LogDirectory
        {
            get
            {
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "DiagLogs");
                try { Directory.CreateDirectory(dir); } catch { }
                return dir;
            }
        }

        public static string CurrentFile => Path.Combine(LogDirectory, $"client-{DateTime.Now:yyyyMMdd}.log");

        public static void Info(string message) => Write("INFO", message, null);
        public static void Warn(string message) => Write("WARN", message, null);
        public static void Error(string message) => Write("ERROR", message, null);
        public static void Exception(string context, Exception ex) => Write("EXCEPTION", context, ex);

        public static void Write(string level, string message, Exception ex)
        {
            try
            {
                var sb = new StringBuilder();
                sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append(" [").Append(level).Append("] ");
                if (!string.IsNullOrEmpty(message)) sb.Append(message);
                sb.AppendLine();

                if (ex != null) sb.AppendLine(ex.ToString());

                lock (Sync)
                {
                    File.AppendAllText(CurrentFile, sb.ToString(), Encoding.UTF8);
                }
            }
            catch
            {
                // 日志失败绝不影响游戏
            }
        }
    }
}
