using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace UosAdb
{
    internal class AppConfig
    {
        public string AdbPath = "";
        public bool AutoRefresh = true;
        public bool BatchDisconnect = false;
        public bool BatchGrantAll = false;
        public bool BatchGrantInstall = false;
        public bool BatchInstall = true;
        public bool BatchRestart = true;
        public bool BatchRetry = false;

        public string BatchTargets = "";
        public string LastAddress = "192.168.0.100:5555";
        public string LastApk = "";
        public string LastPackage = "";
        public List<string> RecentAddresses = new List<string>();
        public string RemoteDir = "/data/local/tmp/";
    }

    internal static class ConfigStore
    {
        private const string FileName = "uos-adb-tool.ini";
        private static string _path;

        public static string Path_
        {
            get
            {
                if (_path != null) return _path;

                string beside = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, FileName);
                try
                {
                    if (File.Exists(beside))
                    {
                        _path = beside;
                        return _path;
                    }

                    // 试写一次，确认程序目录可写（便携优先）
                    using (File.Create(beside, 1, FileOptions.DeleteOnClose))
                    {
                    }

                    _path = beside;
                    return _path;
                }
                catch
                {
                    // 程序目录不可写（如 Program Files），退回用户配置目录
                }

                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UosAdbTool");
                Directory.CreateDirectory(dir);
                _path = Path.Combine(dir, "config.ini");
                return _path;
            }
        }

        public static AppConfig Load()
        {
            var cfg = new AppConfig();
            try
            {
                if (!File.Exists(Path_)) return cfg;
                foreach (var raw in File.ReadAllLines(Path_, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;

                    int idx = line.IndexOf('=');
                    if (idx <= 0) continue;

                    string key = line.Substring(0, idx).Trim();
                    string value = line.Substring(idx + 1).Trim();

                    if (key.Equals("adb_path", StringComparison.OrdinalIgnoreCase)) cfg.AdbPath = value;
                    else if (key.Equals("last_address", StringComparison.OrdinalIgnoreCase)) cfg.LastAddress = value;
                    else if (key.Equals("last_package", StringComparison.OrdinalIgnoreCase)) cfg.LastPackage = value;
                    else if (key.Equals("last_apk", StringComparison.OrdinalIgnoreCase)) cfg.LastApk = value;
                    else if (key.Equals("remote_dir", StringComparison.OrdinalIgnoreCase)) cfg.RemoteDir = value;
                    else if (key.Equals("auto_refresh", StringComparison.OrdinalIgnoreCase))
                        cfg.AutoRefresh = value != "0";
                    else if (key.Equals("recent", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var a in value.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            string t = a.Trim();
                            if (t.Length > 0 && !cfg.RecentAddresses.Contains(t)) cfg.RecentAddresses.Add(t);
                        }
                    }
                    else if (key.Equals("batch_targets", StringComparison.OrdinalIgnoreCase)) cfg.BatchTargets = value;
                    else if (key.Equals("batch_install", StringComparison.OrdinalIgnoreCase))
                        cfg.BatchInstall = value != "0";
                    else if (key.Equals("batch_restart", StringComparison.OrdinalIgnoreCase))
                        cfg.BatchRestart = value != "0";
                    else if (key.Equals("batch_grant_install", StringComparison.OrdinalIgnoreCase))
                        cfg.BatchGrantInstall = value != "0";
                    else if (key.Equals("batch_grant_all", StringComparison.OrdinalIgnoreCase))
                        cfg.BatchGrantAll = value != "0";
                    else if (key.Equals("batch_retry", StringComparison.OrdinalIgnoreCase))
                        cfg.BatchRetry = value != "0";
                    else if (key.Equals("batch_disconnect", StringComparison.OrdinalIgnoreCase))
                        cfg.BatchDisconnect = value != "0";
                }
            }
            catch
            {
                // 配置损坏时按默认值启动
            }

            return cfg;
        }

        public static void Save(AppConfig cfg)
        {
            var lines = new List<string>
            {
                "# UOS ADB 工具配置",
                "adb_path=" + (cfg.AdbPath ?? ""),
                "last_address=" + (cfg.LastAddress ?? ""),
                "last_package=" + (cfg.LastPackage ?? ""),
                "last_apk=" + (cfg.LastApk ?? ""),
                "remote_dir=" + (cfg.RemoteDir ?? "/data/local/tmp/"),
                "auto_refresh=" + (cfg.AutoRefresh ? "1" : "0"),
                "recent=" + string.Join("|", cfg.RecentAddresses.ToArray()),
                "batch_targets=" + (cfg.BatchTargets ?? ""),
                "batch_install=" + (cfg.BatchInstall ? "1" : "0"),
                "batch_restart=" + (cfg.BatchRestart ? "1" : "0"),
                "batch_grant_install=" + (cfg.BatchGrantInstall ? "1" : "0"),
                "batch_grant_all=" + (cfg.BatchGrantAll ? "1" : "0"),
                "batch_retry=" + (cfg.BatchRetry ? "1" : "0"),
                "batch_disconnect=" + (cfg.BatchDisconnect ? "1" : "0")
            };
            File.WriteAllLines(Path_, lines, new UTF8Encoding(true));
        }
    }
}