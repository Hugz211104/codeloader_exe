using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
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
[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyFileVersion("2.0.0.0")]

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
            PointCount = 3;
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

    public class MainForm : Form
    {
        public const string APP_VERSION = "2.0.0";
        private const string API_URL = "https://myblogs.vhug.workers.dev/api/wwm-codes";
        private const string RELEASE_API_URL = "https://api.github.com/repos/Hugz211104/codeloader_exe/releases/latest";

        // Dark Jade palette (matching Hung's Blog)
        private static readonly Color C_BG = Color.FromArgb(22, 28, 26);        // #161C1A
        private static readonly Color C_CARD = Color.FromArgb(31, 39, 37);      // #1F2725
        private static readonly Color C_DEEP = Color.FromArgb(15, 20, 18);      // #0F1412
        private static readonly Color C_ACCENT = Color.FromArgb(159, 199, 184); // #9FC7B8
        private static readonly Color C_INK = Color.FromArgb(227, 226, 218);    // #E3E2DA
        private static readonly Color C_MUTED = Color.FromArgb(150, 158, 151);  // #969E97
        private static readonly Color C_BORDER = Color.FromArgb(52, 62, 58);
        private static readonly Color C_DANGER = Color.FromArgb(239, 108, 108);

        private readonly string configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        private AppConfig cfg = new AppConfig();
        private List<string> apiCodes = new List<string>();
        private HashSet<string> usedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private string filterMode = "all";

        private CancellationTokenSource runCts;
        private bool isRunning = false;
        private readonly Dictionary<int, bool> prevKeys = new Dictionary<int, bool>();
        private System.Windows.Forms.Timer hotkeyTimer;

        private CheckBox chkTopMost;
        private NumericUpDown numPointCount;
        private NumericUpDown numPasteStep;
        private NumericUpDown numStepDelay;
        private NumericUpDown numPasteDelay;
        private NumericUpDown numCycleDelay;
        private CheckBox chkSelectAll;
        private FlowLayoutPanel pointsPanel;
        private Button btnStart;
        private Button btnStop;
        private ProgressBar progressBar;
        private Label lblProgress;
        private TextBox txtLog;

        private Label lblStats;
        private Button btnTabAll;
        private Button btnTabUnused;
        private Button btnTabUsed;
        private TextBox txtSearch;
        private ListBox lstCodes;

        public MainForm()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)3072;
            LoadConfig();
            BuildUi();
            SetupHotkeys();

            Shown += async (s, e) =>
            {
                await SyncApiAsync(false);
                await CheckUpdateAsync(true);
            };
            FormClosing += (s, e) =>
            {
                StopAuto();
                SaveConfig();
            };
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

            if (cfg.PointCount < 1 || cfg.PointCount > 6) cfg.PointCount = 3;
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
            Text = string.Format("CodeLoader WWM (PC · v{0}) — Hưng's Blog", APP_VERSION);
            Size = new Size(950, 680);
            MinimumSize = new Size(880, 600);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = C_BG;
            ForeColor = C_INK;
            Font = new Font("Segoe UI", 9.5f);
            TopMost = cfg.TopMost;

            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Panel header = new Panel { Dock = DockStyle.Top, Height = 64, BackColor = C_CARD, Padding = new Padding(14, 8, 14, 8) };
            Label lblTitle = new Label
            {
                Text = string.Format("CodeLoader WWM · v{0}", APP_VERSION),
                Font = new Font("Segoe UI", 13.5f, FontStyle.Bold),
                ForeColor = C_INK,
                AutoSize = true,
                Location = new Point(16, 10)
            };
            Label lblSub = new Label
            {
                Text = "Live API Giftcode · Tùy chỉnh 1–6 điểm (F1–F6) · F8 Chạy / F9 Dừng",
                Font = new Font("Segoe UI", 8.5f),
                ForeColor = C_MUTED,
                AutoSize = true,
                Location = new Point(17, 36)
            };
            chkTopMost = new CheckBox
            {
                Text = "Luôn trên cùng",
                Checked = cfg.TopMost,
                ForeColor = C_ACCENT,
                AutoSize = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(630, 21)
            };
            chkTopMost.CheckedChanged += (s, e) => { TopMost = cfg.TopMost = chkTopMost.Checked; SaveConfig(); };

            Button btnUpdate = MakeButton("Kiểm tra cập nhật", false, 145, 32);
            btnUpdate.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnUpdate.Location = new Point(775, 16);
            btnUpdate.Click += async (s, e) => await CheckUpdateAsync(false);

            header.Controls.AddRange(new Control[] { lblTitle, lblSub, chkTopMost, btnUpdate });
            Controls.Add(header);

            TableLayoutPanel main = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Padding = new Padding(12, 10, 12, 12),
                BackColor = C_BG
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
            Panel col = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 0, 8, 0), BackColor = C_BG };

            Panel cfgCard = MakeCard();
            cfgCard.Dock = DockStyle.Top;
            cfgCard.Height = 132;
            cfgCard.Padding = new Padding(10);

            Label lblPts = new Label { Text = "Số điểm (1–6):", ForeColor = C_INK, Location = new Point(12, 14), AutoSize = true };
            numPointCount = MakeNum(1, 6, cfg.PointCount, 54);
            numPointCount.Location = new Point(112, 10);
            numPointCount.ValueChanged += (s, e) =>
            {
                cfg.PointCount = (int)numPointCount.Value;
                numPasteStep.Maximum = cfg.PointCount;
                if (cfg.PasteStep > cfg.PointCount) { cfg.PasteStep = cfg.PointCount; numPasteStep.Value = cfg.PasteStep; }
                RebuildPointCards();
                SaveConfig();
            };

            Label lblPaste = new Label { Text = "Điểm dán Ctrl+V (0=Tắt):", ForeColor = C_INK, Location = new Point(182, 14), AutoSize = true };
            numPasteStep = MakeNum(0, cfg.PointCount, cfg.PasteStep, 54);
            numPasteStep.Location = new Point(342, 10);
            numPasteStep.ValueChanged += (s, e) =>
            {
                cfg.PasteStep = (int)numPasteStep.Value;
                RebuildPointCards();
                SaveConfig();
            };

            Label lblD1 = new Label { Text = "Trễ điểm (ms):", ForeColor = C_MUTED, Location = new Point(12, 48), AutoSize = true };
            numStepDelay = MakeNum(100, 5000, cfg.DelayBetweenPoints, 64, 50);
            numStepDelay.Location = new Point(108, 44);
            numStepDelay.ValueChanged += (s, e) => { cfg.DelayBetweenPoints = (int)numStepDelay.Value; SaveConfig(); };

            Label lblD2 = new Label { Text = "Sau dán:", ForeColor = C_MUTED, Location = new Point(182, 48), AutoSize = true };
            numPasteDelay = MakeNum(100, 3000, cfg.DelayAfterPaste, 60, 50);
            numPasteDelay.Location = new Point(242, 44);
            numPasteDelay.ValueChanged += (s, e) => { cfg.DelayAfterPaste = (int)numPasteDelay.Value; SaveConfig(); };

            Label lblD3 = new Label { Text = "Mỗi code:", ForeColor = C_MUTED, Location = new Point(312, 48), AutoSize = true };
            numCycleDelay = MakeNum(300, 10000, cfg.DelayCycle, 66, 100);
            numCycleDelay.Location = new Point(378, 44);
            numCycleDelay.ValueChanged += (s, e) => { cfg.DelayCycle = (int)numCycleDelay.Value; SaveConfig(); };

            chkSelectAll = new CheckBox
            {
                Text = "Tự nhấn Ctrl+A trước khi Ctrl+V (xóa sạch chữ cũ trong ô)",
                Checked = cfg.SelectAllBeforePaste,
                ForeColor = C_MUTED,
                AutoSize = true,
                Location = new Point(12, 82)
            };
            chkSelectAll.CheckedChanged += (s, e) => { cfg.SelectAllBeforePaste = chkSelectAll.Checked; SaveConfig(); };

            Label lblHint = new Label
            {
                Text = "Mẹo: Đang ở trong game chỉ cần rê chuột vào nút rồi bấm F1..F6 để lưu tọa độ!",
                ForeColor = C_ACCENT,
                Font = new Font("Segoe UI", 8.2f),
                AutoSize = true,
                Location = new Point(12, 106)
            };

            cfgCard.Controls.AddRange(new Control[] { lblPts, numPointCount, lblPaste, numPasteStep, lblD1, numStepDelay, lblD2, numPasteDelay, lblD3, numCycleDelay, chkSelectAll, lblHint });

            pointsPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                BackColor = C_BG,
                Padding = new Padding(0, 8, 0, 8)
            };

            Panel bottomPanel = new Panel { Dock = DockStyle.Bottom, Height = 195, BackColor = C_BG, Padding = new Padding(0, 6, 0, 0) };

            TableLayoutPanel btnRow = new TableLayoutPanel { Dock = DockStyle.Top, Height = 44, ColumnCount = 2, RowCount = 1 };
            btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62f));
            btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38f));

            btnStart = MakeButton("▶ BẮT ĐẦU AUTO (F8)", true, 100, 40);
            btnStart.Dock = DockStyle.Fill;
            btnStart.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            btnStart.Click += (s, e) => StartAuto();

            btnStop = MakeButton("⏹ DỪNG NGAY (F9)", false, 100, 40);
            btnStop.Dock = DockStyle.Fill;
            btnStop.ForeColor = C_DANGER;
            btnStop.Enabled = false;
            btnStop.Click += (s, e) => StopAuto();

            btnRow.Controls.Add(btnStart, 0, 0);
            btnRow.Controls.Add(btnStop, 1, 0);

            lblProgress = new Label
            {
                Text = "Sẵn sàng · 0%",
                Dock = DockStyle.Top,
                Height = 22,
                ForeColor = C_ACCENT,
                Font = new Font("Consolas", 9f),
                TextAlign = ContentAlignment.BottomLeft
            };
            progressBar = new ProgressBar { Dock = DockStyle.Top, Height = 10, Style = ProgressBarStyle.Continuous };

            txtLog = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = C_DEEP,
                ForeColor = C_MUTED,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 8.5f)
            };

            bottomPanel.Controls.Add(txtLog);
            bottomPanel.Controls.Add(progressBar);
            bottomPanel.Controls.Add(lblProgress);
            bottomPanel.Controls.Add(btnRow);

            col.Controls.Add(pointsPanel);
            col.Controls.Add(bottomPanel);
            col.Controls.Add(cfgCard);
            return col;
        }

        private Panel BuildRightColumn()
        {
            Panel card = MakeCard();
            card.Dock = DockStyle.Fill;
            card.Padding = new Padding(12);

            lblStats = new Label
            {
                Text = "Đang tải danh sách Giftcode từ API...",
                Dock = DockStyle.Top,
                Height = 24,
                ForeColor = C_ACCENT,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };

            FlowLayoutPanel actionFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 38,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = C_CARD,
                Padding = new Padding(0, 2, 0, 0)
            };
            Button btnSync = MakeButton("Đồng bộ API", true, 98, 30);
            btnSync.Click += async (s, e) => await SyncApiAsync(true);

            Button btnImport = MakeButton("Nạp .txt", false, 72, 30);
            btnImport.Click += (s, e) => ImportTxt();

            Button btnAddManual = MakeButton("+ Dán tay", false, 78, 30);
            btnAddManual.Click += (s, e) => PromptManualCodes();

            Button btnReset = MakeButton("Đặt lại", false, 68, 30);
            btnReset.Click += (s, e) =>
            {
                usedSet.Clear();
                SaveConfig();
                RefreshCodeList();
                Log("Đã đặt lại trạng thái toàn bộ code về Chưa dùng.");
            };
            actionFlow.Controls.AddRange(new Control[] { btnSync, btnImport, btnAddManual, btnReset });

            TableLayoutPanel tabRow = new TableLayoutPanel { Dock = DockStyle.Top, Height = 34, ColumnCount = 3, Padding = new Padding(0, 4, 0, 4) };
            tabRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
            tabRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
            tabRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.4f));

            btnTabAll = MakeButton("Tất cả", true, 80, 26); btnTabAll.Dock = DockStyle.Fill;
            btnTabUnused = MakeButton("Chưa dùng", false, 80, 26); btnTabUnused.Dock = DockStyle.Fill;
            btnTabUsed = MakeButton("Đã dùng", false, 80, 26); btnTabUsed.Dock = DockStyle.Fill;

            btnTabAll.Click += (s, e) => { filterMode = "all"; RefreshCodeList(); };
            btnTabUnused.Click += (s, e) => { filterMode = "unused"; RefreshCodeList(); };
            btnTabUsed.Click += (s, e) => { filterMode = "used"; RefreshCodeList(); };

            tabRow.Controls.Add(btnTabAll, 0, 0);
            tabRow.Controls.Add(btnTabUnused, 1, 0);
            tabRow.Controls.Add(btnTabUsed, 2, 0);

            txtSearch = new TextBox
            {
                Dock = DockStyle.Top,
                BackColor = C_DEEP,
                ForeColor = C_INK,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 9.5f)
            };
            txtSearch.TextChanged += (s, e) => RefreshCodeList();

            Label lblSearchHint = new Label
            {
                Text = "Tìm kiếm mã (nhấp đúp vào mã để Copy nhanh):",
                Dock = DockStyle.Top,
                Height = 20,
                ForeColor = C_MUTED,
                Font = new Font("Segoe UI", 8f)
            };

            lstCodes = new ListBox
            {
                Dock = DockStyle.Fill,
                BackColor = C_DEEP,
                ForeColor = C_INK,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 10f),
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = 26,
                IntegralHeight = false
            };
            lstCodes.DrawItem += DrawCodeItem;
            lstCodes.DoubleClick += (s, e) => CopySelectedCode();

            FlowLayoutPanel listFoot = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 38,
                FlowDirection = FlowDirection.LeftToRight,
                BackColor = C_CARD,
                Padding = new Padding(0, 6, 0, 0)
            };
            Button btnCopySel = MakeButton("Copy mã chọn", true, 110, 30);
            btnCopySel.Click += (s, e) => CopySelectedCode();

            Button btnToggleSel = MakeButton("Đánh dấu / Bỏ dấu", false, 130, 30);
            btnToggleSel.Click += (s, e) => ToggleSelectedCode();

            Button btnExport = MakeButton("Lưu .txt", false, 78, 30);
            btnExport.Click += (s, e) => ExportTxt();

            listFoot.Controls.AddRange(new Control[] { btnCopySel, btnToggleSel, btnExport });

            card.Controls.Add(lstCodes);
            card.Controls.Add(listFoot);
            card.Controls.Add(txtSearch);
            card.Controls.Add(lblSearchHint);
            card.Controls.Add(tabRow);
            card.Controls.Add(actionFlow);
            card.Controls.Add(lblStats);
            return card;
        }

        private void RebuildPointCards()
        {
            pointsPanel.SuspendLayout();
            pointsPanel.Controls.Clear();

            for (int i = 0; i < cfg.PointCount; i++)
            {
                int idx = i;
                int stepNum = i + 1;
                bool isPaste = stepNum == cfg.PasteStep;
                PointCfg pt = cfg.Points[idx];

                Panel row = new Panel
                {
                    Width = Math.Max(430, pointsPanel.ClientSize.Width - 22),
                    Height = 44,
                    BackColor = C_CARD,
                    Margin = new Padding(0, 0, 0, 6)
                };
                row.Paint += (s, e) =>
                {
                    using (Pen pen = new Pen(isPaste ? C_ACCENT : C_BORDER, 1))
                        e.Graphics.DrawRectangle(pen, 0, 0, row.Width - 1, row.Height - 1);
                };

                Label lblName = new Label
                {
                    Text = isPaste ? string.Format("Điểm {0}* · Dán (F{0})", stepNum) : string.Format("Điểm {0} (F{0})", stepNum),
                    ForeColor = isPaste ? C_ACCENT : C_INK,
                    Font = new Font("Segoe UI", 9.5f, isPaste ? FontStyle.Bold : FontStyle.Regular),
                    Location = new Point(10, 12),
                    AutoSize = true
                };

                Label lblCoord = new Label
                {
                    Text = pt.Set ? string.Format("X: {0}  Y: {1}", pt.X, pt.Y) : "Chưa đặt tọa độ",
                    ForeColor = pt.Set ? C_ACCENT : C_MUTED,
                    Font = new Font("Consolas", 9.5f),
                    Location = new Point(178, 13),
                    AutoSize = true
                };

                Button btnPick = MakeButton("Lấy (3s)", false, 84, 28);
                btnPick.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                btnPick.Location = new Point(row.Width - 94, 8);
                btnPick.Click += async (s, e) => await CaptureWithCountdownAsync(idx, btnPick);

                row.Controls.AddRange(new Control[] { lblName, lblCoord, btnPick });
                pointsPanel.Controls.Add(row);
            }
            pointsPanel.ResumeLayout();
        }

        private async Task CaptureWithCountdownAsync(int idx, Button btn)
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
            lblStats.Text = string.Format("Tổng: {0} · Chưa dùng: {1} · Đã dùng: {2}", all.Count, unusedCount, usedCount);

            StyleTab(btnTabAll, filterMode == "all");
            StyleTab(btnTabUnused, filterMode == "unused");
            StyleTab(btnTabUsed, filterMode == "used");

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

            using (SolidBrush bg = new SolidBrush(selected ? Color.FromArgb(42, 62, 56) : (e.Index % 2 == 0 ? C_DEEP : Color.FromArgb(19, 25, 23))))
                e.Graphics.FillRectangle(bg, e.Bounds);

            string badge = isUsed ? "✓ Đã dùng" : "• Chưa dùng";
            using (SolidBrush fg = new SolidBrush(isUsed ? C_MUTED : C_INK))
            using (Font font = new Font("Consolas", 9.5f, isUsed ? FontStyle.Strikeout : FontStyle.Bold))
                e.Graphics.DrawString(code, font, fg, e.Bounds.Left + 8, e.Bounds.Top + 5);

            using (Font bf = new Font("Segoe UI", 8f))
            using (SolidBrush bFg = new SolidBrush(isUsed ? C_MUTED : C_ACCENT))
            {
                SizeF badgeSize = e.Graphics.MeasureString(badge, bf);
                e.Graphics.DrawString(badge, bf, bFg, e.Bounds.Right - badgeSize.Width - 8, e.Bounds.Top + 6);
            }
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
            lblStats.Text = "Đang đồng bộ Live API...";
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
                Size = new Size(420, 320),
                StartPosition = FormStartPosition.CenterParent,
                BackColor = C_BG,
                ForeColor = C_INK
            })
            {
                TextBox box = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, BackColor = C_DEEP, ForeColor = C_INK, Font = new Font("Consolas", 10f) };
                Button ok = MakeButton("Thêm vào danh sách", true, 160, 36);
                ok.Dock = DockStyle.Bottom;
                ok.Click += (s, e) => { dlg.DialogResult = DialogResult.OK; dlg.Close(); };
                dlg.Controls.Add(box);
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
            runCts = new CancellationTokenSource();
            CancellationToken token = runCts.Token;

            progressBar.Maximum = queue.Count;
            progressBar.Value = 0;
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

                    usedSet.Add(code);
                    SaveConfig();
                    progressBar.Value = qIdx + 1;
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
                btnStart.Enabled = true;
                btnStop.Enabled = false;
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

        private Panel MakeCard()
        {
            Panel p = new Panel { BackColor = C_CARD };
            p.Paint += (s, e) =>
            {
                using (Pen pen = new Pen(C_BORDER, 1))
                    e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1);
            };
            return p;
        }

        private Button MakeButton(string text, bool primary, int w, int h)
        {
            Button b = new Button
            {
                Text = text,
                Width = w,
                Height = h,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                BackColor = primary ? C_ACCENT : C_DEEP,
                ForeColor = primary ? C_BG : C_INK,
                Font = new Font("Segoe UI", 8.8f, primary ? FontStyle.Bold : FontStyle.Regular)
            };
            b.FlatAppearance.BorderColor = primary ? C_ACCENT : C_BORDER;
            b.FlatAppearance.BorderSize = 1;
            return b;
        }

        private void StyleTab(Button b, bool active)
        {
            b.BackColor = active ? C_ACCENT : C_DEEP;
            b.ForeColor = active ? C_BG : C_INK;
            b.Font = new Font("Segoe UI", 8.8f, active ? FontStyle.Bold : FontStyle.Regular);
        }

        private NumericUpDown MakeNum(int min, int max, int val, int width, int step = 1)
        {
            return new NumericUpDown
            {
                Minimum = min,
                Maximum = max,
                Value = Math.Max(min, Math.Min(max, val)),
                Increment = step,
                Width = width,
                BackColor = C_DEEP,
                ForeColor = C_INK,
                BorderStyle = BorderStyle.FixedSingle
            };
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
