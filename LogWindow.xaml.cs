using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using Microsoft.Win32;

namespace UosAdb
{
    public partial class LogWindow : Window
    {
        private static readonly Regex LineRegex = new Regex(
            @"^\d{2}-\d{2}\s+\d{2}:\d{2}:\d{2}\.\d{3}\s+\d+\s+\d+\s+([VDIWEF])\s+([^:]+?)\s*:",
            RegexOptions.Compiled);

        private readonly string _adbPath;
        private readonly string _serial;
        private List<string> _lines = new List<string>();

        public LogWindow(string adbPath, string serial)
        {
            InitializeComponent();
            _adbPath = adbPath;
            _serial = serial;
        }

        public string Serial
        {
            get { return _serial; }
        }

        private async void Fetch_Click(object sender, RoutedEventArgs e)
        {
            var args = new List<string> { "-s", _serial, "exec-out", "logcat", "-d", "-v", "threadtime" };

            if (SourceBox.SelectedIndex == 1)
            {
                args.Add("-b");
                args.Add("crash");
            }

            if (RangeBox.SelectedIndex == 1)
            {
                args.Add("-T");
                args.Add(DateTime.Now.AddDays(-1).ToString("MM-dd HH:mm:ss.000"));
            }
            else if (RangeBox.SelectedIndex == 2)
            {
                args.Add("-T");
                args.Add(DateTime.Now.AddDays(-7).ToString("MM-dd HH:mm:ss.000"));
            }
            else
            {
                int lines = LinesValue();
                if (lines > 0)
                {
                    args.Add("-t");
                    args.Add(lines.ToString());
                }
            }

            StatusText.Text = "抓取中…";
            var r = await Adb.RunTextAsync(_adbPath, args.ToArray(), 30000);

            _lines = new List<string>(r.All.Split('\n'));
            LogBox.Text = r.All;
            StatusText.Text = "共 " + _lines.Count + " 行";
        }

        private int LinesValue()
        {
            switch (LinesBox.SelectedIndex)
            {
                case 0:
                    return 500;
                case 1:
                    return 1000;
                case 2:
                    return 5000;
                default:
                    return 0;
            }
        }

        private void Filter_Click(object sender, RoutedEventArgs e)
        {
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            string keyword = KeywordBox.Text.Trim();
            string tag = TagBox.Text.Trim();
            int minLevel = LevelBox.SelectedIndex - 1;

            var sb = new StringBuilder();
            int shown = 0;
            bool lastMatch = true;

            foreach (string line in _lines)
            {
                Match m = LineRegex.Match(line);
                bool match;

                if (!m.Success)
                {
                    match = lastMatch;
                }
                else
                {
                    char level = m.Groups[1].Value[0];
                    string tagName = m.Groups[2].Value.Trim();

                    match = (minLevel < 0 || LevelValue(level) >= minLevel)
                            && (tag.Length == 0 ||
                                tagName.IndexOf(tag, StringComparison.OrdinalIgnoreCase) >= 0)
                            && (keyword.Length == 0 ||
                                line.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0);
                }

                if (match)
                {
                    sb.AppendLine(line);
                    shown++;
                }

                lastMatch = match;
            }

            LogBox.Text = sb.ToString();
            StatusText.Text = "过滤后 " + shown + " 行 / 共 " + _lines.Count + " 行";
        }

        private static int LevelValue(char level)
        {
            switch (level)
            {
                case 'V':
                    return 0;
                case 'D':
                    return 1;
                case 'I':
                    return 2;
                case 'W':
                    return 3;
                case 'E':
                    return 4;
                case 'F':
                    return 5;
                default:
                    return 0;
            }
        }

        private void Reset_Click(object sender, RoutedEventArgs e)
        {
            KeywordBox.Clear();
            TagBox.Clear();
            LevelBox.SelectedIndex = 0;
            LogBox.Text = string.Join(Environment.NewLine, _lines.ToArray());
            StatusText.Text = "共 " + _lines.Count + " 行";
        }

        private void Export_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SaveFileDialog
            {
                Filter = "文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*",
                FileName = "logcat_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt"
            };

            if (dlg.ShowDialog() == true)
            {
                File.WriteAllText(dlg.FileName, LogBox.Text, Encoding.UTF8);
                StatusText.Text = "已导出：" + dlg.FileName;
            }
        }

        private void Clear_Click(object sender, RoutedEventArgs e)
        {
            _lines.Clear();
            LogBox.Clear();
            StatusText.Text = "已清空";
        }
    }
}