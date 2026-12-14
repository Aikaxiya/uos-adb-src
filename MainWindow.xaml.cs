using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace UosAdb
{
    public partial class MainWindow : Window
    {
        private static readonly Brush GreenBrush = Freeze(0x00, 0xB4, 0x2A);
        private static readonly Brush RedBrush = Freeze(0xF5, 0x3F, 0x3F);
        private static readonly Brush BlueBrush = Freeze(0x16, 0x77, 0xFF);
        private static readonly Brush GrayBrush = Freeze(0xC9, 0xCD, 0xD4);
        private static readonly Brush TextDark = Freeze(0x1F, 0x23, 0x29);
        private static readonly Brush TextMuted = Freeze(0x4E, 0x59, 0x69);
        private static readonly Brush NormalBorder = Freeze(0xEE, 0xF0, 0xF3);
        private static readonly Brush HoverBorder = Freeze(0x16, 0x77, 0xFF);
        private static readonly Brush NormalFill = Freeze(0xFF, 0xFF, 0xFF);
        private static readonly Brush HoverFill = Freeze(0xF7, 0xFA, 0xFF);

        // ---------------- 导航 ----------------

        private static readonly string[] PageNames = { "设备连接", "应用管理", "批量操作", "文件传输", "调试工具", "设置", "关于" };
        private readonly ObservableCollection<BatchItem> _batchItems = new ObservableCollection<BatchItem>();
        private readonly ObservableCollection<DeviceEntry> _devices = new ObservableCollection<DeviceEntry>();

        private readonly Dictionary<string, string> _modelCache =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private string _activeSerial;

        private string _adbPath;
        private bool _batchRunning;
        private bool _busy;
        private AppConfig _config;
        private LogWindow _logWindow;
        private DispatcherTimer _pollTimer;
        private bool _ready;
        private bool _syncing;

        public MainWindow()
        {
            InitializeComponent();

            DeviceList.ItemsSource = _devices;
            PillDeviceList.ItemsSource = _devices;
            BatchList.ItemsSource = _batchItems;

            _config = ConfigStore.Load();
            AddressBox.Text = string.IsNullOrEmpty(_config.LastAddress) ? "192.168.0.100:5555" : _config.LastAddress;
            PackageBox.Text = _config.LastPackage ?? "";
            ApkPathBox.Text = _config.LastApk ?? "";
            RemoteDirBox.Text = string.IsNullOrEmpty(_config.RemoteDir) ? "/data/local/tmp/" : _config.RemoteDir;
            ChkAutoRefresh.IsChecked = _config.AutoRefresh;

            BatchIpBox.Text = (_config.BatchTargets ?? "").Replace("|", Environment.NewLine);
            BatchChkInstall.IsChecked = _config.BatchInstall;
            BatchChkRestart.IsChecked = _config.BatchRestart;
            BatchChkGrantInstall.IsChecked = _config.BatchGrantInstall;
            BatchChkGrantAll.IsChecked = _config.BatchGrantAll;
            BatchChkRetry.IsChecked = _config.BatchRetry;
            BatchChkDisconnect.IsChecked = _config.BatchDisconnect;

            _adbPath = AdbLocator.Resolve(_config.AdbPath);
            AdbPathBox.Text = _adbPath ?? "";
            UpdateAdbState(_adbPath != null
                ? "已找到 adb：" + _adbPath
                : "未找到 adb.exe，请指定路径或安装 platform-tools。");

            FillAbout();

            NavList.SelectedIndex = 0;
            _ready = true;

            _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _pollTimer.Tick += async (s, e) => await PollAsync();

            Loaded += async (s, e) =>
            {
                Append("UOS ADB 工具已就绪。远程命令统一走 exec-out。");
                if (_adbPath == null)
                {
                    Append("[提示] 未找到 adb.exe。请到「设置」页指定 adb 路径。");
                    SetStatus("缺少 adb");
                    NavList.SelectedIndex = 5;
                    return;
                }

                Append("adb: " + _adbPath);
                await RefreshDevicesAsync(true);
                if (ChkAutoRefresh.IsChecked == true) _pollTimer.Start();
            };

            Closing += (s, e) =>
            {
                if (_pollTimer != null) _pollTimer.Stop();
                SaveConfig();
            };
        }

        private static Brush Freeze(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        private void SaveConfig()
        {
            try
            {
                _config.AdbPath = _adbPath ?? "";
                _config.LastAddress = AddressBox.Text.Trim();
                _config.LastPackage = PackageBox.Text.Trim();
                _config.LastApk = ApkPathBox.Text.Trim();
                _config.RemoteDir = RemoteDirBox.Text.Trim();
                _config.AutoRefresh = ChkAutoRefresh.IsChecked == true;
                _config.BatchTargets = string.Join("|", ParseTargets(BatchIpBox.Text).ToArray());
                _config.BatchInstall = BatchChkInstall.IsChecked == true;
                _config.BatchRestart = BatchChkRestart.IsChecked == true;
                _config.BatchGrantInstall = BatchChkGrantInstall.IsChecked == true;
                _config.BatchGrantAll = BatchChkGrantAll.IsChecked == true;
                _config.BatchRetry = BatchChkRetry.IsChecked == true;
                _config.BatchDisconnect = BatchChkDisconnect.IsChecked == true;
                ConfigStore.Save(_config);
            }
            catch
            {
                // 配置写入失败不影响主流程
            }
        }

        private void Nav_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_ready) return;
            int i = NavList.SelectedIndex;
            if (PageDevice == null) return;
            if (i < 0 || i >= PageNames.Length) return;

            PageDevice.Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
            PageApp.Visibility = i == 1 ? Visibility.Visible : Visibility.Collapsed;
            PageBatch.Visibility = i == 2 ? Visibility.Visible : Visibility.Collapsed;
            PageFiles.Visibility = i == 3 ? Visibility.Visible : Visibility.Collapsed;
            PageDebug.Visibility = i == 4 ? Visibility.Visible : Visibility.Collapsed;
            PageSettings.Visibility = i == 5 ? Visibility.Visible : Visibility.Collapsed;
            PageAbout.Visibility = i == 6 ? Visibility.Visible : Visibility.Collapsed;
            PageTitle.Text = PageNames[i];

            if (i == 2) SyncBatchInputs();
            if (i == 6) FillAbout();
        }

        /// <summary>首次进入批量页时，复用「应用管理」里已选好的 APK / 包名。</summary>
        private void SyncBatchInputs()
        {
            if (string.IsNullOrWhiteSpace(BatchApkBox.Text) && !string.IsNullOrWhiteSpace(ApkPathBox.Text))
                BatchApkBox.Text = ApkPathBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(BatchPackageBox.Text) && !string.IsNullOrWhiteSpace(PackageBox.Text))
                BatchPackageBox.Text = PackageBox.Text.Trim();
        }

        // ---------------- 输出 ----------------

        private void Append(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (OutputBox.Text.Length > 400000)
                OutputBox.Text = OutputBox.Text.Substring(OutputBox.Text.Length / 2);
            OutputBox.AppendText(text.TrimEnd() + Environment.NewLine);
            OutputBox.ScrollToEnd();
        }

        private void SetStatus(string text)
        {
            StatusText.Text = text;
        }

        private void UpdateAdbState(string text)
        {
            AdbStateText.Text = text;
        }

        private bool EnsureAdb()
        {
            if (!string.IsNullOrEmpty(_adbPath) && File.Exists(_adbPath)) return true;

            Append("[提示] 未找到 adb.exe，请到「设置」页指定路径。");
            SetStatus("缺少 adb");
            NavList.SelectedIndex = 5;
            return false;
        }

        private async Task Guard(Func<Task> action)
        {
            if (!EnsureAdb()) return;
            if (_busy) return;
            _busy = true;
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                Append("[错误] " + ex.Message);
                SetStatus("失败");
            }
            finally
            {
                _busy = false;
            }
        }

        private bool RequireSerial(out string serial)
        {
            string active = _activeSerial;
            serial = active;
            if (!string.IsNullOrEmpty(active) && _devices.Any(d => d.Serial == active)) return true;
            Append("[提示] 没有可用设备，请先连接，或用顶部胶囊切换设备。");
            SetStatus("无设备");
            return false;
        }

        // ---------------- 设备状态 ----------------

        private void UpdatePill()
        {
            var d = _devices.FirstOrDefault(x => x.Serial == _activeSerial);
            if (d == null)
            {
                PillDot.Fill = GrayBrush;
                PillHaloHost.Visibility = Visibility.Collapsed;
                PillText.Text = _devices.Count == 0 ? "未连接设备" : "请选择设备";
                PillText.Foreground = TextMuted;
                DevicePill.ToolTip = "点击切换设备";
            }
            else
            {
                PillDot.Fill = GreenBrush;
                PillHaloHost.Visibility = Visibility.Visible;
                PillText.Text = d.Label;
                PillText.Foreground = TextDark;
                DevicePill.ToolTip = d.Serial + (string.IsNullOrWhiteSpace(d.Model) ? "" : " · " + d.Model);
            }
        }

        private void UpdateActions()
        {
            bool on = !string.IsNullOrEmpty(_activeSerial);
            var buttons = new Button[]
            {
                BtnInfo, BtnTcpip, BtnInstall, BtnUninstall, BtnLaunch, BtnStop, BtnClearData,
                BtnAppInfo, BtnExport, BtnRestartApp, BtnGrantInstall, BtnGrantAll, BtnPush, BtnPull, BtnShot,
                BtnRecord,
                BtnRunShell,
                BtnKeyHome, BtnKeyBack, BtnKeyRecent, BtnKeyPower, BtnKeyVolUp, BtnKeyVolDown,
                BtnReboot, BtnShutdown, BtnLogcat, BtnLogcat500, BtnLogcat1000, BtnLogTool
            };
            foreach (var b in buttons)
                if (b != null)
                    b.IsEnabled = on;
        }

        private void SelectDevice(string serial)
        {
            if (_syncing) return;
            _syncing = true;
            try
            {
                var d = _devices.FirstOrDefault(x => x.Serial == serial);
                _activeSerial = d == null ? null : d.Serial;
                DeviceList.SelectedItem = d;
                PillDeviceList.SelectedItem = d;
            }
            finally
            {
                _syncing = false;
            }

            UpdatePill();
            UpdateActions();
        }

        private void DeviceList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_syncing) return;
            var d = DeviceList.SelectedItem as DeviceEntry;
            if (d == null) return;
            SelectDevice(d.Serial);
            SetStatus("当前设备：" + d.Label);
        }

        private void PillDeviceList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_syncing) return;
            var d = PillDeviceList.SelectedItem as DeviceEntry;
            if (d == null) return;
            SelectDevice(d.Serial);
            DevicePopup.IsOpen = false;
            SetStatus("当前设备：" + d.Label);
        }

        private void DevicePill_Click(object sender, MouseButtonEventArgs e)
        {
            // 弹层宽 320 + 两侧留白 20，右对齐到胶囊右边缘（允许负偏移）
            DevicePopup.HorizontalOffset = DevicePill.ActualWidth - 330;
            DevicePopup.IsOpen = !DevicePopup.IsOpen;
        }

        private void DevicePill_MouseEnter(object sender, MouseEventArgs e)
        {
            DevicePill.BorderBrush = HoverBorder;
            DevicePill.Background = HoverFill;
        }

        private void DevicePill_MouseLeave(object sender, MouseEventArgs e)
        {
            DevicePill.BorderBrush = NormalBorder;
            DevicePill.Background = NormalFill;
        }

        private void PopupRefresh_Click(object sender, RoutedEventArgs e)
        {
            DevicePopup.IsOpen = false;
            Refresh_Click(sender, e);
        }

        private async void PopupDisconnectAll_Click(object sender, RoutedEventArgs e)
        {
            DevicePopup.IsOpen = false;
            await Guard(async () =>
            {
                SetStatus("断开全部");
                var r = await Adb.RunTextAsync(_adbPath, new[] { "disconnect" });
                Append("$ adb disconnect");
                Append(string.IsNullOrEmpty(r.All) ? "已断开全部无线设备" : r.All);
                await RefreshDevicesAsync(false);
            });
        }

        // ---------------- 设备 ----------------

        private List<DeviceEntry> ParseDevices(string stdout)
        {
            var list = new List<DeviceEntry>();
            foreach (var raw in (stdout ?? "").Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("List of devices") || line.StartsWith("*")) continue;

                var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) continue;
                if (parts[1] != "device") continue;

                string serial = parts[0];
                string model = "";
                for (int i = 2; i < parts.Length; i++)
                {
                    if (parts[i].StartsWith("model:"))
                    {
                        // 保留原始下划线，避免设备名被改写
                        model = parts[i].Substring("model:".Length);
                        break;
                    }
                }

                if (model.Length == 0)
                {
                    string cached;
                    if (_modelCache.TryGetValue(serial, out cached)) model = cached;
                }

                list.Add(new DeviceEntry { Serial = serial, State = "device", Model = model });
            }

            return list;
        }

        private async Task RefreshDevicesAsync(bool log)
        {
            if (_adbPath == null) return;

            var r = await Adb.RunTextAsync(_adbPath, new[] { "devices", "-l" });
            var fresh = ParseDevices(r.StdOut);
            string prev = _activeSerial;

            _syncing = true;
            try
            {
                bool same = _devices.Count == fresh.Count &&
                            _devices.Select(x => x.Serial).SequenceEqual(fresh.Select(x => x.Serial));
                if (!same)
                {
                    _devices.Clear();
                    foreach (var d in fresh) _devices.Add(d);
                }
                else
                {
                    for (int i = 0; i < fresh.Count; i++)
                    {
                        _devices[i].State = fresh[i].State;
                        if (string.IsNullOrEmpty(_devices[i].Model) && !string.IsNullOrEmpty(fresh[i].Model))
                            _devices[i].Model = fresh[i].Model;
                    }
                }
            }
            finally
            {
                _syncing = false;
            }

            string target = prev != null && _devices.Any(x => x.Serial == prev)
                ? prev
                : (_devices.Count > 0 ? _devices[0].Serial : null);
            SelectDevice(target);

            if (log)
            {
                if (_devices.Count == 0) Append("发现 0 台设备");
                else
                    Append("发现 " + _devices.Count + " 台设备：" +
                           string.Join("、", _devices.Select(x => x.Serial).ToArray()));
            }

            string all = r.StdOut ?? "";
            if (all.Contains("unauthorized"))
                Append("[提示] 有设备未授权：请在设备上确认 USB 调试授权弹窗。");
            else if (all.Contains("offline"))
                Append("[提示] 有设备处于 offline 状态，可尝试重新插拔或重启 ADB 服务。");

            SetStatus(_devices.Count > 0 ? "已连接 " + _devices.Count + " 台" : "无设备");

            await EnrichModelsAsync();
        }

        private async Task EnrichModelsAsync()
        {
            if (_adbPath == null) return;
            int probed = 0;
            foreach (var d in _devices.ToList())
            {
                // getprop 里的型号才是设备真实名称（adb devices -l 会把连字符/空格转成下划线）
                string cached;
                if (_modelCache.TryGetValue(d.Serial, out cached) && cached.Length > 0)
                {
                    if (d.Model != cached) d.Model = cached;
                    continue;
                }

                if (probed++ >= 4) break;
                try
                {
                    var r = await Adb.RunTextAsync(_adbPath,
                        new[] { "-s", d.Serial, "exec-out", "getprop", "ro.product.model" });
                    string m = (r.StdOut ?? "").Trim();
                    if (m.Length > 0 && m.Length < 64 && !m.Contains("error") && !m.Contains("not found"))
                    {
                        _modelCache[d.Serial] = m;
                        d.Model = m;
                    }
                }
                catch
                {
                    // 型号只是展示用，失败则保留 devices -l 的名称
                }
            }

            UpdatePill();
        }

        private async Task PollAsync()
        {
            if (_busy || _adbPath == null || DevicePopup.IsOpen) return;
            try
            {
                var r = await Adb.RunTextAsync(_adbPath, new[] { "devices" });
                var now = new HashSet<string>(
                    ParseDevices(r.StdOut).Select(x => x.Serial), StringComparer.Ordinal);
                var cur = new HashSet<string>(_devices.Select(x => x.Serial), StringComparer.Ordinal);
                if (!now.SetEquals(cur))
                {
                    Append("检测到设备变化，已自动刷新。");
                    await RefreshDevicesAsync(false);
                }
            }
            catch
            {
                // 轮询失败静默
            }
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                SetStatus("刷新中");
                await RefreshDevicesAsync(true);
            });
        }

        private async void Connect_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                string addr = AddressBox.Text.Trim();
                if (addr.Length == 0)
                {
                    Append("[提示] 请填写设备地址。");
                    return;
                }

                SetStatus("连接中");
                Append("$ adb connect " + addr);
                var r = await Adb.RunTextAsync(_adbPath, new[] { "connect", addr });
                Append(r.All);

                if (r.All.IndexOf("connected to", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    AddRecent(addr);
                    await RefreshDevicesAsync(false);
                    var hit = _devices.FirstOrDefault(x => x.Serial == addr);
                    if (hit != null) SelectDevice(hit.Serial);
                    SetStatus("已连接 " + addr);
                }
                else
                {
                    await RefreshDevicesAsync(false);
                    SetStatus("连接失败");
                }
            });
        }

        private async void Disconnect_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                string addr = AddressBox.Text.Trim();
                if (addr.Length == 0) addr = _activeSerial;
                if (string.IsNullOrEmpty(addr))
                {
                    Append("[提示] 请填写设备地址或先选择设备。");
                    return;
                }

                if (addr.IndexOf(':') < 0)
                {
                    Append("[提示] " + addr + " 是 USB 直连设备，断开请直接拔掉数据线。");
                    SetStatus("USB 设备需拔线");
                    return;
                }

                SetStatus("断开中");
                Append("$ adb disconnect " + addr);
                var r = await Adb.RunTextAsync(_adbPath, new[] { "disconnect", addr });
                Append(string.IsNullOrEmpty(r.All) ? "已断开 " + addr : r.All);
                await RefreshDevicesAsync(false);
            });
        }

        private void AddressBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) Connect_Click(sender, e);
        }

        private void AddressExpand_Click(object sender, RoutedEventArgs e)
        {
            AddressLargeBox.Text = AddressBox.Text;
            AddressPopup.IsOpen = true;
            AddressLargeBox.Focus();
            AddressLargeBox.CaretIndex = AddressLargeBox.Text.Length;
        }

        private void AddressExpandOk_Click(object sender, RoutedEventArgs e)
        {
            string first = AddressLargeBox.Text
                .Split('\n')
                .Select(l => l.Trim())
                .FirstOrDefault(l => l.Length > 0);

            if (!string.IsNullOrEmpty(first))
            {
                AddressBox.Text = first;
            }

            AddressPopup.IsOpen = false;
        }

        private void AddressExpandCancel_Click(object sender, RoutedEventArgs e)
        {
            AddressPopup.IsOpen = false;
        }

        private void Recent_Click(object sender, RoutedEventArgs e)
        {
            var list = _config.RecentAddresses;
            if (list.Count == 0)
            {
                Append("[提示] 暂无历史地址。");
                return;
            }

            var menu = new ContextMenu();
            foreach (var a in list)
            {
                string addr = a;
                var item = new MenuItem { Header = addr };
                item.Click += (s2, e2) => { AddressBox.Text = addr; };
                menu.Items.Add(item);
            }

            var sep = new Separator();
            menu.Items.Add(sep);
            var clear = new MenuItem { Header = "清空历史" };
            clear.Click += (s2, e2) =>
            {
                _config.RecentAddresses.Clear();
                Append("已清空历史地址。");
            };
            menu.Items.Add(clear);

            menu.PlacementTarget = (UIElement)sender;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        private void AddRecent(string addr)
        {
            if (string.IsNullOrWhiteSpace(addr)) return;
            _config.RecentAddresses.Remove(addr);
            _config.RecentAddresses.Insert(0, addr);
            while (_config.RecentAddresses.Count > 8)
                _config.RecentAddresses.RemoveAt(_config.RecentAddresses.Count - 1);
        }

        private async void DeviceInfo_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                string serial;
                if (!RequireSerial(out serial)) return;

                SetStatus("读取设备信息");
                var props = await Adb.RunTextAsync(_adbPath, new[] { "-s", serial, "exec-out", "getprop" });
                var map = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (Match m in Regex.Matches(props.StdOut ?? "", @"\[([^\]]+)\]:\s*\[([^\]]*)\]"))
                    map[m.Groups[1].Value] = m.Groups[2].Value;

                string model = Prop(map, "ro.product.model");
                string brand = Prop(map, "ro.product.brand");
                string ver = Prop(map, "ro.build.version.release");
                string sdk = Prop(map, "ro.build.version.sdk");
                string dev = Prop(map, "ro.product.device");

                var wm = await Adb.RunTextAsync(_adbPath, new[] { "-s", serial, "exec-out", "wm", "size" });
                var sizeMatch = Regex.Match(wm.All ?? "", @"(\d+)\s*x\s*(\d+)");

                var sb = new StringBuilder();
                sb.AppendLine("$ adb -s " + serial + " exec-out getprop");
                sb.AppendLine("设备序列号：" + serial);
                sb.AppendLine("型号：" + (model.Length == 0 ? "未知" : model));
                sb.AppendLine("品牌：" + (brand.Length == 0 ? "未知" : brand));
                sb.AppendLine("设备代号：" + (dev.Length == 0 ? "未知" : dev));
                sb.AppendLine("系统版本：Android " + (ver.Length == 0 ? "?" : ver) + " (SDK " +
                              (sdk.Length == 0 ? "?" : sdk) + ")");
                sb.AppendLine("分辨率：" + (sizeMatch.Success
                    ? sizeMatch.Groups[1].Value + " x " + sizeMatch.Groups[2].Value
                    : "读取失败"));
                Append(sb.ToString());
                SetStatus("设备信息已读取");
            });
        }

        private static string Prop(Dictionary<string, string> map, string key)
        {
            string v;
            return map.TryGetValue(key, out v) ? v : "";
        }

        private async void Tcpip_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                string serial;
                if (!RequireSerial(out serial)) return;

                SetStatus("开启无线调试");
                Append("$ adb -s " + serial + " tcpip 5555");
                var r = await Adb.RunTextAsync(_adbPath, new[] { "-s", serial, "tcpip", "5555" });
                Append(r.All);

                if (r.All.IndexOf("restarting in TCP mode", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    SetStatus("开启失败");
                    return;
                }

                var ip = await Adb.RunTextAsync(_adbPath, new[] { "-s", serial, "exec-out", "ip", "route" });
                var m = Regex.Match(ip.All ?? "", @"src\s+(\d+\.\d+\.\d+\.\d+)");
                if (m.Success)
                {
                    string addr = m.Groups[1].Value + ":5555";
                    AddressBox.Text = addr;
                    AddRecent(addr);
                    Append("设备已进入 TCP 模式，地址：" + addr);
                    Append("拔掉数据线后点「连接」即可无线操作。");
                }
                else
                {
                    Append("设备已进入 TCP 模式。请查看设备 IP，按 IP:5555 连接。");
                }

                SetStatus("无线调试已开启");
                await RefreshDevicesAsync(false);
            });
        }

        // ---------------- 应用 ----------------

        private void Browse_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Filter = "APK 文件 (*.apk)|*.apk|所有文件 (*.*)|*.*" };
            if (dlg.ShowDialog() == true) ApkPathBox.Text = dlg.FileName;
        }

        private async void Install_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                string serial;
                if (!RequireSerial(out serial)) return;

                string apk = ApkPathBox.Text.Trim().Trim('"');
                if (apk.Length == 0)
                {
                    Append("[提示] 请选择 APK 文件。");
                    return;
                }

                if (!File.Exists(apk))
                {
                    Append("[错误] 文件不存在：" + apk);
                    return;
                }

                var args = new List<string> { "-s", serial, "install", "-r" };
                if (ChkDowngrade.IsChecked == true) args.Add("-d");
                if (ChkGrant.IsChecked == true) args.Add("-g");
                args.Add(apk);

                SetStatus("安装中");
                Append("$ adb " + string.Join(" ", args.ToArray()));
                var r = await Adb.RunTextAsync(_adbPath, args.ToArray());
                Append(r.All);

                bool ok = r.All.IndexOf("Success", StringComparison.OrdinalIgnoreCase) >= 0;
                if (ok && PackageBox.Text.Trim().Length == 0)
                {
                    string detected = ApkPackageReader.TryReadPackage(apk);
                    if (!string.IsNullOrEmpty(detected))
                    {
                        PackageBox.Text = detected;
                        Append("[信息] 已从 APK 识别包名：" + detected);
                    }
                    else
                    {
                        Append("[提示] 未能从 APK 识别包名，请手动填写。");
                    }
                }

                SetStatus(ok ? "安装成功" : "安装失败");
            });
        }

        private async void Uninstall_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                string serial;
                if (!RequireSerial(out serial)) return;

                string pkg = PackageBox.Text.Trim();
                if (pkg.Length == 0)
                {
                    Append("[提示] 请填写包名。");
                    return;
                }

                var args = new List<string> { "-s", serial, "exec-out", "pm", "uninstall" };
                if (ChkKeepData.IsChecked == true) args.Add("-k");
                args.Add(pkg);

                if (MessageBox.Show("确定卸载 " + pkg + " 吗？", "确认卸载", MessageBoxButton.OKCancel,
                        MessageBoxImage.Warning) != MessageBoxResult.OK) return;

                SetStatus("卸载中");
                Append("$ adb " + string.Join(" ", args.ToArray()));
                var r = await Adb.RunTextAsync(_adbPath, args.ToArray());
                Append(r.All);
                SetStatus(r.All.IndexOf("Success", StringComparison.OrdinalIgnoreCase) >= 0 ? "卸载成功" : "卸载失败");
            });
        }

        private async void ListPackages_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                string serial;
                if (!RequireSerial(out serial)) return;

                bool all = ChkSystem.IsChecked == true;
                var args = all
                    ? new[] { "-s", serial, "exec-out", "pm", "list", "packages" }
                    : new[] { "-s", serial, "exec-out", "pm", "list", "packages", "-3" };

                SetStatus("读取应用列表");
                var r = await Adb.RunTextAsync(_adbPath, args);
                var packages = r.All.Split('\n')
                    .Select(l => l.Trim())
                    .Where(l => l.Length > 0)
                    .Select(l => l.StartsWith("package:", StringComparison.OrdinalIgnoreCase)
                        ? l.Substring(8).Trim()
                        : l)
                    .Where(l => l.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(l => l, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                PackageList.ItemsSource = packages;
                PackageListHost.Visibility = packages.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

                Append("$ adb " + string.Join(" ", args));
                Append("共 " + packages.Count + " 个应用，点击列表项填入包名。");
                SetStatus((all ? "全部应用 " : "第三方应用 ") + packages.Count + " 个");
            });
        }

        private void PackageList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            string pkg = PackageList.SelectedItem as string;
            if (!string.IsNullOrEmpty(pkg))
            {
                PackageBox.Text = pkg;
                SetStatus("已选择 " + pkg);
            }
        }

        private async void Launch_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                string serial;
                if (!RequireSerial(out serial)) return;

                string pkg = PackageBox.Text.Trim();
                if (pkg.Length == 0)
                {
                    Append("[提示] 请填写包名。");
                    return;
                }

                SetStatus("解析入口");
                var resolve = await Adb.RunTextAsync(_adbPath,
                    new[] { "-s", serial, "exec-out", "cmd", "package", "resolve-activity", "--brief", pkg });

                string component = resolve.All
                    .Split('\n')
                    .Select(l => l.Trim())
                    .LastOrDefault(l => l.Contains("/"));

                if (component == null ||
                    component.IndexOf("No activity found", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Append("[错误] 未找到 " + pkg + " 的启动入口，请确认包名正确。");
                    SetStatus("启动失败");
                    return;
                }

                Append("$ adb exec-out am start -n " + component);
                var r = await Adb.RunTextAsync(_adbPath,
                    new[] { "-s", serial, "exec-out", "am", "start", "-n", component });
                Append(r.All);

                bool ok = !r.All.Contains("Error") && !r.All.Contains("Exception");
                SetStatus(ok ? "已启动 " + component : "启动失败");
            });
        }

        private async void Stop_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                string serial;
                if (!RequireSerial(out serial)) return;

                string pkg = PackageBox.Text.Trim();
                if (pkg.Length == 0)
                {
                    Append("[提示] 请填写包名。");
                    return;
                }

                SetStatus("退出中");
                Append("$ adb exec-out am force-stop " + pkg);
                var r = await Adb.RunTextAsync(_adbPath,
                    new[] { "-s", serial, "exec-out", "am", "force-stop", pkg });
                Append(string.IsNullOrEmpty(r.All) ? "已退出 " + pkg : r.All);
                SetStatus("已退出");
            });
        }

        private async void ClearData_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                string serial;
                if (!RequireSerial(out serial)) return;

                string pkg = PackageBox.Text.Trim();
                if (pkg.Length == 0)
                {
                    Append("[提示] 请填写包名。");
                    return;
                }

                if (MessageBox.Show("清除 " + pkg + " 的全部数据？此操作不可恢复。", "确认清除",
                        MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;

                SetStatus("清除数据");
                Append("$ adb exec-out pm clear " + pkg);
                var r = await Adb.RunTextAsync(_adbPath, new[] { "-s", serial, "exec-out", "pm", "clear", pkg });
                Append(r.All);
                SetStatus(r.All.IndexOf("Success", StringComparison.OrdinalIgnoreCase) >= 0 ? "数据已清除" : "清除失败");
            });
        }

        private async void AppInfo_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                string serial;
                if (!RequireSerial(out serial)) return;

                string pkg = PackageBox.Text.Trim();
                if (pkg.Length == 0)
                {
                    Append("[提示] 请填写包名。");
                    return;
                }

                SetStatus("读取应用详情");
                var r = await Adb.RunTextAsync(_adbPath,
                    new[] { "-s", serial, "exec-out", "dumpsys", "package", pkg });

                var keep = new[]
                {
                    "versionName", "versionCode", "firstInstallTime", "lastUpdateTime", "codePath", "dataDir", "userId="
                };
                var lines = r.All.Split('\n')
                    .Select(l => l.TrimEnd())
                    .Where(l => keep.Any(k => l.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0))
                    .Distinct()
                    .ToList();

                Append("$ adb exec-out dumpsys package " + pkg);
                if (lines.Count == 0) Append("[提示] 未读取到 " + pkg + " 的详情，请确认包名正确。");
                else Append(string.Join(Environment.NewLine, lines.Take(20).ToArray()));
                SetStatus("详情已读取");
            });
        }

        private async void Export_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                string serial;
                if (!RequireSerial(out serial)) return;

                string pkg = PackageBox.Text.Trim();
                if (pkg.Length == 0)
                {
                    Append("[提示] 请填写包名。");
                    return;
                }

                SetStatus("定位 APK");
                var r = await Adb.RunTextAsync(_adbPath, new[] { "-s", serial, "exec-out", "pm", "path", pkg });

                string remote = r.All
                    .Split('\n')
                    .Select(l => l.Trim())
                    .Where(l => l.StartsWith("package:"))
                    .Select(l => l.Substring("package:".Length))
                    .FirstOrDefault();

                if (remote == null)
                {
                    Append("[错误] 未找到 " + pkg + " 的 APK 路径，请确认包名正确。");
                    SetStatus("导出失败");
                    return;
                }

                var dlg = new SaveFileDialog
                {
                    Filter = "APK 文件 (*.apk)|*.apk",
                    FileName = pkg + ".apk"
                };
                if (dlg.ShowDialog() != true) return;

                Append("$ adb pull " + remote);
                var pull = await Adb.RunTextAsync(_adbPath, new[] { "-s", serial, "pull", remote, dlg.FileName });
                Append(pull.All);
                SetStatus(pull.ExitCode == 0 ? "已导出到 " + dlg.FileName : "导出失败");
            });
        }

        private async void RestartApp_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                string serial;
                if (!RequireSerial(out serial))
                {
                    return;
                }

                string pkg = PackageBox.Text.Trim();
                if (pkg.Length == 0)
                {
                    Append("[提示] 请填写包名。");
                    return;
                }

                SetStatus("重启应用中");
                Append("$ adb exec-out am force-stop " + pkg);
                var stop = await Adb.RunTextAsync(_adbPath,
                    new[] { "-s", serial, "exec-out", "am", "force-stop", pkg });
                if (!string.IsNullOrEmpty(stop.All))
                {
                    Append(stop.All);
                }

                var resolve = await Adb.RunTextAsync(_adbPath,
                    new[] { "-s", serial, "exec-out", "cmd", "package", "resolve-activity", "--brief", pkg });
                string component = resolve.All
                    .Split('\n')
                    .Select(l => l.Trim())
                    .LastOrDefault(l => l.Contains("/"));

                if (component == null ||
                    component.IndexOf("No activity found", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Append("[错误] 未找到 " + pkg + " 的启动入口，请确认包名正确。");
                    SetStatus("重启失败");
                    return;
                }

                Append("$ adb exec-out am start -n " + component);
                var start = await Adb.RunTextAsync(_adbPath,
                    new[] { "-s", serial, "exec-out", "am", "start", "-n", component });
                Append(start.All);

                bool ok = !start.All.Contains("Error") && !start.All.Contains("Exception");
                SetStatus(ok ? "已重启 " + pkg : "重启失败");
            });
        }

        private async void GrantInstall_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                string serial;
                if (!RequireSerial(out serial))
                {
                    return;
                }

                string pkg = PackageBox.Text.Trim();
                if (pkg.Length == 0)
                {
                    Append("[提示] 请填写包名。");
                    return;
                }

                var checkArgs = new[]
                {
                    "-s", serial, "exec-out", "appops", "get", pkg, "REQUEST_INSTALL_PACKAGES"
                };
                const string allowToken = "REQUEST_INSTALL_PACKAGES: allow";

                SetStatus("检查授权状态");
                Append("$ adb " + string.Join(" ", checkArgs));
                var check = await Adb.RunTextAsync(_adbPath, checkArgs);
                if (!string.IsNullOrEmpty(check.All))
                {
                    Append(check.All);
                }

                string state = check.All ?? "";
                if (state.IndexOf("No such package", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    state.IndexOf("Unknown package", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Append("[错误] 设备上未找到该包名，请确认包名正确。");
                    SetStatus("授权失败");
                    return;
                }

                if (state.IndexOf(allowToken, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Append("[提示] " + pkg + " 已拥有 REQUEST_INSTALL_PACKAGES 权限，无需重复授权。");
                    SetStatus("已授权");
                    return;
                }

                var args = new[]
                {
                    "-s", serial, "exec-out", "appops", "set", pkg, "REQUEST_INSTALL_PACKAGES", "allow"
                };

                SetStatus("授权中");
                Append("$ adb " + string.Join(" ", args));
                var r = await Adb.RunTextAsync(_adbPath, args);
                if (!string.IsNullOrEmpty(r.All))
                {
                    Append(r.All);
                }

                bool ok = r.ExitCode == 0 &&
                          r.All.IndexOf("Error", StringComparison.OrdinalIgnoreCase) < 0;
                if (!ok)
                {
                    SetStatus("授权失败");
                    return;
                }

                var verify = await Adb.RunTextAsync(_adbPath, checkArgs);
                bool verified = verify.All.IndexOf(allowToken, StringComparison.OrdinalIgnoreCase) >= 0;
                if (verified)
                {
                    Append("[成功] " + pkg + " 已获得 REQUEST_INSTALL_PACKAGES 权限。");
                }
                else
                {
                    Append("[警告] 授权命令已执行，但复核未确认状态，请手动检查。");
                }

                SetStatus(verified ? "已授权" : "授权待确认");
            });
        }

        private async void GrantAll_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                string serial;
                if (!RequireSerial(out serial))
                {
                    return;
                }

                string pkg = PackageBox.Text.Trim();
                if (pkg.Length == 0)
                {
                    Append("[提示] 请填写包名。");
                    return;
                }

                SetStatus("读取权限列表");
                var dumpArgs = new[] { "-s", serial, "exec-out", "dumpsys", "package", pkg };
                Append("$ adb " + string.Join(" ", dumpArgs));
                var dump = await Adb.RunTextAsync(_adbPath, dumpArgs);
                if (dump.ExitCode != 0 ||
                    dump.All.IndexOf("No such package", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    dump.All.IndexOf(pkg, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    Append("[错误] 未找到该包：" + pkg + "，请确认已安装。");
                    SetStatus("授权失败");
                    return;
                }

                var perms = new List<string>();
                bool inRuntime = false;
                foreach (string raw in dump.All.Split('\n'))
                {
                    string line = raw.TrimEnd('\r');
                    string t = line.Trim();
                    if (t.IndexOf("runtime permissions:", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        inRuntime = true;
                        continue;
                    }

                    if (!inRuntime || t.Length == 0)
                    {
                        continue;
                    }

                    if (!char.IsWhiteSpace(line[0]))
                    {
                        break;
                    }

                    var m = Regex.Match(t, @"^([A-Za-z0-9_.]+):\s*granted=");
                    if (m.Success && !perms.Contains(m.Groups[1].Value))
                    {
                        perms.Add(m.Groups[1].Value);
                    }
                }

                if (perms.Count == 0)
                {
                    Append("[提示] 未发现需要授予的运行时权限。" +
                           "特殊权限（如 REQUEST_INSTALL_PACKAGES）请使用「首次安装授权」。");
                    SetStatus("无需授权");
                    return;
                }

                Append("[信息] 待授予运行时权限 " + perms.Count + " 项。");
                int granted = 0;
                foreach (string perm in perms)
                {
                    var args = new[] { "-s", serial, "exec-out", "pm", "grant", pkg, perm };
                    var r = await Adb.RunTextAsync(_adbPath, args);
                    bool ok = r.ExitCode == 0 &&
                              r.All.IndexOf("Error", StringComparison.OrdinalIgnoreCase) < 0;
                    if (ok)
                    {
                        granted++;
                    }
                    else
                    {
                        Append("[跳过] " + perm + "：" + r.All);
                    }
                }

                Append("[结果] 运行时权限已授予 " + granted + " / " + perms.Count + "。" +
                       "特殊权限（如 REQUEST_INSTALL_PACKAGES）请使用「首次安装授权」。");
                SetStatus("已授权 " + granted + "/" + perms.Count);
            });
        }

        // ---------------- 文件 ----------------

        private void BrowsePush_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Filter = "所有文件 (*.*)|*.*" };
            if (dlg.ShowDialog() == true) FilePushBox.Text = dlg.FileName;
        }

        private async void Push_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                string serial;
                if (!RequireSerial(out serial)) return;

                string local = FilePushBox.Text.Trim().Trim('"');
                string dir = RemoteDirBox.Text.Trim();
                if (local.Length == 0)
                {
                    Append("[提示] 请选择本地文件。");
                    return;
                }

                if (!File.Exists(local))
                {
                    Append("[错误] 文件不存在：" + local);
                    return;
                }

                if (dir.Length == 0) dir = "/data/local/tmp/";

                SetStatus("推送中");
                Append("$ adb push " + local + " " + dir);
                var r = await Adb.RunTextAsync(_adbPath, new[] { "-s", serial, "push", local, dir });
                Append(r.All);
                SetStatus(r.ExitCode == 0 ? "推送完成" : "推送失败");
            });
        }

        private async void Pull_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                string serial;
                if (!RequireSerial(out serial)) return;

                string remote = RemoteFileBox.Text.Trim();
                if (remote.Length == 0)
                {
                    Append("[提示] 请填写远端文件路径。");
                    return;
                }

                var dlg = new SaveFileDialog
                {
                    Filter = "所有文件 (*.*)|*.*",
                    FileName = Path.GetFileName(remote)
                };
                if (dlg.ShowDialog() != true) return;

                SetStatus("拉取中");
                Append("$ adb pull " + remote);
                var r = await Adb.RunTextAsync(_adbPath, new[] { "-s", serial, "pull", remote, dlg.FileName });
                Append(r.All);
                SetStatus(r.ExitCode == 0 ? "已保存到 " + dlg.FileName : "拉取失败");
            });
        }

        private async void Screenshot_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                string serial;
                if (!RequireSerial(out serial)) return;

                var dlg = new SaveFileDialog
                {
                    Filter = "PNG 图片 (*.png)|*.png",
                    FileName = "screenshot_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png"
                };
                if (dlg.ShowDialog() != true) return;

                SetStatus("截图中");
                byte[] data = await Adb.RunBinaryAsync(_adbPath,
                    new[] { "-s", serial, "exec-out", "screencap", "-p" });

                if (data == null || data.Length < 1024)
                {
                    Append("[错误] 截图数据异常，长度 " + (data == null ? 0 : data.Length) + " 字节。");
                    SetStatus("截图失败");
                    return;
                }

                File.WriteAllBytes(dlg.FileName, data);
                Append("已保存截图：" + dlg.FileName + "（" + data.Length + " 字节）");

                if (ChkClipboard.IsChecked == true)
                {
                    try
                    {
                        using (var ms = new MemoryStream(data))
                        {
                            var bmp = new BitmapImage();
                            bmp.BeginInit();
                            bmp.CacheOption = BitmapCacheOption.OnLoad;
                            bmp.StreamSource = ms;
                            bmp.EndInit();
                            bmp.Freeze();
                            Clipboard.SetImage(bmp);
                        }

                        Append("截图已复制到剪贴板。");
                    }
                    catch (Exception ex)
                    {
                        Append("[提示] 复制到剪贴板失败：" + ex.Message);
                    }
                }

                SetStatus("截图完成");
            });
        }

        private async void Record_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                string serial;
                if (!RequireSerial(out serial)) return;

                string remote = "/data/local/tmp/rec_" + DateTime.Now.ToString("HHmmss") + ".mp4";
                var dlg = new SaveFileDialog
                {
                    Filter = "MP4 视频 (*.mp4)|*.mp4",
                    FileName = "screenrecord_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".mp4"
                };
                if (dlg.ShowDialog() != true) return;

                SetStatus("录屏中（10 秒）");
                Append("$ adb exec-out screenrecord --time-limit 10 " + remote);
                var rec = await Adb.RunTextAsync(_adbPath,
                    new[] { "-s", serial, "exec-out", "screenrecord", "--time-limit", "10", remote });
                if (!string.IsNullOrEmpty(rec.All)) Append(rec.All);

                SetStatus("下载录像");
                var pull = await Adb.RunTextAsync(_adbPath, new[] { "-s", serial, "pull", remote, dlg.FileName });
                Append(pull.All);
                await Adb.RunTextAsync(_adbPath, new[] { "-s", serial, "exec-out", "rm", "-f", remote });

                bool ok = File.Exists(dlg.FileName) && new FileInfo(dlg.FileName).Length > 1024;
                SetStatus(ok ? "录像已保存：" + dlg.FileName : "录屏失败");
            });
        }

        // ---------------- 调试 ----------------

        private async void RunShell_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                string serial;
                if (!RequireSerial(out serial)) return;

                string cmd = ShellBox.Text.Trim();
                if (cmd.Length == 0)
                {
                    Append("[提示] 请输入要执行的命令。");
                    return;
                }

                var args = new List<string> { "-s", serial, "exec-out" };
                args.AddRange(SplitCommand(cmd));

                SetStatus("执行中");
                Append("$ adb exec-out " + cmd);
                var r = await Adb.RunTextAsync(_adbPath, args.ToArray());
                Append(string.IsNullOrEmpty(r.All) ? "（无输出，exit " + r.ExitCode + "）" : r.All);
                SetStatus("完成");
            });
        }

        private void ShellBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) RunShell_Click(sender, e);
        }

        private static string[] SplitCommand(string cmd)
        {
            var list = new List<string>();
            var sb = new StringBuilder();
            bool quote = false;
            foreach (char c in cmd)
            {
                if (c == '"')
                {
                    quote = !quote;
                    continue;
                }

                if (!quote && char.IsWhiteSpace(c))
                {
                    if (sb.Length > 0)
                    {
                        list.Add(sb.ToString());
                        sb.Length = 0;
                    }

                    continue;
                }

                sb.Append(c);
            }

            if (sb.Length > 0) list.Add(sb.ToString());
            return list.ToArray();
        }

        private async void Key_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                string serial;
                if (!RequireSerial(out serial)) return;

                var btn = sender as Button;
                string code = btn == null ? "" : (btn.Tag ?? "").ToString();
                if (code.Length == 0) return;

                SetStatus("发送按键");
                Append("$ adb exec-out input keyevent " + code);
                var r = await Adb.RunTextAsync(_adbPath,
                    new[] { "-s", serial, "exec-out", "input", "keyevent", code });
                Append(string.IsNullOrEmpty(r.All) ? "已发送 keyevent " + code : r.All);
                SetStatus(r.ExitCode == 0 ? "已发送" : "发送失败");
            });
        }

        private async void Reboot_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                string serial;
                if (!RequireSerial(out serial)) return;

                if (MessageBox.Show("确定重启设备 " + serial + " 吗？", "确认重启", MessageBoxButton.OKCancel,
                        MessageBoxImage.Warning) != MessageBoxResult.OK) return;

                SetStatus("重启中");
                Append("$ adb -s " + serial + " reboot");
                var r = await Adb.RunTextAsync(_adbPath, new[] { "-s", serial, "reboot" });
                Append(string.IsNullOrEmpty(r.All) ? "重启指令已发送。" : r.All);
                SetStatus("重启指令已发送");
            });
        }

        private async void Shutdown_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                string serial;
                if (!RequireSerial(out serial)) return;

                if (MessageBox.Show("确定关机 " + serial + " 吗？", "确认关机", MessageBoxButton.OKCancel,
                        MessageBoxImage.Warning) != MessageBoxResult.OK) return;

                SetStatus("关机中");
                Append("$ adb exec-out reboot -p");
                var r = await Adb.RunTextAsync(_adbPath, new[] { "-s", serial, "exec-out", "reboot", "-p" });
                Append(string.IsNullOrEmpty(r.All) ? "关机指令已发送。" : r.All);
                SetStatus("关机指令已发送");
            });
        }

        private async void Logcat_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                string serial;
                if (!RequireSerial(out serial)) return;

                int lines = 200;
                var btn = sender as Button;
                if (btn != null && btn.Tag != null)
                {
                    int parsed;
                    if (int.TryParse(btn.Tag.ToString(), out parsed) && parsed > 0)
                    {
                        lines = parsed;
                    }
                }

                SetStatus("读取日志");
                var r = await Adb.RunTextAsync(_adbPath,
                    new[] { "-s", serial, "exec-out", "logcat", "-d", "-t", lines.ToString() });
                Append("$ adb exec-out logcat -d -t " + lines);
                Append(string.IsNullOrEmpty(r.All) ? "（无日志输出）" : r.All);
                SetStatus("日志已读取");
            });
        }

        private void LogTool_Click(object sender, RoutedEventArgs e)
        {
            string serial;
            if (!RequireSerial(out serial))
            {
                return;
            }

            if (_logWindow != null && _logWindow.IsVisible)
            {
                if (_logWindow.Serial == serial)
                {
                    if (_logWindow.WindowState == WindowState.Minimized)
                    {
                        _logWindow.WindowState = WindowState.Normal;
                    }

                    _logWindow.Activate();
                    return;
                }

                _logWindow.Close();
            }

            _logWindow = new LogWindow(_adbPath, serial)
            {
                Owner = this,
                ShowInTaskbar = true
            };
            _logWindow.Closed += (s, args) => { _logWindow = null; };
            _logWindow.Show();
        }

        // ---------------- 设置 ----------------

        private void BrowseAdb_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Filter = "adb.exe|adb.exe|可执行文件 (*.exe)|*.exe|所有文件 (*.*)|*.*"
            };
            string current = AdbPathBox.Text.Trim();
            if (current.Length > 0 && File.Exists(current)) dlg.FileName = current;

            if (dlg.ShowDialog() == true) AdbPathBox.Text = dlg.FileName;
        }

        private void DetectAdb_Click(object sender, RoutedEventArgs e)
        {
            string found = AdbLocator.Resolve(null);
            if (found == null)
            {
                AdbPathBox.Text = "";
                UpdateAdbState("未找到 adb.exe。请手动指定，或安装 Android platform-tools 后重试。");
                Append("[提示] 自动检测未找到 adb.exe。");
                SetStatus("未找到 adb");
                return;
            }

            AdbPathBox.Text = found;
            Append("自动检测到 adb：" + found);
            UpdateAdbState("已找到：" + found + "（点「保存」生效）");
            SetStatus("已检测");
        }

        private async void TestAdb_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string path = AdbPathBox.Text.Trim().Trim('"');
                if (path.Length == 0)
                {
                    Append("[提示] 请先填写路径或点「自动检测」。");
                    return;
                }

                if (Directory.Exists(path)) path = Path.Combine(path, "adb.exe");

                if (!File.Exists(path))
                {
                    Append("[错误] 文件不存在：" + path);
                    UpdateAdbState("路径无效：" + path);
                    SetStatus("测试失败");
                    return;
                }

                SetStatus("测试中");
                var r = await Adb.RunTextAsync(path, new[] { "version" });
                Append("$ adb version");
                Append(r.All);

                bool ok = r.ExitCode == 0 &&
                          r.All.IndexOf("Android Debug Bridge", StringComparison.OrdinalIgnoreCase) >= 0;
                UpdateAdbState(ok ? "可用：" + path : "无法执行该文件：" + path);
                SetStatus(ok ? "adb 可用" : "adb 不可用");
            }
            catch (Exception ex)
            {
                Append("[错误] " + ex.Message);
                SetStatus("测试失败");
            }
        }

        private async void SaveAdb_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string path = AdbPathBox.Text.Trim().Trim('"');
                if (path.Length > 0)
                {
                    if (Directory.Exists(path)) path = Path.Combine(path, "adb.exe");
                    if (!File.Exists(path))
                    {
                        Append("[错误] 文件不存在：" + path);
                        SetStatus("保存失败");
                        return;
                    }
                }
                else
                {
                    path = AdbLocator.Resolve(null);
                    if (path == null)
                    {
                        Append("[错误] 路径留空且自动检测未找到 adb.exe。");
                        SetStatus("保存失败");
                        return;
                    }
                }

                _adbPath = path;
                AdbPathBox.Text = path;
                SaveConfig();

                Append("adb 路径已保存：" + path);
                UpdateAdbState("已保存：" + path + Environment.NewLine + "配置文件：" + ConfigStore.Path_);
                SetStatus("已保存");

                await RefreshDevicesAsync(true);
            }
            catch (Exception ex)
            {
                Append("[错误] " + ex.Message);
                SetStatus("保存失败");
            }
        }

        private async void RestartAdb_Click(object sender, RoutedEventArgs e)
        {
            await Guard(async () =>
            {
                SetStatus("重启 ADB 服务");
                var k = await Adb.RunTextAsync(_adbPath, new[] { "kill-server" });
                if (!string.IsNullOrEmpty(k.All)) Append(k.All);
                var s = await Adb.RunTextAsync(_adbPath, new[] { "start-server" });
                Append("ADB 服务已重启。" + (string.IsNullOrEmpty(s.All) ? "" : Environment.NewLine + s.All));
                await RefreshDevicesAsync(true);
                SetStatus("ADB 服务已重启");
            });
        }

        private void OpenConfigDir_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string path = ConfigStore.Path_;
                if (File.Exists(path))
                    Process.Start("explorer.exe", "/select,\"" + path + "\"");
                else
                    Process.Start("explorer.exe", "\"" + Path.GetDirectoryName(path) + "\"");
            }
            catch (Exception ex)
            {
                Append("[错误] 打开目录失败：" + ex.Message);
            }
        }

        // ---------------- 批量操作 ----------------

        private static List<string> ParseTargets(string text)
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(text)) return list;

            var seps = new[] { '\r', '\n', '\t', ' ', ',', ';', '，', '；', '、' };
            foreach (var raw in text.Split(seps, StringSplitOptions.RemoveEmptyEntries))
            {
                string s = raw.Trim();
                if (s.Length == 0) continue;
                if (s.IndexOf(':') < 0) s += ":5555";
                if (!seen.Add(s)) continue;
                list.Add(s);
            }

            return list;
        }

        private void BatchImport_Click(object sender, RoutedEventArgs e)
        {
            var list = ParseTargets(BatchIpBox.Text);
            foreach (var d in _devices)
            {
                if (!list.Contains(d.Serial, StringComparer.OrdinalIgnoreCase)) list.Add(d.Serial);
            }

            BatchIpBox.Text = string.Join(Environment.NewLine, list.ToArray());
            SetStatus("地址列表共 " + list.Count + " 个");
        }

        private void BatchNormalize_Click(object sender, RoutedEventArgs e)
        {
            var list = ParseTargets(BatchIpBox.Text);
            BatchIpBox.Text = string.Join(Environment.NewLine, list.ToArray());
            SetStatus(list.Count == 0 ? "没有可识别的地址" : "整理完成，共 " + list.Count + " 个地址");
        }

        private void BatchBrowseApk_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Filter = "APK 文件 (*.apk)|*.apk|所有文件 (*.*)|*.*" };
            if (dlg.ShowDialog() == true) BatchApkBox.Text = dlg.FileName;
        }

        private void BatchStop_Click(object sender, RoutedEventArgs e)
        {
            _batchRunning = false;
            BatchStopBtn.IsEnabled = false;
            BatchSummary.Text = "正在停止…";
            Append("[批量] 已请求停止，当前设备处理完后不再继续。");
        }

        private async void BatchRun_Click(object sender, RoutedEventArgs e)
        {
            if (_batchRunning) return;
            if (!EnsureAdb()) return;
            if (_busy)
            {
                Append("[提示] 有操作正在进行，请稍候。");
                return;
            }

            var targets = ParseTargets(BatchIpBox.Text);
            if (targets.Count == 0)
            {
                Append("[提示] 请先填写设备地址，每行一个（不写端口会自动补 :5555）。");
                BatchIpBox.Focus();
                return;
            }

            bool doInstall = BatchChkInstall.IsChecked == true;
            bool doRestart = BatchChkRestart.IsChecked == true;
            bool doGrantInstall = BatchChkGrantInstall.IsChecked == true;
            bool doGrantAll = BatchChkGrantAll.IsChecked == true;
            bool doRetry = BatchChkRetry.IsChecked == true;
            bool doDisconnect = BatchChkDisconnect.IsChecked == true;

            string apk = BatchApkBox.Text.Trim().Trim('"');
            string pkg = BatchPackageBox.Text.Trim();

            if ((doGrantInstall || doGrantAll) && pkg.Length == 0 && doInstall && File.Exists(apk))
            {
                pkg = ApkPackageReader.TryReadPackage(apk) ?? "";
                if (pkg.Length > 0)
                {
                    BatchPackageBox.Text = pkg;
                }
            }

            if (doInstall && (apk.Length == 0 || !File.Exists(apk)))
            {
                Append("[错误] 请选择有效的 APK 文件。");
                SetStatus("缺少 APK");
                return;
            }

            if ((doRestart || doGrantInstall || doGrantAll) && pkg.Length == 0)
            {
                Append("[提示] 勾选「安装后重启应用」或授权选项时必须填写包名。");
                BatchPackageBox.Focus();
                return;
            }

            _batchRunning = true;
            _busy = true;
            BatchRunBtn.IsEnabled = false;
            BatchStopBtn.IsEnabled = true;

            _batchItems.Clear();
            foreach (var t in targets)
                _batchItems.Add(new BatchItem { Address = t, Status = "待处理", Detail = "", StatusBrush = TextMuted });

            BatchProgress.Maximum = targets.Count;
            BatchProgress.Value = 0;
            BatchSummary.Text = "准备开始…";

            Append("");
            Append("=== 批量操作开始：共 " + targets.Count + " 台"
                   + (doInstall ? "，安装 " + Path.GetFileName(apk) : "")
                   + (doRestart ? "，重启 " + pkg : "")
                   + (doGrantInstall ? "，首次安装授权" : "")
                   + (doGrantAll ? "，授予全部权限" : "") + " ===");

            int ok = 0, fail = 0, skipped = 0;
            try
            {
                for (int i = 0; i < _batchItems.Count; i++)
                {
                    var item = _batchItems[i];
                    if (!_batchRunning)
                    {
                        SetBatch(item, "已跳过", TextMuted, "用户停止");
                        skipped++;
                        continue;
                    }

                    BatchSummary.Text = "正在处理 " + (i + 1) + "/" + _batchItems.Count + "：" + item.Address;
                    SetStatus("批量 " + (i + 1) + "/" + _batchItems.Count);

                    bool success = await RunBatchItemAsync(item, apk, pkg,
                        doInstall, doRestart, doGrantInstall, doGrantAll, doRetry, doDisconnect);
                    if (success) ok++;
                    else fail++;

                    BatchProgress.Value = i + 1;
                }
            }
            catch (Exception ex)
            {
                Append("[错误] 批量执行异常：" + ex.Message);
            }
            finally
            {
                _batchRunning = false;
                _busy = false;
                BatchRunBtn.IsEnabled = true;
                BatchStopBtn.IsEnabled = false;
            }

            string tail = (skipped > 0 ? "，跳过 " + skipped : "");
            BatchSummary.Text = "完成：成功 " + ok + "，失败 " + fail + tail;
            Append("=== 批量操作结束：成功 " + ok + "，失败 " + fail + tail + " ===");
            SetStatus("批量完成");

            await RefreshDevicesAsync(false);
        }

        private async Task<bool> RunBatchItemAsync(BatchItem item, string apk, string pkg,
            bool doInstall, bool doRestart, bool doGrantInstall, bool doGrantAll,
            bool doRetry, bool doDisconnect)
        {
            int attempts = doRetry ? 2 : 1;
            string lastError = "未知错误";

            for (int attempt = 1; attempt <= attempts; attempt++)
            {
                try
                {
                    SetBatch(item, "连接中", TextMuted, attempt > 1 ? "第 " + attempt + " 次尝试" : "");
                    var c = await Adb.RunTextAsync(_adbPath, new[] { "connect", item.Address }, 15000);
                    string cout = c.All ?? "";
                    bool connected = cout.IndexOf("connected to", StringComparison.OrdinalIgnoreCase) >= 0
                                     || cout.IndexOf("already connected", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!connected)
                    {
                        lastError = FirstLine(cout, "连接失败");
                        continue;
                    }

                    if (doInstall)
                    {
                        SetBatch(item, "安装中", TextMuted, Path.GetFileName(apk));
                        var ins = await Adb.RunTextAsync(_adbPath, new[] { "-s", item.Address, "install", "-r", apk });
                        if (ins.All.IndexOf("Success", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            lastError = FirstLine(ins.All, "安装失败");
                            continue;
                        }
                    }

                    if (doGrantInstall)
                    {
                        SetBatch(item, "授权中", TextMuted, "首次安装授权");
                        bool granted = await BatchGrantInstallAsync(item.Address, pkg);
                        if (!granted)
                        {
                            lastError = "首次安装授权失败";
                            continue;
                        }
                    }

                    if (doGrantAll)
                    {
                        SetBatch(item, "授权中", TextMuted, "授予全部权限");
                        string detail = await BatchGrantAllAsync(item.Address, pkg);
                        Append("[批量] " + item.Address + " → " + detail);
                    }

                    if (doRestart)
                    {
                        SetBatch(item, "重启中", TextMuted, pkg);
                        await Adb.RunTextAsync(_adbPath,
                            new[] { "-s", item.Address, "exec-out", "am", "force-stop", pkg });

                        var resolve = await Adb.RunTextAsync(_adbPath,
                            new[]
                            {
                                "-s", item.Address, "exec-out", "cmd", "package", "resolve-activity", "--brief", pkg
                            });
                        string comp = resolve.All
                            .Split('\n')
                            .Select(x => x.Trim())
                            .LastOrDefault(x => x.Contains("/"));

                        if (comp == null || comp.IndexOf("No activity found", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            lastError = "未找到 " + pkg + " 的启动入口";
                            continue;
                        }

                        var st = await Adb.RunTextAsync(_adbPath,
                            new[] { "-s", item.Address, "exec-out", "am", "start", "-n", comp });
                        if (st.All.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            lastError = FirstLine(st.All, "启动失败");
                            continue;
                        }
                    }

                    string doneDetail = doInstall ? "已安装" : "已完成";
                    if (doRestart)
                    {
                        doneDetail += "并重启";
                    }

                    if (doGrantInstall || doGrantAll)
                    {
                        doneDetail += "并授权";
                    }

                    SetBatch(item, "完成", GreenBrush, doneDetail);
                    Append("[批量] " + item.Address + " → 完成");
                    if (doDisconnect)
                        await Adb.RunTextAsync(_adbPath, new[] { "disconnect", item.Address });
                    return true;
                }
                catch (Exception ex)
                {
                    lastError = ex.Message;
                }
            }

            SetBatch(item, "失败", RedBrush, lastError);
            Append("[批量] " + item.Address + " → 失败：" + lastError);
            if (doDisconnect)
            {
                try
                {
                    await Adb.RunTextAsync(_adbPath, new[] { "disconnect", item.Address });
                }
                catch
                {
                }
            }

            return false;
        }

        private async Task<bool> BatchGrantInstallAsync(string serial, string pkg)
        {
            var checkArgs = new[]
            {
                "-s", serial, "exec-out", "appops", "get", pkg, "REQUEST_INSTALL_PACKAGES"
            };
            var check = await Adb.RunTextAsync(_adbPath, checkArgs);
            string state = check.All ?? "";

            if (state.IndexOf("No such package", StringComparison.OrdinalIgnoreCase) >= 0 ||
                state.IndexOf("Unknown package", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }

            if (state.IndexOf("REQUEST_INSTALL_PACKAGES: allow", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            var r = await Adb.RunTextAsync(_adbPath,
                new[] { "-s", serial, "exec-out", "appops", "set", pkg, "REQUEST_INSTALL_PACKAGES", "allow" });
            return r.ExitCode == 0 &&
                   r.All.IndexOf("Error", StringComparison.OrdinalIgnoreCase) < 0;
        }

        private async Task<string> BatchGrantAllAsync(string serial, string pkg)
        {
            var dump = await Adb.RunTextAsync(_adbPath,
                new[] { "-s", serial, "exec-out", "dumpsys", "package", pkg });
            if (dump.ExitCode != 0 || dump.All.Length == 0)
            {
                return "授予全部权限失败：无法读取权限列表";
            }

            var perms = new List<string>();
            bool inRuntime = false;
            foreach (string raw in dump.All.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                string t = line.Trim();
                if (t.IndexOf("runtime permissions:", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    inRuntime = true;
                    continue;
                }

                if (!inRuntime || t.Length == 0)
                {
                    continue;
                }

                if (!char.IsWhiteSpace(line[0]))
                {
                    break;
                }

                var m = Regex.Match(t, @"^([A-Za-z0-9_.]+):\s*granted=");
                if (m.Success && !perms.Contains(m.Groups[1].Value))
                {
                    perms.Add(m.Groups[1].Value);
                }
            }

            if (perms.Count == 0)
            {
                return "授予全部权限：无运行时权限";
            }

            int granted = 0;
            foreach (string perm in perms)
            {
                var r = await Adb.RunTextAsync(_adbPath,
                    new[] { "-s", serial, "exec-out", "pm", "grant", pkg, perm });
                if (r.ExitCode == 0 &&
                    r.All.IndexOf("Error", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    granted++;
                }
            }

            return "授予全部权限：" + granted + "/" + perms.Count;
        }

        private static void SetBatch(BatchItem item, string status, Brush brush, string detail)
        {
            item.Status = status;
            item.StatusBrush = brush;
            item.Detail = detail ?? "";
        }

        private static string FirstLine(string text, string fallback)
        {
            if (string.IsNullOrWhiteSpace(text)) return fallback;
            foreach (var raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("$")) continue;
                return line.Length > 60 ? line.Substring(0, 60) + "…" : line;
            }

            return fallback;
        }

        // ---------------- 关于 ----------------

        private void FillAbout()
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                string ver = ShortVersion(asm.GetName().Version.ToString());
                string exe = asm.Location;
                var fi = new FileInfo(exe);

                AboutVersion.Text = "v" + ver;
                NavVersion.Text = "v" + ver;

                string framework;
                try
                {
                    framework = RuntimeInformation.FrameworkDescription;
                }
                catch
                {
                    framework = ".NET Framework " + Environment.Version;
                }

                var sb = new StringBuilder();
                sb.AppendLine("版本：" + ver);
                sb.AppendLine("文件：" + exe);
                sb.AppendLine("大小：" + (fi.Exists ? (fi.Length / 1024.0).ToString("0.0") + " KB" : "未知"));
                sb.AppendLine("修改时间：" + (fi.Exists ? fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss") : "未知"));
                sb.AppendLine("SHA256：" + Sha256Of(exe));
                sb.AppendLine("运行时：" + framework);
                sb.AppendLine("系统：" + OsDescription());
                sb.AppendLine("adb：" + (_adbPath ?? "未找到"));
                sb.AppendLine("配置：" + ConfigStore.Path_);
                sb.AppendLine("说明：远程命令统一走 adb exec-out，适配 UOS 等无 pm/am 直连环境的设备。");
                sb.AppendLine("源码：https://github.com/Aikaxiya/uos-adb-src");
                AboutInfo.Text = sb.ToString().TrimEnd();
            }
            catch (Exception ex)
            {
                AboutInfo.Text = "读取信息失败：" + ex.Message;
            }
        }

        private static string ShortVersion(string v)
        {
            if (string.IsNullOrEmpty(v)) return "1.0.0";
            var parts = v.Split('.');
            return parts.Length >= 3 ? parts[0] + "." + parts[1] + "." + parts[2] : v;
        }

        /// <summary>未加应用程序清单时 Environment.OSVersion 只会返回 6.2.9200，改从注册表取真实版本。</summary>
        private static string OsDescription()
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(
                           @"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (key != null)
                    {
                        string name = (key.GetValue("ProductName") as string) ?? "Windows";
                        string build = (key.GetValue("CurrentBuildNumber") as string) ?? "";
                        string disp = (key.GetValue("DisplayVersion") as string) ?? "";

                        int b;
                        if (int.TryParse(build, out b) && b >= 22000 && name.StartsWith("Windows 10"))
                            name = name.Replace("Windows 10", "Windows 11");

                        string s = name;
                        if (!string.IsNullOrEmpty(disp)) s += " " + disp;
                        if (!string.IsNullOrEmpty(build)) s += " (Build " + build + ")";
                        return s + " " + (Environment.Is64BitOperatingSystem ? "64 位" : "32 位");
                    }
                }
            }
            catch
            {
                // 读取注册表失败时回退
            }

            return Environment.OSVersion.VersionString;
        }

        private static string Sha256Of(string path)
        {
            try
            {
                using (var sha = SHA256.Create())
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    byte[] hash = sha.ComputeHash(fs);
                    var sb = new StringBuilder(hash.Length * 2);
                    foreach (byte b in hash) sb.Append(b.ToString("X2"));
                    return sb.ToString();
                }
            }
            catch (Exception ex)
            {
                return "计算失败：" + ex.Message;
            }
        }

        private void AboutCopy_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText("UOS ADB 工具 " + AboutVersion.Text + Environment.NewLine + AboutInfo.Text);
                SetStatus("信息已复制");
            }
            catch (Exception ex)
            {
                Append("[错误] 复制失败：" + ex.Message);
            }
        }

        private void SourceLink_RequestNavigate(object sender,
            RequestNavigateEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri)
                {
                    UseShellExecute = true
                });
                SetStatus("已打开源码页面");
            }
            catch (Exception ex)
            {
                Append("[错误] 打开链接失败：" + ex.Message);
            }

            e.Handled = true;
        }

        // ---------------- 输出工具 ----------------

        private void CopyOutput_Click(object sender, RoutedEventArgs e)
        {
            if (OutputBox.Text.Length == 0) return;
            try
            {
                Clipboard.SetText(OutputBox.Text);
                SetStatus("输出已复制");
            }
            catch (Exception ex)
            {
                Append("[错误] 复制失败：" + ex.Message);
            }
        }

        private void SaveOutput_Click(object sender, RoutedEventArgs e)
        {
            if (OutputBox.Text.Length == 0)
            {
                Append("[提示] 输出为空。");
                return;
            }

            var dlg = new SaveFileDialog
            {
                Filter = "文本文件 (*.txt)|*.txt",
                FileName = "adb_output_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt"
            };
            if (dlg.ShowDialog() != true) return;

            try
            {
                File.WriteAllText(dlg.FileName, OutputBox.Text, new UTF8Encoding(true));
                SetStatus("输出已保存：" + dlg.FileName);
            }
            catch (Exception ex)
            {
                Append("[错误] 保存失败：" + ex.Message);
            }
        }

        private void Clear_Click(object sender, RoutedEventArgs e)
        {
            OutputBox.Clear();
            SetStatus("就绪");
        }
    }
}