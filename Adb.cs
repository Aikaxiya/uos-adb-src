using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace UosAdb
{
    internal class AdbResult
    {
        public int ExitCode;
        public bool TimedOut;
        public string StdOut = "";
        public string StdErr = "";

        public string All
        {
            get
            {
                string s = StdOut;
                if (!string.IsNullOrEmpty(StdErr))
                    s = s.Length == 0 ? StdErr : s + Environment.NewLine + StdErr;
                return s.Trim();
            }
        }
    }

    internal static class Adb
    {
        private static string Quote(string s)
        {
            if (string.IsNullOrEmpty(s)) return "\"\"";
            if (s.IndexOf(' ') < 0 && s.IndexOf('\t') < 0 && s.IndexOf('"') < 0) return s;

            var sb = new StringBuilder("\"");
            int backslashes = 0;
            foreach (char c in s)
            {
                if (c == '\\') { backslashes++; continue; }
                if (c == '"')
                {
                    sb.Append('\\', backslashes * 2 + 1);
                    sb.Append('"');
                    backslashes = 0;
                    continue;
                }
                sb.Append('\\', backslashes);
                backslashes = 0;
                sb.Append(c);
            }
            sb.Append('\\', backslashes * 2);
            sb.Append('"');
            return sb.ToString();
        }

        private static string BuildArguments(string[] args)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < args.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(Quote(args[i]));
            }
            return sb.ToString();
        }

        private static ProcessStartInfo CreateStartInfo(string adbPath, string[] args)
        {
            var psi = new ProcessStartInfo(adbPath)
            {
                Arguments = BuildArguments(args),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            return psi;
        }

        public static Task<AdbResult> RunTextAsync(string adbPath, string[] args)
        {
            return RunTextAsync(adbPath, args, 0);
        }

        /// <summary>timeoutMs &gt; 0 时超时强杀进程，避免不可达地址把批量任务卡死。</summary>
        public static Task<AdbResult> RunTextAsync(string adbPath, string[] args, int timeoutMs)
        {
            return Task.Run(() =>
            {
                var result = new AdbResult();
                var psi = CreateStartInfo(adbPath, args);

                using (var p = new Process())
                {
                    p.StartInfo = psi;
                    p.Start();
                    var outTask = p.StandardOutput.ReadToEndAsync();
                    var errTask = p.StandardError.ReadToEndAsync();

                    if (timeoutMs > 0)
                    {
                        if (!p.WaitForExit(timeoutMs))
                        {
                            try { p.Kill(); } catch { }
                            result.TimedOut = true;
                            result.ExitCode = -1;
                            try { p.WaitForExit(3000); } catch { }
                        }
                        else
                        {
                            result.ExitCode = p.ExitCode;
                        }
                    }
                    else
                    {
                        p.WaitForExit();
                        result.ExitCode = p.ExitCode;
                    }

                    try { result.StdOut = outTask.Wait(3000) ? outTask.Result : ""; } catch { }
                    try { result.StdErr = errTask.Wait(3000) ? errTask.Result : ""; } catch { }

                    if (result.TimedOut && string.IsNullOrEmpty(result.StdErr))
                        result.StdErr = "执行超时（" + (timeoutMs / 1000) + " 秒无响应）";
                }
                return result;
            });
        }

        public static Task<byte[]> RunBinaryAsync(string adbPath, string[] args)
        {
            return Task.Run(() =>
            {
                var psi = CreateStartInfo(adbPath, args);

                using (var p = new Process())
                {
                    p.StartInfo = psi;
                    p.Start();

                    var errTask = p.StandardError.ReadToEndAsync();
                    byte[] data;
                    using (var ms = new MemoryStream())
                    {
                        p.StandardOutput.BaseStream.CopyTo(ms);
                        data = ms.ToArray();
                    }
                    p.WaitForExit();
                    errTask.Wait();
                    return data;
                }
            });
        }
    }
}
