using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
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
using System.Windows.Forms;

[assembly: AssemblyTitle("CodeLoader WWM (PC)")]
[assembly: AssemblyProduct("CodeLoader WWM")]
[assembly: AssemblyVersion("2.2.0.0")]
[assembly: AssemblyFileVersion("2.2.0.0")]

namespace CodeLoaderWWM
{
    public class PointCfg
    {
        public int X { get; set; }
        public int Y { get; set; }
        public bool Set { get; set; }
    }

    public class CodeEntry
    {
        public string Code { get; set; }
        public DateTime? AddedAtUtc { get; set; }
        public DateTime? ExpiresAtUtc { get; set; }
        public List<string> Tags { get; set; }
        public bool IsManual { get; set; }

        public CodeEntry()
        {
            Tags = new List<string>();
        }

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

        public bool IsNew(DateTime nowUtc, DateTime? latestApiDateUtc)
        {
            if (!AddedAtUtc.HasValue) return false;
            if ((nowUtc - AddedAtUtc.Value).TotalDays <= 4.0) return true;
            if (latestApiDateUtc.HasValue && (latestApiDateUtc.Value - AddedAtUtc.Value).TotalDays <= 2.0) return true;
            return false;
        }

        public string FormatExpiry(DateTime nowUtc, out int urgencyLevel)
        {
            // urgencyLevel: 0=permanent, 1=normal, 2=soon(<=3d), 3=urgent(<24h), 4=expired
            if (!ExpiresAtUtc.HasValue)
            {
                urgencyLevel = 0;
                return "Vĩnh viễn";
            }
            TimeSpan rem = ExpiresAtUtc.Value - nowUtc;
            if (rem.TotalSeconds <= 0)
            {
                urgencyLevel = 4;
                return "Hết hạn";
            }
            if (rem.TotalHours < 24.0)
            {
                urgencyLevel = 3;
                int hrs = Math.Max(1, (int)Math.Ceiling(rem.TotalHours));
                return string.Format("Còn {0} giờ", hrs);
            }
            int days = (int)Math.Ceiling(rem.TotalDays);
            if (rem.TotalHours <= 72.0)
            {
                urgencyLevel = 2;
                return string.Format("Còn {0} ngày", days);
            }
            urgencyLevel = 1;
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
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] public static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        public const int EM_SETCUEBANNER = 0x1501;

        public static void EnableDarkScrollbar(IntPtr handle)
        {
            try { SetWindowTheme(handle, "DarkMode_Explorer", null); } catch { }
        }

        public static void SetPlaceholder(TextBox tb, string text)
        {
            try { SendMessage(tb.Handle, EM_SETCUEBANNER, (IntPtr)1, text); } catch { }
        }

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
                DwmSetWindowAttribute(handle, 20, ref one, sizeof(int));
                DwmSetWindowAttribute(handle, 19, ref one, sizeof(int));
                int captionBgr = 0x00201811; // #111820 in BGR
                DwmSetWindowAttribute(handle, 35, ref captionBgr, sizeof(int));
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
        // High-contrast Obsidian Slate + Vibrant Emerald hierarchy
        public static readonly Color Bg = Color.FromArgb(11, 15, 20);          // #0B0F14
        public static readonly Color Header = Color.FromArgb(17, 24, 32);      // #111820
        public static readonly Color Card = Color.FromArgb(22, 31, 40);        // #161F28
        public static readonly Color CardHover = Color.FromArgb(30, 42, 54);   // #1E2A36
        public static readonly Color Deep = Color.FromArgb(13, 19, 26);        // #0D131A
        public static readonly Color Border = Color.FromArgb(43, 59, 76);      // #2B3B4C
        public static readonly Color BorderHi = Color.FromArgb(66, 90, 114);   // #425A72

        public static readonly Color Accent = Color.FromArgb(16, 185, 129);    // #10B981 Emerald
        public static readonly Color AccentHi = Color.FromArgb(52, 211, 153);  // #34D399 Bright Emerald
        public static readonly Color AccentBg = Color.FromArgb(16, 48, 38);    // Dark Emerald tint
        public static readonly Color AccentInk = Color.FromArgb(4, 20, 14);    // Dark crisp ink on emerald

        public static readonly Color Ink = Color.FromArgb(241, 245, 249);      // #F1F5F9
        public static readonly Color Muted = Color.FromArgb(148, 163, 184);    // #94A3B8
        public static readonly Color Dim = Color.FromArgb(100, 116, 139);      // #64748B

        // Semantic status badges
        public static readonly Color NewFg = Color.FromArgb(34, 211, 238);     // #22D3EE Cyan
        public static readonly Color NewBg = Color.FromArgb(14, 52, 66);
        public static readonly Color WarnFg = Color.FromArgb(251, 191, 36);    // #FBBF24 Amber
        public static readonly Color WarnBg = Color.FromArgb(58, 40, 10);
        public static readonly Color UrgentFg = Color.FromArgb(251, 113, 133); // #FB7185 Rose
        public static readonly Color UrgentBg = Color.FromArgb(64, 20, 32);
        public static readonly Color PermFg = Color.FromArgb(167, 139, 250);   // #A78BFA Violet
        public static readonly Color PermBg = Color.FromArgb(38, 28, 66);
        public static readonly Color TagFg = Color.FromArgb(203, 213, 225);    // #CBD5E1
        public static readonly Color TagBg = Color.FromArgb(30, 41, 59);

        public static readonly Color Danger = Color.FromArgb(248, 113, 113);   // #F87171
        public static readonly Color DangerSolid = Color.FromArgb(220, 38, 38);// #DC2626
        public static readonly Color DangerHi = Color.FromArgb(239, 68, 68);   // #EF4444
        public static readonly Color DangerBg = Color.FromArgb(44, 22, 28);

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
            if (r.Width <= 1 || r.Height <= 1)
            {
                path.AddRectangle(new Rectangle(r.X, r.Y, Math.Max(1, r.Width), Math.Max(1, r.Height)));
                return path;
            }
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

        public static void DrawPill(Graphics g, Rectangle rect, string text, Font font, Color bg, Color fg, Color border)
        {
            if (rect.Width <= 4 || rect.Height <= 4) return;
            using (GraphicsPath gp = RoundedRect(rect, rect.Height / 2))
            using (SolidBrush br = new SolidBrush(bg))
            using (Pen pen = new Pen(border, 1f))
            {
                g.FillPath(br, gp);
                g.DrawPath(pen, gp);
            }
            TextRenderer.DrawText(g, text, font, rect, fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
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
        public enum Kind { Primary, Secondary, Danger, Ghost, AccentSoft }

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
                if (StyleKind == Kind.Danger)
                {
                    fillA = Color.FromArgb(30, 20, 24);
                    fillB = fillA;
                    border = Color.FromArgb(72, 42, 48);
                    fg = Color.FromArgb(148, 96, 102);
                }
                else
                {
                    fillA = Color.FromArgb(24, 32, 40);
                    fillB = fillA;
                    border = Color.FromArgb(44, 56, 68);
                    fg = Color.FromArgb(108, 122, 138);
                }
            }
            else if (eff == Kind.Primary)
            {
                fillA = Theme.Accent;
                fillB = Theme.AccentHi;
                border = Theme.AccentHi;
                fg = Theme.AccentInk;
            }
            else if (eff == Kind.AccentSoft)
            {
                fillA = Theme.AccentBg;
                fillB = Color.FromArgb(22, 68, 52);
                border = Theme.Accent;
                fg = Theme.AccentHi;
            }
            else if (eff == Kind.Danger)
            {
                fillA = Theme.DangerSolid;
                fillB = Theme.DangerHi;
                border = Theme.Danger;
                fg = Color.White;
            }
            else if (eff == Kind.Ghost)
            {
                fillA = Color.FromArgb(0, 30, 42, 54);
                fillB = Theme.CardHover;
                border = Theme.Lerp(Color.FromArgb(0, 52, 68, 84), Theme.BorderHi, hoverT);
                fg = Theme.Lerp(Theme.Muted, Theme.Ink, hoverT);
            }
            else
            {
                fillA = Color.FromArgb(26, 36, 48);
                fillB = Color.FromArgb(36, 50, 66);
                border = Theme.Lerp(Theme.Border, Theme.AccentHi, hoverT * 0.7f);
                fg = Theme.Ink;
            }

            Color fill = Theme.Lerp(fillA, fillB, isPressed ? 0.35f : hoverT);
            using (GraphicsPath path = Theme.RoundedRect(rect, Radius))
            using (SolidBrush br = new SolidBrush(fill))
            using (Pen pen = new Pen(border, 1f))
            {
                e.Graphics.FillPath(br, path);
                e.Graphics.DrawPath(pen, path);
            }

            TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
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
                    Invalidate();
                    if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
                }
            }
        }

        private readonly SmoothButton btnMinus;
        private readonly SmoothButton btnPlus;
        private readonly Font valFont = new Font("Consolas", 9.2f, FontStyle.Bold);

        public StepperControl(int min, int max, int initial, int step, string suffix)
        {
            Minimum = min;
            Maximum = max;
            Step = step;
            Suffix = suffix;
            _val = Math.Max(min, Math.Min(max, initial));
            Height = 32;
            Width = 124;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;

            btnMinus = new SmoothButton("−", SmoothButton.Kind.Ghost, 6) { Dock = DockStyle.Left, Width = 26, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold) };
            btnPlus = new SmoothButton("+", SmoothButton.Kind.Ghost, 6) { Dock = DockStyle.Right, Width = 26, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold) };

            btnMinus.Click += (s, e) => Value -= Step;
            btnPlus.Click += (s, e) => Value += Step;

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
            // Draw single-line value cleanly centered between the two buttons (never wraps!)
            Rectangle textRect = new Rectangle(btnMinus.Width, 0, Math.Max(10, Width - btnMinus.Width - btnPlus.Width), Height);
            string display = _val.ToString() + (Suffix ?? "");
            TextRenderer.DrawText(e.Graphics, display, valFont, textRect, Theme.Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) valFont.Dispose();
            base.Dispose(disposing);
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
                    using (LinearGradientBrush gb = new LinearGradientBrush(fillRect, Theme.Accent, Theme.AccentHi, 0f))
                    {
                        e.Graphics.SetClip(tp);
                        e.Graphics.FillPath(gb, fp);
                        if (_running)
                        {
                            int sx = (int)(fillW * _shimmer);
                            Rectangle sr = new Rectangle(sx - 24, 0, 48, Height);
                            using (LinearGradientBrush sb = new LinearGradientBrush(sr, Color.FromArgb(0, 255, 255, 255), Color.FromArgb(110, 255, 255, 255), 0f))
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
            if (Width < 6 || Height < 6) return;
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
            using (Pen ring = new Pen(Theme.AccentHi, 1.8f))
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
        public const string APP_VERSION = "2.2.0";
        private const string API_URL = "https://myblogs.vhug.workers.dev/api/wwm-codes";
        private const string RELEASE_API_URL = "https://api.github.com/repos/Hugz211104/codeloader_exe/releases/latest";

        private readonly string configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");
        private readonly string cachePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "api_cache.json");
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        private AppConfig cfg = new AppConfig();
        private List<CodeEntry> apiEntries = new List<CodeEntry>();
        private DateTime? latestApiDateUtc = null;
        private HashSet<string> usedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Filter & Sort states
        private string filterMode = "all"; // all, unused, soon, used
        private int sortMode = 0; // 0=Mới nhất, 1=Sắp hết hạn, 2=Chưa dùng trước, 3=Tên A-Z
        private static readonly string[] SortLabels = new string[]
        {
            "Sắp xếp: Mới nhất",
            "Sắp xếp: Sắp hết hạn",
            "Sắp xếp: Chưa dùng",
            "Sắp xếp: A → Z"
        };

        private CancellationTokenSource runCts;
        private bool isRunning = false;
        private int activeRunPoint = -1;
        private readonly Dictionary<int, bool> prevKeys = new Dictionary<int, bool>();
        private System.Windows.Forms.Timer hotkeyTimer;
        private System.Windows.Forms.Timer pulseTimer;
        private float pulsePhase = 0f;

        // Shared fonts for owner-drawn list (avoid GDI allocations per paint)
        private readonly Font fCodeBold = new Font("Consolas", 10f, FontStyle.Bold);
        private readonly Font fCodeStrike = new Font("Consolas", 10f, FontStyle.Strikeout);
        private readonly Font fMeta = new Font("Segoe UI", 8.2f, FontStyle.Regular);
        private readonly Font fBadge = new Font("Segoe UI", 7.8f, FontStyle.Bold);
        private readonly Font fColHeader = new Font("Segoe UI", 7.8f, FontStyle.Bold);

        // Layout containers for responsive reflow
        private TableLayoutPanel mainSplit;
        private Panel pointsHost;
        private FlowLayoutPanel pointsPanel;
        private Panel listHeaderBar;
        private bool isWideListMode = false;

        // Header controls
        private SmoothButton btnPin;
        private Panel statusDot;
        private Label lblStatusPill;

        // Left column controls
        private StepperControl stPointCount;
        private StepperControl stPasteStep;
        private StepperControl stStepDelay;
        private StepperControl stPasteDelay;
        private StepperControl stCycleDelay;
        private CheckBox chkSelectAll;
        private SmoothButton btnStart;
        private SmoothButton btnStop;
        private GlowProgressBar progressBar;
        private Label lblProgress;
        private TextBox txtLog;

        // Right column controls
        private Label lblStatTotal;
        private Label lblStatUnused;
        private Label lblStatSoon;
        private Label lblStatUsed;
        private SmoothButton btnTabAll;
        private SmoothButton btnTabUnused;
        private SmoothButton btnTabSoon;
        private SmoothButton btnTabUsed;
        private SmoothButton btnSort;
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
            Resize += (s, e) => ApplyResponsiveLayout();
            Shown += async (s, e) =>
            {
                Native.EnableDarkTitleBar(Handle);
                ApplyResponsiveLayout();
                Task syncTask = SyncApiAsync(false);
                await FadeInAsync();
                await syncTask;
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
                await Task.Delay(12);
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

            // Instant startup from local API cache if available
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

        private void BuildUi()
        {
            Text = string.Format("CodeLoader WWM · v{0}", APP_VERSION);
            Size = new Size(1120, 740);
            MinimumSize = new Size(1020, 660);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Bg;
            ForeColor = Theme.Ink;
            Font = new Font("Segoe UI", 9.2f);
            TopMost = cfg.TopMost;

            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            // Header bar
            Panel header = new Panel { Dock = DockStyle.Top, Height = 70, BackColor = Theme.Header, Padding = new Padding(16, 12, 16, 12) };
            header.Paint += (s, e) =>
            {
                using (Pen p = new Pen(Theme.Border, 1))
                    e.Graphics.DrawLine(p, 0, header.Height - 1, header.Width, header.Height - 1);
            };

            AvatarBadge avatar = new AvatarBadge { Location = new Point(16, 13) };
            Label lblTitle = new Label
            {
                Text = "CodeLoader WWM",
                Font = new Font("Segoe UI Semibold", 13.5f, FontStyle.Bold),
                ForeColor = Theme.Ink,
                AutoSize = true,
                Location = new Point(70, 11)
            };
            Label lblVer = new Label
            {
                Text = string.Format("v{0} · PC", APP_VERSION),
                Font = new Font("Consolas", 8.5f, FontStyle.Bold),
                ForeColor = Theme.AccentHi,
                AutoSize = true,
                Location = new Point(256, 17)
            };
            Label lblSub = new Label
            {
                Text = "Live API Giftcode · 1–6 điểm (F1–F6) · F8 Chạy / F9 Dừng",
                Font = new Font("Segoe UI", 8.6f),
                ForeColor = Theme.Muted,
                AutoSize = true,
                Location = new Point(71, 38)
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

            RoundedPanel pillStatus = new RoundedPanel { Size = new Size(118, 34), Radius = 17, FillColor = Theme.Deep, BorderColor = Theme.Border, Margin = new Padding(0, 0, 8, 0) };
            statusDot = new Panel { Size = new Size(8, 8), Location = new Point(12, 13), BackColor = Color.Transparent };
            statusDot.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                int alpha = isRunning ? (int)(135 + 120 * Math.Sin(pulsePhase)) : 255;
                Color dotCol = isRunning ? Color.FromArgb(alpha, 52, 211, 153) : Theme.AccentHi;
                using (SolidBrush br = new SolidBrush(dotCol))
                    e.Graphics.FillEllipse(br, 0, 0, 7, 7);
            };
            lblStatusPill = new Label
            {
                Text = "Sẵn sàng",
                ForeColor = Theme.AccentHi,
                Font = new Font("Segoe UI", 8.6f, FontStyle.Bold),
                Location = new Point(26, 8),
                AutoSize = true,
                BackColor = Color.Transparent
            };
            pillStatus.Controls.Add(statusDot);
            pillStatus.Controls.Add(lblStatusPill);

            btnPin = new SmoothButton(cfg.TopMost ? "Ghim: Bật" : "Ghim: Tắt", SmoothButton.Kind.Secondary, 9)
            {
                Size = new Size(94, 34),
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

            SmoothButton btnUpdate = new SmoothButton("Cập nhật", SmoothButton.Kind.Secondary, 9) { Size = new Size(94, 34), Margin = new Padding(0) };
            btnUpdate.Click += async (s, e) => await CheckUpdateAsync(false);

            rightHeader.Controls.AddRange(new Control[] { pillStatus, btnPin, btnUpdate });
            header.Controls.AddRange(new Control[] { rightHeader, avatar, lblTitle, lblVer, lblSub });
            Controls.Add(header);

            pulseTimer = new System.Windows.Forms.Timer { Interval = 50 };
            pulseTimer.Tick += (s, e) => { pulsePhase += 0.25f; statusDot.Invalidate(); };

            // Main 2-column responsive body
            mainSplit = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Padding = new Padding(14, 12, 14, 14),
                BackColor = Theme.Bg
            };
            mainSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 510f));
            mainSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            mainSplit.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            Controls.Add(mainSplit);
            mainSplit.BringToFront();

            mainSplit.Controls.Add(BuildLeftColumn(), 0, 0);
            mainSplit.Controls.Add(BuildRightColumn(), 1, 0);

            RebuildPointCards();
            RefreshCodeList();
        }

        private Panel BuildLeftColumn()
        {
            Panel col = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 0, 12, 0), BackColor = Theme.Bg };

            // 1. Config Card (responsive grid so steppers NEVER wrap or clip!)
            RoundedPanel cfgCard = new RoundedPanel { Dock = DockStyle.Top, Height = 166, Padding = new Padding(14, 10, 14, 10) };

            Label lblSec1 = new Label
            {
                Text = "CẤU HÌNH ĐIỂM CHẠM & TỐC ĐỘ",
                UseMnemonic = false,
                Dock = DockStyle.Top,
                Height = 20,
                Font = new Font("Segoe UI", 8f, FontStyle.Bold),
                ForeColor = Theme.AccentHi,
                BackColor = Color.Transparent
            };

            // Row 1: PointCount & PasteStep
            TableLayoutPanel row1 = new TableLayoutPanel { Dock = DockStyle.Top, Height = 40, ColumnCount = 4, RowCount = 1, BackColor = Color.Transparent, Padding = new Padding(0, 4, 0, 0) };
            row1.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row1.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48f));
            row1.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row1.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52f));
            row1.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            Label lPts = new Label { Text = "Số điểm (1–6)", ForeColor = Theme.Ink, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 7, 8, 0), BackColor = Color.Transparent };
            stPointCount = new StepperControl(1, 6, cfg.PointCount, 1, "") { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 12, 2) };
            stPointCount.ValueChanged += (s, e) =>
            {
                cfg.PointCount = stPointCount.Value;
                stPasteStep.Maximum = cfg.PointCount;
                if (cfg.PasteStep > cfg.PointCount) { cfg.PasteStep = cfg.PointCount; stPasteStep.Value = cfg.PasteStep; }
                RebuildPointCards();
                SaveConfig();
            };

            Label lPaste = new Label { Text = "Điểm dán Ctrl+V", ForeColor = Theme.Ink, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 7, 8, 0), BackColor = Color.Transparent };
            stPasteStep = new StepperControl(0, cfg.PointCount, cfg.PasteStep, 1, "") { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 2) };
            stPasteStep.ValueChanged += (s, e) => { cfg.PasteStep = stPasteStep.Value; RebuildPointCards(); SaveConfig(); };

            row1.Controls.Add(lPts, 0, 0);
            row1.Controls.Add(stPointCount, 1, 0);
            row1.Controls.Add(lPaste, 2, 0);
            row1.Controls.Add(stPasteStep, 3, 0);

            // Row 2: 3 Delay steppers in equal spacious columns (label stacked above or compact inline -> 3 equal columns with label on top is crisp & zero-wrap!)
            TableLayoutPanel row2 = new TableLayoutPanel { Dock = DockStyle.Top, Height = 56, ColumnCount = 3, RowCount = 2, BackColor = Color.Transparent, Padding = new Padding(0, 4, 0, 0) };
            row2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
            row2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
            row2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34f));
            row2.RowStyles.Add(new RowStyle(SizeType.Absolute, 18f));
            row2.RowStyles.Add(new RowStyle(SizeType.Absolute, 34f));

            Label lD1 = new Label { Text = "Trễ giữa điểm", ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8f), AutoSize = true, BackColor = Color.Transparent };
            Label lD2 = new Label { Text = "Chờ sau dán", ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8f), AutoSize = true, BackColor = Color.Transparent };
            Label lD3 = new Label { Text = "Nghỉ mỗi mã", ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8f), AutoSize = true, BackColor = Color.Transparent };

            stStepDelay = new StepperControl(100, 5000, cfg.DelayBetweenPoints, 50, "ms") { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 8, 0) };
            stStepDelay.ValueChanged += (s, e) => { cfg.DelayBetweenPoints = stStepDelay.Value; SaveConfig(); };

            stPasteDelay = new StepperControl(100, 3000, cfg.DelayAfterPaste, 50, "ms") { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 8, 0) };
            stPasteDelay.ValueChanged += (s, e) => { cfg.DelayAfterPaste = stPasteDelay.Value; SaveConfig(); };

            stCycleDelay = new StepperControl(300, 10000, cfg.DelayCycle, 100, "ms") { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 0) };
            stCycleDelay.ValueChanged += (s, e) => { cfg.DelayCycle = stCycleDelay.Value; SaveConfig(); };

            row2.Controls.Add(lD1, 0, 0);
            row2.Controls.Add(lD2, 1, 0);
            row2.Controls.Add(lD3, 2, 0);
            row2.Controls.Add(stStepDelay, 0, 1);
            row2.Controls.Add(stPasteDelay, 1, 1);
            row2.Controls.Add(stCycleDelay, 2, 1);

            chkSelectAll = new CheckBox
            {
                Text = "Tự Ctrl+A xóa ô trước khi dán · Rê chuột trong game bấm F1–F6 lưu nhanh",
                Checked = cfg.SelectAllBeforePaste,
                ForeColor = Theme.Muted,
                Font = new Font("Segoe UI", 8.3f),
                Dock = DockStyle.Top,
                Height = 26,
                Padding = new Padding(0, 6, 0, 0),
                BackColor = Color.Transparent
            };
            chkSelectAll.CheckedChanged += (s, e) => { cfg.SelectAllBeforePaste = chkSelectAll.Checked; SaveConfig(); };

            cfgCard.Controls.Add(chkSelectAll);
            cfgCard.Controls.Add(row2);
            cfgCard.Controls.Add(row1);
            cfgCard.Controls.Add(lblSec1);

            // 2. Point Cards Host (Dock.Top with smart auto-height so NO huge empty gap on maximize!)
            pointsHost = new Panel { Dock = DockStyle.Top, Height = 200, BackColor = Theme.Bg, Padding = new Padding(0, 10, 0, 4) };
            pointsPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                BackColor = Theme.Bg
            };
            pointsPanel.HandleCreated += (s, e) => Native.EnableDarkScrollbar(pointsPanel.Handle);
            pointsPanel.SizeChanged += (s, e) => ResizePointCards();
            pointsHost.Controls.Add(pointsPanel);

            // 3. Action Buttons & Progress (Dock.Top right below Point Cards — always tight & connected!)
            Panel actionBlock = new Panel { Dock = DockStyle.Top, Height = 92, BackColor = Theme.Bg, Padding = new Padding(0, 6, 0, 6) };

            TableLayoutPanel btnRow = new TableLayoutPanel { Dock = DockStyle.Top, Height = 46, ColumnCount = 2, RowCount = 1, BackColor = Color.Transparent };
            btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60f));
            btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40f));
            btnRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            btnStart = new SmoothButton("▶  BẮT ĐẦU AUTO (F8)", SmoothButton.Kind.Primary, 10)
            {
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                Margin = new Padding(0, 0, 8, 0)
            };
            btnStart.Click += (s, e) => StartAuto();

            btnStop = new SmoothButton("⏹  DỪNG NGAY (F9)", SmoothButton.Kind.Danger, 10)
            {
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Enabled = false,
                Margin = new Padding(0)
            };
            btnStop.Click += (s, e) => StopAuto();

            btnRow.Controls.Add(btnStart, 0, 0);
            btnRow.Controls.Add(btnStop, 1, 0);

            lblProgress = new Label
            {
                Text = "Sẵn sàng · 0%",
                Dock = DockStyle.Top,
                Height = 22,
                ForeColor = Theme.AccentHi,
                Font = new Font("Consolas", 9f, FontStyle.Bold),
                TextAlign = ContentAlignment.BottomLeft
            };

            progressBar = new GlowProgressBar { Dock = DockStyle.Top, Height = 10 };
            Panel pgSpacer = new Panel { Dock = DockStyle.Top, Height = 4, BackColor = Theme.Bg };

            actionBlock.Controls.Add(progressBar);
            actionBlock.Controls.Add(pgSpacer);
            actionBlock.Controls.Add(lblProgress);
            actionBlock.Controls.Add(btnRow);

            // 4. Activity Log (Dock.Fill -> cleanly uses remaining height when maximized!)
            RoundedPanel logCard = new RoundedPanel { Dock = DockStyle.Fill, FillColor = Theme.Card, BorderColor = Theme.Border, Radius = 12, Padding = new Padding(10, 8, 10, 10) };
            Label lblLogCap = new Label
            {
                Text = "NHẬT KÝ HOẠT ĐỘNG",
                Dock = DockStyle.Top,
                Height = 20,
                ForeColor = Theme.Muted,
                Font = new Font("Segoe UI", 7.8f, FontStyle.Bold),
                BackColor = Color.Transparent
            };
            RoundedPanel logWrap = new RoundedPanel { Dock = DockStyle.Fill, FillColor = Theme.Deep, BorderColor = Theme.Border, Radius = 8, Padding = new Padding(8, 6, 8, 6) };
            txtLog = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Theme.Deep,
                ForeColor = Theme.Ink,
                BorderStyle = BorderStyle.None,
                Font = new Font("Consolas", 8.6f)
            };
            txtLog.HandleCreated += (s, e) => Native.EnableDarkScrollbar(txtLog.Handle);
            logWrap.Controls.Add(txtLog);
            logCard.Controls.Add(logWrap);
            logCard.Controls.Add(lblLogCap);

            // Docking order: Fill first, then Tops in reverse visual order
            col.Controls.Add(logCard);
            col.Controls.Add(actionBlock);
            col.Controls.Add(pointsHost);
            col.Controls.Add(cfgCard);
            return col;
        }

        private Panel BuildRightColumn()
        {
            RoundedPanel card = new RoundedPanel { Dock = DockStyle.Fill, Padding = new Padding(14) };

            // 1. 4 KPI Stat Boxes (CÒN HẠN / CHƯA DÙNG / SẮP HẾT HẠN / ĐÃ DÙNG)
            TableLayoutPanel kpiRow = new TableLayoutPanel { Dock = DockStyle.Top, Height = 58, ColumnCount = 4, RowCount = 1, BackColor = Color.Transparent };
            for (int c = 0; c < 4; c++) kpiRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            kpiRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            lblStatTotal = BuildKpiBox(kpiRow, 0, "CÒN HẠN", Theme.Ink, Theme.Border);
            lblStatUnused = BuildKpiBox(kpiRow, 1, "CHƯA DÙNG", Theme.AccentHi, Theme.Accent);
            lblStatSoon = BuildKpiBox(kpiRow, 2, "SẮP HẾT HẠN", Theme.WarnFg, Color.FromArgb(140, 245, 158, 11));
            lblStatUsed = BuildKpiBox(kpiRow, 3, "ĐÃ DÙNG", Theme.Muted, Theme.Border);

            // 2. Action Toolbar (responsive equal-proportional row, never clips)
            TableLayoutPanel actionBar = new TableLayoutPanel { Dock = DockStyle.Top, Height = 44, ColumnCount = 4, RowCount = 1, BackColor = Color.Transparent, Padding = new Padding(0, 10, 0, 0) };
            actionBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32f));
            actionBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 23f));
            actionBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24f));
            actionBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 21f));
            actionBar.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            SmoothButton btnSync = new SmoothButton("↻ Đồng bộ API", SmoothButton.Kind.Primary, 8) { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 6, 0) };
            btnSync.Click += async (s, e) => await SyncApiAsync(true);

            SmoothButton btnImport = new SmoothButton("Nạp .txt", SmoothButton.Kind.Secondary, 8) { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 6, 0) };
            btnImport.Click += (s, e) => ImportTxt();

            SmoothButton btnAddManual = new SmoothButton("+ Dán tay", SmoothButton.Kind.Secondary, 8) { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 6, 0) };
            btnAddManual.Click += (s, e) => PromptManualCodes();

            SmoothButton btnReset = new SmoothButton("Đặt lại", SmoothButton.Kind.Secondary, 8) { Dock = DockStyle.Fill, Margin = new Padding(0) };
            btnReset.Click += (s, e) =>
            {
                usedSet.Clear();
                SaveConfig();
                RefreshCodeList();
                Log("Đã đặt lại toàn bộ code về Chưa dùng.");
            };
            actionBar.Controls.Add(btnSync, 0, 0);
            actionBar.Controls.Add(btnImport, 1, 0);
            actionBar.Controls.Add(btnAddManual, 2, 0);
            actionBar.Controls.Add(btnReset, 3, 0);

            // 3. 4 Filter Tabs (Tất cả / Chưa dùng / Sắp hết hạn / Đã dùng)
            TableLayoutPanel tabRow = new TableLayoutPanel { Dock = DockStyle.Top, Height = 38, ColumnCount = 4, RowCount = 1, Padding = new Padding(0, 6, 0, 4), BackColor = Color.Transparent };
            tabRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 22f));
            tabRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 26f));
            tabRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 29f));
            tabRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 23f));
            tabRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            btnTabAll = new SmoothButton("Tất cả", SmoothButton.Kind.Secondary, 8) { Dock = DockStyle.Fill, Active = true, Margin = new Padding(0, 0, 5, 0) };
            btnTabUnused = new SmoothButton("Chưa dùng", SmoothButton.Kind.Secondary, 8) { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 5, 0) };
            btnTabSoon = new SmoothButton("Sắp hết hạn", SmoothButton.Kind.Secondary, 8) { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 5, 0) };
            btnTabUsed = new SmoothButton("Đã dùng", SmoothButton.Kind.Secondary, 8) { Dock = DockStyle.Fill, Margin = new Padding(0) };

            btnTabAll.Click += (s, e) => { filterMode = "all"; RefreshCodeList(); };
            btnTabUnused.Click += (s, e) => { filterMode = "unused"; RefreshCodeList(); };
            btnTabSoon.Click += (s, e) => { filterMode = "soon"; RefreshCodeList(); };
            btnTabUsed.Click += (s, e) => { filterMode = "used"; RefreshCodeList(); };

            tabRow.Controls.Add(btnTabAll, 0, 0);
            tabRow.Controls.Add(btnTabUnused, 1, 0);
            tabRow.Controls.Add(btnTabSoon, 2, 0);
            tabRow.Controls.Add(btnTabUsed, 3, 0);

            // 4. Search + Sort row (explicit RowStyle Percent 100% fixes clipping!)
            TableLayoutPanel searchSortRow = new TableLayoutPanel { Dock = DockStyle.Top, Height = 42, ColumnCount = 2, RowCount = 1, Padding = new Padding(0, 4, 0, 4), BackColor = Color.Transparent };
            searchSortRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            searchSortRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 174f));
            searchSortRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            RoundedPanel searchWrap = new RoundedPanel { Dock = DockStyle.Fill, Height = 32, FillColor = Theme.Deep, BorderColor = Theme.Border, Radius = 8, Padding = new Padding(10, 7, 10, 4), Margin = new Padding(0, 0, 8, 0) };
            txtSearch = new TextBox
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Deep,
                ForeColor = Theme.Ink,
                BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI", 9.3f)
            };
            Label lblSearchPh = new Label
            {
                Text = "Tìm mã code hoặc nguồn (hutuo, dài hạn)...",
                ForeColor = Theme.Dim,
                BackColor = Theme.Deep,
                Font = new Font("Segoe UI", 9f),
                AutoSize = true,
                Location = new Point(10, 8),
                Cursor = Cursors.IBeam
            };
            lblSearchPh.Click += (s, e) => txtSearch.Focus();
            txtSearch.Enter += (s, e) => { searchWrap.BorderColor = Theme.AccentHi; searchWrap.Invalidate(); };
            txtSearch.Leave += (s, e) => { searchWrap.BorderColor = Theme.Border; searchWrap.Invalidate(); };
            txtSearch.TextChanged += (s, e) => { lblSearchPh.Visible = txtSearch.Text.Length == 0; RefreshCodeList(); };
            searchWrap.Controls.Add(lblSearchPh);
            searchWrap.Controls.Add(txtSearch);
            lblSearchPh.BringToFront();

            btnSort = new SmoothButton(SortLabels[sortMode], SmoothButton.Kind.AccentSoft, 8)
            {
                Dock = DockStyle.Fill,
                Height = 32,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                Margin = new Padding(0)
            };
            btnSort.Click += (s, e) =>
            {
                sortMode = (sortMode + 1) % SortLabels.Length;
                btnSort.Text = SortLabels[sortMode];
                RefreshCodeList();
            };

            searchSortRow.Controls.Add(searchWrap, 0, 0);
            searchSortRow.Controls.Add(btnSort, 1, 0);

            Label lblHint = new Label
            {
                Text = "Nhấp đúp dòng để Copy nhanh · bấm nút Sắp xếp để đổi thứ tự hiển thị & chạy Auto:",
                UseMnemonic = false,
                Dock = DockStyle.Top,
                Height = 19,
                ForeColor = Theme.Muted,
                Font = new Font("Segoe UI", 8f),
                BackColor = Color.Transparent
            };

            // 5. Responsive Code List with adaptive Column Header Bar
            RoundedPanel listWrap = new RoundedPanel { Dock = DockStyle.Fill, FillColor = Theme.Deep, BorderColor = Theme.Border, Radius = 10, Padding = new Padding(4, 4, 4, 4) };

            listHeaderBar = new Panel { Dock = DockStyle.Top, Height = 26, BackColor = Color.FromArgb(18, 26, 35), Visible = false };
            listHeaderBar.Paint += PaintListHeader;

            lstCodes = new ListBox
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Deep,
                ForeColor = Theme.Ink,
                BorderStyle = BorderStyle.None,
                Font = fCodeBold,
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = 54,
                IntegralHeight = false
            };
            lstCodes.HandleCreated += (s, e) => Native.EnableDarkScrollbar(lstCodes.Handle);
            lstCodes.DrawItem += DrawCodeItem;
            lstCodes.DoubleClick += (s, e) => CopySelectedCode();
            lstCodes.SizeChanged += (s, e) => UpdateListResponsiveMode();

            listWrap.Controls.Add(lstCodes);
            listWrap.Controls.Add(listHeaderBar);

            // 6. Bottom action bar (TableLayoutPanel with RowStyle Percent 100% -> NEVER clips!)
            TableLayoutPanel listFoot = new TableLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 48,
                ColumnCount = 3,
                RowCount = 1,
                BackColor = Color.Transparent,
                Padding = new Padding(0, 10, 0, 2)
            };
            listFoot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35f));
            listFoot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 41f));
            listFoot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24f));
            listFoot.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            SmoothButton btnCopySel = new SmoothButton("Copy mã chọn", SmoothButton.Kind.Primary, 8) { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 6, 0) };
            btnCopySel.Click += (s, e) => CopySelectedCode();

            SmoothButton btnToggleSel = new SmoothButton("Đánh dấu / Bỏ dấu", SmoothButton.Kind.Secondary, 8) { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 6, 0) };
            btnToggleSel.Click += (s, e) => ToggleSelectedCode();

            SmoothButton btnExport = new SmoothButton("Lưu .txt", SmoothButton.Kind.Secondary, 8) { Dock = DockStyle.Fill, Margin = new Padding(0) };
            btnExport.Click += (s, e) => ExportTxt();

            listFoot.Controls.Add(btnCopySel, 0, 0);
            listFoot.Controls.Add(btnToggleSel, 1, 0);
            listFoot.Controls.Add(btnExport, 2, 0);

            Panel sp = new Panel { Dock = DockStyle.Top, Height = 5, BackColor = Color.Transparent };

            // Exact WinForms docking order: Fill first, then Bottom, then Tops in reverse visual order
            card.Controls.Add(listWrap);
            card.Controls.Add(sp);
            card.Controls.Add(searchSortRow);
            card.Controls.Add(lblHint);
            card.Controls.Add(tabRow);
            card.Controls.Add(actionBar);
            card.Controls.Add(kpiRow);
            card.Controls.Add(listFoot);
            return card;
        }

        private Label BuildKpiBox(TableLayoutPanel parent, int col, string caption, Color valColor, Color borderCol)
        {
            RoundedPanel box = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                FillColor = Theme.Deep,
                BorderColor = borderCol,
                Radius = 10,
                Margin = new Padding(col == 0 ? 0 : 4, 0, col == 3 ? 0 : 4, 0)
            };
            Label lblNum = new Label
            {
                Text = "0",
                Dock = DockStyle.Top,
                Height = 32,
                TextAlign = ContentAlignment.BottomCenter,
                ForeColor = valColor,
                Font = new Font("Consolas", 14f, FontStyle.Bold),
                BackColor = Color.Transparent
            };
            Label lblCap = new Label
            {
                Text = caption,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.TopCenter,
                ForeColor = Theme.Muted,
                Font = new Font("Segoe UI", 7.3f, FontStyle.Bold),
                BackColor = Color.Transparent
            };
            box.Controls.Add(lblCap);
            box.Controls.Add(lblNum);
            parent.Controls.Add(box, col, 0);
            return lblNum;
        }

        private void ApplyResponsiveLayout()
        {
            if (mainSplit == null || ClientSize.Width < 400) return;

            // Keep left panel crisp & compact (490..540px), give ALL extra maximized width to the rich right-hand code table!
            int targetLeft = Math.Max(495, Math.Min(550, (int)(ClientSize.Width * 0.44)));
            mainSplit.ColumnStyles[0].SizeType = SizeType.Absolute;
            mainSplit.ColumnStyles[0].Width = targetLeft;

            UpdatePointsHostHeight();
            ResizePointCards();
            UpdateListResponsiveMode();
        }

        private void UpdatePointsHostHeight()
        {
            if (pointsHost == null) return;
            // Each point row = 48px + 7px margin = 55px; top+bottom padding = 14px + small breathing room
            int needed = cfg.PointCount * 56 + 18;
            int maxAllowed = Math.Max(248, ClientSize.Height - 386);
            pointsHost.Height = Math.Min(needed, maxAllowed);
        }

        private void ResizePointCards()
        {
            if (pointsPanel == null) return;
            pointsPanel.HorizontalScroll.Maximum = 0;
            pointsPanel.HorizontalScroll.Visible = false;
            int needsVScroll = (cfg.PointCount * 55) > pointsPanel.ClientSize.Height ? 20 : 4;
            int w = Math.Max(360, pointsPanel.ClientSize.Width - needsVScroll - 4);
            foreach (Control c in pointsPanel.Controls)
                c.Width = w;
        }

        private void UpdateListResponsiveMode()
        {
            if (lstCodes == null || listHeaderBar == null) return;
            bool wide = lstCodes.ClientSize.Width >= 560;
            if (wide != isWideListMode)
            {
                isWideListMode = wide;
                listHeaderBar.Visible = wide;
                lstCodes.ItemHeight = wide ? 40 : 54;
            }
            if (wide) listHeaderBar.Invalidate();
            lstCodes.Invalidate();
        }

        private void PaintListHeader(object sender, PaintEventArgs e)
        {
            int w = listHeaderBar.ClientSize.Width - 18; // account for scrollbar width
            if (w < 300) return;
            int cCode = (int)(w * 0.29);
            int cSrc = (int)(w * 0.22);
            int cAdded = (int)(w * 0.13);
            int cExp = (int)(w * 0.20);
            int cStatus = w - cCode - cSrc - cAdded - cExp;

            int x = 10;
            TextRenderer.DrawText(e.Graphics, "MÃ GIFTCODE", fColHeader, new Rectangle(x, 0, cCode, 26), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            x += cCode;
            TextRenderer.DrawText(e.Graphics, "PHÂN LOẠI / NGUỒN", fColHeader, new Rectangle(x, 0, cSrc, 26), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            x += cSrc;
            TextRenderer.DrawText(e.Graphics, "NGÀY THÊM", fColHeader, new Rectangle(x, 0, cAdded, 26), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            x += cAdded;
            TextRenderer.DrawText(e.Graphics, "THỜI HẠN", fColHeader, new Rectangle(x, 0, cExp, 26), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            x += cExp;
            TextRenderer.DrawText(e.Graphics, "TRẠNG THÁI", fColHeader, new Rectangle(x, 0, Math.Max(40, cStatus - 6), 26), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Right);

            using (Pen sep = new Pen(Theme.Border, 1f))
                e.Graphics.DrawLine(sep, 0, 25, listHeaderBar.Width, 25);
        }

        private void RebuildPointCards()
        {
            pointsPanel.SuspendLayout();
            pointsPanel.Controls.Clear();

            UpdatePointsHostHeight();
            int cardW = Math.Max(420, pointsPanel.ClientSize.Width - 6);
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
                    FillColor = isActive ? Theme.CardHover : (isPaste ? Color.FromArgb(20, 36, 40) : Theme.Card),
                    BorderColor = isActive ? badgeCol : (isPaste ? Theme.Accent : Theme.Border),
                    Margin = new Padding(0, 0, 0, 7)
                };

                Panel badge = new Panel { Size = new Size(28, 28), Location = new Point(10, 10), BackColor = Color.Transparent };
                badge.Paint += (s, e) =>
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    using (SolidBrush br = new SolidBrush(badgeCol))
                        e.Graphics.FillEllipse(br, 1, 1, 25, 25);
                    string txt = isPaste ? string.Format("{0}*", stepNum) : stepNum.ToString();
                    TextRenderer.DrawText(e.Graphics, txt, fBadge, new Rectangle(0, 0, 28, 28), Theme.Bg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                };

                Label lblName = new Label
                {
                    Text = isPaste ? string.Format("Điểm {0} · Tự dán Ctrl+V (F{0})", stepNum) : string.Format("Điểm {0} · Click (F{0})", stepNum),
                    ForeColor = isPaste ? Theme.AccentHi : Theme.Ink,
                    Font = new Font("Segoe UI", 9.1f, isPaste ? FontStyle.Bold : FontStyle.Regular),
                    Location = new Point(46, 14),
                    AutoSize = true,
                    BackColor = Color.Transparent
                };

                Label lblCoord = new Label
                {
                    Text = pt.Set ? string.Format("({0}, {1})", pt.X, pt.Y) : "Chưa đặt",
                    ForeColor = pt.Set ? Theme.AccentHi : Theme.Muted,
                    Font = new Font("Consolas", 9.1f, pt.Set ? FontStyle.Bold : FontStyle.Regular),
                    Location = new Point(256, 15),
                    AutoSize = true,
                    BackColor = Color.Transparent
                };

                SmoothButton btnPick = new SmoothButton("Lấy (3s)", SmoothButton.Kind.Secondary, 8)
                {
                    Size = new Size(84, 30),
                    Anchor = AnchorStyles.Top | AnchorStyles.Right,
                    Location = new Point(row.Width - 94, 9)
                };
                btnPick.Click += async (s, e) => await CaptureWithCountdownAsync(idx, btnPick);

                row.Controls.AddRange(new Control[] { badge, lblName, lblCoord, btnPick });
                pointsPanel.Controls.Add(row);
            }
            pointsPanel.ResumeLayout();
            ResizePointCards();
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

        private List<CodeEntry> GetAllEntriesCombined()
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<CodeEntry> list = new List<CodeEntry>();

            foreach (string c in cfg.ManualCodes)
            {
                string t = (c ?? "").Trim();
                if (t.Length > 0 && seen.Add(t))
                {
                    list.Add(new CodeEntry { Code = t, IsManual = true });
                }
            }
            foreach (CodeEntry e in apiEntries)
            {
                string t = (e.Code ?? "").Trim();
                if (t.Length > 0 && seen.Add(t))
                {
                    list.Add(e);
                }
            }
            return list;
        }

        private List<CodeEntry> SortEntries(List<CodeEntry> input, DateTime nowUtc)
        {
            if (sortMode == 0)
            {
                // Mới nhất: Manual first, then AddedAtUtc descending
                return input
                    .OrderByDescending(e => e.IsManual ? 1 : 0)
                    .ThenByDescending(e => e.AddedAtUtc ?? DateTime.MinValue)
                    .ThenBy(e => e.Code, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            if (sortMode == 1)
            {
                // Sắp hết hạn: expiring soonest first, permanent last
                return input
                    .OrderBy(e => e.ExpiresAtUtc.HasValue ? (e.IsExpired(nowUtc) ? 2 : 0) : 1)
                    .ThenBy(e => e.ExpiresAtUtc ?? DateTime.MaxValue)
                    .ThenByDescending(e => e.AddedAtUtc ?? DateTime.MinValue)
                    .ToList();
            }
            if (sortMode == 2)
            {
                // Chưa dùng trước
                return input
                    .OrderBy(e => usedSet.Contains(e.Code) ? 1 : 0)
                    .ThenByDescending(e => e.AddedAtUtc ?? DateTime.MinValue)
                    .ToList();
            }
            // A -> Z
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

            btnTabAll.Active = filterMode == "all"; btnTabAll.Invalidate();
            btnTabUnused.Active = filterMode == "unused"; btnTabUnused.Invalidate();
            btnTabSoon.Active = filterMode == "soon"; btnTabSoon.Invalidate();
            btnTabUsed.Active = filterMode == "used"; btnTabUsed.Invalidate();

            string q = (txtSearch != null ? txtSearch.Text : "").Trim().ToLowerInvariant();
            List<CodeEntry> filtered = all.Where(e =>
            {
                bool isUsed = usedSet.Contains(e.Code);
                if (filterMode == "unused" && isUsed) return false;
                if (filterMode == "used" && !isUsed) return false;
                if (filterMode == "soon" && (!e.IsExpiringSoon(nowUtc) || isUsed)) return false;
                if (q.Length > 0)
                {
                    bool hitCode = e.Code.ToLowerInvariant().Contains(q);
                    bool hitSrc = e.FormatSource().ToLowerInvariant().Contains(q);
                    if (!hitCode && !hitSrc) return false;
                }
                return true;
            }).ToList();

            List<CodeEntry> sorted = SortEntries(filtered, nowUtc);

            string selectedCode = null;
            CodeEntry prevSel = lstCodes.SelectedItem as CodeEntry;
            if (prevSel != null) selectedCode = prevSel.Code;

            lstCodes.BeginUpdate();
            lstCodes.Items.Clear();
            int restoreIdx = -1;
            for (int i = 0; i < sorted.Count; i++)
            {
                lstCodes.Items.Add(sorted[i]);
                if (selectedCode != null && string.Equals(sorted[i].Code, selectedCode, StringComparison.OrdinalIgnoreCase))
                    restoreIdx = i;
            }
            if (restoreIdx >= 0) lstCodes.SelectedIndex = restoreIdx;
            lstCodes.EndUpdate();
        }

        private void DrawCodeItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= lstCodes.Items.Count) return;
            CodeEntry entry = lstCodes.Items[e.Index] as CodeEntry;
            if (entry == null) return;

            DateTime nowUtc = DateTime.UtcNow;
            bool isUsed = usedSet.Contains(entry.Code);
            bool selected = (e.State & DrawItemState.Selected) != 0;
            bool isNew = !isUsed && entry.IsNew(nowUtc, latestApiDateUtc);

            int urgency;
            string expText = entry.FormatExpiry(nowUtc, out urgency);
            Color expBg, expFg, expBorder;
            if (urgency == 3) { expBg = Theme.UrgentBg; expFg = Theme.UrgentFg; expBorder = Theme.UrgentFg; }
            else if (urgency == 2) { expBg = Theme.WarnBg; expFg = Theme.WarnFg; expBorder = Color.FromArgb(160, 251, 191, 36); }
            else if (urgency == 0) { expBg = Theme.PermBg; expFg = Theme.PermFg; expBorder = Color.FromArgb(130, 167, 139, 250); }
            else if (urgency == 4) { expBg = Theme.TagBg; expFg = Theme.Dim; expBorder = Theme.Border; }
            else { expBg = Theme.AccentBg; expFg = Theme.AccentHi; expBorder = Theme.Accent; }

            if (isUsed)
            {
                expBg = Color.FromArgb(20, 28, 36);
                expFg = Theme.Dim;
                expBorder = Theme.Border;
            }

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush clear = new SolidBrush(Theme.Deep))
                e.Graphics.FillRectangle(clear, e.Bounds);

            Rectangle r = new Rectangle(e.Bounds.X + 2, e.Bounds.Y + 2, e.Bounds.Width - 4, e.Bounds.Height - 4);
            Color rowBg = selected
                ? Color.FromArgb(20, 56, 48)
                : (e.Index % 2 == 0 ? Color.FromArgb(17, 24, 32) : Color.FromArgb(21, 29, 39));

            using (GraphicsPath gp = Theme.RoundedRect(r, 7))
            using (SolidBrush bg = new SolidBrush(rowBg))
            {
                e.Graphics.FillPath(bg, gp);
                if (selected)
                {
                    using (Pen selPen = new Pen(Theme.AccentHi, 1.2f))
                        e.Graphics.DrawPath(selPen, gp);
                }
                else if (urgency >= 2 && !isUsed)
                {
                    // Subtle left accent stripe for expiring-soon items
                    using (SolidBrush stripe = new SolidBrush(urgency == 3 ? Theme.UrgentFg : Theme.WarnFg))
                        e.Graphics.FillRectangle(stripe, r.Left + 1, r.Top + 6, 3, r.Height - 12);
                }
            }

            string srcText = entry.FormatSource();
            string addedStr = entry.AddedAtUtc.HasValue ? entry.AddedAtUtc.Value.ToLocalTime().ToString("dd/MM/yy") : "—";
            string statusText = isUsed ? "✓ Đã dùng" : "• Chưa dùng";

            if (isWideListMode)
            {
                // Full 5-column responsive table layout (fills wide/maximized window cleanly!)
                int w = r.Width - 12;
                int cCode = (int)(w * 0.29);
                int cSrc = (int)(w * 0.22);
                int cAdded = (int)(w * 0.13);
                int cExp = (int)(w * 0.20);
                int cStatus = w - cCode - cSrc - cAdded - cExp;

                int x = r.Left + 10;
                // Col 1: Code
                TextRenderer.DrawText(e.Graphics, entry.Code, isUsed ? fCodeStrike : fCodeBold, new Rectangle(x, r.Top, cCode - 6, r.Height), isUsed ? Theme.Dim : Theme.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                x += cCode;

                // Col 2: NEW badge + Source pill
                int badgeX = x;
                if (isNew)
                {
                    Theme.DrawPill(e.Graphics, new Rectangle(badgeX, r.Top + (r.Height - 20) / 2, 42, 20), "MỚI", fBadge, Theme.NewBg, Theme.NewFg, Theme.NewFg);
                    badgeX += 48;
                }
                int srcW = Math.Max(40, Math.Min(110, x + cSrc - badgeX - 6));
                Theme.DrawPill(e.Graphics, new Rectangle(badgeX, r.Top + (r.Height - 20) / 2, srcW, 20), srcText, fBadge, Theme.TagBg, isUsed ? Theme.Dim : Theme.TagFg, Theme.Border);
                x += cSrc;

                // Col 3: Added Date
                TextRenderer.DrawText(e.Graphics, addedStr, fMeta, new Rectangle(x, r.Top, cAdded - 4, r.Height), isUsed ? Theme.Dim : Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine);
                x += cAdded;

                // Col 4: Expiry Pill
                int expW = Math.Min(108, Math.Max(74, cExp - 8));
                Theme.DrawPill(e.Graphics, new Rectangle(x, r.Top + (r.Height - 22) / 2, expW, 22), expText, fBadge, expBg, expFg, expBorder);
                x += cExp;

                // Col 5: Status Pill right-aligned
                int stW = Math.Min(92, Math.Max(72, cStatus - 4));
                Rectangle stRect = new Rectangle(r.Right - stW - 8, r.Top + (r.Height - 22) / 2, stW, 22);
                Theme.DrawPill(e.Graphics, stRect, statusText, fBadge, isUsed ? Theme.TagBg : Theme.AccentBg, isUsed ? Theme.Dim : Theme.AccentHi, isUsed ? Theme.Border : Theme.Accent);
            }
            else
            {
                // Compact 2-line rich card layout for normal window widths
                int topY = r.Top + 4;
                int botY = r.Top + 26;

                // Top-Right: Status badge + Expiry badge
                int stW = 82;
                int expW = 84;
                Rectangle stRect = new Rectangle(r.Right - stW - 8, topY + 1, stW, 20);
                Rectangle expRect = new Rectangle(stRect.Left - expW - 6, topY + 1, expW, 20);

                Theme.DrawPill(e.Graphics, stRect, statusText, fBadge, isUsed ? Theme.TagBg : Theme.AccentBg, isUsed ? Theme.Dim : Theme.AccentHi, isUsed ? Theme.Border : Theme.Accent);
                Theme.DrawPill(e.Graphics, expRect, expText, fBadge, expBg, expFg, expBorder);

                // Top-Left: Code + optional MỚI badge
                int leftX = r.Left + 10;
                int availLeft = Math.Max(60, expRect.Left - leftX - 6);
                if (isNew && availLeft > 120)
                {
                    Size codeSz = TextRenderer.MeasureText(e.Graphics, entry.Code, fCodeBold);
                    int drawW = Math.Min(codeSz.Width, availLeft - 46);
                    TextRenderer.DrawText(e.Graphics, entry.Code, fCodeBold, new Rectangle(leftX, topY, drawW, 22), Theme.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                    Theme.DrawPill(e.Graphics, new Rectangle(leftX + drawW + 4, topY + 2, 38, 18), "MỚI", fBadge, Theme.NewBg, Theme.NewFg, Theme.NewFg);
                }
                else
                {
                    TextRenderer.DrawText(e.Graphics, entry.Code, isUsed ? fCodeStrike : fCodeBold, new Rectangle(leftX, topY, availLeft, 22), isUsed ? Theme.Dim : Theme.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                }

                // Bottom line: Source + Added date
                string metaLine = entry.AddedAtUtc.HasValue
                    ? string.Format("Nguồn: {0}  ·  Thêm: {1}", srcText, addedStr)
                    : string.Format("Nguồn: {0}", srcText);
                TextRenderer.DrawText(e.Graphics, metaLine, fMeta, new Rectangle(leftX, botY, r.Width - 20, 18), isUsed ? Theme.Dim : Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            }
        }

        private void CopySelectedCode()
        {
            CodeEntry entry = lstCodes.SelectedItem as CodeEntry;
            if (entry == null) return;
            try
            {
                Clipboard.SetText(entry.Code);
                Log(string.Format("Đã copy vào Clipboard: {0}", entry.Code));
            }
            catch { }
        }

        private void ToggleSelectedCode()
        {
            CodeEntry entry = lstCodes.SelectedItem as CodeEntry;
            if (entry == null) return;
            if (usedSet.Contains(entry.Code)) usedSet.Remove(entry.Code);
            else usedSet.Add(entry.Code);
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
                Log(string.Format("Đã đồng bộ {0} code còn hạn từ Live API.", apiEntries.Count));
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
            List<string> unused = GetAllEntriesCombined().Where(e => !usedSet.Contains(e.Code)).Select(e => e.Code).ToList();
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

            // Respect current sort order (e.g., Sắp hết hạn runs expiring codes first!)
            DateTime nowUtc = DateTime.UtcNow;
            List<string> queue = SortEntries(GetAllEntriesCombined().Where(e => !usedSet.Contains(e.Code)).ToList(), nowUtc)
                .Select(e => e.Code)
                .ToList();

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

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                fCodeBold.Dispose();
                fCodeStrike.Dispose();
                fMeta.Dispose();
                fBadge.Dispose();
                fColHeader.Dispose();
            }
            base.Dispose(disposing);
        }

        [STAThread]
        public static void Main()
        {
            Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) =>
            {
                MessageBox.Show(e.Exception.ToString(), "CodeLoader WWM Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            };
            Application.Run(new MainForm());
        }
    }
}
