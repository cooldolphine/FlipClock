// FlipClock - lightweight flip clock / screen saver / dual-display settings for Windows 10
// Single file, no dependencies. Build with build.bat (uses the C# compiler already inside Windows).
//
//   FlipClock.exe        -> opens Settings
//   FlipClock.exe /run   -> flip clock on all screens (Esc or click to close)
//   FlipClock.exe /s     -> screen saver mode (closes on key / click / mouse move)
//   FlipClock.exe /c     -> Settings (what Windows calls for a .scr)

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace FlipClock
{
    enum Mode { Saver, Run }

    // ------------------------------------------------------------------ entry point
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            try { Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); }   // per-monitor v2
            catch { try { Native.SetProcessDPIAware(); } catch { } }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string a = args.Length > 0 ? args[0].ToLowerInvariant().Trim() : "";
            int colon = a.IndexOf(':');
            if (colon > 0) a = a.Substring(0, colon);

            if (a == "/p" || a == "-p") return;                               // tiny preview pane: not drawn
            if (a == "/s" || a == "-s") { RunClock(Mode.Saver); return; }
            if (a == "/run" || a == "-run") { RunClock(Mode.Run); return; }
            Application.Run(new SettingsForm());                              // none, /c
        }

        static void RunClock(Mode mode)
        {
            Cfg c = Cfg.Load();
            ClockEngine eng = new ClockEngine(c);
            List<ClockForm> forms = new List<ClockForm>();
            foreach (Screen s in Screen.AllScreens)
                forms.Add(new ClockForm(s, eng, mode, c.ShowOn(s.DeviceName)));
            foreach (ClockForm f in forms) f.Show();
            forms[0].Activate();
            Application.Run();
        }
    }

    // ------------------------------------------------------------------ settings (registry)
    class Cfg
    {
        public bool H24 = false, ShowDate = true, Animate = true, Secure = false;
        public string DateFmt = "dddd, d MMMM yyyy";
        public Color Bg = Color.Black, Tile = Color.FromArgb(22, 22, 22), Digit = Color.FromArgb(200, 200, 200);
        public string Screens = "";          // comma separated device names that show the clock; empty = all
        public int Minutes = 5;
        public int ClockScale = 100;         // % size of the time tiles
        public int DateScale = 100;          // % size of the date text

        const string KeyPath = @"Software\FlipClock";

        public bool ShowOn(string dev)
        {
            if (string.IsNullOrEmpty(Screens)) return true;
            foreach (string s in Screens.Split(',')) if (s == dev) return true;
            return false;
        }

        static int GetI(RegistryKey k, string n, int d)
        {
            object v = k.GetValue(n);
            if (v == null) return d;
            int r;
            return int.TryParse(Convert.ToString(v), out r) ? r : d;
        }

        public static Cfg Load()
        {
            Cfg c = new Cfg();
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(KeyPath))
                {
                    if (k == null) return c;
                    c.H24 = GetI(k, "H24", 0) == 1;
                    c.ShowDate = GetI(k, "ShowDate", 1) == 1;
                    c.Animate = GetI(k, "Animate", 1) == 1;
                    c.Secure = GetI(k, "Secure", 0) == 1;
                    c.Minutes = Math.Max(1, GetI(k, "Minutes", 5));
                    c.ClockScale = Math.Max(30, Math.Min(150, GetI(k, "ClockScale", 100)));
                    c.DateScale = Math.Max(50, Math.Min(250, GetI(k, "DateScale", 100)));
                    c.Bg = Color.FromArgb(GetI(k, "Bg", c.Bg.ToArgb()));
                    c.Tile = Color.FromArgb(GetI(k, "Tile", c.Tile.ToArgb()));
                    c.Digit = Color.FromArgb(GetI(k, "Digit", c.Digit.ToArgb()));
                    object df = k.GetValue("DateFmt"); if (df != null && df.ToString().Length > 0) c.DateFmt = df.ToString();
                    object sc = k.GetValue("Screens"); if (sc != null) c.Screens = sc.ToString();
                }
            }
            catch { }
            return c;
        }

        public void Save()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(KeyPath))
                {
                    k.SetValue("H24", H24 ? 1 : 0, RegistryValueKind.DWord);
                    k.SetValue("ShowDate", ShowDate ? 1 : 0, RegistryValueKind.DWord);
                    k.SetValue("Animate", Animate ? 1 : 0, RegistryValueKind.DWord);
                    k.SetValue("Secure", Secure ? 1 : 0, RegistryValueKind.DWord);
                    k.SetValue("Minutes", Minutes, RegistryValueKind.DWord);
                    k.SetValue("ClockScale", ClockScale, RegistryValueKind.DWord);
                    k.SetValue("DateScale", DateScale, RegistryValueKind.DWord);
                    k.SetValue("Bg", Bg.ToArgb(), RegistryValueKind.DWord);
                    k.SetValue("Tile", Tile.ToArgb(), RegistryValueKind.DWord);
                    k.SetValue("Digit", Digit.ToArgb(), RegistryValueKind.DWord);
                    k.SetValue("DateFmt", DateFmt, RegistryValueKind.String);
                    k.SetValue("Screens", Screens, RegistryValueKind.String);
                }
            }
            catch { }
        }
    }

    // ------------------------------------------------------------------ clock state (one timer for all screens)
    class ClockEngine
    {
        public Cfg C;
        public string CurH = "", PrevH = "", CurM = "", PrevM = "", Ap = "", DateText = "";
        public event Action Changed;

        const int Dur = 650;                       // flip duration in ms
        Stopwatch sw = Stopwatch.StartNew();
        long tH = -100000, tM = -100000;
        Timer t = new Timer();

        public ClockEngine(Cfg c)
        {
            C = c;
            Update(true);
            t.Tick += delegate { Update(false); Schedule(); if (Changed != null) Changed(); };
            Schedule();
            t.Start();
        }

        void Update(bool first)
        {
            DateTime n = DateTime.Now;
            int h = n.Hour;
            string ap = "";
            if (!C.H24) { ap = h >= 12 ? "PM" : "AM"; h = h % 12; if (h == 0) h = 12; }
            string hs = C.H24 ? h.ToString("00") : h.ToString();
            string ms = n.Minute.ToString("00");
            long now = sw.ElapsedMilliseconds;

            if (first) { CurH = PrevH = hs; CurM = PrevM = ms; }
            else
            {
                if (hs != CurH) { PrevH = CurH; CurH = hs; tH = now; }
                if (ms != CurM) { PrevM = CurM; CurM = ms; tM = now; }
            }
            Ap = ap;
            try { DateText = n.ToString(C.DateFmt); } catch { DateText = n.ToLongDateString(); }
        }

        float Prog(long start)
        {
            if (!C.Animate) return 1f;
            double p = (sw.ElapsedMilliseconds - start) / (double)Dur;
            return p < 0 ? 0f : (p > 1 ? 1f : (float)p);
        }
        public float ProgH() { return Prog(tH); }
        public float ProgM() { return Prog(tM); }

        void Schedule()
        {
            if (ProgH() < 1f || ProgM() < 1f) { t.Interval = 33; return; }     // animating
            DateTime n = DateTime.Now;
            int ms = 60000 - (n.Second * 1000 + n.Millisecond);                  // sleep until next minute
            t.Interval = Math.Max(20, Math.Min(1000, ms + 10));
        }
    }

    // ------------------------------------------------------------------ full-screen form
    class ClockForm : Form
    {
        ClockEngine eng; Cfg c; Mode mode; bool clock; Screen scr;
        Point startPos; bool started;

        Size lastSize = Size.Empty;
        RectangleF card1, card2, dateRect;
        float s, em, glyphCy;
        Font digitFont, dateFnt, apFont;
        StringFormat sfC, sfDate;
        static string fam; static FontStyle famStyle;

        public ClockForm(Screen screen, ClockEngine e, Mode m, bool showClock)
        {
            eng = e; c = e.C; mode = m; clock = showClock; scr = screen;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            BackColor = c.Bg;
            Bounds = scr.Bounds;

            sfC = new StringFormat(StringFormat.GenericTypographic);
            sfC.Alignment = StringAlignment.Center; sfC.LineAlignment = StringAlignment.Near;
            sfC.FormatFlags |= StringFormatFlags.NoWrap;
            sfDate = new StringFormat(); sfDate.Alignment = StringAlignment.Center; sfDate.LineAlignment = StringAlignment.Center;

            if (clock) eng.Changed += OnChanged;
            Shown += delegate
            {
                Bounds = scr.Bounds;
                startPos = Cursor.Position;
                started = true;
                Cursor.Hide(); cursorHidden = true;
            };
        }

        bool cursorHidden;

        void OnChanged() { Invalidate(); }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            eng.Changed -= OnChanged;
            if (cursorHidden) { Cursor.Show(); cursorHidden = false; }
            base.OnFormClosed(e);
            Application.Exit();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (mode == Mode.Saver || e.KeyCode == Keys.Escape) Application.Exit();
        }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Application.Exit(); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (mode != Mode.Saver || !started) return;
            Point p = Cursor.Position;
            if (Math.Abs(p.X - startPos.X) + Math.Abs(p.Y - startPos.Y) > 12) Application.Exit();
        }

        static void PickFont()
        {
            if (fam != null) return;
            string[] pref = { "Bahnschrift SemiBold Condensed", "Bahnschrift Condensed", "Arial Narrow", "Arial" };
            foreach (string n in pref)
            {
                FontStyle st = n.StartsWith("Bahn") ? FontStyle.Regular : FontStyle.Bold;
                try { using (FontFamily ff = new FontFamily(n)) if (ff.IsStyleAvailable(st)) { fam = n; famStyle = st; return; } }
                catch { }
            }
            fam = "Arial"; famStyle = FontStyle.Bold;
        }

        void DoLayout(Graphics g)
        {
            PickFont();
            float W = ClientSize.Width, H = ClientSize.Height;
            bool stack = H > W * 1.15f;                                    // portrait: stack hours over minutes
            float cs = c.ClockScale / 100f, ds = c.DateScale / 100f;
            s = (stack ? Math.Min(W * 0.72f, H * 0.30f) : Math.Min(W * 0.40f, H * 0.60f)) * cs;
            // never let the block grow past the screen
            float dk = c.ShowDate ? 0.221f * ds : 0f;
            float fw = stack ? 1f : 2.07f;
            float fh = stack ? 2.07f + dk : 1f + dk;
            s = Math.Min(s, Math.Min(W * 0.98f / fw, H * 0.98f / fh));
            float gap = s * 0.07f;
            float dFont = s * 0.085f * ds;
            float dH = c.ShowDate ? dFont * 2.6f : 0f;
            float bw = stack ? s : 2 * s + gap;
            float bh = (stack ? 2 * s + gap : s) + dH;
            float x0 = (W - bw) / 2f, y0 = (H - bh) / 2f;
            card1 = new RectangleF(x0, y0, s, s);
            card2 = stack ? new RectangleF(x0, y0 + s + gap, s, s) : new RectangleF(x0 + s + gap, y0, s, s);
            dateRect = new RectangleF(0, y0 + bh - dH, W, dH);

            if (digitFont != null) digitFont.Dispose();
            if (dateFnt != null) dateFnt.Dispose();
            if (apFont != null) apFont.Dispose();

            em = s;
            using (Font tf = new Font(fam, em, famStyle, GraphicsUnit.Pixel))
            {
                float w = g.MeasureString("00", tf, PointF.Empty, StringFormat.GenericTypographic).Width;
                if (w > s * 0.82f) em = em * s * 0.82f / w;
            }
            digitFont = new Font(fam, em, famStyle, GraphicsUnit.Pixel);
            using (FontFamily ff = new FontFamily(fam))
            using (GraphicsPath gp = new GraphicsPath())
            {
                gp.AddString("0", ff, (int)famStyle, em, PointF.Empty, StringFormat.GenericTypographic);
                RectangleF b = gp.GetBounds();
                glyphCy = b.Y + b.Height / 2f;
            }
            dateFnt = new Font("Segoe UI Semibold", dFont, FontStyle.Regular, GraphicsUnit.Pixel);
            apFont = new Font("Arial", s * 0.085f, FontStyle.Bold, GraphicsUnit.Pixel);
            lastSize = ClientSize;
        }

        static GraphicsPath RR(RectangleF r, float rad)
        {
            float d = rad * 2f;
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        void DrawHalf(Graphics g, RectangleF card, string text, bool top, float scale, float shade)
        {
            if (scale <= 0.001f) return;
            float mid = card.Y + card.Height / 2f;
            RectangleF half = new RectangleF(card.X, top ? card.Y : mid, card.Width, card.Height / 2f);
            GraphicsState st = g.Save();
            g.SetClip(half);
            if (scale < 0.999f)
            {
                g.TranslateTransform(0, mid);
                g.ScaleTransform(1f, scale);
                g.TranslateTransform(0, -mid);
            }
            using (GraphicsPath gp = RR(card, s * 0.06f))
            {
                using (SolidBrush b = new SolidBrush(c.Tile)) g.FillPath(b, gp);
                using (SolidBrush tb = new SolidBrush(c.Digit))
                    g.DrawString(text, digitFont, tb, new RectangleF(card.X, mid - glyphCy, card.Width, em * 2f), sfC);
                if (shade > 0.01f)
                    using (SolidBrush sh = new SolidBrush(Color.FromArgb((int)(shade * 150), 0, 0, 0))) g.FillPath(sh, gp);
            }
            g.Restore(st);
        }

        void DrawCard(Graphics g, RectangleF card, string cur, string prev, float p)
        {
            DrawHalf(g, card, cur, true, 1f, 0f);                           // new top is revealed
            DrawHalf(g, card, p < 1f ? prev : cur, false, 1f, 0f);          // old bottom stays until the flap lands
            if (p < 0.5f) DrawHalf(g, card, prev, true, 1f - 2f * p, 2f * p);        // old top folds down
            else if (p < 1f) DrawHalf(g, card, cur, false, 2f * p - 1f, 2f - 2f * p); // new bottom unfolds
            float mid = card.Y + card.Height / 2f, th = Math.Max(2f, s * 0.012f);
            using (SolidBrush bb = new SolidBrush(c.Bg)) g.FillRectangle(bb, card.X, mid - th / 2f, card.Width, th);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(c.Bg);
            if (!clock) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            if (digitFont == null || ClientSize != lastSize) DoLayout(g);

            DrawCard(g, card1, eng.CurH, eng.PrevH, eng.ProgH());
            DrawCard(g, card2, eng.CurM, eng.PrevM, eng.ProgM());

            if (!c.H24 && eng.Ap.Length > 0)
                using (SolidBrush ab = new SolidBrush(c.Digit))
                    g.DrawString(eng.Ap, apFont, ab, card1.X + s * 0.08f, card1.Bottom - s * 0.08f - apFont.Height);

            if (c.ShowDate)
                using (SolidBrush db = new SolidBrush(Color.FromArgb(150, c.Digit)))
                    g.DrawString(eng.DateText, dateFnt, db, dateRect, sfDate);
        }
    }

    // ------------------------------------------------------------------ Win32 display helpers
    static class Native
    {
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool EnumDisplayDevices(string dev, uint idx, ref DISPLAY_DEVICE dd, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool EnumDisplaySettings(string dev, int mode, ref DEVMODE dm);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int ChangeDisplaySettingsEx(string dev, ref DEVMODE dm, IntPtr hwnd, uint flags, IntPtr lp);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool SystemParametersInfo(uint action, uint param, IntPtr pv, uint flags);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public int dmFields;
        public int dmPositionX, dmPositionY;
        public int dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2;
        public int dmPanningWidth, dmPanningHeight;
    }

    class MonInfo { public string Dev; public string Label; public DEVMODE Cur; }

    static class Disp
    {
        public static DEVMODE NewDm()
        {
            DEVMODE d = new DEVMODE();
            d.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
            return d;
        }

        public static List<MonInfo> Monitors()
        {
            List<MonInfo> list = new List<MonInfo>();
            for (uint i = 0; ; i++)
            {
                DISPLAY_DEVICE d = new DISPLAY_DEVICE(); d.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
                if (!Native.EnumDisplayDevices(null, i, ref d, 0)) break;
                if ((d.StateFlags & 0x1) == 0) continue;      // not attached to desktop
                if ((d.StateFlags & 0x8) != 0) continue;      // mirroring driver
                DEVMODE dm = NewDm();
                if (!Native.EnumDisplaySettings(d.DeviceName, -1, ref dm)) continue;

                string name = d.DeviceString;
                DISPLAY_DEVICE m = new DISPLAY_DEVICE(); m.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
                if (Native.EnumDisplayDevices(d.DeviceName, 0, ref m, 0) && !string.IsNullOrEmpty(m.DeviceString)) name = m.DeviceString;

                MonInfo mi = new MonInfo();
                mi.Dev = d.DeviceName;
                mi.Cur = dm;
                mi.Label = d.DeviceName.Replace(@"\\.\", "") + " - " + name + ((d.StateFlags & 0x4) != 0 ? "  (main)" : "");
                list.Add(mi);
            }
            return list;
        }

        // resolutions in landscape terms (width >= height), largest first
        public static List<Size> Modes(MonInfo mi)
        {
            HashSet<long> seen = new HashSet<long>();
            List<Size> res = new List<Size>();
            for (int i = 0; ; i++)
            {
                DEVMODE dm = NewDm();
                if (!Native.EnumDisplaySettings(mi.Dev, i, ref dm)) break;
                if (dm.dmBitsPerPel < 32) continue;
                int w = Math.Max(dm.dmPelsWidth, dm.dmPelsHeight), h = Math.Min(dm.dmPelsWidth, dm.dmPelsHeight);
                if (w < 800 || h < 600) continue;
                long key = ((long)w << 32) | (uint)h;
                if (seen.Add(key)) res.Add(new Size(w, h));
            }
            res.Sort(delegate (Size a, Size b)
            {
                int c = (b.Width * b.Height).CompareTo(a.Width * a.Height);
                return c != 0 ? c : b.Width.CompareTo(a.Width);
            });
            return res;
        }

        // returns null on success, otherwise an error message
        public static string Apply(MonInfo mi, int w, int h, int orient)
        {
            DEVMODE dm = mi.Cur;
            bool port = orient == 1 || orient == 3;
            dm.dmPelsWidth = port ? h : w;
            dm.dmPelsHeight = port ? w : h;
            dm.dmDisplayOrientation = orient;
            dm.dmFields = 0x80 | 0x80000 | 0x100000;           // orientation | width | height

            int r = Native.ChangeDisplaySettingsEx(mi.Dev, ref dm, IntPtr.Zero, 0x2, IntPtr.Zero);   // CDS_TEST
            if (r == 0) r = Native.ChangeDisplaySettingsEx(mi.Dev, ref dm, IntPtr.Zero, 0x1, IntPtr.Zero); // CDS_UPDATEREGISTRY
            if (r == 0) return null;
            switch (r)
            {
                case -2: return "This display doesn't support that resolution / orientation combination.";
                case 1: return "Windows needs a restart to apply that change.";
                case -1: return "The display driver failed to apply the change.";
                default: return "Windows refused the change (code " + r + ").";
            }
        }

        public static void Revert(MonInfo mi)
        {
            DEVMODE dm = mi.Cur;
            Native.ChangeDisplaySettingsEx(mi.Dev, ref dm, IntPtr.Zero, 0x1, IntPtr.Zero);
        }
    }

    // "Keep these settings?" with 15 s auto-revert
    class KeepDialog : Form
    {
        int left = 15; Label lbl; Timer t = new Timer();

        public KeepDialog()
        {
            Text = "Keep display settings?";
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9f);
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; Padding = new Padding(14);

            FlowLayoutPanel f = new FlowLayoutPanel();
            f.FlowDirection = FlowDirection.TopDown; f.AutoSize = true; f.WrapContents = false;
            lbl = new Label(); lbl.AutoSize = true; lbl.Margin = new Padding(0, 0, 0, 10);
            f.Controls.Add(lbl);

            FlowLayoutPanel row = new FlowLayoutPanel(); row.AutoSize = true;
            Button keep = new Button(); keep.Text = "Keep changes"; keep.AutoSize = true; keep.DialogResult = DialogResult.Yes;
            Button rev = new Button(); rev.Text = "Revert"; rev.AutoSize = true; rev.DialogResult = DialogResult.No;
            row.Controls.Add(keep); row.Controls.Add(rev);
            f.Controls.Add(row);
            Controls.Add(f);
            CancelButton = rev;

            Upd();
            t.Interval = 1000;
            t.Tick += delegate { left--; if (left <= 0) { t.Stop(); DialogResult = DialogResult.No; } else Upd(); };
            t.Start();
        }
        void Upd() { lbl.Text = "Keep these display settings?\nReverting automatically in " + left + " s if you don't answer."; }
        protected override void Dispose(bool d) { if (d) t.Dispose(); base.Dispose(d); }
    }

    // ------------------------------------------------------------------ settings window
    class SettingsForm : Form
    {
        Cfg c; float sc;
        CheckBox cb24, cbDate, cbAnim, cbSecure;
        ComboBox cmbDate;
        Button bBg, bTile, bDigit;
        CheckedListBox clb;
        NumericUpDown nud;
        FlowLayoutPanel dispHost;
        Label status;
        List<string> screenDevs = new List<string>();

        int S(int v) { return (int)Math.Round(v * sc); }

        public SettingsForm()
        {
            c = Cfg.Load();
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) sc = g.DpiX / 96f;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Segoe UI", 9f);
            Text = "Flip Clock - Settings";
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(S(560), S(520));

            TabControl tabs = new TabControl(); tabs.Dock = DockStyle.Fill;
            tabs.TabPages.Add(BuildClockTab());
            tabs.TabPages.Add(BuildDisplayTab());
            tabs.TabPages.Add(BuildSaverTab());
            Controls.Add(tabs);

            Panel bar = new Panel(); bar.Dock = DockStyle.Bottom; bar.Height = S(46);
            status = new Label(); status.AutoSize = true; status.Location = new Point(S(12), S(15));
            Button save = new Button(); save.Text = "Save"; save.Size = new Size(S(84), S(30)); save.Location = new Point(ClientSize.Width - S(186), S(8));
            save.Click += delegate { Collect(); c.Save(); status.Text = "Saved."; };
            Button close = new Button(); close.Text = "Close"; close.Size = new Size(S(84), S(30)); close.Location = new Point(ClientSize.Width - S(96), S(8));
            close.Click += delegate { Close(); };
            bar.Controls.Add(status); bar.Controls.Add(save); bar.Controls.Add(close);
            Controls.Add(bar);
        }

        // ---- small UI helpers
        FlowLayoutPanel Page()
        {
            FlowLayoutPanel f = new FlowLayoutPanel();
            f.Dock = DockStyle.Fill; f.FlowDirection = FlowDirection.TopDown; f.WrapContents = false;
            f.AutoScroll = true; f.Padding = new Padding(S(10));
            return f;
        }
        CheckBox CB(string text, bool on)
        {
            CheckBox b = new CheckBox(); b.Text = text; b.Checked = on; b.AutoSize = true; b.Margin = new Padding(3, S(5), 3, S(5));
            return b;
        }
        Label Lbl(string text)
        {
            Label l = new Label(); l.Text = text; l.AutoSize = true; l.Margin = new Padding(3, S(6), 8, 3);
            return l;
        }
        Label Note(string text)
        {
            Label l = new Label(); l.Text = text; l.AutoSize = true; l.MaximumSize = new Size(S(500), 0);
            l.ForeColor = SystemColors.GrayText; l.Margin = new Padding(3, S(4), 3, S(8));
            return l;
        }
        FlowLayoutPanel Row(params Control[] cs)
        {
            FlowLayoutPanel r = new FlowLayoutPanel();
            r.FlowDirection = FlowDirection.LeftToRight; r.AutoSize = true; r.WrapContents = false; r.Margin = new Padding(0);
            foreach (Control x in cs) r.Controls.Add(x);
            return r;
        }
        Button Btn(string text, int w, EventHandler h)
        {
            Button b = new Button(); b.Text = text; b.Size = new Size(S(w), S(30)); b.Margin = new Padding(3, S(4), 6, S(4));
            b.Click += h;
            return b;
        }
        TrackBar tbClock, tbDate;

        FlowLayoutPanel SliderRow(string name, int min, int max, int val, out TrackBar tb)
        {
            TrackBar t = new TrackBar();
            t.Minimum = min; t.Maximum = max; t.Value = Math.Max(min, Math.Min(max, val));
            t.TickFrequency = 10; t.SmallChange = 5; t.LargeChange = 10;
            t.Width = S(260); t.Height = S(40); t.AutoSize = false;
            Label nl = Lbl(name); nl.AutoSize = false; nl.Width = S(80);
            Label vl = Lbl(t.Value + "%"); vl.AutoSize = false; vl.Width = S(50);
            t.ValueChanged += delegate { vl.Text = t.Value + "%"; };
            tb = t;
            return Row(nl, t, vl);
        }

        Button ColorBtn(string text, Color col)
        {
            Button b = new Button(); b.Text = text; b.Size = new Size(S(110), S(30)); b.Margin = new Padding(3, S(2), 6, S(2));
            b.UseVisualStyleBackColor = false; b.BackColor = col; Contrast(b);
            b.Click += delegate
            {
                using (ColorDialog cd = new ColorDialog())
                {
                    cd.Color = b.BackColor; cd.FullOpen = true;
                    if (cd.ShowDialog(this) == DialogResult.OK) { b.BackColor = cd.Color; Contrast(b); }
                }
            };
            return b;
        }
        static void Contrast(Button b)
        {
            Color k = b.BackColor;
            b.ForeColor = (k.R * 0.3 + k.G * 0.59 + k.B * 0.11) > 140 ? Color.Black : Color.White;
        }

        // ---- tab: clock
        TabPage BuildClockTab()
        {
            TabPage tp = new TabPage("Clock");
            FlowLayoutPanel f = Page();
            cb24 = CB("Use 24-hour time", c.H24);
            cbAnim = CB("Flip animation", c.Animate);
            cbDate = CB("Show the date under the clock", c.ShowDate);
            cmbDate = new ComboBox(); cmbDate.DropDownStyle = ComboBoxStyle.DropDown; cmbDate.Width = S(220);
            cmbDate.Items.AddRange(new object[] { "dddd, d MMMM yyyy", "dddd, MMMM d", "ddd d MMM yyyy", "dd/MM/yyyy", "d MMMM yyyy" });
            cmbDate.Text = c.DateFmt;
            bBg = ColorBtn("Background", c.Bg);
            bTile = ColorBtn("Tiles", c.Tile);
            bDigit = ColorBtn("Digits / text", c.Digit);

            f.Controls.Add(SliderRow("Clock size", 30, 150, c.ClockScale, out tbClock));
            f.Controls.Add(SliderRow("Date size", 50, 250, c.DateScale, out tbDate));
            f.Controls.Add(Note("100% is the default. The clock is always kept within the screen, so very large values stop growing once it fills the display."));
            f.Controls.Add(cb24); f.Controls.Add(cbAnim); f.Controls.Add(cbDate);
            f.Controls.Add(Row(Lbl("Date format:"), cmbDate));
            f.Controls.Add(Note("Standard .NET patterns: dddd = weekday, d = day, MMMM = month, yyyy = year."));
            f.Controls.Add(Row(Lbl("Colors:"), bBg, bTile, bDigit));
            f.Controls.Add(Btn("Reset sizes && colors", 150, delegate
            {
                Cfg d = new Cfg();
                tbClock.Value = 100; tbDate.Value = 100;
                bBg.BackColor = d.Bg; bTile.BackColor = d.Tile; bDigit.BackColor = d.Digit;
                Contrast(bBg); Contrast(bTile); Contrast(bDigit);
            }));
            f.Controls.Add(Note("Tip: use the \"Run clock now\" button on the Screen saver tab to try your changes."));
            tp.Controls.Add(f);
            return tp;
        }

        // ---- tab: displays
        TabPage BuildDisplayTab()
        {
            TabPage tp = new TabPage("Displays");
            FlowLayoutPanel f = Page();
            f.Controls.Add(Note("Pick a resolution and orientation for each screen, then press Apply. Windows asks you to confirm; if you don't answer within 15 seconds the old setting comes back."));
            dispHost = new FlowLayoutPanel();
            dispHost.FlowDirection = FlowDirection.TopDown; dispHost.WrapContents = false; dispHost.AutoSize = true; dispHost.Margin = new Padding(0);
            f.Controls.Add(dispHost);
            f.Controls.Add(Row(
                Btn("Refresh", 90, delegate { BuildDisplays(); }),
                Btn("Windows display settings...", 200, delegate { try { Process.Start("ms-settings:display"); } catch { } })));
            tp.Controls.Add(f);
            BuildDisplays();
            return tp;
        }

        void BuildDisplays()
        {
            dispHost.Controls.Clear();
            foreach (MonInfo mon in Disp.Monitors())
            {
                MonInfo m = mon;
                List<Size> modes = Disp.Modes(m);
                int curOri = m.Cur.dmDisplayOrientation;
                bool curPort = curOri == 1 || curOri == 3;
                int cw = Math.Max(m.Cur.dmPelsWidth, m.Cur.dmPelsHeight), ch = Math.Min(m.Cur.dmPelsWidth, m.Cur.dmPelsHeight);
                if (!modes.Contains(new Size(cw, ch))) modes.Insert(0, new Size(cw, ch));

                GroupBox gb = new GroupBox(); gb.Text = m.Label; gb.Size = new Size(S(510), S(112)); gb.Margin = new Padding(3, 3, 3, S(8));

                Label l1 = new Label(); l1.Text = "Resolution"; l1.AutoSize = true; l1.Location = new Point(S(14), S(33));
                ComboBox cr = new ComboBox(); cr.DropDownStyle = ComboBoxStyle.DropDownList; cr.Location = new Point(S(95), S(29)); cr.Width = S(160);
                foreach (Size z in modes) cr.Items.Add(z.Width + " x " + z.Height);
                cr.SelectedIndex = modes.IndexOf(new Size(cw, ch));

                Label l2 = new Label(); l2.Text = "Orientation"; l2.AutoSize = true; l2.Location = new Point(S(14), S(71));
                ComboBox co = new ComboBox(); co.DropDownStyle = ComboBoxStyle.DropDownList; co.Location = new Point(S(95), S(67)); co.Width = S(160);
                co.Items.AddRange(new object[] { "Landscape", "Portrait", "Landscape (flipped)", "Portrait (flipped)" });
                co.SelectedIndex = Math.Max(0, Math.Min(3, curOri));

                Button ap = new Button(); ap.Text = "Apply"; ap.Size = new Size(S(100), S(34)); ap.Location = new Point(S(290), S(46));
                ap.Click += delegate
                {
                    if (cr.SelectedIndex < 0 || co.SelectedIndex < 0) return;
                    Size z = modes[cr.SelectedIndex];
                    string err = Disp.Apply(m, z.Width, z.Height, co.SelectedIndex);
                    if (err != null) { MessageBox.Show(this, err, "Flip Clock", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                    using (KeepDialog kd = new KeepDialog())
                        if (kd.ShowDialog() != DialogResult.Yes) Disp.Revert(m);
                    BuildDisplays();
                };
                gb.Controls.Add(l1); gb.Controls.Add(cr); gb.Controls.Add(l2); gb.Controls.Add(co); gb.Controls.Add(ap);
                dispHost.Controls.Add(gb);
            }
        }

        // ---- tab: screen saver
        TabPage BuildSaverTab()
        {
            TabPage tp = new TabPage("Screen saver");
            FlowLayoutPanel f = Page();

            clb = new CheckedListBox(); clb.CheckOnClick = true; clb.Size = new Size(S(500), S(70)); clb.Margin = new Padding(3, 3, 3, S(2));
            int n = 1;
            foreach (Screen s in Screen.AllScreens)
            {
                screenDevs.Add(s.DeviceName);
                clb.Items.Add("Display " + n + "  (" + s.Bounds.Width + " x " + s.Bounds.Height + ")" + (s.Primary ? "  main" : ""), c.ShowOn(s.DeviceName));
                n++;
            }
            nud = new NumericUpDown(); nud.Minimum = 1; nud.Maximum = 999; nud.Width = S(60);
            nud.Value = Math.Max(1, Math.Min(999, c.Minutes));
            cbSecure = CB("On resume, show the sign-in screen", c.Secure);

            f.Controls.Add(Lbl("Show the clock on these screens (unticked screens go black):"));
            f.Controls.Add(clb);
            f.Controls.Add(Row(Lbl("Start after"), nud, Lbl("minutes of inactivity")));
            f.Controls.Add(cbSecure);
            f.Controls.Add(Row(
                Btn("Set as my screen saver", 170, delegate { SetSaver(); }),
                Btn("Turn screen saver off", 160, delegate { RemoveSaver(); })));
            f.Controls.Add(Row(
                Btn("Preview (saver mode)", 170, delegate { Launch("/s"); }),
                Btn("Run clock now (Esc to close)", 190, delegate { Launch("/run"); })));
            f.Controls.Add(Note("Saver mode closes on any key, click or mouse movement, so the preview disappears as soon as you touch the mouse. \"Run clock now\" stays up until you press Esc or click."));
            tp.Controls.Add(f);
            return tp;
        }

        // ---- actions
        void Collect()
        {
            c.H24 = cb24.Checked; c.Animate = cbAnim.Checked; c.ShowDate = cbDate.Checked;
            c.DateFmt = cmbDate.Text.Trim().Length > 0 ? cmbDate.Text.Trim() : "dddd, d MMMM yyyy";
            c.Bg = bBg.BackColor; c.Tile = bTile.BackColor; c.Digit = bDigit.BackColor;
            c.Minutes = (int)nud.Value; c.Secure = cbSecure.Checked;
            c.ClockScale = tbClock.Value; c.DateScale = tbDate.Value;
            List<string> sel = new List<string>();
            for (int i = 0; i < clb.Items.Count; i++) if (clb.GetItemChecked(i)) sel.Add(screenDevs[i]);
            c.Screens = (sel.Count == 0 || sel.Count == clb.Items.Count) ? "" : string.Join(",", sel.ToArray());
        }

        void Launch(string arg)
        {
            Collect(); c.Save();
            try { Process.Start(Application.ExecutablePath, arg); } catch { }
        }

        void SetSaver()
        {
            Collect(); c.Save();
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FlipClock");
                Directory.CreateDirectory(dir);
                string target = Path.Combine(dir, "FlipClock.scr");
                if (!string.Equals(Path.GetFullPath(Application.ExecutablePath), target, StringComparison.OrdinalIgnoreCase))
                    File.Copy(Application.ExecutablePath, target, true);

                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Control Panel\Desktop"))
                {
                    k.SetValue("SCRNSAVE.EXE", target, RegistryValueKind.String);
                    k.SetValue("ScreenSaveActive", "1", RegistryValueKind.String);
                    k.SetValue("ScreenSaveTimeOut", (c.Minutes * 60).ToString(), RegistryValueKind.String);
                    k.SetValue("ScreenSaverIsSecure", c.Secure ? "1" : "0", RegistryValueKind.String);
                }
                Native.SystemParametersInfo(0x000F, (uint)(c.Minutes * 60), IntPtr.Zero, 0x3);   // timeout
                Native.SystemParametersInfo(0x0077, c.Secure ? 1u : 0u, IntPtr.Zero, 0x3);       // secure
                Native.SystemParametersInfo(0x0011, 1, IntPtr.Zero, 0x3);                        // active
                status.Text = "Screen saver set.";
                MessageBox.Show(this, "Flip Clock is now your screen saver (starts after " + c.Minutes + " min).\n\nIf it doesn't trigger right away, sign out and back in once.",
                    "Flip Clock", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Couldn't set the screen saver:\n" + ex.Message, "Flip Clock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void RemoveSaver()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Control Panel\Desktop"))
                {
                    k.SetValue("ScreenSaveActive", "0", RegistryValueKind.String);
                    k.DeleteValue("SCRNSAVE.EXE", false);
                }
                Native.SystemParametersInfo(0x0011, 0, IntPtr.Zero, 0x3);
                status.Text = "Screen saver turned off.";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Flip Clock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
