using System;
using System.Collections.Generic;
using System.IO;

namespace UosAdb
{
    internal static class AdbLocator
    {
        /// <summary>按优先级返回所有候选 adb.exe 路径。</summary>
        public static IEnumerable<string> Candidates(string configured)
        {
            if (!string.IsNullOrWhiteSpace(configured))
            {
                string p = configured.Trim().Trim('"');
                if (Directory.Exists(p)) yield return Path.Combine(p, "adb.exe");
                else yield return p;
            }

            yield return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "adb.exe");

            string pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var raw in pathVar.Split(';'))
            {
                string dir = raw.Trim();
                if (dir.Length == 0) continue;
                string candidate = null;
                try { candidate = Path.Combine(dir, "adb.exe"); }
                catch { }
                if (!string.IsNullOrEmpty(candidate)) yield return candidate;
            }

            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(local))
                yield return Path.Combine(local, @"Android\Sdk\platform-tools\adb.exe");

            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!string.IsNullOrEmpty(pf))
                yield return Path.Combine(pf, @"Android\platform-tools\adb.exe");

            yield return @"C:\platform-tools\adb.exe";
        }

        public static string Resolve(string configured)
        {
            foreach (var c in Candidates(configured))
            {
                try
                {
                    if (!string.IsNullOrEmpty(c) && File.Exists(c)) return c;
                }
                catch { }
            }
            return null;
        }
    }
}
