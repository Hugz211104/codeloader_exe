using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

[assembly: AssemblyTitle("CodeLoader WWM (PC)")]
[assembly: AssemblyProduct("CodeLoader WWM")]
[assembly: AssemblyVersion("3.0.0.0")]
[assembly: AssemblyFileVersion("3.0.0.0")]

namespace CodeLoaderWWM
{
    public class PointCfg
    {
        public int X { get; set; }
        public int Y { get; set; }
        public bool Set { get; set; }
    }

    public class AppConfig
    {
        public int PointCount { get; set; }
        public int PasteStep { get; set; }
        public int DelayBetweenPoints { get; set; }
        public int DelayAfterPaste { get; set; }
        public int DelayCycle { get; set; }
        public bool SelectAllBeforePaste { get; set; }
        public bool TopMost { get; set; }
        public List<PointCfg> Points { get; set; }
        public List<string> UsedCodes { get; set; }
        public List<string> ManualCodes { get; set; }

        public AppConfig()
        {
            PointCount = 4;
            PasteStep = 2;
            DelayBetweenPoints = 450;
            DelayAfterPaste = 250;
            DelayCycle = 1200;
            SelectAllBeforePaste = true;
            TopMost = true;
            Points = new List<PointCfg>();
            UsedCodes = new List<string>();
            ManualCodes = new List<string>();
        }
    }

    public class CodeEntry
    {
        public string Code { get; set; }
        public DateTime? AddedAtUtc { get; set; }
        public DateTime? ExpiresAtUtc { get; set; }
        public List<string> Tags { get; set; }
        public bool IsManual { get; set; }

        public CodeEntry() { Tags = new List<string>(); }

        public bool IsExpired(DateTime nowUtc)
        {
            return ExpiresAtUtc.HasValue && ExpiresAtUtc.Value <= nowUtc;
        }

        public bool IsExpiringSoon(DateTime nowUtc)
        {
            if (!ExpiresAtUtc.HasValue) return false;
            TimeSpan rem = ExpiresAtUtc.Value - nowUtc;
            return rem.TotalSeconds > 0 && rem.TotalHours <= 72.0;
        }

        public bool IsNew(DateTime nowUtc, DateTime? latestApiUtc)
        {
            if (!AddedAtUtc.HasValue) return false;
            if ((nowUtc - AddedAtUtc.Value).TotalDays <= 4.0) return true;
            if (latestApiUtc.HasValue && (latestApiUtc.Value - AddedAtUtc.Value).TotalDays <= 2.0) return true;
            return false;
        }

        public string FormatExpiry(DateTime nowUtc, out int urgency)
        {
            // 0=permanent, 1=normal, 2=soon(<=3d), 3=urgent(<24h), 4=expired
            if (!ExpiresAtUtc.HasValue) { urgency = 0; return "Vĩnh viễn"; }
            TimeSpan rem = ExpiresAtUtc.Value - nowUtc;
            if (rem.TotalSeconds <= 0) { urgency = 4; return "Hết hạn"; }
            if (rem.TotalHours < 24.0)
            {
                urgency = 3;
                return string.Format("Còn {0} giờ", Math.Max(1, (int)Math.Ceiling(rem.TotalHours)));
            }
            int days = (int)Math.Ceiling(rem.TotalDays);
            urgency = rem.TotalHours <= 72.0 ? 2 : 1;
            return string.Format("Còn {0} ngày", days);
        }

        public string FormatSource()
        {
            if (IsManual) return "Thủ công";
            if (Tags == null || Tags.Count == 0) return "Live API";
            List<string> pretty = new List<string>();
            foreach (string t in Tags)
            {
                string low = (t ?? "").Trim().ToLowerInvariant();
                if (low == "long term") pretty.Add("Dài hạn");
                else if (low.Length > 0) pretty.Add(t.Trim());
            }
            return pretty.Count > 0 ? string.Join(" · ", pretty.ToArray()) : "Live API";
        }
    }

    public class CodeRowVm : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        private void Raise(string name) { if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(name)); }

        public CodeEntry Entry { get; set; }
        public string Code { get; set; }
        public string Source { get; set; }
        public string AddedText { get; set; }
        public string MetaLine { get; set; }
        public string ExpiryText { get; set; }
        public string StatusText { get; set; }
        public bool IsUsed { get; set; }
        public bool IsNew { get; set; }
        public Visibility NewVisibility { get { return IsNew ? Visibility.Visible : Visibility.Collapsed; } }
        public TextDecorationCollection CodeDecorations { get { return IsUsed ? TextDecorations.Strikethrough : null; } }

        public Brush CodeBrush { get; set; }
        public Brush MetaBrush { get; set; }
        public Brush StripeBrush { get; set; }
        public Brush ExpiryBg { get; set; }
        public Brush ExpiryFg { get; set; }
        public Brush ExpiryBorder { get; set; }
        public Brush StatusBg { get; set; }
        public Brush StatusFg { get; set; }
        public Brush StatusBorder { get; set; }

        private string _copyLabel = "Copy";
        public string CopyLabel
        {
            get { return _copyLabel; }
            set { _copyLabel = value; Raise("CopyLabel"); }
        }

        public string ToggleLabel { get { return IsUsed ? "Mở lại" : "Đã dùng"; } }
    }

    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT lpPoint);
        [DllImport("user32.dll")] public static extern bool SetCursorPos(int X, int Y);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")] public static extern void mouse_event(uint dwFlags, int dx, int dy, uint dwData, UIntPtr dwExtraInfo);
        [DllImport("user32.dll")] public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        public const uint MOUSEEVENTF_LEFTUP = 0x0004;
        public const uint KEYEVENTF_KEYUP = 0x0002;

        public const byte VK_CONTROL = 0x11;
        public const byte VK_A = 0x41;
        public const byte VK_V = 0x56;
        public const int VK_F1 = 0x70;
        public const int VK_F8 = 0x77;
        public const int VK_F9 = 0x78;
        public const int VK_HOME = 0x24;
        public const int VK_END = 0x23;

        public static void EnableDarkTitleBar(Window w)
        {
            try
            {
                IntPtr handle = new WindowInteropHelper(w).Handle;
                if (handle == IntPtr.Zero) return;
                int one = 1;
                DwmSetWindowAttribute(handle, 20, ref one, sizeof(int));
                DwmSetWindowAttribute(handle, 19, ref one, sizeof(int));
                int captionBgr = 0x000E1011; // #11100E in BGR
                DwmSetWindowAttribute(handle, 35, ref captionBgr, sizeof(int));
                int borderBgr = 0x0023272A; // #2A2723 in BGR
                DwmSetWindowAttribute(handle, 34, ref borderBgr, sizeof(int));
            }
            catch { }
        }

        public static void ClickAt(int x, int y)
        {
            SetCursorPos(x, y);
            Thread.Sleep(25);
            mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
            Thread.Sleep(25);
            mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
        }

        public static void SendCtrlKey(byte vk)
        {
            keybd_event(VK_CONTROL, 0, 0, UIntPtr.Zero);
            Thread.Sleep(20);
            keybd_event(vk, 0, 0, UIntPtr.Zero);
            Thread.Sleep(25);
            keybd_event(vk, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            Thread.Sleep(20);
            keybd_event(VK_CONTROL, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        }
    }

    internal static class Palette
    {
        public static SolidColorBrush B(string hex)
        {
            SolidColorBrush b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        public static readonly Brush Ink = B("#F5F3EE");
        public static readonly Brush Muted = B("#9E9890");
        public static readonly Brush Dim = B("#6F6A63");
        public static readonly Brush Accent = B("#D9B15F");
        public static readonly Brush AccentHi = B("#E8C67A");
        public static readonly Brush AccentSoft = B("#231D11");
        public static readonly Brush Bg = B("#0B0A09");
        public static readonly Brush Card = B("#151412");
        public static readonly Brush Frag = B("#1C1A17");
        public static readonly Brush Deep = B("#0E0D0B");
        public static readonly Brush Border = B("#2A2723");
        public static readonly Brush BorderHi = B("#3E3A34");

        // Semantic pills (NO violet — design-taste-frontend compliant)
        public static readonly Brush NewFg = B("#38BDF8");
        public static readonly Brush NewBg = B("#0D2535");
        public static readonly Brush NewBd = B("#1E6085");

        public static readonly Brush WarnFg = B("#F59E0B");
        public static readonly Brush WarnBg = B("#312109");
        public static readonly Brush WarnBd = B("#7A5212");

        public static readonly Brush UrgentFg = B("#FB7185");
        public static readonly Brush UrgentBg = B("#3B121C");
        public static readonly Brush UrgentBd = B("#9F2D43");

        public static readonly Brush PermFg = B("#2DD4BF"); // Jade Teal (no violet!)
        public static readonly Brush PermBg = B("#0D2B28");
        public static readonly Brush PermBd = B("#1E6B63");

        public static readonly Brush UnusedFg = B("#34D399");
        public static readonly Brush UnusedBg = B("#0D291F");
        public static readonly Brush UnusedBd = B("#1D6B4F");

        public static readonly Brush UsedBg = B("#1B1A18");
        public static readonly Brush UsedBd = B("#2D2A26");
        public static readonly Brush Transparent = Brushes.Transparent;

        public static readonly Brush[] PinBrushes = new Brush[]
        {
            B("#38BDF8"), // Sky
            B("#D9B15F"), // Wuxia Gold
            B("#34D399"), // Emerald
            B("#FB923C"), // Warm Orange
            B("#FB7185"), // Coral Rose
            B("#2DD4BF")  // Jade Teal
        };
    }

    public class MiniHudWindow : Window
    {
        private readonly MainWindow owner;
        private readonly Ellipse dot;
        private readonly TextBlock txtStatus;
        private readonly TextBlock txtMeta;
        private readonly Button btnStart;
        private readonly Button btnStop;

        public MiniHudWindow(MainWindow ownerWin)
        {
            owner = ownerWin;
            Title = "CodeLoader HUD";
            Width = 420;
            Height = 58;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            Left = Math.Max(20, SystemParameters.WorkArea.Right - 444);
            Top = 24;

            Border root = new Border
            {
                Background = Palette.B("#EB11100E"),
                BorderBrush = Palette.Accent,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(12, 8, 10, 8),
                Cursor = Cursors.SizeAll
            };
            root.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };

            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            dot = new Ellipse { Width = 9, Height = 9, Fill = Palette.UnusedFg, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            Grid.SetColumn(dot, 0);

            StackPanel info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            txtStatus = new TextBlock { Text = "CodeLoader WWM · Sẵn sàng", Foreground = Palette.Ink, FontFamily = new FontFamily("Segoe UI"), FontWeight = FontWeights.Bold, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
            txtMeta = new TextBlock { Text = "F8 Chạy · F9 Dừng · Kéo để di chuyển", Foreground = Palette.Muted, FontFamily = new FontFamily("Consolas"), FontSize = 10.5, TextTrimming = TextTrimming.CharacterEllipsis };
            info.Children.Add(txtStatus);
            info.Children.Add(txtMeta);
            Grid.SetColumn(info, 1);

            btnStart = new Button { Content = "▶ F8", Style = (Style)Application.Current.Resources["PrimaryBtn"], Padding = new Thickness(10, 5, 10, 5), FontSize = 11.5, Margin = new Thickness(0, 0, 6, 0) };
            btnStart.Click += (s, e) => owner.TriggerStartFromHud();
            Grid.SetColumn(btnStart, 2);

            btnStop = new Button { Content = "⏹ F9", Style = (Style)Application.Current.Resources["DangerBtn"], Padding = new Thickness(10, 5, 10, 5), FontSize = 11.5, IsEnabled = false, Margin = new Thickness(0, 0, 6, 0) };
            btnStop.Click += (s, e) => owner.TriggerStopFromHud();
            Grid.SetColumn(btnStop, 3);

            Button btnExpand = new Button { Content = "⤢", ToolTip = "Mở rộng cửa sổ chính", Style = (Style)Application.Current.Resources["SecondaryBtn"], Padding = new Thickness(9, 5, 9, 5), FontSize = 12 };
            btnExpand.Click += (s, e) => owner.ExitHudMode();
            Grid.SetColumn(btnExpand, 4);

            grid.Children.Add(dot);
            grid.Children.Add(info);
            grid.Children.Add(btnStart);
            grid.Children.Add(btnStop);
            grid.Children.Add(btnExpand);
            root.Child = grid;
            Content = root;
        }

        public void SyncState(bool running, string titleText, string subText)
        {
            btnStart.IsEnabled = !running;
            btnStop.IsEnabled = running;
            dot.Fill = running ? Palette.AccentHi : Palette.UnusedFg;
            txtStatus.Text = titleText;
            txtMeta.Text = subText;
        }
    }

    public class MainWindow : Window
    {
        public const string APP_VERSION = "3.0.0";
        private const string API_URL = "https://myblogs.vhug.workers.dev/api/wwm-codes";
        private const string RELEASE_API_URL = "https://api.github.com/repos/Hugz211104/codeloader_exe/releases/latest";

        private readonly string configPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");
        private readonly string cachePath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "api_cache.json");
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        private AppConfig cfg = new AppConfig();
        private List<CodeEntry> apiEntries = new List<CodeEntry>();
        private DateTime? latestApiDateUtc = null;
        private HashSet<string> usedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly ObservableCollection<CodeRowVm> visibleRows = new ObservableCollection<CodeRowVm>();

        private string filterMode = "all"; // all, unused, soon, used
        private int sortMode = 0;
        private static readonly string[] SortLabels = new string[]
        {
            "↕ Mới nhất",
            "↕ Sắp hết hạn",
            "↕ Chưa dùng",
            "↕ Tên A → Z"
        };

        private CancellationTokenSource runCts;
        private bool isRunning = false;
        private int activeRunPoint = -1;
        private readonly Dictionary<int, bool> prevKeys = new Dictionary<int, bool>();
        private DispatcherTimer hotkeyTimer;
        private DispatcherTimer toastTimer;
        private MiniHudWindow hudWin;

        // UI references
        private Grid rootLayout;
        private ColumnDefinition leftColDef;
        private Ellipse statusDot;
        private TextBlock lblStatusPill;
        private Button btnPin;

        private TextBlock valPoints, valPaste, valStepDelay, valPasteDelay, valCycleDelay;
        private CheckBox chkSelectAll;
        private StackPanel pointsStack;
        private ScrollViewer pointsScroll;
        private Button btnStart, btnStop;
        private TextBlock lblProgress;
        private Border progressTrack, progressFill;
        private TextBox txtLog;

        private Border kpiTotalCard, kpiUnusedCard, kpiSoonCard, kpiUsedCard;
        private TextBlock lblStatTotal, lblStatUnused, lblStatSoon, lblStatUsed;
        private Button btnTabAll, btnTabUnused, btnTabSoon, btnTabUsed, btnSort, btnClearSearch;
        private TextBox txtSearch;
        private TextBlock lblSearchPlaceholder;
        private Border wideHeaderBar;
        private ListBox lstCodes;
        private bool isWideList = false;

        private Border toastBanner;
        private TextBlock txtToast;
        private TranslateTransform toastY;

        public MainWindow()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)3072;

            Title = string.Format("CodeLoader WWM · v{0}", APP_VERSION);
            Width = 1140;
            Height = 750;
            MinWidth = 1000;
            MinHeight = 660;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Palette.Bg;
            Foreground = Palette.Ink;
            FontFamily = new FontFamily("Segoe UI");
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);

            LoadConfig();
            Topmost = cfg.TopMost;
            BuildUi();
            SetupHotkeys();

            SourceInitialized += (s, e) => Native.EnableDarkTitleBar(this);
            SizeChanged += (s, e) => ApplyResponsiveLayout();
            Loaded += async (s, e) =>
            {
                ApplyResponsiveLayout();
                PlayEntranceAnimation();
                await SyncApiAsync(false);
                await CheckUpdateAsync(true);
            };
            Closing += (s, e) =>
            {
                StopAuto();
                if (hudWin != null) { try { hudWin.Close(); } catch { } }
                SaveConfig();
            };
        }

        private void PlayEntranceAnimation()
        {
            rootLayout.Opacity = 0;
            TranslateTransform tt = new TranslateTransform(0, 10);
            rootLayout.RenderTransform = tt;

            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            rootLayout.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(280)) { EasingFunction = ease });
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
        }

        private void ShowToast(string msg)
        {
            txtToast.Text = msg;
            toastBanner.Visibility = Visibility.Visible;
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            toastBanner.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
            toastY.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });

            if (toastTimer == null)
            {
                toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2000) };
                toastTimer.Tick += (s, e) =>
                {
                    toastTimer.Stop();
                    DoubleAnimation fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(200));
                    fade.Completed += (s2, e2) => toastBanner.Visibility = Visibility.Collapsed;
                    toastBanner.BeginAnimation(OpacityProperty, fade);
                };
            }
            toastTimer.Stop();
            toastTimer.Start();
        }

        private void LoadConfig()
        {
            try
            {
                if (File.Exists(configPath))
                {
                    AppConfig loaded = json.Deserialize<AppConfig>(File.ReadAllText(configPath, Encoding.UTF8));
                    if (loaded != null) cfg = loaded;
                }
            }
            catch { }

            if (cfg.PointCount < 1 || cfg.PointCount > 6) cfg.PointCount = 4;
            if (cfg.PasteStep < 0 || cfg.PasteStep > cfg.PointCount) cfg.PasteStep = Math.Min(2, cfg.PointCount);
            if (cfg.Points == null) cfg.Points = new List<PointCfg>();
            while (cfg.Points.Count < 6) cfg.Points.Add(new PointCfg());
            if (cfg.UsedCodes == null) cfg.UsedCodes = new List<string>();
            if (cfg.ManualCodes == null) cfg.ManualCodes = new List<string>();
            usedSet = new HashSet<string>(cfg.UsedCodes, StringComparer.OrdinalIgnoreCase);

            try
            {
                if (File.Exists(cachePath))
                    ParseApiJson(File.ReadAllText(cachePath, Encoding.UTF8));
            }
            catch { }
        }

        private void SaveConfig()
        {
            try
            {
                cfg.UsedCodes = usedSet.ToList();
                File.WriteAllText(configPath, json.Serialize(cfg), Encoding.UTF8);
            }
            catch { }
        }

        private BitmapImage LoadEmbeddedAvatar()
        {
            try
            {
                using (Stream st = Assembly.GetExecutingAssembly().GetManifestResourceStream("avatar.png"))
                {
                    if (st == null) return null;
                    BitmapImage bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.StreamSource = st;
                    bi.EndInit();
                    bi.Freeze();
                    return bi;
                }
            }
            catch { return null; }
        }

        private void BuildUi()
        {
            Grid host = new Grid { Background = Palette.Bg };
            rootLayout = new Grid();
            rootLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rootLayout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // 1. HEADER BAR
            Border header = new Border
            {
                Background = Palette.B("#11100E"),
                BorderBrush = Palette.Border,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(18, 12, 18, 12)
            };
            Grid headerGrid = new Grid();
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Left Brand Cluster
            StackPanel brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Border avFrame = new Border
            {
                Width = 42,
                Height = 42,
                CornerRadius = new CornerRadius(21),
                BorderBrush = Palette.Accent,
                BorderThickness = new Thickness(1.5),
                Margin = new Thickness(0, 0, 12, 0),
                ClipToBounds = true
            };
            BitmapImage avImg = LoadEmbeddedAvatar();
            if (avImg != null)
            {
                avFrame.Background = new ImageBrush(avImg) { Stretch = Stretch.UniformToFill };
            }
            else
            {
                avFrame.Background = Palette.AccentSoft;
            }
            brand.Children.Add(avFrame);

            StackPanel titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            StackPanel titleLine = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titleLine.Children.Add(new TextBlock
            {
                Text = "CodeLoader WWM",
                Foreground = Palette.Ink,
                FontWeight = FontWeights.Bold,
                FontSize = 16.5
            });
            Border verBadge = new Border
            {
                Background = Palette.AccentSoft,
                BorderBrush = Palette.B("#5E4C27"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(7, 1, 7, 2),
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = string.Format("v{0} · WPF", APP_VERSION),
                    Foreground = Palette.AccentHi,
                    FontFamily = new FontFamily("Consolas"),
                    FontWeight = FontWeights.Bold,
                    FontSize = 10.5
                }
            };
            titleLine.Children.Add(verBadge);
            titleStack.Children.Add(titleLine);
            titleStack.Children.Add(new TextBlock
            {
                Text = "Live API Giftcode · 1–6 tọa độ (F1–F6) · F8 Chạy / F9 Dừng",
                Foreground = Palette.Muted,
                FontSize = 11.5,
                Margin = new Thickness(0, 2, 0, 0)
            });
            brand.Children.Add(titleStack);
            Grid.SetColumn(brand, 0);

            // Right Header Controls
            StackPanel rightBar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            Border statusPill = new Border
            {
                Background = Palette.Deep,
                BorderBrush = Palette.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(15),
                Padding = new Thickness(12, 6, 13, 6),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            StackPanel stInner = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            statusDot = new Ellipse { Width = 8, Height = 8, Fill = Palette.UnusedFg, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
            lblStatusPill = new TextBlock { Text = "Sẵn sàng", Foreground = Palette.UnusedFg, FontWeight = FontWeights.SemiBold, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
            stInner.Children.Add(statusDot);
            stInner.Children.Add(lblStatusPill);
            statusPill.Child = stInner;
            rightBar.Children.Add(statusPill);

            Button btnHud = new Button { Content = "▣ Thu gọn HUD", Style = (Style)Application.Current.Resources["SecondaryBtn"], Margin = new Thickness(0, 0, 8, 0), ToolTip = "Thu gọn thành thanh nổi nhỏ đè trên game" };
            btnHud.Click += (s, e) => EnterHudMode();
            rightBar.Children.Add(btnHud);

            btnPin = new Button { Content = cfg.TopMost ? "Ghim: Bật" : "Ghim: Tắt", Style = (Style)Application.Current.Resources[cfg.TopMost ? "AccentSoftBtn" : "SecondaryBtn"], Margin = new Thickness(0, 0, 8, 0) };
            btnPin.Click += (s, e) =>
            {
                cfg.TopMost = !cfg.TopMost;
                Topmost = cfg.TopMost;
                btnPin.Content = cfg.TopMost ? "Ghim: Bật" : "Ghim: Tắt";
                btnPin.Style = (Style)Application.Current.Resources[cfg.TopMost ? "AccentSoftBtn" : "SecondaryBtn"];
                SaveConfig();
                ShowToast(cfg.TopMost ? "✓ Đã bật Ghim cửa sổ trên cùng" : "Đã tắt Ghim cửa sổ");
            };
            rightBar.Children.Add(btnPin);

            Button btnUpdate = new Button { Content = "Cập nhật", Style = (Style)Application.Current.Resources["SecondaryBtn"] };
            btnUpdate.Click += async (s, e) => await CheckUpdateAsync(false);
            rightBar.Children.Add(btnUpdate);

            Grid.SetColumn(rightBar, 1);
            headerGrid.Children.Add(brand);
            headerGrid.Children.Add(rightBar);
            header.Child = headerGrid;
            Grid.SetRow(header, 0);
            rootLayout.Children.Add(header);

            // 2. MAIN TWO-COLUMN RESPONSIVE BODY
            Grid body = new Grid { Margin = new Thickness(16, 14, 16, 16) };
            leftColDef = new ColumnDefinition { Width = new GridLength(485) };
            body.ColumnDefinitions.Add(leftColDef);
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            UIElement leftPane = BuildLeftColumn();
            Grid.SetColumn(leftPane, 0);
            body.Children.Add(leftPane);

            UIElement rightPane = BuildRightColumn();
            Grid.SetColumn(rightPane, 2);
            body.Children.Add(rightPane);

            Grid.SetRow(body, 1);
            rootLayout.Children.Add(body);
            host.Children.Add(rootLayout);

            // 3. FLOATING TOAST NOTIFICATION
            toastY = new TranslateTransform(0, 14);
            toastBanner = new Border
            {
                Background = Palette.B("#F21C1A17"),
                BorderBrush = Palette.Accent,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 9, 14, 9),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 26, 22),
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
                RenderTransform = toastY
            };
            txtToast = new TextBlock { Foreground = Palette.Ink, FontWeight = FontWeights.SemiBold, FontSize = 12 };
            toastBanner.Child = txtToast;
            host.Children.Add(toastBanner);

            Content = host;

            RebuildPointCards();
            RefreshCodeList();
        }

        private Border MakeCard(UIElement child, Thickness pad)
        {
            // cards.md rule: 1px hairline border + subtle 1px inner top highlight
            Grid inner = new Grid();
            inner.Children.Add(new Border
            {
                BorderBrush = Palette.B("#12FFFFFF"),
                BorderThickness = new Thickness(0, 1, 0, 0),
                CornerRadius = new CornerRadius(12, 12, 0, 0),
                IsHitTestVisible = false
            });
            Border padWrap = new Border { Padding = pad, Child = child };
            inner.Children.Add(padWrap);

            return new Border
            {
                Background = Palette.Card,
                BorderBrush = Palette.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Child = inner
            };
        }

        private Border BuildStepper(string initialText, Action onMinus, Action onPlus, out TextBlock valueLabel)
        {
            Border wrap = new Border
            {
                Background = Palette.Deep,
                BorderBrush = Palette.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Height = 34
            };
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Button bM = new Button { Content = "−", Style = (Style)Application.Current.Resources["StepBtn"] };
            bM.Click += (s, e) => onMinus();
            Grid.SetColumn(bM, 0);

            valueLabel = new TextBlock
            {
                Text = initialText,
                Foreground = Palette.Ink,
                FontFamily = new FontFamily("Consolas"),
                FontWeight = FontWeights.Bold,
                FontSize = 12.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.NoWrap
            };
            Grid.SetColumn(valueLabel, 1);

            Button bP = new Button { Content = "+", Style = (Style)Application.Current.Resources["StepBtn"] };
            bP.Click += (s, e) => onPlus();
            Grid.SetColumn(bP, 2);

            g.Children.Add(bM);
            g.Children.Add(valueLabel);
            g.Children.Add(bP);
            wrap.Child = g;
            return wrap;
        }

        private UIElement BuildLeftColumn()
        {
            Grid col = new Grid();
            col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Config card
            col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Point cards (auto-fits cleanly!)
            col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Action buttons + progress
            col.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Log fills cleanly

            // 1. Config Card
            StackPanel cfgStack = new StackPanel();
            cfgStack.Children.Add(new TextBlock
            {
                Text = "CẤU HÌNH ĐIỂM CHẠM & TỐC ĐỘ",
                Foreground = Palette.AccentHi,
                FontWeight = FontWeights.Bold,
                FontSize = 10.5,
                Margin = new Thickness(0, 0, 0, 10)
            });

            // Row 1: Points & Paste Step
            Grid r1 = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            r1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            r1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            r1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            StackPanel p1 = new StackPanel();
            p1.Children.Add(new TextBlock { Text = "Số điểm chạm (1–6)", Foreground = Palette.Muted, FontSize = 11, Margin = new Thickness(0, 0, 0, 4) });
            p1.Children.Add(BuildStepper(cfg.PointCount.ToString(),
                () => UpdatePointCount(cfg.PointCount - 1),
                () => UpdatePointCount(cfg.PointCount + 1),
                out valPoints));
            Grid.SetColumn(p1, 0);

            StackPanel p2 = new StackPanel();
            p2.Children.Add(new TextBlock { Text = "Điểm tự dán Ctrl+V (0 = Tắt)", Foreground = Palette.Muted, FontSize = 11, Margin = new Thickness(0, 0, 0, 4) });
            p2.Children.Add(BuildStepper(cfg.PasteStep.ToString(),
                () => UpdatePasteStep(cfg.PasteStep - 1),
                () => UpdatePasteStep(cfg.PasteStep + 1),
                out valPaste));
            Grid.SetColumn(p2, 2);

            r1.Children.Add(p1);
            r1.Children.Add(p2);
            cfgStack.Children.Add(r1);

            // Row 2: 3 Delay Steppers in spacious equal columns (zero text wrap!)
            Grid r2 = new Grid { Margin = new Thickness(0, 0, 0, 11) };
            r2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            r2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            r2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            r2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            r2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            StackPanel d1 = new StackPanel();
            d1.Children.Add(new TextBlock { Text = "Trễ giữa điểm", Foreground = Palette.Muted, FontSize = 11, Margin = new Thickness(0, 0, 0, 4) });
            d1.Children.Add(BuildStepper(cfg.DelayBetweenPoints + "ms",
                () => { cfg.DelayBetweenPoints = Math.Max(100, cfg.DelayBetweenPoints - 50); valStepDelay.Text = cfg.DelayBetweenPoints + "ms"; SaveConfig(); },
                () => { cfg.DelayBetweenPoints = Math.Min(5000, cfg.DelayBetweenPoints + 50); valStepDelay.Text = cfg.DelayBetweenPoints + "ms"; SaveConfig(); },
                out valStepDelay));
            Grid.SetColumn(d1, 0);

            StackPanel d2 = new StackPanel();
            d2.Children.Add(new TextBlock { Text = "Chờ sau dán", Foreground = Palette.Muted, FontSize = 11, Margin = new Thickness(0, 0, 0, 4) });
            d2.Children.Add(BuildStepper(cfg.DelayAfterPaste + "ms",
                () => { cfg.DelayAfterPaste = Math.Max(100, cfg.DelayAfterPaste - 50); valPasteDelay.Text = cfg.DelayAfterPaste + "ms"; SaveConfig(); },
                () => { cfg.DelayAfterPaste = Math.Min(3000, cfg.DelayAfterPaste + 50); valPasteDelay.Text = cfg.DelayAfterPaste + "ms"; SaveConfig(); },
                out valPasteDelay));
            Grid.SetColumn(d2, 2);

            StackPanel d3 = new StackPanel();
            d3.Children.Add(new TextBlock { Text = "Nghỉ mỗi mã", Foreground = Palette.Muted, FontSize = 11, Margin = new Thickness(0, 0, 0, 4) });
            d3.Children.Add(BuildStepper(cfg.DelayCycle + "ms",
                () => { cfg.DelayCycle = Math.Max(300, cfg.DelayCycle - 100); valCycleDelay.Text = cfg.DelayCycle + "ms"; SaveConfig(); },
                () => { cfg.DelayCycle = Math.Min(10000, cfg.DelayCycle + 100); valCycleDelay.Text = cfg.DelayCycle + "ms"; SaveConfig(); },
                out valCycleDelay));
            Grid.SetColumn(d3, 4);

            r2.Children.Add(d1);
            r2.Children.Add(d2);
            r2.Children.Add(d3);
            cfgStack.Children.Add(r2);

            chkSelectAll = new CheckBox
            {
                Content = "Tự Ctrl+A xóa ô trước khi dán  ·  Rê chuột trong game bấm F1–F6",
                IsChecked = cfg.SelectAllBeforePaste,
                Style = (Style)Application.Current.Resources["SwitchCheckBox"]
            };
            chkSelectAll.Checked += (s, e) => { cfg.SelectAllBeforePaste = true; SaveConfig(); };
            chkSelectAll.Unchecked += (s, e) => { cfg.SelectAllBeforePaste = false; SaveConfig(); };
            cfgStack.Children.Add(chkSelectAll);

            Border cfgCard = MakeCard(cfgStack, new Thickness(14, 12, 14, 12));
            Grid.SetRow(cfgCard, 0);
            col.Children.Add(cfgCard);

            // 2. Point Cards Viewport (clean vertical stack, auto-height up to 310px so NO gap & NO scroll at 4 points)
            pointsStack = new StackPanel();
            pointsScroll = new ScrollViewer
            {
                Content = pointsStack,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                MaxHeight = 320,
                Margin = new Thickness(0, 10, 0, 2)
            };
            Grid.SetRow(pointsScroll, 1);
            col.Children.Add(pointsScroll);

            // 3. Action Buttons + Animated Progress Bar
            StackPanel actStack = new StackPanel { Margin = new Thickness(0, 8, 0, 10) };
            Grid btnGrid = new Grid { Height = 44 };
            btnGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60, GridUnitType.Star) });
            btnGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            btnGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40, GridUnitType.Star) });

            btnStart = new Button { Content = "▶  BẮT ĐẦU AUTO (F8)", Style = (Style)Application.Current.Resources["PrimaryBtn"], FontSize = 13 };
            btnStart.Click += (s, e) => StartAuto();
            Grid.SetColumn(btnStart, 0);

            btnStop = new Button { Content = "⏹  DỪNG NGAY (F9)", Style = (Style)Application.Current.Resources["DangerBtn"], FontSize = 12.5, IsEnabled = false };
            btnStop.Click += (s, e) => StopAuto();
            Grid.SetColumn(btnStop, 2);

            btnGrid.Children.Add(btnStart);
            btnGrid.Children.Add(btnStop);
            actStack.Children.Add(btnGrid);

            lblProgress = new TextBlock
            {
                Text = "Sẵn sàng · 0%",
                Foreground = Palette.AccentHi,
                FontFamily = new FontFamily("Consolas"),
                FontWeight = FontWeights.Bold,
                FontSize = 11.5,
                Margin = new Thickness(2, 10, 0, 5)
            };
            actStack.Children.Add(lblProgress);

            progressTrack = new Border
            {
                Height = 8,
                CornerRadius = new CornerRadius(4),
                Background = Palette.Deep,
                BorderBrush = Palette.Border,
                BorderThickness = new Thickness(1),
                ClipToBounds = true
            };
            progressFill = new Border
            {
                Width = 0,
                HorizontalAlignment = HorizontalAlignment.Left,
                CornerRadius = new CornerRadius(4),
                Background = new LinearGradientBrush(
                    (Color)ColorConverter.ConvertFromString("#C9A048"),
                    (Color)ColorConverter.ConvertFromString("#F3D58D"),
                    0)
            };
            progressTrack.Child = progressFill;
            actStack.Children.Add(progressTrack);

            Grid.SetRow(actStack, 2);
            col.Children.Add(actStack);

            // 4. Activity Log (cleanly fills remaining height on maximize!)
            Grid logInner = new Grid();
            logInner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            logInner.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            TextBlock lblLogCap = new TextBlock
            {
                Text = "NHẬT KÝ HOẠT ĐỘNG",
                Foreground = Palette.Muted,
                FontWeight = FontWeights.Bold,
                FontSize = 10,
                Margin = new Thickness(0, 0, 0, 6)
            };
            Grid.SetRow(lblLogCap, 0);

            Border logBox = new Border
            {
                Background = Palette.Deep,
                BorderBrush = Palette.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 6, 4, 6)
            };
            txtLog = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = Brushes.Transparent,
                Foreground = Palette.Ink,
                BorderThickness = new Thickness(0),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11.5
            };
            logBox.Child = txtLog;
            Grid.SetRow(logBox, 1);

            logInner.Children.Add(lblLogCap);
            logInner.Children.Add(logBox);

            Border logCard = MakeCard(logInner, new Thickness(12, 10, 12, 12));
            Grid.SetRow(logCard, 3);
            col.Children.Add(logCard);

            return col;
        }

        private UIElement BuildRightColumn()
        {
            Grid inner = new Grid();
            inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 4 KPI cards
            inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Action buttons
            inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Filter tabs
            inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Search + Sort
            inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Wide Table Header
            inner.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Virtualized Code List
            inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Bottom Action Bar

            // 1. 4 Clickable KPI Cards
            Grid kpiGrid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            for (int i = 0; i < 4; i++)
            {
                kpiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                if (i < 3) kpiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            }

            kpiTotalCard = BuildKpiCard("CÒN HẠN", Palette.Ink, Palette.Border, () => SetFilter("all"), out lblStatTotal);
            Grid.SetColumn(kpiTotalCard, 0);

            kpiUnusedCard = BuildKpiCard("CHƯA DÙNG", Palette.UnusedFg, Palette.UnusedBd, () => SetFilter("unused"), out lblStatUnused);
            Grid.SetColumn(kpiUnusedCard, 2);

            kpiSoonCard = BuildKpiCard("SẮP HẾT HẠN", Palette.WarnFg, Palette.WarnBd, () => SetFilter("soon"), out lblStatSoon);
            Grid.SetColumn(kpiSoonCard, 4);

            kpiUsedCard = BuildKpiCard("ĐÃ DÙNG", Palette.Muted, Palette.Border, () => SetFilter("used"), out lblStatUsed);
            Grid.SetColumn(kpiUsedCard, 6);

            kpiGrid.Children.Add(kpiTotalCard);
            kpiGrid.Children.Add(kpiUnusedCard);
            kpiGrid.Children.Add(kpiSoonCard);
            kpiGrid.Children.Add(kpiUsedCard);
            Grid.SetRow(kpiGrid, 0);
            inner.Children.Add(kpiGrid);

            // 2. Action Toolbar
            Grid actGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            actGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32, GridUnitType.Star) });
            actGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            actGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22, GridUnitType.Star) });
            actGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            actGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24, GridUnitType.Star) });
            actGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            actGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22, GridUnitType.Star) });

            Button btnSync = new Button { Content = "Đồng bộ API", Style = (Style)Application.Current.Resources["PrimaryBtn"], Height = 34 };
            btnSync.Click += async (s, e) => await SyncApiAsync(true);
            Grid.SetColumn(btnSync, 0);

            Button btnImport = new Button { Content = "Nạp .txt", Style = (Style)Application.Current.Resources["SecondaryBtn"], Height = 34 };
            btnImport.Click += (s, e) => ImportTxt();
            Grid.SetColumn(btnImport, 2);

            Button btnAddManual = new Button { Content = "+ Dán tay", Style = (Style)Application.Current.Resources["SecondaryBtn"], Height = 34 };
            btnAddManual.Click += (s, e) => PromptManualCodes();
            Grid.SetColumn(btnAddManual, 4);

            Button btnReset = new Button { Content = "Đặt lại", Style = (Style)Application.Current.Resources["SecondaryBtn"], Height = 34 };
            btnReset.Click += (s, e) =>
            {
                usedSet.Clear();
                SaveConfig();
                RefreshCodeList();
                Log("Đã đặt lại toàn bộ code về Chưa dùng.");
                ShowToast("✓ Đã đặt lại toàn bộ mã về Chưa dùng");
            };
            Grid.SetColumn(btnReset, 6);

            actGrid.Children.Add(btnSync);
            actGrid.Children.Add(btnImport);
            actGrid.Children.Add(btnAddManual);
            actGrid.Children.Add(btnReset);
            Grid.SetRow(actGrid, 1);
            inner.Children.Add(actGrid);

            // 3. 4 Filter Tabs
            Grid tabGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            tabGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22, GridUnitType.Star) });
            tabGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            tabGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26, GridUnitType.Star) });
            tabGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            tabGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(29, GridUnitType.Star) });
            tabGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            tabGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(23, GridUnitType.Star) });

            btnTabAll = new Button { Content = "Tất cả", Height = 30 };
            btnTabAll.Click += (s, e) => SetFilter("all");
            Grid.SetColumn(btnTabAll, 0);

            btnTabUnused = new Button { Content = "Chưa dùng", Height = 30 };
            btnTabUnused.Click += (s, e) => SetFilter("unused");
            Grid.SetColumn(btnTabUnused, 2);

            btnTabSoon = new Button { Content = "Sắp hết hạn", Height = 30 };
            btnTabSoon.Click += (s, e) => SetFilter("soon");
            Grid.SetColumn(btnTabSoon, 4);

            btnTabUsed = new Button { Content = "Đã dùng", Height = 30 };
            btnTabUsed.Click += (s, e) => SetFilter("used");
            Grid.SetColumn(btnTabUsed, 6);

            tabGrid.Children.Add(btnTabAll);
            tabGrid.Children.Add(btnTabUnused);
            tabGrid.Children.Add(btnTabSoon);
            tabGrid.Children.Add(btnTabUsed);
            Grid.SetRow(tabGrid, 2);
            inner.Children.Add(tabGrid);

            // 4. Search Input + Clear Button + Sort Cycle Button
            Grid searchGrid = new Grid { Margin = new Thickness(0, 0, 0, 8), Height = 34 };
            searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(148) });

            Border searchWrap = new Border
            {
                Background = Palette.Deep,
                BorderBrush = Palette.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 0, 6, 0)
            };
            Grid sg = new Grid();
            sg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            sg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            lblSearchPlaceholder = new TextBlock
            {
                Text = "Tìm mã code hoặc nguồn (hutuo, dài hạn)...",
                Foreground = Palette.Dim,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            Grid.SetColumn(lblSearchPlaceholder, 0);

            txtSearch = new TextBox
            {
                Background = Brushes.Transparent,
                Foreground = Palette.Ink,
                CaretBrush = Palette.AccentHi,
                BorderThickness = new Thickness(0),
                FontSize = 12.5,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            txtSearch.GotFocus += (s, e) => searchWrap.BorderBrush = Palette.Accent;
            txtSearch.LostFocus += (s, e) => searchWrap.BorderBrush = Palette.Border;
            txtSearch.TextChanged += (s, e) =>
            {
                bool has = !string.IsNullOrEmpty(txtSearch.Text);
                lblSearchPlaceholder.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
                btnClearSearch.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
                RefreshCodeList();
            };
            Grid.SetColumn(txtSearch, 0);

            btnClearSearch = new Button
            {
                Content = "✕",
                Style = (Style)Application.Current.Resources["StepBtn"],
                Width = 22,
                Height = 22,
                FontSize = 10,
                Visibility = Visibility.Collapsed
            };
            btnClearSearch.Click += (s, e) => { txtSearch.Clear(); txtSearch.Focus(); };
            Grid.SetColumn(btnClearSearch, 1);

            sg.Children.Add(lblSearchPlaceholder);
            sg.Children.Add(txtSearch);
            sg.Children.Add(btnClearSearch);
            searchWrap.Child = sg;
            Grid.SetColumn(searchWrap, 0);

            btnSort = new Button
            {
                Content = SortLabels[sortMode],
                Style = (Style)Application.Current.Resources["AccentSoftBtn"],
                ToolTip = "Bấm để đổi thứ tự hiển thị & thứ tự chạy Auto (F8)"
            };
            btnSort.Click += (s, e) =>
            {
                sortMode = (sortMode + 1) % SortLabels.Length;
                btnSort.Content = SortLabels[sortMode];
                RefreshCodeList();
            };
            Grid.SetColumn(btnSort, 2);

            searchGrid.Children.Add(searchWrap);
            searchGrid.Children.Add(btnSort);
            Grid.SetRow(searchGrid, 3);
            inner.Children.Add(searchGrid);

            // 5. Sticky 5-Column Header Bar (visible automatically in Wide / Maximized mode!)
            wideHeaderBar = BuildWideHeaderBar();
            wideHeaderBar.Visibility = Visibility.Collapsed;
            Grid.SetRow(wideHeaderBar, 4);
            inner.Children.Add(wideHeaderBar);

            // 6. Virtualized Responsive Code List
            Border listFrame = new Border
            {
                Background = Palette.Deep,
                BorderBrush = Palette.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(5, 5, 3, 5)
            };
            lstCodes = new ListBox
            {
                ItemsSource = visibleRows,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                ItemContainerStyle = (Style)Application.Current.Resources["CodeListItemStyle"],
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(lstCodes, ScrollBarVisibility.Disabled);
            ScrollViewer.SetCanContentScroll(lstCodes, true);
            VirtualizingPanel.SetIsVirtualizing(lstCodes, true);
            VirtualizingPanel.SetVirtualizationMode(lstCodes, VirtualizationMode.Recycling);
            lstCodes.MouseDoubleClick += (s, e) => CopySelectedCode();
            lstCodes.SizeChanged += (s, e) => UpdateListResponsiveTemplate();
            listFrame.Child = lstCodes;
            Grid.SetRow(listFrame, 5);
            inner.Children.Add(listFrame);

            // 7. Bottom Footer Bar (always crisp & unclipped at every window size)
            Grid footGrid = new Grid { Margin = new Thickness(0, 10, 0, 0), Height = 36 };
            footGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36, GridUnitType.Star) });
            footGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            footGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40, GridUnitType.Star) });
            footGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            footGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24, GridUnitType.Star) });

            Button btnCopySel = new Button { Content = "Copy mã chọn", Style = (Style)Application.Current.Resources["PrimaryBtn"] };
            btnCopySel.Click += (s, e) => CopySelectedCode();
            Grid.SetColumn(btnCopySel, 0);

            Button btnToggleSel = new Button { Content = "Đánh dấu / Bỏ dấu", Style = (Style)Application.Current.Resources["SecondaryBtn"] };
            btnToggleSel.Click += (s, e) => ToggleSelectedCode();
            Grid.SetColumn(btnToggleSel, 2);

            Button btnExport = new Button { Content = "Lưu .txt", Style = (Style)Application.Current.Resources["SecondaryBtn"] };
            btnExport.Click += (s, e) => ExportTxt();
            Grid.SetColumn(btnExport, 4);

            footGrid.Children.Add(btnCopySel);
            footGrid.Children.Add(btnToggleSel);
            footGrid.Children.Add(btnExport);
            Grid.SetRow(footGrid, 6);
            inner.Children.Add(footGrid);

            return MakeCard(inner, new Thickness(14, 12, 14, 12));
        }

        private Border BuildKpiCard(string caption, Brush valBrush, Brush borderBrush, Action onClick, out TextBlock numBlock)
        {
            Border card = new Border
            {
                Background = Palette.Deep,
                BorderBrush = borderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(8, 8, 8, 7),
                Cursor = Cursors.Hand
            };
            StackPanel sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            numBlock = new TextBlock
            {
                Text = "0",
                Foreground = valBrush,
                FontFamily = new FontFamily("Consolas"),
                FontWeight = FontWeights.Bold,
                FontSize = 18,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            TextBlock cap = new TextBlock
            {
                Text = caption,
                Foreground = Palette.Muted,
                FontWeight = FontWeights.Bold,
                FontSize = 9.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 1, 0, 0)
            };
            sp.Children.Add(numBlock);
            sp.Children.Add(cap);
            card.Child = sp;

            card.MouseEnter += (s, e) => card.Background = Palette.Frag;
            card.MouseLeave += (s, e) => card.Background = Palette.Deep;
            card.MouseLeftButtonUp += (s, e) => onClick();
            return card;
        }

        private Border BuildWideHeaderBar()
        {
            Border bar = new Border
            {
                Background = Palette.Frag,
                BorderBrush = Palette.Border,
                BorderThickness = new Thickness(1, 1, 1, 0),
                CornerRadius = new CornerRadius(8, 8, 0, 0),
                Padding = new Thickness(19, 6, 22, 6),
                Margin = new Thickness(0, 0, 0, -2)
            };
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(25, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(13, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(17, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(25, GridUnitType.Star) });

            string[] cols = new string[] { "MÃ GIFTCODE", "PHÂN LOẠI / NGUỒN", "NGÀY THÊM", "THỜI HẠN", "TRẠNG THÁI & THAO TÁC" };
            for (int i = 0; i < cols.Length; i++)
            {
                TextBlock tb = new TextBlock
                {
                    Text = cols[i],
                    Foreground = Palette.Muted,
                    FontWeight = FontWeights.Bold,
                    FontSize = 10,
                    HorizontalAlignment = i == 4 ? HorizontalAlignment.Right : HorizontalAlignment.Left
                };
                Grid.SetColumn(tb, i);
                g.Children.Add(tb);
            }
            bar.Child = g;
            return bar;
        }

        private DataTemplate CreateCompactRowTemplate()
        {
            string xaml =
                "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>" +
                "  <Grid Margin='0'>" +
                "    <Border Width='3' HorizontalAlignment='Left' Margin='1,7,0,7' CornerRadius='1.5' Background='{Binding StripeBrush}'/>" +
                "    <Grid Margin='11,7,10,7'>" +
                "      <Grid.RowDefinitions><RowDefinition Height='Auto'/><RowDefinition Height='Auto'/></Grid.RowDefinitions>" +
                "      <Grid Grid.Row='0'>" +
                "        <Grid.ColumnDefinitions><ColumnDefinition Width='*'/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>" +
                "        <StackPanel Grid.Column='0' Orientation='Horizontal' VerticalAlignment='Center'>" +
                "          <TextBlock Text='{Binding Code}' Foreground='{Binding CodeBrush}' TextDecorations='{Binding CodeDecorations}' FontFamily='Consolas' FontWeight='Bold' FontSize='13.5' VerticalAlignment='Center'/>" +
                "          <Border Visibility='{Binding NewVisibility}' Background='#0D2535' BorderBrush='#1E6085' BorderThickness='1' CornerRadius='5' Padding='5,1' Margin='7,0,0,0' VerticalAlignment='Center'>" +
                "            <TextBlock Text='MỚI' Foreground='#38BDF8' FontWeight='Bold' FontSize='9.5'/>" +
                "          </Border>" +
                "        </StackPanel>" +
                "        <StackPanel Grid.Column='1' Orientation='Horizontal' VerticalAlignment='Center'>" +
                "          <Border Background='{Binding ExpiryBg}' BorderBrush='{Binding ExpiryBorder}' BorderThickness='1' CornerRadius='10' Padding='8,2' Margin='6,0,0,0' VerticalAlignment='Center'>" +
                "            <TextBlock Text='{Binding ExpiryText}' Foreground='{Binding ExpiryFg}' FontWeight='SemiBold' FontSize='10.5'/>" +
                "          </Border>" +
                "          <Border Background='{Binding StatusBg}' BorderBrush='{Binding StatusBorder}' BorderThickness='1' CornerRadius='10' Padding='8,2' Margin='6,0,0,0' VerticalAlignment='Center'>" +
                "            <TextBlock Text='{Binding StatusText}' Foreground='{Binding StatusFg}' FontWeight='SemiBold' FontSize='10.5'/>" +
                "          </Border>" +
                "        </StackPanel>" +
                "      </Grid>" +
                "      <Grid Grid.Row='1' Margin='0,4,0,0'>" +
                "        <Grid.ColumnDefinitions><ColumnDefinition Width='*'/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>" +
                "        <TextBlock Grid.Column='0' Text='{Binding MetaLine}' Foreground='{Binding MetaBrush}' FontSize='11' VerticalAlignment='Center' TextTrimming='CharacterEllipsis'/>" +
                "        <StackPanel Grid.Column='1' Orientation='Horizontal'>" +
                "          <Button Tag='COPY' Content='{Binding CopyLabel}' Style='{DynamicResource RowActionBtn}' Margin='6,0,0,0'/>" +
                "          <Button Tag='TOGGLE' Content='{Binding ToggleLabel}' Style='{DynamicResource RowActionBtn}' Margin='5,0,0,0'/>" +
                "        </StackPanel>" +
                "      </Grid>" +
                "    </Grid>" +
                "  </Grid>" +
                "</DataTemplate>";
            return (DataTemplate)XamlReader.Parse(xaml);
        }

        private DataTemplate CreateWideRowTemplate()
        {
            string xaml =
                "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>" +
                "  <Grid Margin='0'>" +
                "    <Border Width='3' HorizontalAlignment='Left' Margin='1,6,0,6' CornerRadius='1.5' Background='{Binding StripeBrush}'/>" +
                "    <Grid Margin='11,8,10,8'>" +
                "      <Grid.ColumnDefinitions>" +
                "        <ColumnDefinition Width='25*'/>" +
                "        <ColumnDefinition Width='20*'/>" +
                "        <ColumnDefinition Width='13*'/>" +
                "        <ColumnDefinition Width='17*'/>" +
                "        <ColumnDefinition Width='25*'/>" +
                "      </Grid.ColumnDefinitions>" +
                "      <TextBlock Grid.Column='0' Text='{Binding Code}' Foreground='{Binding CodeBrush}' TextDecorations='{Binding CodeDecorations}' FontFamily='Consolas' FontWeight='Bold' FontSize='13.5' VerticalAlignment='Center' TextTrimming='CharacterEllipsis' Margin='0,0,6,0'/>" +
                "      <StackPanel Grid.Column='1' Orientation='Horizontal' VerticalAlignment='Center'>" +
                "        <Border Visibility='{Binding NewVisibility}' Background='#0D2535' BorderBrush='#1E6085' BorderThickness='1' CornerRadius='5' Padding='5,1' Margin='0,0,5,0' VerticalAlignment='Center'>" +
                "          <TextBlock Text='MỚI' Foreground='#38BDF8' FontWeight='Bold' FontSize='9.5'/>" +
                "        </Border>" +
                "        <Border Background='#1C1A17' BorderBrush='#2E2B26' BorderThickness='1' CornerRadius='5' Padding='7,2' VerticalAlignment='Center'>" +
                "          <TextBlock Text='{Binding Source}' Foreground='{Binding MetaBrush}' FontWeight='SemiBold' FontSize='10.5'/>" +
                "        </Border>" +
                "      </StackPanel>" +
                "      <TextBlock Grid.Column='2' Text='{Binding AddedText}' Foreground='{Binding MetaBrush}' FontFamily='Consolas' FontSize='11.5' VerticalAlignment='Center'/>" +
                "      <Border Grid.Column='3' HorizontalAlignment='Left' Background='{Binding ExpiryBg}' BorderBrush='{Binding ExpiryBorder}' BorderThickness='1' CornerRadius='10' Padding='9,2' VerticalAlignment='Center'>" +
                "        <TextBlock Text='{Binding ExpiryText}' Foreground='{Binding ExpiryFg}' FontWeight='SemiBold' FontSize='10.5'/>" +
                "      </Border>" +
                "      <StackPanel Grid.Column='4' Orientation='Horizontal' HorizontalAlignment='Right' VerticalAlignment='Center'>" +
                "        <Border Background='{Binding StatusBg}' BorderBrush='{Binding StatusBorder}' BorderThickness='1' CornerRadius='10' Padding='8,2' Margin='0,0,6,0' VerticalAlignment='Center'>" +
                "          <TextBlock Text='{Binding StatusText}' Foreground='{Binding StatusFg}' FontWeight='SemiBold' FontSize='10.5'/>" +
                "        </Border>" +
                "        <Button Tag='COPY' Content='{Binding CopyLabel}' Style='{DynamicResource RowActionBtn}' Margin='0,0,4,0'/>" +
                "        <Button Tag='TOGGLE' Content='{Binding ToggleLabel}' Style='{DynamicResource RowActionBtn}'/>" +
                "      </StackPanel>" +
                "    </Grid>" +
                "  </Grid>" +
                "</DataTemplate>";
            return (DataTemplate)XamlReader.Parse(xaml);
        }

        private DataTemplate compactTpl;
        private DataTemplate wideTpl;

        private void ApplyResponsiveLayout()
        {
            if (leftColDef == null) return;
            // Keep left column compact & steady (475..520px), give ALL extra maximized space to the right code table!
            double targetLeft = Math.Max(475.0, Math.Min(525.0, ActualWidth * 0.42));
            leftColDef.Width = new GridLength(targetLeft);
            UpdateListResponsiveTemplate();
        }

        private void UpdateListResponsiveTemplate()
        {
            if (lstCodes == null) return;
            if (compactTpl == null)
            {
                compactTpl = CreateCompactRowTemplate();
                wideTpl = CreateWideRowTemplate();
                lstCodes.AddHandler(Button.ClickEvent, new RoutedEventHandler(OnRowInlineButtonClick));
            }
            bool wide = lstCodes.ActualWidth >= 610.0;
            if (lstCodes.ItemTemplate == null || wide != isWideList)
            {
                isWideList = wide;
                wideHeaderBar.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
                lstCodes.ItemTemplate = wide ? wideTpl : compactTpl;
            }
        }

        private async void OnRowInlineButtonClick(object sender, RoutedEventArgs e)
        {
            Button btn = e.OriginalSource as Button;
            if (btn == null || btn.Tag == null) return;
            CodeRowVm vm = btn.DataContext as CodeRowVm;
            if (vm == null) return;

            string tag = btn.Tag.ToString();
            if (tag == "COPY")
            {
                e.Handled = true;
                try
                {
                    Clipboard.SetText(vm.Code);
                    Log(string.Format("Đã copy vào Clipboard: {0}", vm.Code));
                    ShowToast(string.Format("✓ Đã copy {0}", vm.Code));
                    // motion.md rule: copy button swaps to check in place for 1.5s
                    vm.CopyLabel = "✓";
                    await Task.Delay(1500);
                    vm.CopyLabel = "Copy";
                }
                catch { }
            }
            else if (tag == "TOGGLE")
            {
                e.Handled = true;
                if (usedSet.Contains(vm.Code)) usedSet.Remove(vm.Code);
                else usedSet.Add(vm.Code);
                SaveConfig();
                RefreshCodeList();
            }
        }

        private void UpdatePointCount(int newVal)
        {
            int clamped = Math.Max(1, Math.Min(6, newVal));
            if (clamped == cfg.PointCount) return;
            cfg.PointCount = clamped;
            if (cfg.PasteStep > cfg.PointCount)
            {
                cfg.PasteStep = cfg.PointCount;
                valPaste.Text = cfg.PasteStep.ToString();
            }
            valPoints.Text = cfg.PointCount.ToString();
            RebuildPointCards();
            SaveConfig();
        }

        private void UpdatePasteStep(int newVal)
        {
            int clamped = Math.Max(0, Math.Min(cfg.PointCount, newVal));
            if (clamped == cfg.PasteStep) return;
            cfg.PasteStep = clamped;
            valPaste.Text = cfg.PasteStep.ToString();
            RebuildPointCards();
            SaveConfig();
        }

        private void RebuildPointCards()
        {
            pointsStack.Children.Clear();
            for (int i = 0; i < cfg.PointCount; i++)
            {
                int idx = i;
                int stepNum = i + 1;
                bool isPaste = stepNum == cfg.PasteStep;
                bool isActive = idx == activeRunPoint;
                PointCfg pt = cfg.Points[idx];
                Brush pinBrush = Palette.PinBrushes[idx % Palette.PinBrushes.Length];

                Border card = new Border
                {
                    Background = isActive ? Palette.B("#252014") : (isPaste ? Palette.B("#1A1711") : Palette.Card),
                    BorderBrush = isActive ? pinBrush : (isPaste ? Palette.Accent : Palette.Border),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(10, 8, 10, 8),
                    Margin = new Thickness(0, 0, 0, 7)
                };

                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                Border badge = new Border
                {
                    Width = 28,
                    Height = 28,
                    CornerRadius = new CornerRadius(14),
                    Background = pinBrush,
                    Margin = new Thickness(0, 0, 10, 0),
                    Child = new TextBlock
                    {
                        Text = isPaste ? string.Format("{0}*", stepNum) : stepNum.ToString(),
                        Foreground = Palette.Bg,
                        FontWeight = FontWeights.Bold,
                        FontSize = 11.5,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                Grid.SetColumn(badge, 0);

                TextBlock lblName = new TextBlock
                {
                    Text = isPaste ? string.Format("Điểm {0} · Tự dán Ctrl+V (F{0})", stepNum) : string.Format("Điểm {0} · Click (F{0})", stepNum),
                    Foreground = isPaste ? Palette.AccentHi : Palette.Ink,
                    FontWeight = isPaste ? FontWeights.Bold : FontWeights.SemiBold,
                    FontSize = 12.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                Grid.SetColumn(lblName, 1);

                TextBlock lblCoord = new TextBlock
                {
                    Text = pt.Set ? string.Format("({0}, {1})", pt.X, pt.Y) : "Chưa đặt",
                    Foreground = pt.Set ? Palette.UnusedFg : Palette.Muted,
                    FontFamily = new FontFamily("Consolas"),
                    FontWeight = pt.Set ? FontWeights.Bold : FontWeights.Normal,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(10, 0, 12, 0)
                };
                Grid.SetColumn(lblCoord, 2);

                Button btnPick = new Button
                {
                    Content = "Lấy (3s)",
                    Style = (Style)Application.Current.Resources["SecondaryBtn"],
                    Padding = new Thickness(10, 4, 10, 4),
                    FontSize = 11.5
                };
                btnPick.Click += async (s, e) => await CaptureWithCountdownAsync(idx, btnPick);
                Grid.SetColumn(btnPick, 3);

                g.Children.Add(badge);
                g.Children.Add(lblName);
                g.Children.Add(lblCoord);
                g.Children.Add(btnPick);
                card.Child = g;
                pointsStack.Children.Add(card);
            }
        }

        private async Task CaptureWithCountdownAsync(int idx, Button btn)
        {
            btn.IsEnabled = false;
            for (int sec = 3; sec >= 1; sec--)
            {
                btn.Content = string.Format("Rê ({0}s)...", sec);
                await Task.Delay(1000);
            }
            CapturePointNow(idx);
            btn.IsEnabled = true;
        }

        private void CapturePointNow(int idx)
        {
            if (idx < 0 || idx >= cfg.PointCount) return;
            Native.POINT p;
            Native.GetCursorPos(out p);
            cfg.Points[idx].X = p.X;
            cfg.Points[idx].Y = p.Y;
            cfg.Points[idx].Set = true;
            SaveConfig();
            RebuildPointCards();
            string msg = string.Format("Đã lưu Điểm {0}: ({1}, {2})", idx + 1, p.X, p.Y);
            Log(msg);
            ShowToast("✓ " + msg);
        }

        private void SetupHotkeys()
        {
            hotkeyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
            hotkeyTimer.Tick += (s, e) =>
            {
                for (int i = 0; i < cfg.PointCount; i++)
                {
                    if (KeyJustPressed(Native.VK_F1 + i)) CapturePointNow(i);
                }
                if (KeyJustPressed(Native.VK_F8) || KeyJustPressed(Native.VK_HOME))
                {
                    if (!isRunning) StartAuto();
                }
                if (KeyJustPressed(Native.VK_F9) || KeyJustPressed(Native.VK_END))
                {
                    if (isRunning) StopAuto();
                }
            };
            hotkeyTimer.Start();
        }

        private bool KeyJustPressed(int vk)
        {
            bool down = (Native.GetAsyncKeyState(vk) & 0x8000) != 0;
            bool wasDown;
            prevKeys.TryGetValue(vk, out wasDown);
            prevKeys[vk] = down;
            return down && !wasDown;
        }

        private void SetFilter(string mode)
        {
            filterMode = mode;
            RefreshCodeList();
        }

        private List<CodeEntry> GetAllEntriesCombined()
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<CodeEntry> list = new List<CodeEntry>();
            foreach (string c in cfg.ManualCodes)
            {
                string t = (c ?? "").Trim();
                if (t.Length > 0 && seen.Add(t)) list.Add(new CodeEntry { Code = t, IsManual = true });
            }
            foreach (CodeEntry e in apiEntries)
            {
                string t = (e.Code ?? "").Trim();
                if (t.Length > 0 && seen.Add(t)) list.Add(e);
            }
            return list;
        }

        private List<CodeEntry> SortEntries(List<CodeEntry> input, DateTime nowUtc)
        {
            if (sortMode == 0)
                return input.OrderByDescending(e => e.IsManual ? 1 : 0).ThenByDescending(e => e.AddedAtUtc ?? DateTime.MinValue).ThenBy(e => e.Code, StringComparer.OrdinalIgnoreCase).ToList();
            if (sortMode == 1)
                return input.OrderBy(e => e.ExpiresAtUtc.HasValue ? (e.IsExpired(nowUtc) ? 2 : 0) : 1).ThenBy(e => e.ExpiresAtUtc ?? DateTime.MaxValue).ThenByDescending(e => e.AddedAtUtc ?? DateTime.MinValue).ToList();
            if (sortMode == 2)
                return input.OrderBy(e => usedSet.Contains(e.Code) ? 1 : 0).ThenByDescending(e => e.AddedAtUtc ?? DateTime.MinValue).ToList();
            return input.OrderBy(e => e.Code, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private void RefreshCodeList()
        {
            DateTime nowUtc = DateTime.UtcNow;
            List<CodeEntry> all = GetAllEntriesCombined();
            int usedCount = all.Count(e => usedSet.Contains(e.Code));
            int unusedCount = all.Count - usedCount;
            int soonCount = all.Count(e => !usedSet.Contains(e.Code) && e.IsExpiringSoon(nowUtc));

            lblStatTotal.Text = all.Count.ToString();
            lblStatUnused.Text = unusedCount.ToString();
            lblStatSoon.Text = soonCount.ToString();
            lblStatUsed.Text = usedCount.ToString();

            Style primaryStyle = (Style)Application.Current.Resources["PrimaryBtn"];
            Style secondaryStyle = (Style)Application.Current.Resources["SecondaryBtn"];
            btnTabAll.Style = filterMode == "all" ? primaryStyle : secondaryStyle;
            btnTabUnused.Style = filterMode == "unused" ? primaryStyle : secondaryStyle;
            btnTabSoon.Style = filterMode == "soon" ? primaryStyle : secondaryStyle;
            btnTabUsed.Style = filterMode == "used" ? primaryStyle : secondaryStyle;

            string q = (txtSearch != null ? txtSearch.Text : "").Trim().ToLowerInvariant();
            List<CodeEntry> filtered = all.Where(e =>
            {
                bool isUsed = usedSet.Contains(e.Code);
                if (filterMode == "unused" && isUsed) return false;
                if (filterMode == "used" && !isUsed) return false;
                if (filterMode == "soon" && (!e.IsExpiringSoon(nowUtc) || isUsed)) return false;
                if (q.Length > 0)
                {
                    if (!e.Code.ToLowerInvariant().Contains(q) && !e.FormatSource().ToLowerInvariant().Contains(q))
                        return false;
                }
                return true;
            }).ToList();

            List<CodeEntry> sorted = SortEntries(filtered, nowUtc);
            visibleRows.Clear();
            foreach (CodeEntry e in sorted)
            {
                bool isUsed = usedSet.Contains(e.Code);
                bool isNew = !isUsed && e.IsNew(nowUtc, latestApiDateUtc);
                int urgency;
                string expText = e.FormatExpiry(nowUtc, out urgency);

                Brush expBg, expFg, expBd, stripe = Palette.Transparent;
                if (isUsed)
                {
                    expBg = Palette.UsedBg; expFg = Palette.Dim; expBd = Palette.UsedBd;
                }
                else if (urgency == 3)
                {
                    expBg = Palette.UrgentBg; expFg = Palette.UrgentFg; expBd = Palette.UrgentBd; stripe = Palette.UrgentFg;
                }
                else if (urgency == 2)
                {
                    expBg = Palette.WarnBg; expFg = Palette.WarnFg; expBd = Palette.WarnBd; stripe = Palette.WarnFg;
                }
                else if (urgency == 0)
                {
                    expBg = Palette.PermBg; expFg = Palette.PermFg; expBd = Palette.PermBd;
                }
                else if (urgency == 4)
                {
                    expBg = Palette.UsedBg; expFg = Palette.Dim; expBd = Palette.UsedBd;
                }
                else
                {
                    expBg = Palette.UnusedBg; expFg = Palette.UnusedFg; expBd = Palette.UnusedBd;
                }

                string src = e.FormatSource();
                string added = e.AddedAtUtc.HasValue ? e.AddedAtUtc.Value.ToLocalTime().ToString("dd/MM/yy") : "—";

                visibleRows.Add(new CodeRowVm
                {
                    Entry = e,
                    Code = e.Code,
                    Source = src,
                    AddedText = added,
                    MetaLine = e.AddedAtUtc.HasValue ? string.Format("Nguồn: {0}  ·  Thêm: {1}", src, added) : string.Format("Nguồn: {0}", src),
                    ExpiryText = expText,
                    StatusText = isUsed ? "✓ Đã dùng" : "• Chưa dùng",
                    IsUsed = isUsed,
                    IsNew = isNew,
                    CodeBrush = isUsed ? Palette.Dim : Palette.Ink,
                    MetaBrush = isUsed ? Palette.Dim : Palette.Muted,
                    StripeBrush = stripe,
                    ExpiryBg = expBg,
                    ExpiryFg = expFg,
                    ExpiryBorder = expBd,
                    StatusBg = isUsed ? Palette.UsedBg : Palette.UnusedBg,
                    StatusFg = isUsed ? Palette.Dim : Palette.UnusedFg,
                    StatusBorder = isUsed ? Palette.UsedBd : Palette.UnusedBd
                });
            }
        }

        private void CopySelectedCode()
        {
            CodeRowVm vm = lstCodes.SelectedItem as CodeRowVm;
            if (vm == null) return;
            try
            {
                Clipboard.SetText(vm.Code);
                Log(string.Format("Đã copy vào Clipboard: {0}", vm.Code));
                ShowToast(string.Format("✓ Đã copy {0}", vm.Code));
            }
            catch { }
        }

        private void ToggleSelectedCode()
        {
            CodeRowVm vm = lstCodes.SelectedItem as CodeRowVm;
            if (vm == null) return;
            if (usedSet.Contains(vm.Code)) usedSet.Remove(vm.Code);
            else usedSet.Add(vm.Code);
            SaveConfig();
            RefreshCodeList();
        }

        private static DateTime? ParseIsoUtc(object raw)
        {
            string s = raw != null ? Convert.ToString(raw).Trim() : "";
            if (string.IsNullOrEmpty(s)) return null;
            DateTime dt;
            if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out dt))
                return dt;
            return null;
        }

        private void ParseApiJson(string body)
        {
            Dictionary<string, object> dict = json.Deserialize<Dictionary<string, object>>(body);
            ArrayList activeObj = (dict != null && dict.ContainsKey("active")) ? dict["active"] as ArrayList : null;
            List<CodeEntry> loaded = new List<CodeEntry>();
            DateTime? newest = null;

            if (activeObj != null)
            {
                foreach (object item in activeObj)
                {
                    Dictionary<string, object> map = item as Dictionary<string, object>;
                    if (map == null || !map.ContainsKey("code")) continue;
                    string raw = Convert.ToString(map["code"]);
                    string code = raw != null ? raw.Trim() : "";
                    if (code.Length == 0) continue;

                    CodeEntry ce = new CodeEntry
                    {
                        Code = code,
                        AddedAtUtc = map.ContainsKey("addedAt") ? ParseIsoUtc(map["addedAt"]) : null,
                        ExpiresAtUtc = map.ContainsKey("expiresAt") ? ParseIsoUtc(map["expiresAt"]) : null,
                        IsManual = false
                    };
                    if (ce.AddedAtUtc.HasValue && (!newest.HasValue || ce.AddedAtUtc.Value > newest.Value))
                        newest = ce.AddedAtUtc.Value;

                    if (map.ContainsKey("tags"))
                    {
                        ArrayList tagArr = map["tags"] as ArrayList;
                        if (tagArr != null)
                        {
                            foreach (object t in tagArr)
                            {
                                string ts = t != null ? Convert.ToString(t).Trim() : "";
                                if (ts.Length > 0) ce.Tags.Add(ts);
                            }
                        }
                    }
                    loaded.Add(ce);
                }
            }
            apiEntries = loaded;
            latestApiDateUtc = newest;
        }

        private async Task SyncApiAsync(bool verbose)
        {
            lblStatusPill.Text = "Đang tải...";
            lblStatusPill.Foreground = Palette.AccentHi;
            statusDot.Fill = Palette.AccentHi;
            try
            {
                string body = await Task.Run(() =>
                {
                    using (WebClient wc = new WebClient { Encoding = Encoding.UTF8 })
                    {
                        wc.Headers.Add("User-Agent", string.Format("CodeLoaderWWM-PC/{0}", APP_VERSION));
                        return wc.DownloadString(API_URL);
                    }
                });
                ParseApiJson(body);
                try { File.WriteAllText(cachePath, body, Encoding.UTF8); } catch { }
                RefreshCodeList();
                string msg = string.Format("Đã đồng bộ {0} code còn hạn từ Live API.", apiEntries.Count);
                Log(msg);
                if (verbose) ShowToast("✓ " + msg);
            }
            catch (Exception ex)
            {
                RefreshCodeList();
                Log(string.Format("Lỗi tải Live API: {0}", ex.Message));
                if (verbose) MessageBox.Show(string.Format("Không tải được API:\n{0}", ex.Message), "Lỗi Live API", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                if (!isRunning)
                {
                    lblStatusPill.Text = "Sẵn sàng";
                    lblStatusPill.Foreground = Palette.UnusedFg;
                    statusDot.Fill = Palette.UnusedFg;
                }
            }
        }

        private void ImportTxt()
        {
            OpenFileDialog ofd = new OpenFileDialog { Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*" };
            if (ofd.ShowDialog(this) != true) return;
            List<string> lines = File.ReadAllLines(ofd.FileName, Encoding.UTF8)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0 && !l.StartsWith("#"))
                .ToList();
            cfg.ManualCodes.AddRange(lines);
            SaveConfig();
            RefreshCodeList();
            string msg = string.Format("Đã nạp {0} mã từ {1}.", lines.Count, System.IO.Path.GetFileName(ofd.FileName));
            Log(msg);
            ShowToast("✓ " + msg);
        }

        private void ExportTxt()
        {
            List<string> unused = GetAllEntriesCombined().Where(e => !usedSet.Contains(e.Code)).Select(e => e.Code).ToList();
            SaveFileDialog sfd = new SaveFileDialog { FileName = "codes_unused.txt", Filter = "Text files (*.txt)|*.txt" };
            if (sfd.ShowDialog(this) != true) return;
            File.WriteAllLines(sfd.FileName, unused, Encoding.UTF8);
            string msg = string.Format("Đã lưu {0} mã chưa dùng ra {1}.", unused.Count, System.IO.Path.GetFileName(sfd.FileName));
            Log(msg);
            ShowToast("✓ " + msg);
        }

        private void PromptManualCodes()
        {
            Window dlg = new Window
            {
                Title = "Dán thêm danh sách mã (mỗi dòng 1 mã)",
                Width = 440,
                Height = 350,
                Owner = this,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = Palette.Bg,
                Foreground = Palette.Ink,
                ResizeMode = ResizeMode.NoResize
            };
            dlg.SourceInitialized += (s, e) => Native.EnableDarkTitleBar(dlg);

            Grid g = new Grid { Margin = new Thickness(14) };
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Border boxWrap = new Border { Background = Palette.Deep, BorderBrush = Palette.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(8) };
            TextBox box = new TextBox
            {
                AcceptsReturn = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = Brushes.Transparent,
                Foreground = Palette.Ink,
                CaretBrush = Palette.AccentHi,
                BorderThickness = new Thickness(0),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 13
            };
            boxWrap.Child = box;
            Grid.SetRow(boxWrap, 0);

            Button ok = new Button { Content = "Thêm vào danh sách", Style = (Style)Application.Current.Resources["PrimaryBtn"], Height = 38, Margin = new Thickness(0, 12, 0, 0) };
            ok.Click += (s, e) => { dlg.DialogResult = true; dlg.Close(); };
            Grid.SetRow(ok, 1);

            g.Children.Add(boxWrap);
            g.Children.Add(ok);
            dlg.Content = g;

            if (dlg.ShowDialog() == true)
            {
                List<string> lines = box.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(l => l.Trim())
                    .Where(l => l.Length > 0 && !l.StartsWith("#"))
                    .ToList();
                cfg.ManualCodes.AddRange(lines);
                SaveConfig();
                RefreshCodeList();
                string msg = string.Format("Đã thêm {0} mã thủ công.", lines.Count);
                Log(msg);
                ShowToast("✓ " + msg);
            }
        }

        public void EnterHudMode()
        {
            if (hudWin == null) hudWin = new MiniHudWindow(this);
            hudWin.SyncState(isRunning, isRunning ? "Đang chạy Auto..." : "CodeLoader WWM · Sẵn sàng", lblProgress.Text);
            Hide();
            hudWin.Show();
        }

        public void ExitHudMode()
        {
            if (hudWin != null) hudWin.Hide();
            Show();
            Activate();
        }

        public void TriggerStartFromHud() { StartAuto(); }
        public void TriggerStopFromHud() { StopAuto(); }

        private void SetProgressFraction(double frac)
        {
            double clamped = Math.Max(0.0, Math.Min(1.0, frac));
            double targetW = Math.Max(0.0, (progressTrack.ActualWidth - 2) * clamped);
            progressFill.BeginAnimation(WidthProperty, new DoubleAnimation(targetW, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
        }

        private void SetStatusPulse(bool active)
        {
            if (active)
            {
                DoubleAnimation pulse = new DoubleAnimation(1.0, 0.3, TimeSpan.FromMilliseconds(550)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
                statusDot.BeginAnimation(OpacityProperty, pulse);
                statusDot.Fill = Palette.AccentHi;
                lblStatusPill.Foreground = Palette.AccentHi;
                lblStatusPill.Text = "Đang chạy";
            }
            else
            {
                statusDot.BeginAnimation(OpacityProperty, null);
                statusDot.Opacity = 1.0;
                statusDot.Fill = Palette.UnusedFg;
                lblStatusPill.Foreground = Palette.UnusedFg;
                lblStatusPill.Text = "Sẵn sàng";
            }
        }

        private async void StartAuto()
        {
            if (isRunning) return;
            for (int i = 0; i < cfg.PointCount; i++)
            {
                if (!cfg.Points[i].Set)
                {
                    MessageBox.Show(
                        string.Format("Bạn chưa đặt tọa độ cho Điểm {0}!\nHãy bấm 'Lấy (3s)' hoặc bấm F{0} khi rê chuột vào game.", i + 1),
                        "Thiếu tọa độ",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning
                    );
                    return;
                }
            }

            DateTime nowUtc = DateTime.UtcNow;
            List<string> queue = SortEntries(GetAllEntriesCombined().Where(e => !usedSet.Contains(e.Code)).ToList(), nowUtc)
                .Select(e => e.Code)
                .ToList();

            if (queue.Count == 0)
            {
                MessageBox.Show("Không còn mã nào chưa dùng! Hãy đồng bộ API hoặc bấm 'Đặt lại'.", "Hết mã", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            isRunning = true;
            btnStart.IsEnabled = false;
            btnStop.IsEnabled = true;
            SetStatusPulse(true);
            SetProgressFraction(0);

            runCts = new CancellationTokenSource();
            CancellationToken token = runCts.Token;
            Log(string.Format("▶ Bắt đầu chạy Auto {0} mã ({1} điểm, dán ở Điểm {2})...", queue.Count, cfg.PointCount, cfg.PasteStep));

            try
            {
                for (int qIdx = 0; qIdx < queue.Count; qIdx++)
                {
                    token.ThrowIfCancellationRequested();
                    string code = queue[qIdx];
                    Clipboard.SetText(code);
                    lblProgress.Text = string.Format("Đang nhập ({0}/{1}): {2}", qIdx + 1, queue.Count, code);
                    if (hudWin != null && hudWin.IsVisible)
                        hudWin.SyncState(true, string.Format("Đang nhập {0}/{1}", qIdx + 1, queue.Count), code);

                    for (int pIdx = 0; pIdx < cfg.PointCount; pIdx++)
                    {
                        token.ThrowIfCancellationRequested();
                        activeRunPoint = pIdx;
                        RebuildPointCards();

                        PointCfg pt = cfg.Points[pIdx];
                        int stepNum = pIdx + 1;
                        await Task.Run(() => Native.ClickAt(pt.X, pt.Y), token);

                        if (stepNum == cfg.PasteStep)
                        {
                            await Task.Delay(120, token);
                            if (cfg.SelectAllBeforePaste)
                            {
                                await Task.Run(() => Native.SendCtrlKey(Native.VK_A), token);
                                await Task.Delay(40, token);
                            }
                            await Task.Run(() => Native.SendCtrlKey(Native.VK_V), token);
                            await Task.Delay(cfg.DelayAfterPaste, token);
                        }
                        else
                        {
                            await Task.Delay(cfg.DelayBetweenPoints, token);
                        }
                    }

                    activeRunPoint = -1;
                    usedSet.Add(code);
                    SaveConfig();
                    double frac = (double)(qIdx + 1) / queue.Count;
                    SetProgressFraction(frac);
                    int pct = (int)Math.Round(frac * 100.0);
                    lblProgress.Text = string.Format("Đã nhập {0}/{1} ({2}%) · {3}", qIdx + 1, queue.Count, pct, code);
                    Log(string.Format("✓ [{0}/{1}] Đã gửi: {2}", qIdx + 1, queue.Count, code));
                    RefreshCodeList();

                    if (qIdx + 1 < queue.Count)
                        await Task.Delay(cfg.DelayCycle, token);
                }

                Log("Hoàn thành toàn bộ danh sách mã!");
                ShowToast("✓ Đã nhập xong toàn bộ mã!");
            }
            catch (OperationCanceledException)
            {
                Log("⏹ Đã dừng khẩn cấp.");
                ShowToast("⏹ Đã dừng Auto");
            }
            catch (Exception ex)
            {
                Log(string.Format("Lỗi khi chạy Auto: {0}", ex.Message));
            }
            finally
            {
                isRunning = false;
                activeRunPoint = -1;
                RebuildPointCards();
                btnStart.IsEnabled = true;
                btnStop.IsEnabled = false;
                SetStatusPulse(false);
                if (hudWin != null && hudWin.IsVisible)
                    hudWin.SyncState(false, "CodeLoader WWM · Sẵn sàng", lblProgress.Text);
            }
        }

        private void StopAuto()
        {
            if (runCts != null && !runCts.IsCancellationRequested)
                runCts.Cancel();
        }

        private async Task CheckUpdateAsync(bool silent)
        {
            try
            {
                string body = await Task.Run(() =>
                {
                    using (WebClient wc = new WebClient { Encoding = Encoding.UTF8 })
                    {
                        wc.Headers.Add("User-Agent", string.Format("CodeLoaderWWM-PC/{0}", APP_VERSION));
                        wc.Headers.Add("Accept", "application/vnd.github+json");
                        return wc.DownloadString(RELEASE_API_URL);
                    }
                });

                Dictionary<string, object> dict = json.Deserialize<Dictionary<string, object>>(body);
                string tag = (dict != null && dict.ContainsKey("tag_name") ? Convert.ToString(dict["tag_name"]) : "").Trim();
                string htmlUrl = (dict != null && dict.ContainsKey("html_url") ? Convert.ToString(dict["html_url"]) : "");
                string notes = (dict != null && dict.ContainsKey("body") ? Convert.ToString(dict["body"]) : "");
                string downloadUrl = htmlUrl;

                ArrayList assets = (dict != null && dict.ContainsKey("assets")) ? dict["assets"] as ArrayList : null;
                if (assets != null)
                {
                    foreach (object a in assets)
                    {
                        Dictionary<string, object> map = a as Dictionary<string, object>;
                        string name = (map != null && map.ContainsKey("name") ? Convert.ToString(map["name"]) : "");
                        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        {
                            downloadUrl = (map.ContainsKey("browser_download_url") ? Convert.ToString(map["browser_download_url"]) : htmlUrl);
                            break;
                        }
                    }
                }

                if (!string.IsNullOrEmpty(tag) && CompareVersions(tag, APP_VERSION) > 0)
                {
                    MessageBoxResult ans = MessageBox.Show(
                        string.Format("Đã có phiên bản mới: {0} (hiện tại v{1})\n\n{2}\n\nMở trình duyệt để tải bản mới ngay?", tag, APP_VERSION, notes),
                        "Cập nhật CodeLoader WWM",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Information
                    );
                    if (ans == MessageBoxResult.Yes && !string.IsNullOrEmpty(downloadUrl))
                        Process.Start(new ProcessStartInfo(downloadUrl) { UseShellExecute = true });
                }
                else if (!silent)
                {
                    ShowToast(string.Format("✓ Đang dùng bản mới nhất (v{0})", APP_VERSION));
                }
            }
            catch (Exception ex)
            {
                if (!silent)
                    MessageBox.Show(string.Format("Không kiểm tra được cập nhật:\n{0}", ex.Message), "Cập nhật", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private static int CompareVersions(string a, string b)
        {
            int[] pa = a.TrimStart('v', 'V').Split('.').Select(x => { int v; return int.TryParse(x, out v) ? v : 0; }).ToArray();
            int[] pb = b.TrimStart('v', 'V').Split('.').Select(x => { int v; return int.TryParse(x, out v) ? v : 0; }).ToArray();
            int len = Math.Max(pa.Length, pb.Length);
            for (int i = 0; i < len; i++)
            {
                int va = i < pa.Length ? pa[i] : 0;
                int vb = i < pb.Length ? pb[i] : 0;
                if (va != vb) return va.CompareTo(vb);
            }
            return 0;
        }

        private void Log(string msg)
        {
            if (txtLog == null) return;
            txtLog.AppendText(string.Format("[{0:HH:mm:ss}] {1}{2}", DateTime.Now, msg, Environment.NewLine));
            txtLog.ScrollToEnd();
        }
    }

    public class CodeLoaderApp : Application
    {
        public static void LoadThemeResources(Application app)
        {
            using (Stream st = Assembly.GetExecutingAssembly().GetManifestResourceStream("ui.xaml"))
            {
                if (st != null)
                {
                    ResourceDictionary dict = (ResourceDictionary)XamlReader.Load(st);
                    app.Resources.MergedDictionaries.Add(dict);
                }
            }
        }

        [STAThread]
        public static void Main()
        {
            CodeLoaderApp app = new CodeLoaderApp();
            app.DispatcherUnhandledException += (s, e) =>
            {
                MessageBox.Show(e.Exception.ToString(), "CodeLoader WWM Error", MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true;
            };
            LoadThemeResources(app);
            MainWindow win = new MainWindow();
            app.Run(win);
        }
    }
}
