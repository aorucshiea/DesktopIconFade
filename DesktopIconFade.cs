// ============================================================
//  DesktopIconFade  v3
//
//  Trigger : mouse ON the desktop  -> icons fade in
//            mouse ON any window   -> icons fade out
//  No delay: the fade starts the instant the cursor leaves the desktop
//  Modes   : fade (default) / instant  - switchable in Settings
//
//  v1/v2 tried to make the desktop icon view itself layered. That is a dead
//  end on this machine: a layered child window does not composite what its
//  parent painted, so the wallpaper turned black (v1) and a colour key on
//  the icon view background was ignored, leaving a magenta screen (v2).
//
//  v3 never touches the icon view. It puts a click-through window that
//  paints the current wallpaper directly ABOVE the desktop and BELOW every
//  other window, then animates that window's opacity:
//      opacity 0   -> icons fully visible
//      opacity 255 -> icons fully covered, desktop looks like bare wallpaper
//  The icon view keeps its native rendering the whole time.
//
//  Requirement for the fade: the desktop background must be a plain picture
//  (BackgroundType = 0) or a solid colour (= 1). Slideshow / Windows
//  Spotlight / dynamic wallpaper apps cannot be reproduced, so the program
//  falls back to instant hide/show and says so in a balloon.
//
//  Build : double-click build.cmd
//  Run   : DesktopIconFade.exe        (tray icon, right-click for menu)
//  Reset : DesktopIconFade.exe --reset
// ============================================================

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DesktopIconFade
{
    static class Native
    {
        public const int WS_EX_LAYERED = 0x00080000;
        public const int WS_EX_TRANSPARENT = 0x00000020;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_NOACTIVATE = 0x08000000;

        public const int SW_HIDE = 0;
        public const int SW_SHOW = 5;
        public const int SW_SHOWNOACTIVATE = 4;

        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOACTIVATE = 0x0010;

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter,
                                                 string lpszClass, string lpszWindow);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern IntPtr GetParent(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        public static extern IntPtr WindowFromPoint(POINT Point);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
                                               int X, int Y, int cx, int cy, uint uFlags);
    }

    static class Desktop
    {
        // Icon view: Progman\SHELLDLL_DefView\SysListView32 (or under a WorkerW)
        public static IntPtr Find()
        {
            IntPtr progman = Native.FindWindow("Progman", null);
            if (progman != IntPtr.Zero)
            {
                IntPtr defView = Native.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (defView != IntPtr.Zero)
                {
                    IntPtr lv = Native.FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
                    if (lv != IntPtr.Zero) return lv;
                }
            }

            IntPtr found = IntPtr.Zero;
            Native.EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                IntPtr dv = Native.FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (dv != IntPtr.Zero)
                {
                    IntPtr lv = Native.FindWindowEx(dv, IntPtr.Zero, "SysListView32", null);
                    if (lv != IntPtr.Zero) { found = lv; return false; }
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        public static IntPtr FindProgman()
        {
            return Native.FindWindow("Progman", null);
        }

        // our own cover windows must never count as "a window"
        static List<IntPtr> ignore = new List<IntPtr>();

        public static void AddIgnore(IntPtr h)
        {
            if (h != IntPtr.Zero && !ignore.Contains(h)) ignore.Add(h);
        }

        public static void ClearIgnore()
        {
            ignore.Clear();
        }

        static bool IsDesktopOrTaskbarClass(IntPtr h)
        {
            StringBuilder sb = new StringBuilder(64);
            Native.GetClassName(h, sb, 64);
            string cls = sb.ToString();

            return cls == "Progman"
                || cls == "WorkerW"
                || cls == "SHELLDLL_DefView"
                || cls == "SysListView32"
                || cls == "Shell_TrayWnd"          // taskbar
                || cls == "TrayNotifyWnd"          // notification area
                || cls == "TrayClockWClass"        // clock
                || cls == "MSTaskListWClass"       // task buttons
                || cls == "TrayShowDesktopButton"; // show desktop button
        }

        public static bool CursorOnDesktop()
        {
            Native.POINT p;
            if (!Native.GetCursorPos(out p)) return true;
            IntPtr h = Native.WindowFromPoint(p);
            if (h == IntPtr.Zero) return true;

            // Walk up the parent chain: the taskbar's children (start button,
            // clock, tray icons) must count as "not a window" too.
            IntPtr cur = h;
            for (int i = 0; i < 8 && cur != IntPtr.Zero; i++)
            {
                if (ignore.Contains(cur)) return true;
                if (IsDesktopOrTaskbarClass(cur)) return true;
                cur = Native.GetParent(cur);
            }
            return false;
        }

        public static void ShowNative(IntPtr h)
        {
            if (h != IntPtr.Zero && Native.IsWindow(h)) Native.ShowWindow(h, Native.SW_SHOW);
        }

        public static void HideNative(IntPtr h)
        {
            if (h != IntPtr.Zero && Native.IsWindow(h)) Native.ShowWindow(h, Native.SW_HIDE);
        }
    }

    static class Wallpaper
    {
        // Reads exactly what the desktop itself uses, so the cover matches.
        public static bool TryLoad(out Image img, out Color back, out int style, out bool tile)
        {
            img = null;
            back = Color.Black;
            style = 10;
            tile = false;

            try
            {
                int bgType = 0;
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Explorer\Wallpapers", false))
                {
                    if (k != null)
                    {
                        object v = k.GetValue("BackgroundType");
                        if (v != null) bgType = Convert.ToInt32(v);
                    }
                }

                if (bgType == 1)
                {
                    // solid colour
                    using (RegistryKey c = Registry.CurrentUser.OpenSubKey(@"Control Panel\Colors", false))
                    {
                        string s = (c == null) ? null : (c.GetValue("Background") as string);
                        if (!string.IsNullOrEmpty(s))
                        {
                            string[] parts = s.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                            if (parts.Length >= 3)
                            {
                                int r = int.Parse(parts[0]);
                                int g = int.Parse(parts[1]);
                                int b = int.Parse(parts[2]);
                                back = Color.FromArgb(r, g, b);
                                return true;
                            }
                        }
                    }
                    return false;
                }

                if (bgType != 0) return false;   // slideshow / spotlight: cannot reproduce

                string path = null;
                string tileStr = null;
                int st = 10;
                using (RegistryKey d = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", false))
                {
                    if (d == null) return false;
                    path = d.GetValue("Wallpaper") as string;
                    object sv = d.GetValue("WallpaperStyle");
                    if (sv != null) st = Convert.ToInt32(sv);
                    tileStr = d.GetValue("TileWallpaper") as string;
                }

                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;

                // copy into memory so the file is not kept locked
                using (Image tmp = Image.FromFile(path))
                {
                    img = new Bitmap(tmp);
                }
                style = st;
                tile = (tileStr == "1");
                return true;
            }
            catch
            {
                if (img != null) { img.Dispose(); img = null; }
                return false;
            }
        }
    }

    class Overlay : Form
    {
        Image img;
        Color back;
        int style;
        bool tile;

        public Overlay(Rectangle bounds, Image img, Color back, int style, bool tile)
        {
            this.img = img;
            this.back = back;
            this.style = style;
            this.tile = tile;

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Bounds = bounds;
            TopMost = false;
            Opacity = 0;
            SetStyle(ControlStyles.AllPaintingInWmPaint
                   | ControlStyles.UserPaint
                   | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_LAYERED
                            | Native.WS_EX_TRANSPARENT
                            | Native.WS_EX_TOOLWINDOW
                            | Native.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.Clear(back);

            if (img == null) return;

            Rectangle b = ClientRectangle;
            int iw = img.Width;
            int ih = img.Height;
            if (iw <= 0 || ih <= 0) return;

            if (tile)
            {
                for (int y = 0; y < b.Height; y += ih)
                    for (int x = 0; x < b.Width; x += iw)
                        g.DrawImage(img, x, y);
                return;
            }

            if (style == 2)                       // stretch
            {
                g.DrawImage(img, b);
                return;
            }

            double sx = (double)b.Width / iw;
            double sy = (double)b.Height / ih;
            double s;
            if (style == 6) s = Math.Min(sx, sy);        // fit
            else if (style == 0) s = 1.0;                // centre, native size
            else s = Math.Max(sx, sy);                   // fill / span

            int w = (int)Math.Round(iw * s);
            int h = (int)Math.Round(ih * s);
            int x0 = (b.Width - w) / 2;
            int y0 = (b.Height - h) / 2;
            g.DrawImage(img, new Rectangle(x0, y0, w, h));
        }
    }

    class SettingsForm : Form
    {
        public bool Enabled;
        public bool Fade;
        public double Seconds;
        public double Delay;
        public bool Startup;

        CheckBox cbEnable;
        ComboBox cbMode;
        NumericUpDown nudSeconds;
        NumericUpDown nudDelay;
        CheckBox cbStartup;

        public SettingsForm(bool enabled, bool fade, double seconds, double delay, bool startup)
        {
            Enabled = enabled; Fade = fade; Seconds = seconds; Delay = delay; Startup = startup;

            Text = "\u684C\u9762\u56FE\u6807\u6E10\u9690";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(360, 244);

            Label hint = new Label();
            hint.Text = "\u9F20\u6807\u5728\u684C\u9762\u65F6\u663E\u793A\u56FE\u6807\uFF0C\u79FB\u5230\u7A97\u53E3\u4E0A\u65F6\u9690\u85CF";
            hint.Location = new Point(14, 12);
            hint.Size = new Size(330, 32);
            hint.ForeColor = Color.FromArgb(90, 90, 90);
            Controls.Add(hint);

            cbEnable = new CheckBox();
            cbEnable.Text = "\u542F\u7528\u81EA\u52A8\u9690\u85CF";
            cbEnable.Location = new Point(14, 52);
            cbEnable.Size = new Size(200, 22);
            cbEnable.Checked = enabled;
            Controls.Add(cbEnable);

            Label lMode = new Label();
            lMode.Text = "\u9690\u85CF\u65B9\u5F0F";
            lMode.Location = new Point(14, 88);
            lMode.Size = new Size(90, 20);
            Controls.Add(lMode);

            cbMode = new ComboBox();
            cbMode.DropDownStyle = ComboBoxStyle.DropDownList;
            cbMode.Location = new Point(112, 85);
            cbMode.Size = new Size(160, 22);
            cbMode.Items.Add("\u6DE1\u5165\u6DE1\u51FA");
            cbMode.Items.Add("\u77AC\u95F4\u9690\u85CF");
            cbMode.SelectedIndex = fade ? 0 : 1;
            Controls.Add(cbMode);

            Label lTime = new Label();
            lTime.Text = "\u6DE1\u5165\u6DE1\u51FA\u65F6\u95F4";
            lTime.Location = new Point(14, 120);
            lTime.Size = new Size(90, 20);
            Controls.Add(lTime);

            nudSeconds = new NumericUpDown();
            nudSeconds.DecimalPlaces = 1;
            nudSeconds.Increment = 0.1m;
            nudSeconds.Minimum = 0.1m;
            nudSeconds.Maximum = 10.0m;
            nudSeconds.Value = (decimal)seconds;
            nudSeconds.Location = new Point(112, 117);
            nudSeconds.Size = new Size(80, 22);
            Controls.Add(nudSeconds);

            Label lUnit = new Label();
            lUnit.Text = "\u79D2";
            lUnit.Location = new Point(198, 120);
            lUnit.Size = new Size(30, 20);
            Controls.Add(lUnit);

            Label lDelay = new Label();
            lDelay.Text = "\u79BB\u5F00\u540E\u5EF6\u8FDF";
            lDelay.Location = new Point(14, 152);
            lDelay.Size = new Size(90, 20);
            Controls.Add(lDelay);

            nudDelay = new NumericUpDown();
            nudDelay.DecimalPlaces = 1;
            nudDelay.Increment = 0.1m;
            nudDelay.Minimum = 0.0m;
            nudDelay.Maximum = 10.0m;
            nudDelay.Value = (decimal)delay;
            nudDelay.Location = new Point(112, 149);
            nudDelay.Size = new Size(80, 22);
            Controls.Add(nudDelay);

            Label lUnit2 = new Label();
            lUnit2.Text = "\u79D2";
            lUnit2.Location = new Point(198, 152);
            lUnit2.Size = new Size(30, 20);
            Controls.Add(lUnit2);

            cbStartup = new CheckBox();
            cbStartup.Text = "\u5F00\u673A\u81EA\u52A8\u542F\u52A8";
            cbStartup.Location = new Point(14, 184);
            cbStartup.Size = new Size(200, 22);
            cbStartup.Checked = startup;
            Controls.Add(cbStartup);

            Button ok = new Button();
            ok.Text = "\u786E\u5B9A";
            ok.DialogResult = DialogResult.OK;
            ok.Location = new Point(178, 210);
            ok.Size = new Size(80, 26);
            Controls.Add(ok);

            Button cancel = new Button();
            cancel.Text = "\u53D6\u6D88";
            cancel.DialogResult = DialogResult.Cancel;
            cancel.Location = new Point(266, 210);
            cancel.Size = new Size(80, 26);
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
        }

        public void Apply()
        {
            Enabled = cbEnable.Checked;
            Fade = (cbMode.SelectedIndex == 0);
            Seconds = (double)nudSeconds.Value;
            Delay = (double)nudDelay.Value;
            Startup = cbStartup.Checked;
        }
    }

    class TrayContext : ApplicationContext
    {
        const string RUN_KEY = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RUN_NAME = "DesktopIconFade";
        const int TIMER_MS = 30;
        const int COVER_MAX = 255;   // overlay fully opaque -> icons covered
        const int COVER_MIN = 0;     // overlay invisible -> icons visible

        NotifyIcon tray;
        Bitmap trayBitmap;
        ContextMenu menu;
        System.Windows.Forms.Timer timer;

        IntPtr hIcon = IntPtr.Zero;
        DateTime lastFind = DateTime.MinValue;

        bool enabled = true;
        bool fadeMode = true;          // default: fade
        double fadeSeconds = 1.0;      // how long one fade takes
        double hideDelay = 1.0;        // how long the cursor must stay off the desktop
        bool pendingHide = false;
        DateTime hideAt = DateTime.MinValue;
        bool iconsShown = true;
        bool animating = false;
        int cover = COVER_MIN;         // current overlay opacity 0..255
        int animTarget = COVER_MIN;

        List<Overlay> overlays = new List<Overlay>();
        Image wpImg = null;
        bool overlayUsable = false;
        bool overlayChecked = false;
        bool overlayShown = false;

        DateTime forceShowUntil = DateTime.MinValue;
        DateTime forceHideUntil = DateTime.MinValue;

        public TrayContext()
        {
            LoadConfig();
            BuildMenu();
            BuildTray();

            timer = new System.Windows.Forms.Timer();
            timer.Interval = TIMER_MS;
            timer.Tick += OnTick;
            timer.Start();

            Application.ApplicationExit += delegate { Shutdown(); };
            AppDomain.CurrentDomain.ProcessExit += delegate { Shutdown(); };
        }

        // ---------------- tray ----------------

        void BuildTray()
        {
            trayBitmap = new Bitmap(16, 16);
            using (Graphics g = Graphics.FromImage(trayBitmap))
            {
                g.Clear(Color.Transparent);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(96, 165, 235)))
                    g.FillRectangle(b, 1, 3, 14, 9);
                using (Pen p = new Pen(Color.FromArgb(232, 238, 248), 1f))
                {
                    g.DrawRectangle(p, 1, 3, 14, 9);
                    g.DrawLine(p, 5, 13, 11, 13);
                    g.DrawLine(p, 8, 12, 8, 13);
                }
            }

            tray = new NotifyIcon();
            tray.Icon = Icon.FromHandle(trayBitmap.GetHicon());
            tray.Text = "\u684C\u9762\u56FE\u6807\u6E10\u9690";
            tray.ContextMenu = menu;
            tray.Visible = true;
            tray.DoubleClick += delegate { OpenSettings(); };
        }

        void BuildMenu()
        {
            menu = new ContextMenu();

            MenuItem miSettings = new MenuItem("\u8BBE\u7F6E");
            miSettings.Click += delegate { OpenSettings(); };
            menu.MenuItems.Add(miSettings);

            MenuItem miShow = new MenuItem("\u7ACB\u5373\u663E\u793A\u56FE\u6807");
            miShow.Click += delegate { forceHideUntil = DateTime.MinValue; forceShowUntil = DateTime.Now.AddSeconds(10); };
            menu.MenuItems.Add(miShow);

            MenuItem miHide = new MenuItem("\u7ACB\u5373\u9690\u85CF\u56FE\u6807");
            miHide.Click += delegate { forceShowUntil = DateTime.MinValue; forceHideUntil = DateTime.Now.AddSeconds(10); };
            menu.MenuItems.Add(miHide);

            menu.MenuItems.Add(new MenuItem("-"));

            MenuItem miReset = new MenuItem("\u6062\u590D\u9ED8\u8BA4\u663E\u793A");
            miReset.Click += delegate { RestoreAll(); };
            menu.MenuItems.Add(miReset);

            menu.MenuItems.Add(new MenuItem("-"));

            MenuItem miExit = new MenuItem("\u9000\u51FA");
            miExit.Click += delegate { ExitThread(); };
            menu.MenuItems.Add(miExit);
        }

        void OpenSettings()
        {
            using (SettingsForm f = new SettingsForm(enabled, fadeMode, fadeSeconds, hideDelay, IsStartupEnabled()))
            {
                if (f.ShowDialog() == DialogResult.OK)
                {
                    f.Apply();
                    enabled = f.Enabled;
                    fadeMode = f.Fade;
                    fadeSeconds = f.Seconds;
                    hideDelay = f.Delay;
                    if (f.Startup != IsStartupEnabled()) SetStartup(f.Startup);
                    SaveConfig();
                }
            }
        }

        // ---------------- overlay ----------------

        bool EnsureOverlay()
        {
            if (overlayUsable) return true;
            if (overlayChecked) return false;
            overlayChecked = true;

            Color back;
            int style;
            bool tile;
            Image img;
            if (!Wallpaper.TryLoad(out img, out back, out style, out tile)) return false;

            IntPtr progman = Desktop.FindProgman();
            if (progman == IntPtr.Zero)
            {
                img.Dispose();
                return false;
            }

            wpImg = img;
            try
            {
                foreach (Screen s in Screen.AllScreens)
                {
                    Overlay o = new Overlay(s.Bounds, wpImg, back, style, tile);
                    IntPtr h = o.Handle;          // force handle creation
                    o.Opacity = 0;
                    Desktop.AddIgnore(h);
                    // created hidden; only shown while a cover is needed
                    Native.ShowWindow(h, Native.SW_HIDE);
                    overlays.Add(o);
                }
                overlayUsable = true;
                return true;
            }
            catch
            {
                DisposeOverlays();
                return false;
            }
        }

        // Show the cover without activating it and pin it directly above the
        // desktop, i.e. below every other window. WinForms Show() would raise
        // the window to the top and cover the user's applications.
        void ShowOverlays()
        {
            IntPtr progman = Desktop.FindProgman();
            foreach (Overlay ov in overlays)
            {
                Native.ShowWindow(ov.Handle, Native.SW_SHOWNOACTIVATE);
                if (progman != IntPtr.Zero)
                {
                    Native.SetWindowPos(ov.Handle, progman, 0, 0, 0, 0,
                                        Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                }
            }
            overlayShown = true;
        }

        void PinOverlays()
        {
            if (!overlayShown) return;
            IntPtr progman = Desktop.FindProgman();
            if (progman == IntPtr.Zero) return;
            foreach (Overlay ov in overlays)
            {
                Native.SetWindowPos(ov.Handle, progman, 0, 0, 0, 0,
                                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            }
        }

        void SetCover(int value)
        {
            cover = value;
            if (!overlayShown) ShowOverlays(); else PinOverlays();

            double o = value / 255.0;
            foreach (Overlay ov in overlays) ov.Opacity = o;
        }

        void HideOverlays()
        {
            foreach (Overlay ov in overlays)
            {
                try { Native.ShowWindow(ov.Handle, Native.SW_HIDE); }
                catch { }
            }
            overlayShown = false;
        }

        void DisposeOverlays()
        {
            foreach (Overlay ov in overlays)
            {
                try { ov.Close(); ov.Dispose(); }
                catch { }
            }
            overlays.Clear();
            Desktop.ClearIgnore();
            if (wpImg != null) { wpImg.Dispose(); wpImg = null; }
            overlayUsable = false;
        }

        // ---------------- main loop ----------------

        void OnTick(object sender, EventArgs e)
        {
            try
            {
                Tick();
            }
            catch (Exception ex)
            {
                LogError(ex);
                try { RestoreAll(); }
                catch { }
                fadeMode = false;   // fall back to the safe instant mode
                try
                {
                    tray.ShowBalloonTip(5000, "\u684C\u9762\u56FE\u6807\u6E10\u9690",
                        "\u58C1\u7EB8\u4E0D\u53EF\u7528\uFF0C\u5DF2\u9000\u56DE\u77AC\u95F4\u9690\u85CF",
                        ToolTipIcon.Warning);
                }
                catch { }
            }
        }

        void Tick()
        {
            if (hIcon == IntPtr.Zero || !Native.IsWindow(hIcon))
            {
                animating = false;
                iconsShown = true;
                cover = COVER_MIN;
                if ((DateTime.Now - lastFind).TotalMilliseconds > 800)
                {
                    lastFind = DateTime.Now;
                    hIcon = Desktop.Find();
                }
                if (hIcon == IntPtr.Zero) return;
            }

            bool wantShow;
            DateTime now = DateTime.Now;
            bool forced = (now < forceShowUntil) || (now < forceHideUntil);
            if (now < forceShowUntil) wantShow = true;
            else if (now < forceHideUntil) wantShow = false;
            else if (!enabled) wantShow = true;
            else wantShow = Desktop.CursorOnDesktop();

            // hide only after the cursor has stayed off the desktop for hideDelay;
            // showing is always immediate
            if (wantShow)
            {
                pendingHide = false;
            }
            else if (!pendingHide)
            {
                pendingHide = true;
                hideAt = now.AddSeconds(hideDelay);
            }
            bool allowHide = !wantShow && (forced || now >= hideAt);

            bool useFade = fadeMode && EnsureOverlay();

            if (!useFade)
            {
                // instant mode: plain show/hide, overlay parked
                if (animating) { animating = false; cover = COVER_MIN; }
                HideOverlays();
                if (wantShow && !iconsShown)
                {
                    Desktop.ShowNative(hIcon);
                    iconsShown = true;
                }
                else if (!wantShow && iconsShown && allowHide)
                {
                    Desktop.HideNative(hIcon);
                    iconsShown = false;
                    pendingHide = false;
                }
                return;
            }

            if (animating)
            {
                StepAnimation();
                return;
            }

            if (overlayShown) PinOverlays();   // keep the cover under every app window

            if (wantShow == iconsShown) return;
            if (!wantShow && !allowHide) return;   // still waiting out the delay

            pendingHide = false;
            if (wantShow)
            {
                // icons first, still under the opaque cover, then fade the cover away
                Desktop.ShowNative(hIcon);
                animTarget = COVER_MIN;
            }
            else
            {
                animTarget = COVER_MAX;
            }
            animating = true;
        }

        // alpha step per tick for the configured fade duration
        int StepNow()
        {
            int frames = (int)Math.Round(fadeSeconds * 1000.0 / TIMER_MS);
            if (frames < 1) frames = 1;
            int s = (int)Math.Round(255.0 / frames);
            if (s < 1) s = 1;
            return s;
        }

        void StepAnimation()
        {
            int s = StepNow();
            if (cover < animTarget) cover = Math.Min(cover + s, animTarget);
            else if (cover > animTarget) cover = Math.Max(cover - s, animTarget);

            SetCover(cover);

            if (cover != animTarget) return;

            animating = false;
            if (animTarget == COVER_MAX)
            {
                Desktop.HideNative(hIcon);   // fully covered -> icons cannot be clicked
                iconsShown = false;
            }
            else
            {
                HideOverlays();              // cover gone, icons are native again
                iconsShown = true;
            }
        }

        void RestoreAll()
        {
            animating = false;
            cover = COVER_MIN;
            HideOverlays();
            Desktop.ShowNative(hIcon);
            iconsShown = true;
            forceHideUntil = DateTime.MinValue;
        }

        // ---------------- error log ----------------

        static void LogError(Exception ex)
        {
            try
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "DesktopIconFade");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "error.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + ex.ToString() +
                    Environment.NewLine);
            }
            catch { }
        }

        // ---------------- config ----------------

        static string ConfigPath()
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "DesktopIconFade");
            try { Directory.CreateDirectory(dir); }
            catch { }
            return Path.Combine(dir, "config.ini");
        }

        void LoadConfig()
        {
            try
            {
                string p = ConfigPath();
                if (!File.Exists(p)) return;
                foreach (string raw in File.ReadAllLines(p))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string v = line.Substring(eq + 1).Trim();
                    if (k == "enabled") enabled = (v == "1");
                    else if (k == "mode") fadeMode = (v != "instant");
                    else if (k == "fade")
                    {
                        double d;
                        if (double.TryParse(v, System.Globalization.NumberStyles.Float,
                                            System.Globalization.CultureInfo.InvariantCulture, out d)
                            && d >= 0.1 && d <= 10.0) fadeSeconds = d;
                    }
                    else if (k == "delay")
                    {
                        double d;
                        if (double.TryParse(v, System.Globalization.NumberStyles.Float,
                                            System.Globalization.CultureInfo.InvariantCulture, out d)
                            && d >= 0.0 && d <= 10.0) hideDelay = d;
                    }
                    else if (k == "step")
                    {
                        // legacy key: convert the old per-tick step into a duration
                        int n;
                        if (int.TryParse(v, out n) && n >= 1 && n <= 255)
                        {
                            double d = (254.0 / n) * TIMER_MS / 1000.0;
                            if (d < 0.1) d = 0.1;
                            if (d > 10.0) d = 10.0;
                            fadeSeconds = d;
                        }
                    }
                }
            }
            catch { }
        }

        void SaveConfig()
        {
            try
            {
                File.WriteAllLines(ConfigPath(), new string[]
                {
                    "# DesktopIconFade config",
                    "enabled=" + (enabled ? "1" : "0"),
                    "mode=" + (fadeMode ? "fade" : "instant"),
                    "fade=" + fadeSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "delay=" + hideDelay.ToString(System.Globalization.CultureInfo.InvariantCulture)
                });
            }
            catch { }
        }

        // ---------------- startup ----------------

        static bool IsStartupEnabled()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RUN_KEY, false))
                {
                    if (k == null) return false;
                    return k.GetValue(RUN_NAME) != null;
                }
            }
            catch { return false; }
        }

        static void SetStartup(bool on)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RUN_KEY, true))
                {
                    if (k == null) return;
                    if (on) k.SetValue(RUN_NAME, "\"" + Application.ExecutablePath + "\"");
                    else k.DeleteValue(RUN_NAME, false);
                }
            }
            catch { }
        }

        // ---------------- shutdown ----------------

        void Shutdown()
        {
            try
            {
                if (timer != null) timer.Stop();
                animating = false;
                RestoreAll();
                DisposeOverlays();
                if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
                if (trayBitmap != null) { trayBitmap.Dispose(); trayBitmap = null; }
            }
            catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Shutdown();
            base.Dispose(disposing);
        }
    }

    static class Program
    {
        static Mutex mutex;

        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length > 0 && args[0].ToLowerInvariant() == "--reset")
            {
                Desktop.ShowNative(Desktop.Find());
                return;
            }

            bool created;
            mutex = new Mutex(true, "DesktopIconFade_SingleInstance", out created);
            if (!created) return;

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            AppDomain.CurrentDomain.UnhandledException += delegate
            {
                try { Desktop.ShowNative(Desktop.Find()); }
                catch { }
            };

            Application.Run(new TrayContext());
        }
    }
}
