using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyTitle("CodeLoader WWM (PC)")]
[assembly: AssemblyProduct("CodeLoader WWM")]
[assembly: AssemblyVersion("2.1.1.0")]
[assembly: AssemblyFileVersion("2.1.1.0")]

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

    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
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

        public static void EnableDarkTitleBar(IntPtr handle)
        {
            try
            {
                int one = 1;
                DwmSetWindowAttribute(handle, 20, ref one, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
                DwmSetWindowAttribute(handle, 19, ref one, sizeof(int)); // fallback Win10 1809
                int captionBgr = 0x001D201A; // #1A201D in BGR
                DwmSetWindowAttribute(handle, 35, ref captionBgr, sizeof(int)); // DWMWA_CAPTION_COLOR (Win11)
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

    internal static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(18, 23, 21);          // #121715
        public static readonly Color Header = Color.FromArgb(24, 31, 29);      // #181F1D
        public static readonly Color Card = Color.FromArgb(27, 35, 33);        // #1B2321
        public static readonly Color CardHover = Color.FromArgb(34, 44, 41);   // #222C29
        public static readonly Color Deep = Color.FromArgb(13, 18, 16);        // #0D1210
        public static readonly Color Accent = Color.FromArgb(159, 199, 184);   // #9FC7B8
        public static readonly Color AccentHi = Color.FromArgb(184, 222, 208); // #B8DED0
        public static readonly Color AccentDim = Color.FromArgb(60, 159, 199, 184);
        public static readonly Color Ink = Color.FromArgb(234, 233, 225);      // #EAE9E1
        public static readonly Color Muted = Color.FromArgb(148, 158, 151);    // #949E97
        public static readonly Color Border = Color.FromArgb(46, 58, 54);
        public static readonly Color Danger = Color.FromArgb(240, 113, 120);
        public static readonly Color DangerBg = Color.FromArgb(56, 30, 32);

        public static readonly Color[] PinColors = new Color[]
        {
            Color.FromArgb(56, 189, 248),  // Cyan
            Color.FromArgb(251, 191, 36),  // Amber
            Color.FromArgb(52, 211, 153),  // Emerald
            Color.FromArgb(167, 139, 250), // Violet
            Color.FromArgb(251, 113, 133), // Rose
            Color.FromArgb(251, 146, 60)   // Orange
        };

        public static GraphicsPath RoundedRect(Rectangle r, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            if (r.Width <= 1 || r.Height <= 1) { path.AddRectangle(new Rectangle(r.X, r.Y, Math.Max(1, r.Width), Math.Max(1, r.Height))); return path; }
            int d = Math.Max(2, radius * 2);
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static Color Lerp(Color a, Color b, float t)
        {
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            return Color.FromArgb(
                (int)(a.A + (b.A - a.A) * t),
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t)
            );
        }
    }

    internal class RoundedPanel : Panel
    {
        public int Radius { get; set; }
        public Color FillColor { get; set; }
        public Color BorderColor { get; set; }

        public RoundedPanel()
        {
            Radius = 12;
            FillColor = Theme.Card;
            BorderColor = Theme.Border;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 3 || Height < 3) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = Theme.RoundedRect(rect, Radius))
            using (SolidBrush br = new SolidBrush(FillColor))
            using (Pen pen = new Pen(BorderColor, 1f))
            {
                e.Graphics.FillPath(br, path);
                e.Graphics.DrawPath(pen, path);
            }
        }
    }

    internal class SmoothButton : Control
    {
        public enum Kind { Primary, Secondary, Danger, Ghost }

        public Kind StyleKind { get; set; }
        public int Radius { get; set; }
        public bool Active { get; set; }

        private float hoverT = 0f;
        private bool isHovered = false;
        private bool isPressed = false;
        private readonly System.Windows.Forms.Timer animTimer;

        public SmoothButton(string text, Kind kind, int radius)
        {
            Text = text;
            StyleKind = kind;
            Radius = radius;
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI", 9f, kind == Kind.Primary ? FontStyle.Bold : FontStyle.Regular);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;

            animTimer = new System.Windows.Forms.Timer { Interval = 16 };
            animTimer.Tick += (s, e) =>
            {
                float target = isHovered && Enabled ? 1f : 0f;
                hoverT += (target - hoverT) * 0.28f;
                if (Math.Abs(target - hoverT) < 0.02f)
                {
                    hoverT = target;
                    animTimer.Stop();
                }
                Invalidate();
            };
        }

        protected override void OnMouseEnter(EventArgs e) { isHovered = true; animTimer.Start(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { isHovered = false; isPressed = false; animTimer.Start(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { isPressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { isPressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 6 || Height < 6) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Rectangle rect = new Rectangle(1, 1, Width - 3, Height - 3);
            Color fillA, fillB, border, fg;

            Kind eff = Active ? Kind.Primary : StyleKind;
            if (!Enabled)
            {
                fillA = Color.FromArgb(26, 33, 31);
                fillB = fillA;
                border = Color.FromArgb(40, 49, 46);
                fg = Color.FromArgb(92, 102, 96);
            }
            else if (eff == Kind.Primary)
            {
                fillA = Theme.Accent;
                fillB = Theme.AccentHi;
                border = Theme.Accent;
                fg = Theme.Bg;
            }
            else if (eff == Kind.Danger)
            {
                fillA = Theme.DangerBg;
                fillB = Color.FromArgb(84, 38, 42);
                border = Color.FromArgb(140, 240, 113, 120);
                fg = Theme.Danger;
            }
            else if (eff == Kind.Ghost)
            {
                fillA = Color.FromArgb(0, 34, 44, 41);
                fillB = Theme.CardHover;
                border = Theme.Lerp(Color.FromArgb(0, 52, 62, 58), Theme.Border, hoverT);
                fg = Theme.Lerp(Theme.Muted, Theme.Ink, hoverT);
            }
            else
            {
                fillA = Theme.Deep;
                fillB = Theme.CardHover;
                border = Theme.Lerp(Theme.Border, Theme.Accent, hoverT * 0.65f);
                fg = Theme.Ink;
            }

            Color fill = Theme.Lerp(fillA, fillB, isPressed ? 0.4f : hoverT);
            using (GraphicsPath path = Theme.RoundedRect(rect, Radius))
            using (SolidBrush br = new SolidBrush(fill))
            using (Pen pen = new Pen(border, 1f))
            {
                e.Graphics.FillPath(br, path);
                e.Graphics.DrawPath(pen, path);
            }

            TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(e.Graphics, Text, Font, rect, fg, flags);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) animTimer.Dispose();
            base.Dispose(disposing);
        }
    }

    internal class StepperControl : UserControl
    {
        public event EventHandler ValueChanged;
        public int Minimum { get; set; }
        public int Maximum { get; set; }
        public int Step { get; set; }
        public string Suffix { get; set; }

        private int _val;
        public int Value
        {
            get { return _val; }
            set
            {
                int clamped = Math.Max(Minimum, Math.Min(Maximum, value));
                if (clamped != _val)
                {
                    _val = clamped;
                    lblVal.Text = _val.ToString() + (Suffix ?? "");
                    if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
                }
            }
        }

        private readonly Label lblVal;

        public StepperControl(int min, int max, int initial, int step, string suffix)
        {
            Minimum = min;
            Maximum = max;
            Step = step;
            Suffix = suffix;
            _val = Math.Max(min, Math.Min(max, initial));
            Height = 30;
            Width = 104;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;

            SmoothButton btnMinus = new SmoothButton("-", SmoothButton.Kind.Ghost, 6) { Dock = DockStyle.Left, Width = 28, Font = new Font("Segoe UI", 11f, FontStyle.Bold) };
            SmoothButton btnPlus = new SmoothButton("+", SmoothButton.Kind.Ghost, 6) { Dock = DockStyle.Right, Width = 28, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold) };
            lblVal = new Label
            {
                Dock = DockStyle.Fill,
                Text = _val.ToString() + (suffix ?? ""),
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Theme.Ink,
                BackColor = Color.Transparent,
                Font = new Font("Consolas", 9.5f, FontStyle.Bold)
            };

            btnMinus.Click += (s, e) => Value -= Step;
            btnPlus.Click += (s, e) => Value += Step;

            Controls.Add(lblVal);
            Controls.Add(btnMinus);
            Controls.Add(btnPlus);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 4 || Height < 4) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = Theme.RoundedRect(r, 8))
            using (SolidBrush br = new SolidBrush(Theme.Deep))
            using (Pen pen = new Pen(Theme.Border, 1f))
            {
                e.Graphics.FillPath(br, path);
                e.Graphics.DrawPath(pen, path);
            }
        }
    }

    internal class GlowProgressBar : Control
    {
        private float _progress = 0f;
        private float _shimmer = -0.3f;
        private bool _running = false;
        private readonly System.Windows.Forms.Timer timer;

        public float Progress
        {
            get { return _progress; }
            set { _progress = Math.Max(0f, Math.Min(1f, value)); Invalidate(); }
        }

        public bool Running
        {
            get { return _running; }
            set
            {
                _running = value;
                if (_running) timer.Start();
                else timer.Stop();
                Invalidate();
            }
        }

        public GlowProgressBar()
        {
            Height = 10;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            timer = new System.Windows.Forms.Timer { Interval = 24 };
            timer.Tick += (s, e) =>
            {
                _shimmer += 0.035f;
                if (_shimmer > 1.3f) _shimmer = -0.3f;
                Invalidate();
            };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 4 || Height < 4) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle track = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath tp = Theme.RoundedRect(track, Height / 2))
            using (SolidBrush tb = new SolidBrush(Theme.Deep))
            using (Pen border = new Pen(Theme.Border, 1f))
            {
                e.Graphics.FillPath(tb, tp);
                int fillW = (int)Math.Round(Width * _progress);
                if (fillW > 2)
                {
                    Rectangle fillRect = new Rectangle(0, 0, Math.Max(Height, fillW), Height);
                    using (GraphicsPath fp = Theme.RoundedRect(fillRect, Height / 2))
                    using (LinearGradientBrush gb = new LinearGradientBrush(fillRect, Color.FromArgb(110, 178, 155), Theme.AccentHi, 0f))
                    {
                        e.Graphics.SetClip(tp);
                        e.Graphics.FillPath(gb, fp);
                        if (_running)
                        {
                            int sx = (int)(fillW * _shimmer);
                            Rectangle sr = new Rectangle(sx - 24, 0, 48, Height);
                            using (LinearGradientBrush sb = new LinearGradientBrush(sr, Color.FromArgb(0, 255, 255, 255), Color.FromArgb(95, 255, 255, 255), 0f))
                            {
                                e.Graphics.FillRectangle(sb, sr);
                            }
                        }
                        e.Graphics.ResetClip();
                    }
                }
                e.Graphics.DrawPath(border, tp);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) timer.Dispose();
            base.Dispose(disposing);
        }
    }

    internal class AvatarBadge : Control
    {
        private readonly Image img;
        public AvatarBadge()
        {
            Size = new Size(44, 44);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            try
            {
                using (Stream st = Assembly.GetExecutingAssembly().GetManifestResourceStream("avatar.png"))
                {
                    if (st != null)
                    {
                        using (Image raw = Image.FromStream(st))
                            img = new Bitmap(raw);
                    }
                }
            }
            catch { }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            Rectangle r = new Rectangle(2, 2, Width - 5, Height - 5);
            using (GraphicsPath gp = new GraphicsPath())
            {
                gp.AddEllipse(r);
                e.Graphics.SetClip(gp);
                if (img != null) e.Graphics.DrawImage(img, r);
                else
                {
                    using (SolidBrush br = new SolidBrush(Theme.Accent)) e.Graphics.FillEllipse(br, r);
                }
                e.Graphics.ResetClip();
            }
            using (Pen ring = new Pen(Theme.Accent, 1.8f))
                e.Graphics.DrawEllipse(ring, r);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && img != null) img.Dispose();
            base.Dispose(disposing);
        }
    }

    public class MainForm : Form
    {
        public const string APP_VERSION = "2.1.1";
        private const string API_URL = "https://myblogs.vhug.workers.dev/api/wwm-codes";
        private const string RELEASE_API_URL = "https://api.github.com/repos/Hugz211104/codeloader_exe/releases/latest";

        private readonly string configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        private AppConfig cfg = new AppConfig();
        private List<string> apiCodes = new List<string>();
        private HashSet<string> usedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private string filterMode = "all";

        private CancellationTokenSource runCts;
        private bool isRunning = false;
        private int activeRunPoint = -1;
        private readonly Dictionary<int, bool> prevKeys = new Dictionary<int, bool>();
        private System.Windows.Forms.Timer hotkeyTimer;
        private System.Windows.Forms.Timer pulseTimer;
        private float pulsePhase = 0f;

        private SmoothButton btnPin;
        private Panel statusDot;
        private Label lblStatusPill;

        private StepperControl stPointCount;
        private StepperControl stPasteStep;
        private StepperControl stStepDelay;
        private StepperControl stPasteDelay;
        private StepperControl stCycleDelay;
        private CheckBox chkSelectAll;
        private FlowLayoutPanel pointsPanel;
        private SmoothButton btnStart;
        private SmoothButton btnStop;
        private GlowProgressBar progressBar;
        private Label lblProgress;
        private TextBox txtLog;

        private Label lblStatTotal;
        private Label lblStatUnused;
        private Label lblStatUsed;
        private SmoothButton btnTabAll;
        private SmoothButton btnTabUnused;
        private SmoothButton btnTabUsed;
        private TextBox txtSearch;
        private ListBox lstCodes;

        public MainForm()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)3072;
            SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
            LoadConfig();
            BuildUi();
            SetupHotkeys();

            Opacity = 0.0;
            HandleCreated += (s, e) => Native.EnableDarkTitleBar(Handle);
            Shown += async (s, e) =>
            {
                Native.EnableDarkTitleBar(Handle);
                await FadeInAsync();
                await SyncApiAsync(false);
                await CheckUpdateAsync(true);
            };
            FormClosing += (s, e) =>
            {
                StopAuto();
                SaveConfig();
            };
        }

        private async Task FadeInAsync()
        {
            for (int i = 1; i <= 10; i++)
            {
                Opacity = i / 10.0;
                await Task.Delay(14);
            }
            Opacity = 1.0;
        }

        private void LoadConfig()
        {
            try
            {
                if (File.Exists(configPath))
                {
                    string raw = File.ReadAllText(configPath, Encoding.UTF8);
                    AppConfig loaded = json.Deserialize<AppConfig>(raw);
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

        private void BuildUi()
        {
            Text = string.Format("CodeLoader WWM · v{0}", APP_VERSION);
            Size = new Size(1040, 720);
            MinimumSize = new Size(980, 640);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Bg;
            ForeColor = Theme.Ink;
            Font = new Font("Segoe UI", 9.5f);
            TopMost = cfg.TopMost;

            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            // Header bar with avatar, title, pulsing status pill, Pin & Update buttons
            Panel header = new Panel { Dock = DockStyle.Top, Height = 72, BackColor = Theme.Header, Padding = new Padding(16, 12, 16, 12) };
            header.Paint += (s, e) =>
            {
                using (Pen p = new Pen(Theme.Border, 1))
                    e.Graphics.DrawLine(p, 0, header.Height - 1, header.Width, header.Height - 1);
            };

            AvatarBadge avatar = new AvatarBadge { Location = new Point(16, 14) };
            Label lblTitle = new Label
            {
                Text = "CodeLoader WWM",
                Font = new Font("Segoe UI Semibold", 13.5f, FontStyle.Bold),
                ForeColor = Theme.Ink,
                AutoSize = true,
                Location = new Point(70, 12)
            };
            Label lblVer = new Label
            {
                Text = string.Format("v{0} · PC", APP_VERSION),
                Font = new Font("Consolas", 8.5f, FontStyle.Bold),
                ForeColor = Theme.Accent,
                AutoSize = true,
                Location = new Point(256, 18)
            };
            Label lblSub = new Label
            {
                Text = "Live API Giftcode · 1–6 điểm (F1–F6) · F8 Chạy / F9 Dừng",
                Font = new Font("Segoe UI", 8.5f),
                ForeColor = Theme.Muted,
                AutoSize = true,
                Location = new Point(71, 39)
            };

            FlowLayoutPanel rightHeader = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = Color.Transparent,
                Padding = new Padding(0, 6, 0, 0)
            };

            RoundedPanel pillStatus = new RoundedPanel { Size = new Size(116, 34), Radius = 17, FillColor = Theme.Deep, BorderColor = Theme.Border, Margin = new Padding(0, 0, 8, 0) };
            statusDot = new Panel { Size = new Size(8, 8), Location = new Point(12, 13), BackColor = Color.Transparent };
            statusDot.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                int alpha = isRunning ? (int)(135 + 120 * Math.Sin(pulsePhase)) : 230;
                Color dotCol = isRunning ? Color.FromArgb(alpha, 52, 211, 153) : Theme.Accent;
                using (SolidBrush br = new SolidBrush(dotCol))
                    e.Graphics.FillEllipse(br, 0, 0, 7, 7);
            };
            lblStatusPill = new Label
            {
                Text = "Sẵn sàng",
                ForeColor = Theme.Accent,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                Location = new Point(26, 8),
                AutoSize = true,
                BackColor = Color.Transparent
            };
            pillStatus.Controls.Add(statusDot);
            pillStatus.Controls.Add(lblStatusPill);

            btnPin = new SmoothButton(cfg.TopMost ? "Ghim: Bật" : "Ghim: Tắt", SmoothButton.Kind.Secondary, 10)
            {
                Size = new Size(92, 34),
                Active = cfg.TopMost,
                Margin = new Padding(0, 0, 8, 0)
            };
            btnPin.Click += (s, e) =>
            {
                cfg.TopMost = !cfg.TopMost;
                TopMost = cfg.TopMost;
                btnPin.Active = cfg.TopMost;
                btnPin.Text = cfg.TopMost ? "Ghim: Bật" : "Ghim: Tắt";
                SaveConfig();
            };

            SmoothButton btnUpdate = new SmoothButton("Cập nhật", SmoothButton.Kind.Secondary, 10) { Size = new Size(92, 34) };
            btnUpdate.Click += async (s, e) => await CheckUpdateAsync(false);

            rightHeader.Controls.AddRange(new Control[] { pillStatus, btnPin, btnUpdate });
            header.Controls.AddRange(new Control[] { rightHeader, avatar, lblTitle, lblVer, lblSub });
            Controls.Add(header);

            pulseTimer = new System.Windows.Forms.Timer { Interval = 50 };
            pulseTimer.Tick += (s, e) => { pulsePhase += 0.25f; statusDot.Invalidate(); };

            // Main 2-column body
            TableLayoutPanel main = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Padding = new Padding(14, 12, 14, 14),
                BackColor = Theme.Bg
            };
            main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 53f));
            main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 47f));
            Controls.Add(main);
            main.BringToFront();

            main.Controls.Add(BuildLeftColumn(), 0, 0);
            main.Controls.Add(BuildRightColumn(), 1, 0);

            RebuildPointCards();
            RefreshCodeList();
        }

        private Panel BuildLeftColumn()
        {
            Panel col = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 0, 10, 0), BackColor = Theme.Bg };

            // Card 1: Steppers & Delays
            RoundedPanel cfgCard = new RoundedPanel { Dock = DockStyle.Top, Height = 152, Padding = new Padding(14, 10, 14, 10) };

            Label lblSec1 = new Label { Text = "CẤU HÌNH ĐIỂM CHẠM & TỐC ĐỘ", Font = new Font("Segoe UI", 8f, FontStyle.Bold), ForeColor = Theme.Muted, Location = new Point(14, 10), AutoSize = true };

            Label lPts = new Label { Text = "Số điểm (1–6)", ForeColor = Theme.Ink, Location = new Point(14, 38), AutoSize = true };
            stPointCount = new StepperControl(1, 6, cfg.PointCount, 1, "") { Location = new Point(110, 32), Width = 96 };
            stPointCount.ValueChanged += (s, e) =>
            {
                cfg.PointCount = stPointCount.Value;
                stPasteStep.Maximum = cfg.PointCount;
                if (cfg.PasteStep > cfg.PointCount) { cfg.PasteStep = cfg.PointCount; stPasteStep.Value = cfg.PasteStep; }
                RebuildPointCards();
                SaveConfig();
            };

            Label lPaste = new Label { Text = "Điểm dán Ctrl+V", ForeColor = Theme.Ink, Location = new Point(222, 38), AutoSize = true };
            stPasteStep = new StepperControl(0, cfg.PointCount, cfg.PasteStep, 1, "") { Location = new Point(332, 32), Width = 96 };
            stPasteStep.ValueChanged += (s, e) => { cfg.PasteStep = stPasteStep.Value; RebuildPointCards(); SaveConfig(); };

            Label lD1 = new Label { Text = "Trễ điểm", ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8.5f), Location = new Point(14, 77), AutoSize = true };
            stStepDelay = new StepperControl(100, 5000, cfg.DelayBetweenPoints, 50, "ms") { Location = new Point(68, 71), Width = 96 };
            stStepDelay.ValueChanged += (s, e) => { cfg.DelayBetweenPoints = stStepDelay.Value; SaveConfig(); };

            Label lD2 = new Label { Text = "Sau dán", ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8.5f), Location = new Point(172, 77), AutoSize = true };
            stPasteDelay = new StepperControl(100, 3000, cfg.DelayAfterPaste, 50, "ms") { Location = new Point(224, 71), Width = 94 };
            stPasteDelay.ValueChanged += (s, e) => { cfg.DelayAfterPaste = stPasteDelay.Value; SaveConfig(); };

            Label lD3 = new Label { Text = "Vòng", ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8.5f), Location = new Point(326, 77), AutoSize = true };
            stCycleDelay = new StepperControl(300, 10000, cfg.DelayCycle, 100, "ms") { Location = new Point(362, 71), Width = 100 };
            stCycleDelay.ValueChanged += (s, e) => { cfg.DelayCycle = stCycleDelay.Value; SaveConfig(); };

            chkSelectAll = new CheckBox
            {
                Text = "Tự Ctrl+A xóa ô trước khi dán · Rê chuột trong game bấm F1–F6 để lưu nhanh",
                Checked = cfg.SelectAllBeforePaste,
                ForeColor = Theme.Muted,
                Font = new Font("Segoe UI", 8.4f),
                AutoSize = true,
                Location = new Point(14, 114)
            };
            chkSelectAll.CheckedChanged += (s, e) => { cfg.SelectAllBeforePaste = chkSelectAll.Checked; SaveConfig(); };

            cfgCard.Controls.AddRange(new Control[] { lblSec1, lPts, stPointCount, lPaste, stPasteStep, lD1, stStepDelay, lD2, stPasteDelay, lD3, stCycleDelay, chkSelectAll });

            // Middle: Scrollable Point Cards
            pointsPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                BackColor = Theme.Bg,
                Padding = new Padding(0, 10, 0, 6)
            };
            pointsPanel.SizeChanged += (s, e) =>
            {
                int w = Math.Max(420, pointsPanel.ClientSize.Width - 20);
                foreach (Control c in pointsPanel.Controls) c.Width = w;
            };

            // Bottom: Action Buttons + Glow Progress + Log Card
            Panel bottom = new Panel { Dock = DockStyle.Bottom, Height = 202, BackColor = Theme.Bg, Padding = new Padding(0, 6, 0, 0) };

            TableLayoutPanel btnRow = new TableLayoutPanel { Dock = DockStyle.Top, Height = 48, ColumnCount = 2, RowCount = 1, Padding = new Padding(0, 0, 0, 4) };
            btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62f));
            btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38f));

            btnStart = new SmoothButton("▶  BẮT ĐẦU AUTO (F8)", SmoothButton.Kind.Primary, 10) { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 10f, FontStyle.Bold), Margin = new Padding(0, 0, 6, 0) };
            btnStart.Click += (s, e) => StartAuto();

            btnStop = new SmoothButton("⏹  DỪNG NGAY (F9)", SmoothButton.Kind.Danger, 10) { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), Enabled = false };
            btnStop.Click += (s, e) => StopAuto();

            btnRow.Controls.Add(btnStart, 0, 0);
            btnRow.Controls.Add(btnStop, 1, 0);

            lblProgress = new Label
            {
                Text = "Sẵn sàng · 0%",
                Dock = DockStyle.Top,
                Height = 22,
                ForeColor = Theme.Accent,
                Font = new Font("Consolas", 9f),
                TextAlign = ContentAlignment.BottomLeft
            };

            progressBar = new GlowProgressBar { Dock = DockStyle.Top, Height = 10, Margin = new Padding(0, 4, 0, 6) };

            RoundedPanel logWrap = new RoundedPanel { Dock = DockStyle.Fill, FillColor = Theme.Deep, BorderColor = Theme.Border, Radius = 10, Padding = new Padding(8, 6, 8, 6) };
            txtLog = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Theme.Deep,
                ForeColor = Theme.Muted,
                BorderStyle = BorderStyle.None,
                Font = new Font("Consolas", 8.5f)
            };
            logWrap.Controls.Add(txtLog);

            Panel spacer = new Panel { Dock = DockStyle.Top, Height = 6, BackColor = Theme.Bg };
            bottom.Controls.Add(logWrap);
            bottom.Controls.Add(spacer);
            bottom.Controls.Add(progressBar);
            bottom.Controls.Add(lblProgress);
            bottom.Controls.Add(btnRow);

            col.Controls.Add(pointsPanel);
            col.Controls.Add(bottom);
            col.Controls.Add(cfgCard);
            return col;
        }

        private Panel BuildRightColumn()
        {
            RoundedPanel card = new RoundedPanel { Dock = DockStyle.Fill, Padding = new Padding(14) };

            // 3 Mini KPI stat boxes
            TableLayoutPanel kpiRow = new TableLayoutPanel { Dock = DockStyle.Top, Height = 56, ColumnCount = 3, RowCount = 1, BackColor = Color.Transparent };
            kpiRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
            kpiRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
            kpiRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.4f));

            lblStatTotal = BuildKpiBox(kpiRow, 0, "CÒN HẠN", Theme.Ink);
            lblStatUnused = BuildKpiBox(kpiRow, 1, "CHƯA DÙNG", Theme.Accent);
            lblStatUsed = BuildKpiBox(kpiRow, 2, "ĐÃ DÙNG", Theme.Muted);

            // Action toolbar
            FlowLayoutPanel actionFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 42,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = Color.Transparent,
                Padding = new Padding(0, 8, 0, 0)
            };
            SmoothButton btnSync = new SmoothButton("Đồng bộ API", SmoothButton.Kind.Primary, 8) { Size = new Size(104, 32), Margin = new Padding(0, 0, 6, 0) };
            btnSync.Click += async (s, e) => await SyncApiAsync(true);

            SmoothButton btnImport = new SmoothButton("Nạp .txt", SmoothButton.Kind.Secondary, 8) { Size = new Size(74, 32), Margin = new Padding(0, 0, 6, 0) };
            btnImport.Click += (s, e) => ImportTxt();

            SmoothButton btnAddManual = new SmoothButton("+ Dán tay", SmoothButton.Kind.Secondary, 8) { Size = new Size(82, 32), Margin = new Padding(0, 0, 6, 0) };
            btnAddManual.Click += (s, e) => PromptManualCodes();

            SmoothButton btnReset = new SmoothButton("Đặt lại", SmoothButton.Kind.Secondary, 8) { Size = new Size(72, 32) };
            btnReset.Click += (s, e) =>
            {
                usedSet.Clear();
                SaveConfig();
                RefreshCodeList();
                Log("Đã đặt lại toàn bộ code về Chưa dùng.");
            };
            actionFlow.Controls.AddRange(new Control[] { btnSync, btnImport, btnAddManual, btnReset });

            // Filter tabs
            TableLayoutPanel tabRow = new TableLayoutPanel { Dock = DockStyle.Top, Height = 38, ColumnCount = 3, Padding = new Padding(0, 6, 0, 4), BackColor = Color.Transparent };
            tabRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
            tabRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
            tabRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.4f));

            btnTabAll = new SmoothButton("Tất cả", SmoothButton.Kind.Secondary, 8) { Dock = DockStyle.Fill, Active = true, Margin = new Padding(0, 0, 4, 0) };
            btnTabUnused = new SmoothButton("Chưa dùng", SmoothButton.Kind.Secondary, 8) { Dock = DockStyle.Fill, Margin = new Padding(2, 0, 2, 0) };
            btnTabUsed = new SmoothButton("Đã dùng", SmoothButton.Kind.Secondary, 8) { Dock = DockStyle.Fill, Margin = new Padding(4, 0, 0, 0) };

            btnTabAll.Click += (s, e) => { filterMode = "all"; RefreshCodeList(); };
            btnTabUnused.Click += (s, e) => { filterMode = "unused"; RefreshCodeList(); };
            btnTabUsed.Click += (s, e) => { filterMode = "used"; RefreshCodeList(); };

            tabRow.Controls.Add(btnTabAll, 0, 0);
            tabRow.Controls.Add(btnTabUnused, 1, 0);
            tabRow.Controls.Add(btnTabUsed, 2, 0);

            // Rounded search box
            RoundedPanel searchWrap = new RoundedPanel { Dock = DockStyle.Top, Height = 34, FillColor = Theme.Deep, BorderColor = Theme.Border, Radius = 8, Padding = new Padding(10, 6, 10, 5), Margin = new Padding(0, 4, 0, 8) };
            txtSearch = new TextBox
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Deep,
                ForeColor = Theme.Ink,
                BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI", 9.5f)
            };
            txtSearch.Enter += (s, e) => { searchWrap.BorderColor = Theme.Accent; searchWrap.Invalidate(); };
            txtSearch.Leave += (s, e) => { searchWrap.BorderColor = Theme.Border; searchWrap.Invalidate(); };
            txtSearch.TextChanged += (s, e) => RefreshCodeList();
            searchWrap.Controls.Add(txtSearch);

            Label lblHint = new Label
            {
                Text = "Tìm mã code (nhấp đúp vào dòng để Copy nhanh):",
                Dock = DockStyle.Top,
                Height = 20,
                ForeColor = Theme.Muted,
                Font = new Font("Segoe UI", 8f)
            };

            RoundedPanel listWrap = new RoundedPanel { Dock = DockStyle.Fill, FillColor = Theme.Deep, BorderColor = Theme.Border, Radius = 10, Padding = new Padding(4) };
            lstCodes = new ListBox
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Deep,
                ForeColor = Theme.Ink,
                BorderStyle = BorderStyle.None,
                Font = new Font("Consolas", 10f),
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = 30,
                IntegralHeight = false
            };
            lstCodes.DrawItem += DrawCodeItem;
            lstCodes.DoubleClick += (s, e) => CopySelectedCode();
            listWrap.Controls.Add(lstCodes);

            FlowLayoutPanel listFoot = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 40,
                FlowDirection = FlowDirection.LeftToRight,
                BackColor = Color.Transparent,
                Padding = new Padding(0, 8, 0, 0)
            };
            SmoothButton btnCopySel = new SmoothButton("Copy mã chọn", SmoothButton.Kind.Primary, 8) { Size = new Size(112, 32), Margin = new Padding(0, 0, 6, 0) };
            btnCopySel.Click += (s, e) => CopySelectedCode();

            SmoothButton btnToggleSel = new SmoothButton("Đánh dấu / Bỏ dấu", SmoothButton.Kind.Secondary, 8) { Size = new Size(134, 32), Margin = new Padding(0, 0, 6, 0) };
            btnToggleSel.Click += (s, e) => ToggleSelectedCode();

            SmoothButton btnExport = new SmoothButton("Lưu .txt", SmoothButton.Kind.Secondary, 8) { Size = new Size(76, 32) };
            btnExport.Click += (s, e) => ExportTxt();

            listFoot.Controls.AddRange(new Control[] { btnCopySel, btnToggleSel, btnExport });

            Panel sp = new Panel { Dock = DockStyle.Top, Height = 6, BackColor = Color.Transparent };
            card.Controls.Add(listWrap);
            card.Controls.Add(sp);
            card.Controls.Add(searchWrap);
            card.Controls.Add(lblHint);
            card.Controls.Add(tabRow);
            card.Controls.Add(actionFlow);
            card.Controls.Add(kpiRow);
            card.Controls.Add(listFoot);
            return card;
        }

        private Label BuildKpiBox(TableLayoutPanel parent, int col, string caption, Color valColor)
        {
            RoundedPanel box = new RoundedPanel { Dock = DockStyle.Fill, FillColor = Theme.Deep, BorderColor = Theme.Border, Radius = 10, Margin = new Padding(col == 0 ? 0 : 4, 0, col == 2 ? 0 : 4, 0) };
            Label lblNum = new Label
            {
                Text = "0",
                Dock = DockStyle.Top,
                Height = 30,
                TextAlign = ContentAlignment.BottomCenter,
                ForeColor = valColor,
                Font = new Font("Consolas", 13.5f, FontStyle.Bold),
                BackColor = Color.Transparent
            };
            Label lblCap = new Label
            {
                Text = caption,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.TopCenter,
                ForeColor = Theme.Muted,
                Font = new Font("Segoe UI", 7.2f, FontStyle.Bold),
                BackColor = Color.Transparent
            };
            box.Controls.Add(lblCap);
            box.Controls.Add(lblNum);
            parent.Controls.Add(box, col, 0);
            return lblNum;
        }

        private void RebuildPointCards()
        {
            pointsPanel.SuspendLayout();
            pointsPanel.Controls.Clear();

            int cardW = Math.Max(440, pointsPanel.ClientSize.Width - 20);
            for (int i = 0; i < cfg.PointCount; i++)
            {
                int idx = i;
                int stepNum = i + 1;
                bool isPaste = stepNum == cfg.PasteStep;
                bool isActive = idx == activeRunPoint;
                PointCfg pt = cfg.Points[idx];
                Color badgeCol = Theme.PinColors[idx % Theme.PinColors.Length];

                RoundedPanel row = new RoundedPanel
                {
                    Width = cardW,
                    Height = 48,
                    Radius = 10,
                    FillColor = isActive ? Theme.CardHover : Theme.Card,
                    BorderColor = isActive ? badgeCol : (isPaste ? Theme.Accent : Theme.Border),
                    Margin = new Padding(0, 0, 0, 7)
                };

                // Colored circle badge (1, 2*, 3...)
                Panel badge = new Panel { Size = new Size(28, 28), Location = new Point(10, 10), BackColor = Color.Transparent };
                badge.Paint += (s, e) =>
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    using (SolidBrush br = new SolidBrush(badgeCol))
                        e.Graphics.FillEllipse(br, 1, 1, 25, 25);
                    string txt = isPaste ? string.Format("{0}*", stepNum) : stepNum.ToString();
                    TextRenderer.DrawText(e.Graphics, txt, new Font("Segoe UI", 8.5f, FontStyle.Bold), new Rectangle(0, 0, 28, 28), Theme.Bg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                };

                Label lblName = new Label
                {
                    Text = isPaste ? string.Format("Điểm {0} · Tự dán Ctrl+V  (F{0})", stepNum) : string.Format("Điểm {0} · Click  (F{0})", stepNum),
                    ForeColor = isPaste ? Theme.Accent : Theme.Ink,
                    Font = new Font("Segoe UI", 9.2f, isPaste ? FontStyle.Bold : FontStyle.Regular),
                    Location = new Point(46, 14),
                    AutoSize = true,
                    BackColor = Color.Transparent
                };

                Label lblCoord = new Label
                {
                    Text = pt.Set ? string.Format("({0}, {1})", pt.X, pt.Y) : "Chưa đặt",
                    ForeColor = pt.Set ? Theme.Accent : Theme.Muted,
                    Font = new Font("Consolas", 9.2f, pt.Set ? FontStyle.Bold : FontStyle.Regular),
                    Location = new Point(256, 15),
                    AutoSize = true,
                    BackColor = Color.Transparent
                };

                SmoothButton btnPick = new SmoothButton("Lấy (3s)", SmoothButton.Kind.Secondary, 8)
                {
                    Size = new Size(82, 30),
                    Anchor = AnchorStyles.Top | AnchorStyles.Right,
                    Location = new Point(row.Width - 92, 9)
                };
                btnPick.Click += async (s, e) => await CaptureWithCountdownAsync(idx, btnPick);

                row.Controls.AddRange(new Control[] { badge, lblName, lblCoord, btnPick });
                pointsPanel.Controls.Add(row);
            }
            pointsPanel.ResumeLayout();
        }

        private async Task CaptureWithCountdownAsync(int idx, SmoothButton btn)
        {
            btn.Enabled = false;
            for (int sec = 3; sec >= 1; sec--)
            {
                btn.Text = string.Format("Rê ({0}s)...", sec);
                await Task.Delay(1000);
            }
            CapturePointNow(idx);
            btn.Enabled = true;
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
            Log(string.Format("Đã lưu Điểm {0}: ({1}, {2})", idx + 1, p.X, p.Y));
        }

        private void SetupHotkeys()
        {
            hotkeyTimer = new System.Windows.Forms.Timer { Interval = 30 };
            hotkeyTimer.Tick += (s, e) =>
            {
                for (int i = 0; i < cfg.PointCount; i++)
                {
                    int vk = Native.VK_F1 + i;
                    if (KeyJustPressed(vk)) CapturePointNow(i);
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

        private List<string> GetAllCodesCombined()
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> list = new List<string>();
            foreach (string c in cfg.ManualCodes)
            {
                string t = (c ?? "").Trim();
                if (t.Length > 0 && seen.Add(t)) list.Add(t);
            }
            foreach (string c in apiCodes)
            {
                string t = (c ?? "").Trim();
                if (t.Length > 0 && seen.Add(t)) list.Add(t);
            }
            return list;
        }

        private void RefreshCodeList()
        {
            List<string> all = GetAllCodesCombined();
            int usedCount = all.Count(c => usedSet.Contains(c));
            int unusedCount = all.Count - usedCount;
            lblStatTotal.Text = all.Count.ToString();
            lblStatUnused.Text = unusedCount.ToString();
            lblStatUsed.Text = usedCount.ToString();

            btnTabAll.Active = filterMode == "all"; btnTabAll.Invalidate();
            btnTabUnused.Active = filterMode == "unused"; btnTabUnused.Invalidate();
            btnTabUsed.Active = filterMode == "used"; btnTabUsed.Invalidate();

            string q = (txtSearch != null ? txtSearch.Text : "").Trim().ToLowerInvariant();
            List<string> filtered = all.Where(c =>
            {
                bool isUsed = usedSet.Contains(c);
                if (filterMode == "unused" && isUsed) return false;
                if (filterMode == "used" && !isUsed) return false;
                if (q.Length > 0 && !c.ToLowerInvariant().Contains(q)) return false;
                return true;
            }).ToList();

            lstCodes.BeginUpdate();
            lstCodes.Items.Clear();
            foreach (string c in filtered) lstCodes.Items.Add(c);
            lstCodes.EndUpdate();
        }

        private void DrawCodeItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            string code = lstCodes.Items[e.Index].ToString();
            bool isUsed = usedSet.Contains(code);
            bool selected = (e.State & DrawItemState.Selected) != 0;

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(e.Bounds.X + 2, e.Bounds.Y + 2, e.Bounds.Width - 4, e.Bounds.Height - 4);
            using (SolidBrush clear = new SolidBrush(Theme.Deep))
                e.Graphics.FillRectangle(clear, e.Bounds);

            Color rowBg = selected ? Color.FromArgb(40, 62, 55) : (e.Index % 2 == 0 ? Color.FromArgb(18, 24, 22) : Color.FromArgb(22, 29, 27));
            using (GraphicsPath gp = Theme.RoundedRect(r, 6))
            using (SolidBrush bg = new SolidBrush(rowBg))
            {
                e.Graphics.FillPath(bg, gp);
                if (selected)
                {
                    using (Pen selPen = new Pen(Theme.Accent, 1f))
                        e.Graphics.DrawPath(selPen, gp);
                }
            }

            string badge = isUsed ? "✓ Đã dùng" : "• Chưa dùng";
            using (Font font = new Font("Consolas", 9.5f, isUsed ? FontStyle.Strikeout : FontStyle.Bold))
                TextRenderer.DrawText(e.Graphics, code, font, new Rectangle(r.Left + 10, r.Top, r.Width - 95, r.Height), isUsed ? Theme.Muted : Theme.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            using (Font bf = new Font("Segoe UI", 8f, FontStyle.Bold))
                TextRenderer.DrawText(e.Graphics, badge, bf, new Rectangle(r.Right - 88, r.Top, 80, r.Height), isUsed ? Theme.Muted : Theme.Accent, TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
        }

        private void CopySelectedCode()
        {
            if (lstCodes.SelectedItem == null) return;
            string code = lstCodes.SelectedItem.ToString();
            try
            {
                Clipboard.SetText(code);
                Log(string.Format("Đã copy vào Clipboard: {0}", code));
            }
            catch { }
        }

        private void ToggleSelectedCode()
        {
            if (lstCodes.SelectedItem == null) return;
            string code = lstCodes.SelectedItem.ToString();
            if (usedSet.Contains(code)) usedSet.Remove(code);
            else usedSet.Add(code);
            SaveConfig();
            RefreshCodeList();
        }

        private async Task SyncApiAsync(bool verbose)
        {
            lblStatusPill.Text = "Đang tải...";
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

                Dictionary<string, object> dict = json.Deserialize<Dictionary<string, object>>(body);
                ArrayList activeObj = (dict != null && dict.ContainsKey("active")) ? dict["active"] as ArrayList : null;
                List<string> loaded = new List<string>();
                if (activeObj != null)
                {
                    foreach (object item in activeObj)
                    {
                        Dictionary<string, object> map = item as Dictionary<string, object>;
                        if (map != null && map.ContainsKey("code"))
                        {
                            string raw = Convert.ToString(map["code"]);
                            string code = raw != null ? raw.Trim() : "";
                            if (code.Length > 0) loaded.Add(code);
                        }
                    }
                }
                apiCodes = loaded;
                RefreshCodeList();
                Log(string.Format("Đã đồng bộ {0} code còn hạn từ Live API.", apiCodes.Count));
            }
            catch (Exception ex)
            {
                RefreshCodeList();
                Log(string.Format("Lỗi tải Live API: {0}", ex.Message));
                if (verbose) MessageBox.Show(string.Format("Không tải được API:\n{0}", ex.Message), "Lỗi Live API", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                if (!isRunning) lblStatusPill.Text = "Sẵn sàng";
            }
        }

        private void ImportTxt()
        {
            using (OpenFileDialog ofd = new OpenFileDialog { Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*" })
            {
                if (ofd.ShowDialog() != DialogResult.OK) return;
                List<string> lines = File.ReadAllLines(ofd.FileName, Encoding.UTF8)
                    .Select(l => l.Trim())
                    .Where(l => l.Length > 0 && !l.StartsWith("#"))
                    .ToList();
                cfg.ManualCodes.AddRange(lines);
                SaveConfig();
                RefreshCodeList();
                Log(string.Format("Đã nạp {0} mã từ {1}.", lines.Count, Path.GetFileName(ofd.FileName)));
            }
        }

        private void ExportTxt()
        {
            List<string> unused = GetAllCodesCombined().Where(c => !usedSet.Contains(c)).ToList();
            using (SaveFileDialog sfd = new SaveFileDialog { FileName = "codes_unused.txt", Filter = "Text files (*.txt)|*.txt" })
            {
                if (sfd.ShowDialog() != DialogResult.OK) return;
                File.WriteAllLines(sfd.FileName, unused, Encoding.UTF8);
                Log(string.Format("Đã lưu {0} mã chưa dùng ra {1}.", unused.Count, Path.GetFileName(sfd.FileName)));
            }
        }

        private void PromptManualCodes()
        {
            using (Form dlg = new Form
            {
                Text = "Dán thêm danh sách mã (mỗi dòng 1 mã)",
                Size = new Size(440, 340),
                StartPosition = FormStartPosition.CenterParent,
                BackColor = Theme.Bg,
                ForeColor = Theme.Ink,
                Padding = new Padding(12)
            })
            {
                dlg.HandleCreated += (s, e) => Native.EnableDarkTitleBar(dlg.Handle);
                TextBox box = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, BackColor = Theme.Deep, ForeColor = Theme.Ink, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Consolas", 10f) };
                SmoothButton ok = new SmoothButton("Thêm vào danh sách", SmoothButton.Kind.Primary, 8) { Dock = DockStyle.Bottom, Height = 38 };
                ok.Click += (s, e) => { dlg.DialogResult = DialogResult.OK; dlg.Close(); };
                dlg.Controls.Add(box);
                dlg.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 10, BackColor = Theme.Bg });
                dlg.Controls.Add(ok);
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    List<string> lines = box.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                        .Select(l => l.Trim())
                        .Where(l => l.Length > 0 && !l.StartsWith("#"))
                        .ToList();
                    cfg.ManualCodes.AddRange(lines);
                    SaveConfig();
                    RefreshCodeList();
                    Log(string.Format("Đã thêm {0} mã thủ công.", lines.Count));
                }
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
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning
                    );
                    return;
                }
            }

            List<string> queue = GetAllCodesCombined().Where(c => !usedSet.Contains(c)).ToList();
            if (queue.Count == 0)
            {
                MessageBox.Show("Không còn mã nào chưa dùng! Hãy đồng bộ API hoặc bấm 'Đặt lại'.", "Hết mã", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            isRunning = true;
            btnStart.Enabled = false;
            btnStop.Enabled = true;
            lblStatusPill.Text = "Đang chạy";
            pulseTimer.Start();
            progressBar.Running = true;
            progressBar.Progress = 0f;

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
                    progressBar.Progress = (float)(qIdx + 1) / queue.Count;
                    int pct = (int)Math.Round((qIdx + 1) * 100.0 / queue.Count);
                    lblProgress.Text = string.Format("Đã nhập {0}/{1} ({2}%) · {3}", qIdx + 1, queue.Count, pct, code);
                    Log(string.Format("✓ [{0}/{1}] Đã gửi: {2}", qIdx + 1, queue.Count, code));
                    RefreshCodeList();

                    if (qIdx + 1 < queue.Count)
                        await Task.Delay(cfg.DelayCycle, token);
                }

                Log("Hoàn thành toàn bộ danh sách mã!");
            }
            catch (OperationCanceledException)
            {
                Log("⏹ Đã dừng khẩn cấp.");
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
                btnStart.Enabled = true;
                btnStop.Enabled = false;
                pulseTimer.Stop();
                progressBar.Running = false;
                lblStatusPill.Text = "Sẵn sàng";
                statusDot.Invalidate();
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
                    DialogResult ans = MessageBox.Show(
                        string.Format("Đã có phiên bản mới: {0} (hiện tại v{1})\n\n{2}\n\nMở trình duyệt để tải bản mới ngay?", tag, APP_VERSION, notes),
                        "Cập nhật CodeLoader WWM",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Information
                    );
                    if (ans == DialogResult.Yes && !string.IsNullOrEmpty(downloadUrl))
                        Process.Start(new ProcessStartInfo(downloadUrl) { UseShellExecute = true });
                }
                else if (!silent)
                {
                    MessageBox.Show(string.Format("Bạn đang dùng phiên bản mới nhất (v{0})!", APP_VERSION), "Đã mới nhất", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                if (!silent)
                    MessageBox.Show(string.Format("Không kiểm tra được cập nhật:\n{0}", ex.Message), "Cập nhật", MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
        }

        [STAThread]
        public static void Main()
        {
            Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
