// ============================================================
//  DesktopIconFade  v3.5
//
//  Trigger : mouse ON the desktop  -> icons fade in (after "showDelay")
//            mouse ON any window   -> icons fade out (after "hideDelay")
//            mouse ON the taskbar  -> NEUTRAL: neither shows nor hides
//  Modes   : fade (default) / instant  - switchable in Settings
//
//  Changelog 3.5
//   - context menus (class #32768), Win11 XAML popups / flyouts, tooltips,
//     shell flyouts (Start, search, quick settings, input panel) and tool
//     windows are explicitly ignored by the "desktop has no windows" test
//
//  Changelog 3.4
//   - added "double-click lock": when no application window is open,
//     double-clicking blank desktop space hides the icons; double-clicking
//     again brings them back. The chosen state is a FORCED state: it sticks
//     through cursor movement / auto show-hide delays until the next
//     double-click (or tray show/hide/reset, or exit)
//   - blank-space test uses the desktop list view's MSAA hit test, so a
//     double-click on an icon never toggles the lock
//   - the lock only engages when the desktop has no visible application
//     windows (minimised / tool / cloaked windows and shell windows such as
//     Progman, WorkerW and the taskbar do not count)
//
//  Changelog 3.3
//   - taskbar is now a neutral zone: dwelling on the taskbar no longer
//     makes hidden icons appear, and moving onto the taskbar does not
//     hide visible icons either (state stays as it was)
//   - the taskbar is matched by window rectangle, covering the Win11
//     search box, weather widget and tray islands
//
//  Changelog 3.2
//   - added "show delay": how long the cursor must stay on the desktop
//     before icons start to appear (default 0.7 s)
//   - fixed: icons kept flashing in and out while the cursor was inside an
//     Explorer folder window. The desktop test matched class names
//     (SHELLDLL_DefView / SysListView32) anywhere in the parent chain, and
//     Explorer windows contain those same classes. Only the top-level
//     window under the cursor decides now.
//
//  Changelog 3.1
//   - fixed: cover could stay visible forever after Explorer restarted
//   - rebuilds the cover when the wallpaper changes (e.g. Bing daily image)
//   - retries the cover when the background becomes a plain picture later
//   - DPI aware process so overlay bounds match physical pixels
//   - --reset now stops a running instance first, then restores icons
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
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("DesktopIconFade")]
[assembly: System.Reflection.AssemblyProduct("DesktopIconFade")]
[assembly: System.Reflection.AssemblyDescription("Fade desktop icons out when the cursor leaves the desktop")]
[assembly: System.Reflection.AssemblyVersion("1.3.1.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.3.1.0")]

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

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hWnd);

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
        public static extern IntPtr GetAncestor(IntPtr hWnd, uint gaFlags);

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

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        // ---- double-click lock support ----
        public const int WH_MOUSE_LL = 14;
        public const int WM_LBUTTONDOWN = 0x0201;
        public const int GWL_EXSTYLE = -20;
        public const int DWMWA_CLOAKED = 14;
        public const int SM_CXDOUBLECLK = 36;
        public const int SM_CYDOUBLECLK = 37;

        [StructLayout(LayoutKind.Sequential)]
        public struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        public delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn,
                                                     IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
        public static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll")]
        public static extern uint GetDoubleClickTime();

        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int nIndex);

        [DllImport("user32.dll")]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("dwmapi.dll")]
        public static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute,
                                                       out int pvAttribute, int cbAttribute);

        [DllImport("oleacc.dll")]
        public static extern int AccessibleObjectFromPoint(POINT pt, out IntPtr ppacc, IntPtr pvarChild);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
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

        const uint GA_ROOT = 2;

        static string ClassName(IntPtr h)
        {
            if (h == IntPtr.Zero) return "";
            StringBuilder sb = new StringBuilder(128);
            if (Native.GetClassName(h, sb, 128) == 0) return "";
            return sb.ToString();
        }

        static bool ClassIs(IntPtr h, string name)
        {
            if (h == IntPtr.Zero) return false;
            return ClassName(h) == name;
        }

        // Taskbar area (main + secondary monitors). On Windows 11 some
        // taskbar pieces (search box, weather widget, tray islands) are
        // separate top-level windows not rooted at Shell_TrayWnd, so the
        // taskbar rectangle is used instead of the class name.
        static bool InTaskbarBand(Native.POINT p)
        {
            IntPtr tb = Native.FindWindow("Shell_TrayWnd", null);
            if (tb != IntPtr.Zero && InBarRect(tb, p)) return true;

            IntPtr prev = IntPtr.Zero;
            while (true)
            {
                prev = Native.FindWindowEx(IntPtr.Zero, prev, "Shell_SecondaryTrayWnd", null);
                if (prev == IntPtr.Zero) break;
                if (InBarRect(prev, p)) return true;
            }
            return false;
        }

        static bool InBarRect(IntPtr h, Native.POINT p)
        {
            if (!Native.IsWindowVisible(h)) return false;
            Native.RECT r;
            if (!Native.GetWindowRect(h, out r)) return false;
            if ((r.Bottom - r.Top) < 4 || (r.Right - r.Left) < 4) return false;   // hidden / collapsed
            return p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;
        }

        // Is this screen point on the desktop background (Progman / WorkerW)?
        // Our own cover windows never count as "a window".
        public static bool PointOnDesktop(Native.POINT p)
        {
            IntPtr h = Native.WindowFromPoint(p);
            if (h == IntPtr.Zero) return true;

            IntPtr root = Native.GetAncestor(h, GA_ROOT);
            if (root == IntPtr.Zero) root = h;

            if (ignore.Contains(h) || ignore.Contains(root)) return true;

            return ClassIs(root, "Progman")
                || ClassIs(root, "WorkerW");
        }

        public static bool CursorOnDesktop()
        {
            Native.POINT p;
            if (!Native.GetCursorPos(out p)) return true;
            return PointOnDesktop(p);
        }

        // True when at least one real application window is visible on the
        // desktop. Desktop shell windows (Progman / WorkerW / taskbar), our own
        // cover windows, tool windows, minimised windows, cloaked UWP windows
        // (other virtual desktops), context menus / popups and shell flyouts
        // (Start, search, quick settings, input panel ...) do not count.
        public static bool HasOtherWindows()
        {
            bool found = false;
            Native.EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                if (IsRealWindow(h)) { found = true; return false; }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        // Context menus / popups / shell flyouts are not "windows" in the
        // "the desktop has no windows" sense. Right-click menus (class
        // #32768, Win11 XAML context menus and flyouts) are owned by the
        // shell and usually carry WS_EX_TOOLWINDOW as well.
        static bool IsShellUiWindow(IntPtr h)
        {
            string cls = ClassName(h);
            if (cls == "Progman" || cls == "WorkerW"
                || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd"
                || cls == "NotifyIconOverflowWindow"
                || cls == "ApplicationManager_DesktopShellWindow"
                || cls == "#32768" || cls == "SysShadow" || cls == "tooltips_class32"
                || cls == "XamlExplorerHostIslandWindow"
                || cls == "IME" || cls == "MSCTFIME UI"
                || cls == "Windows.UI.Core.CoreWindow")
                return true;

            // Shell flyouts hosted by these processes: Start, search, quick
            // settings, notification centre, emoji / input panel ...
            try
            {
                uint pid;
                Native.GetWindowThreadProcessId(h, out pid);
                if (pid == 0) return false;
                string name = Process.GetProcessById((int)pid).ProcessName;
                return name.Equals("ShellExperienceHost", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("StartMenuExperienceHost", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("SearchHost", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("TextInputHost", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("ShellHost", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        static bool IsRealWindow(IntPtr h)
        {
            if (!Native.IsWindowVisible(h)) return false;
            if (Native.IsIconic(h)) return false;
            if (ignore.Contains(h)) return false;
            if (IsShellUiWindow(h)) return false;
            if ((Native.GetWindowLong(h, Native.GWL_EXSTYLE) & Native.WS_EX_TOOLWINDOW) != 0)
                return false;

            int cloaked = 0;
            try
            {
                if (Native.DwmGetWindowAttribute(h, Native.DWMWA_CLOAKED, out cloaked, 4) == 0
                    && cloaked != 0)
                    return false;
            }
            catch { }

            Native.RECT r;
            if (!Native.GetWindowRect(h, out r)) return false;
            if ((r.Right - r.Left) < 4 || (r.Bottom - r.Top) < 4) return false;

            return true;
        }

        // MSAA hit test on the desktop list view: every icon cell reports a
        // child id != CHILDID_SELF. True means the point is on an icon (or the
        // result could not be verified), false means blank desktop space.
        public static bool PointHitsIcon(Native.POINT p)
        {
            IntPtr pv = IntPtr.Zero;
            try
            {
                pv = Marshal.AllocHGlobal(32);   // VARIANT is 16 bytes (x86) / 24 bytes (x64)
                for (int i = 0; i < 32; i++) Marshal.WriteByte(pv, i, 0);

                IntPtr pacc;
                int hr = Native.AccessibleObjectFromPoint(p, out pacc, pv);
                if (pacc != IntPtr.Zero) Marshal.Release(pacc);
                if (hr != 0) return true;        // cannot verify: never toggle

                short vt = Marshal.ReadInt16(pv);
                if (vt == 3) return Marshal.ReadInt32(pv, 8) != 0;   // VT_I4
                if (vt == 2) return Marshal.ReadInt16(pv, 8) != 0;   // VT_I2
                return vt == 9 || vt == 13;                          // VT_DISPATCH / VT_UNKNOWN
            }
            catch { return true; }
            finally
            {
                if (pv != IntPtr.Zero) Marshal.FreeHGlobal(pv);
            }
        }

        // The cursor is on the taskbar area (main or secondary monitor).
        // Measured by the taskbar window rectangle so the Win11 search box,
        // weather widget and tray islands (separate top-level windows) are
        // included. The taskbar is a NEUTRAL zone for the icon state: it
        // must neither make hidden icons appear nor hide visible ones.
        public static bool CursorOnTaskbar()
        {
            Native.POINT p;
            if (!Native.GetCursorPos(out p)) return false;
            return InTaskbarBand(p);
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
        // Cheap signature of what the desktop currently paints. Checked on a
        // timer so the cover is rebuilt when the wallpaper changes (Bing
        // daily image, picking another picture, solid colour change ...).
        public static string Signature()
        {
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

                if (bgType == 1)   // solid colour
                {
                    string col = "";
                    using (RegistryKey c = Registry.CurrentUser.OpenSubKey(@"Control Panel\Colors", false))
                    {
                        if (c != null) col = (c.GetValue("Background") as string) ?? "";
                    }
                    return "1|" + col;
                }
                if (bgType != 0) return "x|" + bgType.ToString();

                string path = "", style = "", tile = "";
                using (RegistryKey d = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", false))
                {
                    if (d != null)
                    {
                        path = (d.GetValue("Wallpaper") as string) ?? "";
                        object sv = d.GetValue("WallpaperStyle");
                        if (sv != null) style = sv.ToString();
                        tile = (d.GetValue("TileWallpaper") as string) ?? "";
                    }
                }

                string stamp = "";
                try
                {
                    FileInfo fi = new FileInfo(path);
                    if (fi.Exists) stamp = fi.Length.ToString() + "@" + fi.LastWriteTimeUtc.Ticks.ToString();
                }
                catch { }

                return "0|" + path + "|" + style + "|" + tile + "|" + stamp;
            }
            catch { return "?"; }
        }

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
            AutoScaleMode = AutoScaleMode.None;   // bounds are physical pixels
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

    // ==================== UI kit ====================

    static class UiTheme
    {
        public static bool Dark;
        public static Color Bg, Card, Text, SubText, Track, Accent, AccentText, Border, Hover, SegBg;

        static UiTheme()
        {
            Dark = false;
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false))
                {
                    if (k != null)
                    {
                        object v = k.GetValue("AppsUseLightTheme");
                        if (v != null) Dark = (Convert.ToInt32(v) == 0);
                    }
                }
            }
            catch { }

            if (Dark)
            {
                Bg = Color.FromArgb(28, 30, 34);
                Card = Color.FromArgb(40, 43, 49);
                Text = Color.FromArgb(238, 240, 244);
                SubText = Color.FromArgb(154, 160, 170);
                Track = Color.FromArgb(74, 79, 88);
                Accent = Color.FromArgb(76, 141, 255);
                AccentText = Color.White;
                Border = Color.FromArgb(58, 62, 70);
                Hover = Color.FromArgb(56, 60, 68);
                SegBg = Color.FromArgb(30, 32, 36);
            }
            else
            {
                Bg = Color.FromArgb(243, 244, 246);
                Card = Color.White;
                Text = Color.FromArgb(26, 28, 32);
                SubText = Color.FromArgb(110, 116, 126);
                Track = Color.FromArgb(214, 218, 224);
                Accent = Color.FromArgb(59, 130, 246);
                AccentText = Color.White;
                Border = Color.FromArgb(226, 229, 234);
                Hover = Color.FromArgb(237, 240, 244);
                SegBg = Color.FromArgb(235, 238, 242);
            }
        }
    }

    static class UiDraw
    {
        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            float d = radius * 2f;
            if (d <= 0f || d > Math.Min(r.Width, r.Height))
            {
                p.AddRectangle(r);
                return p;
            }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    abstract class FlatControl : Control
    {
        protected bool hover = false;

        public FlatControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint
                   | ControlStyles.UserPaint
                   | ControlStyles.OptimizedDoubleBuffer
                   | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            BackColor = UiTheme.Card;
            ForeColor = UiTheme.Text;
            TabStop = false;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            Invalidate();
            base.OnMouseLeave(e);
        }
    }

    class ToggleSwitch : FlatControl
    {
        public bool Checked;
        public event EventHandler Changed;

        public ToggleSwitch(bool on)
        {
            Checked = on;
            Size = new Size(46, 26);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            RectangleF track = new RectangleF(1f, 1f, Width - 2f, Height - 2f);
            using (GraphicsPath p = UiDraw.RoundRect(track, track.Height / 2f))
            using (SolidBrush b = new SolidBrush(Checked ? UiTheme.Accent : UiTheme.Track))
            {
                g.FillPath(b, p);
            }

            float d = Height - 8f;
            float x = Checked ? (Width - d - 4f) : 4f;
            using (SolidBrush kb = new SolidBrush(Color.White))
            {
                g.FillEllipse(kb, x, 4f, d, d);
            }
        }

        protected override void OnClick(EventArgs e)
        {
            Checked = !Checked;
            Invalidate();
            if (Changed != null) Changed(this, EventArgs.Empty);
            base.OnClick(e);
        }
    }

    class SegmentedControl : FlatControl
    {
        string[] items;
        public int SelectedIndex;
        public event EventHandler Changed;

        public SegmentedControl(string[] items, int selected)
        {
            this.items = items;
            SelectedIndex = selected;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            using (GraphicsPath p = UiDraw.RoundRect(r, 8f))
            using (SolidBrush b = new SolidBrush(UiTheme.SegBg))
            {
                g.FillPath(b, p);
            }

            float w = (Width - 4f) / items.Length;
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;

                for (int i = 0; i < items.Length; i++)
                {
                    RectangleF seg = new RectangleF(2f + i * w, 2f, w, Height - 4f);
                    bool sel = (i == SelectedIndex);
                    if (sel)
                    {
                        using (GraphicsPath sp = UiDraw.RoundRect(seg, 6f))
                        using (SolidBrush sb = new SolidBrush(UiTheme.Accent))
                        {
                            g.FillPath(sb, sp);
                        }
                    }
                    using (SolidBrush tb = new SolidBrush(sel ? UiTheme.AccentText : UiTheme.SubText))
                    {
                        g.DrawString(items[i], Font, tb, seg, sf);
                    }
                }
            }
        }

        protected override void OnClick(EventArgs e)
        {
            Point pt = PointToClient(Cursor.Position);
            float w = (Width - 4f) / items.Length;
            int idx = (int)((pt.X - 2) / w);
            if (idx < 0) idx = 0;
            if (idx >= items.Length) idx = items.Length - 1;
            if (idx != SelectedIndex)
            {
                SelectedIndex = idx;
                Invalidate();
                if (Changed != null) Changed(this, EventArgs.Empty);
            }
            base.OnClick(e);
        }
    }

    class Fader : FlatControl
    {
        public double Min = 0.0;
        public double Max = 10.0;
        public double Step = 0.1;
        public double Value = 1.0;
        public event EventHandler Changed;

        bool dragging = false;

        public Fader(double min, double max, double step, double value)
        {
            Min = min;
            Max = max;
            Step = step;
            Value = value;
            Height = 26;
        }

        float Ratio()
        {
            if (Max <= Min) return 0f;
            double t = (Value - Min) / (Max - Min);
            if (t < 0.0) t = 0.0;
            if (t > 1.0) t = 1.0;
            return (float)t;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            int pad = 9;
            int cy = Height / 2;
            bool on = Enabled;

            RectangleF track = new RectangleF(pad, cy - 2.5f, Width - pad * 2, 5f);
            using (GraphicsPath tp = UiDraw.RoundRect(track, 2.5f))
            using (SolidBrush tb = new SolidBrush(UiTheme.Track))
            {
                g.FillPath(tb, tp);
            }

            float x = pad + (Width - pad * 2) * Ratio();
            float fw = x - pad;
            if (on && fw > 0.5f)
            {
                RectangleF fill = new RectangleF(pad, cy - 2.5f, fw, 5f);
                using (GraphicsPath fp = UiDraw.RoundRect(fill, 2.5f))
                using (SolidBrush fb = new SolidBrush(UiTheme.Accent))
                {
                    g.FillPath(fb, fp);
                }
            }

            using (SolidBrush hb = new SolidBrush(Color.White))
            {
                g.FillEllipse(hb, x - 7f, cy - 7f, 14f, 14f);
            }
            using (Pen hp = new Pen(on ? UiTheme.Accent : UiTheme.SubText, 2f))
            {
                g.DrawEllipse(hp, x - 6f, cy - 6f, 12f, 12f);
            }
        }

        void SetFromX(int px)
        {
            int pad = 9;
            float span = Width - pad * 2;
            if (span <= 0f) return;

            double t = (px - pad) / span;
            if (t < 0.0) t = 0.0;
            if (t > 1.0) t = 1.0;

            double v = Min + t * (Max - Min);
            if (Step > 0.0) v = Math.Round(v / Step) * Step;
            v = Math.Round(v, 1);
            if (v < Min) v = Min;
            if (v > Max) v = Max;
            if (Math.Abs(v - Value) < 0.0001) return;

            Value = v;
            Invalidate();
            if (Changed != null) Changed(this, EventArgs.Empty);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            dragging = true;
            SetFromX(e.X);
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging) SetFromX(e.X);
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            dragging = false;
            base.OnMouseUp(e);
        }
    }

    class FlatButton : FlatControl
    {
        public bool Primary;

        public FlatButton(string text, bool primary)
        {
            Text = text;
            Primary = primary;
            Size = new Size(100, 36);
            Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            using (GraphicsPath p = UiDraw.RoundRect(r, 8f))
            {
                if (Primary)
                {
                    using (SolidBrush b = new SolidBrush(hover ? Color.FromArgb(
                        Math.Min(255, UiTheme.Accent.R + 18),
                        Math.Min(255, UiTheme.Accent.G + 18),
                        Math.Min(255, UiTheme.Accent.B + 18)) : UiTheme.Accent))
                    {
                        g.FillPath(b, p);
                    }
                }
                else
                {
                    using (SolidBrush b = new SolidBrush(hover ? UiTheme.Hover : UiTheme.Card))
                    {
                        g.FillPath(b, p);
                    }
                    using (Pen pen = new Pen(UiTheme.Border))
                    {
                        g.DrawPath(pen, p);
                    }
                }
            }

            using (StringFormat sf = new StringFormat())
            using (SolidBrush tb = new SolidBrush(Primary ? UiTheme.AccentText : UiTheme.Text))
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString(Text, Font, tb, new RectangleF(0f, 0f, Width, Height), sf);
            }
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
        }
    }

    // ==================== settings window ====================

    class SettingsForm : Form
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);

        public bool Enabled;
        public bool Fade;
        public double Seconds;
        public double Delay;
        public double ShowDelay;
        public bool Startup;

        ToggleSwitch togEnable;
        ToggleSwitch togStartup;
        SegmentedControl segMode;
        Fader faderSec;
        Fader faderDelay;
        Fader faderShow;
        Label lblSecVal;
        Label lblDelayVal;
        Label lblShowVal;

        float scale = 1f;
        Rectangle closeRect;
        bool closeHover = false;

        int Px(float v) { return (int)Math.Round(v * scale); }

        Label MakeLabel(string text, float pt, bool bold, Color color, Color back, int x, int y, int w, int h, ContentAlignment align)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = new Font("Microsoft YaHei UI", pt, bold ? FontStyle.Bold : FontStyle.Regular);
            l.ForeColor = color;
            l.BackColor = back;
            l.AutoSize = false;
            l.Location = new Point(Px(x), Px(y));
            l.Size = new Size(Px(w), Px(h));
            l.TextAlign = align;
            return l;
        }

        public SettingsForm(bool enabled, bool fade, double seconds, double delay, double showDelay, bool startup)
        {
            Enabled = enabled;
            Fade = fade;
            Seconds = seconds;
            Delay = delay;
            ShowDelay = showDelay;
            Startup = startup;

            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
            {
                scale = g.DpiX / 96f;
            }
            if (scale < 1f) scale = 1f;

            Text = "\u684C\u9762\u56FE\u6807\u6E10\u9690";
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ShowInTaskbar = false;
            KeyPreview = true;
            BackColor = UiTheme.Bg;
            Font = new Font("Microsoft YaHei UI", 9f);
            ClientSize = new Size(Px(424), Px(490));

            SetStyle(ControlStyles.AllPaintingInWmPaint
                   | ControlStyles.UserPaint
                   | ControlStyles.OptimizedDoubleBuffer
                   | ControlStyles.ResizeRedraw, true);

            closeRect = new Rectangle(Px(378), Px(10), Px(32), Px(32));

            // ---- header ----
            Label lblTitle = MakeLabel("\u684C\u9762\u56FE\u6807\u6E10\u9690", 13.5f, true, UiTheme.Text, UiTheme.Bg,
                                       62, 12, 280, 28, ContentAlignment.MiddleLeft);
            Label lblSub = MakeLabel("DesktopIconFade", 8.5f, false, UiTheme.SubText, UiTheme.Bg,
                                     63, 38, 240, 18, ContentAlignment.MiddleLeft);
            MouseEventHandler onDrag = delegate(object s, MouseEventArgs me)
            {
                if (me.Button == MouseButtons.Left) BeginDrag();
            };
            lblTitle.MouseDown += onDrag;
            lblSub.MouseDown += onDrag;
            Controls.Add(lblTitle);
            Controls.Add(lblSub);

            // ---- card rows ----
            // A: enable
            Controls.Add(MakeLabel("\u542F\u7528\u81EA\u52A8\u9690\u85CF", 9.5f, false, UiTheme.Text, UiTheme.Card,
                                   36, 86, 240, 26, ContentAlignment.MiddleLeft));
            togEnable = new ToggleSwitch(enabled);
            togEnable.Location = new Point(Px(342), Px(86));
            togEnable.Size = new Size(Px(46), Px(26));
            Controls.Add(togEnable);

            // B: mode
            Controls.Add(MakeLabel("\u9690\u85CF\u65B9\u5F0F", 9.5f, false, UiTheme.Text, UiTheme.Card,
                                   36, 128, 120, 28, ContentAlignment.MiddleLeft));
            segMode = new SegmentedControl(new string[] {
                "\u6DE1\u5165\u6DE1\u51FA", "\u77AC\u95F4\u9690\u85CF" }, fade ? 0 : 1);
            segMode.Location = new Point(Px(208), Px(126));
            segMode.Size = new Size(Px(180), Px(32));
            segMode.Font = new Font("Microsoft YaHei UI", 9f);
            Controls.Add(segMode);

            // C: fade duration
            Controls.Add(MakeLabel("\u6DE1\u5165\u6DE1\u51FA\u65F6\u95F4", 9.5f, false, UiTheme.Text, UiTheme.Card,
                                   36, 172, 180, 26, ContentAlignment.MiddleLeft));
            lblSecVal = MakeLabel(seconds.ToString("0.0") + " \u79D2", 9.5f, false, UiTheme.SubText, UiTheme.Card,
                                  298, 172, 90, 26, ContentAlignment.MiddleRight);
            Controls.Add(lblSecVal);
            faderSec = new Fader(0.1, 10.0, 0.1, seconds);
            faderSec.Location = new Point(Px(30), Px(198));
            faderSec.Size = new Size(Px(364), Px(26));
            faderSec.Enabled = fade;
            Controls.Add(faderSec);

            // D: delay
            Controls.Add(MakeLabel("\u79BB\u5F00\u540E\u5EF6\u8FDF", 9.5f, false, UiTheme.Text, UiTheme.Card,
                                   36, 230, 180, 26, ContentAlignment.MiddleLeft));
            lblDelayVal = MakeLabel(delay.ToString("0.0") + " \u79D2", 9.5f, false, UiTheme.SubText, UiTheme.Card,
                                    298, 230, 90, 26, ContentAlignment.MiddleRight);
            Controls.Add(lblDelayVal);
            faderDelay = new Fader(0.0, 10.0, 0.1, delay);
            faderDelay.Location = new Point(Px(30), Px(256));
            faderDelay.Size = new Size(Px(364), Px(26));
            Controls.Add(faderDelay);

            // E: show delay
            Controls.Add(MakeLabel("\u505C\u7559\u684C\u9762\u540E\u663E\u793A", 9.5f, false, UiTheme.Text, UiTheme.Card,
                                   36, 288, 180, 26, ContentAlignment.MiddleLeft));
            lblShowVal = MakeLabel(showDelay.ToString("0.0") + " \u79D2", 9.5f, false, UiTheme.SubText, UiTheme.Card,
                                   298, 288, 90, 26, ContentAlignment.MiddleRight);
            Controls.Add(lblShowVal);
            faderShow = new Fader(0.0, 10.0, 0.1, showDelay);
            faderShow.Location = new Point(Px(30), Px(314));
            faderShow.Size = new Size(Px(364), Px(26));
            Controls.Add(faderShow);

            // F: startup
            Controls.Add(MakeLabel("\u5F00\u673A\u81EA\u52A8\u542F\u52A8", 9.5f, false, UiTheme.Text, UiTheme.Card,
                                   36, 362, 240, 26, ContentAlignment.MiddleLeft));
            togStartup = new ToggleSwitch(startup);
            togStartup.Location = new Point(Px(342), Px(362));
            togStartup.Size = new Size(Px(46), Px(26));
            Controls.Add(togStartup);

            // ---- footer ----
            Controls.Add(MakeLabel("\u9F20\u6807\u5728\u684C\u9762\u65F6\u663E\u793A\u56FE\u6807\uFF0C\u79FB\u5230\u7A97\u53E3\u4E0A\u65F6\u9690\u85CF",
                                   8.5f, false, UiTheme.SubText, UiTheme.Bg,
                                   20, 440, 250, 22, ContentAlignment.MiddleLeft));

            FlatButton btnCancel = new FlatButton("\u53D6\u6D88", false);
            btnCancel.Location = new Point(Px(202), Px(436));
            btnCancel.Size = new Size(Px(96), Px(36));
            btnCancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(btnCancel);

            FlatButton btnOk = new FlatButton("\u786E\u5B9A", true);
            btnOk.Location = new Point(Px(308), Px(436));
            btnOk.Size = new Size(Px(100), Px(36));
            btnOk.Click += delegate { Apply(); DialogResult = DialogResult.OK; Close(); };
            Controls.Add(btnOk);

            segMode.Changed += delegate
            {
                faderSec.Enabled = (segMode.SelectedIndex == 0);
                faderSec.Invalidate();
            };
            faderSec.Changed += delegate
            {
                lblSecVal.Text = faderSec.Value.ToString("0.0") + " \u79D2";
            };
            faderDelay.Changed += delegate
            {
                lblDelayVal.Text = faderDelay.Value.ToString("0.0") + " \u79D2";
            };
            faderShow.Changed += delegate
            {
                lblShowVal.Text = faderShow.Value.ToString("0.0") + " \u79D2";
            };
        }

        public void Apply()
        {
            Enabled = togEnable.Checked;
            Fade = (segMode.SelectedIndex == 0);
            Seconds = faderSec.Value;
            Delay = faderDelay.Value;
            ShowDelay = faderShow.Value;
            Startup = togStartup.Checked;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000;   // CS_DROPSHADOW
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int pref = 2;   // DWMWCP_ROUND
                DwmSetWindowAttribute(Handle, 33, ref pref, sizeof(int));
                int dark = UiTheme.Dark ? 1 : 0;
                DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
            }
            catch { }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(UiTheme.Bg);

            // header app icon
            RectangleF ir = new RectangleF(Px(20), Px(14), Px(34), Px(34));
            using (GraphicsPath ip = UiDraw.RoundRect(ir, Px(9)))
            using (LinearGradientBrush lb = new LinearGradientBrush(ir,
                Color.FromArgb(96, 165, 250), Color.FromArgb(37, 99, 235), 45f))
            {
                g.FillPath(lb, ip);
            }
            using (Pen w = new Pen(Color.White, 1.6f * scale))
            {
                float cx = ir.X + ir.Width / 2f;
                g.DrawRectangle(w, ir.X + 8f * scale, ir.Y + 10f * scale, 18f * scale, 11f * scale);
                g.DrawLine(w, cx, ir.Y + 21f * scale, cx, ir.Y + 24f * scale);
                g.DrawLine(w, ir.X + 12f * scale, ir.Y + 25f * scale, ir.X + 22f * scale, ir.Y + 25f * scale);
            }

            // card
            RectangleF card = new RectangleF(Px(16), Px(72), Px(392), Px(340));
            using (GraphicsPath cp = UiDraw.RoundRect(card, Px(14)))
            {
                using (SolidBrush b = new SolidBrush(UiTheme.Card)) g.FillPath(b, cp);
                using (Pen pen = new Pen(UiTheme.Border)) g.DrawPath(pen, cp);
            }

            // close button
            if (closeHover)
            {
                RectangleF cr = new RectangleF(closeRect.X, closeRect.Y, closeRect.Width, closeRect.Height);
                using (GraphicsPath hp = UiDraw.RoundRect(cr, Px(8)))
                using (SolidBrush hb = new SolidBrush(UiTheme.Hover))
                {
                    g.FillPath(hb, hp);
                }
            }
            float mx = closeRect.X + closeRect.Width / 2f;
            float my = closeRect.Y + closeRect.Height / 2f;
            float rr = 5f * scale;
            using (Pen xp = new Pen(closeHover ? UiTheme.Text : UiTheme.SubText, 1.6f * scale))
            {
                g.DrawLine(xp, mx - rr, my - rr, mx + rr, my + rr);
                g.DrawLine(xp, mx - rr, my + rr, mx + rr, my - rr);
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0084)   // WM_NCHITTEST
            {
                base.WndProc(ref m);
                if (m.Result.ToInt32() == 1)   // HTCLIENT
                {
                    Point p = PointToClient(Cursor.Position);
                    if (p.Y <= Px(66) && !closeRect.Contains(p))
                    {
                        m.Result = (IntPtr)2;   // HTCAPTION -> drag the window
                    }
                }
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool h = closeRect.Contains(e.Location);
            if (h != closeHover)
            {
                closeHover = h;
                Invalidate(closeRect);
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (closeHover)
            {
                closeHover = false;
                Invalidate(closeRect);
            }
            base.OnMouseLeave(e);
        }

        void BeginDrag()
        {
            Native.ReleaseCapture();
            Native.SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);   // WM_NCLBUTTONDOWN / HTCAPTION
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && closeRect.Contains(e.Location))
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }
            if (e.Button == MouseButtons.Left && e.Y <= Px(66))
            {
                BeginDrag();
                return;
            }
            base.OnMouseDown(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }
            if (e.KeyCode == Keys.Enter)
            {
                Apply();
                DialogResult = DialogResult.OK;
                Close();
                return;
            }
            base.OnKeyDown(e);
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
        double showDelay = 0.7;        // how long the cursor must stay on the desktop
        bool pendingHide = false;
        DateTime hideAt = DateTime.MinValue;
        bool pendingShow = false;
        DateTime showAt = DateTime.MinValue;
        bool iconsShown = true;
        bool animating = false;
        int cover = COVER_MIN;         // current overlay opacity 0..255
        int animTarget = COVER_MIN;

        List<Overlay> overlays = new List<Overlay>();
        Image wpImg = null;
        bool overlayUsable = false;
        bool overlayShown = false;
        string wpSig = "";
        DateTime overlayRetryAt = DateTime.MinValue;
        DateTime nextSigCheck = DateTime.MinValue;
        EventWaitHandle resetEvent = null;

        DateTime forceShowUntil = DateTime.MinValue;
        DateTime forceHideUntil = DateTime.MinValue;

        // double-click lock: 0 = auto, 1 = forced hidden, 2 = forced shown
        int manualLock = 0;
        Native.LowLevelMouseProc mouseProc;
        IntPtr mouseHook = IntPtr.Zero;
        bool clickPending = false;
        Native.POINT clickPt;
        DateTime clickTime = DateTime.MinValue;
        DateTime lastBlankClick = DateTime.MinValue;
        Native.POINT lastBlankPt;

        public TrayContext()
        {
            LoadConfig();
            BuildMenu();
            BuildTray();
            InstallMouseHook();

            timer = new System.Windows.Forms.Timer();
            timer.Interval = TIMER_MS;
            timer.Tick += OnTick;
            timer.Start();

            try
            {
                resetEvent = new EventWaitHandle(false, EventResetMode.ManualReset, "DesktopIconFade_Reset");
            }
            catch { resetEvent = null; }

            Application.ApplicationExit += delegate { Shutdown(); };
            AppDomain.CurrentDomain.ProcessExit += delegate { Shutdown(); };
        }

        // ---------------- tray ----------------

        void BuildTray()
        {
            trayBitmap = new Bitmap(16, 16);
            using (Graphics g = Graphics.FromImage(trayBitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (GraphicsPath p = UiDraw.RoundRect(new RectangleF(0.5f, 0.5f, 15f, 15f), 4f))
                using (LinearGradientBrush b = new LinearGradientBrush(
                    new RectangleF(0f, 0f, 16f, 16f),
                    Color.FromArgb(96, 165, 250), Color.FromArgb(37, 99, 235), 90f))
                {
                    g.FillPath(b, p);
                }
                using (Pen w = new Pen(Color.White, 1.4f))
                {
                    g.DrawRectangle(w, 3.2f, 4.6f, 9.6f, 6.2f);
                    g.DrawLine(w, 8f, 10.8f, 8f, 12.4f);
                    g.DrawLine(w, 5.6f, 12.6f, 10.4f, 12.6f);
                }
            }

            tray = new NotifyIcon();
            IntPtr hTmp = trayBitmap.GetHicon();
            try
            {
                using (Icon tmp = Icon.FromHandle(hTmp))
                {
                    tray.Icon = (Icon)tmp.Clone();
                }
            }
            finally
            {
                Native.DestroyIcon(hTmp);   // Icon.FromHandle does not own the handle
            }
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
            miShow.Click += delegate { manualLock = 0; forceHideUntil = DateTime.MinValue; forceShowUntil = DateTime.Now.AddSeconds(10); };
            menu.MenuItems.Add(miShow);

            MenuItem miHide = new MenuItem("\u7ACB\u5373\u9690\u85CF\u56FE\u6807");
            miHide.Click += delegate { manualLock = 0; forceShowUntil = DateTime.MinValue; forceHideUntil = DateTime.Now.AddSeconds(10); };
            menu.MenuItems.Add(miHide);

            menu.MenuItems.Add(new MenuItem("-"));

            MenuItem miReset = new MenuItem("\u6062\u590D\u9ED8\u8BA4\u663E\u793A");
            miReset.Click += delegate { RestoreAll(); forceShowUntil = DateTime.Now.AddSeconds(10); };
            menu.MenuItems.Add(miReset);

            menu.MenuItems.Add(new MenuItem("-"));

            MenuItem miExit = new MenuItem("\u9000\u51FA");
            miExit.Click += delegate { ExitThread(); };
            menu.MenuItems.Add(miExit);
        }

        void OpenSettings()
        {
            using (SettingsForm f = new SettingsForm(enabled, fadeMode, fadeSeconds, hideDelay, showDelay, IsStartupEnabled()))
            {
                if (f.ShowDialog() == DialogResult.OK)
                {
                    f.Apply();
                    enabled = f.Enabled;
                    fadeMode = f.Fade;
                    fadeSeconds = f.Seconds;
                    hideDelay = f.Delay;
                    showDelay = f.ShowDelay;
                    if (f.Startup != IsStartupEnabled()) SetStartup(f.Startup);
                    SaveConfig();
                }
            }
        }

        // ---------------- overlay ----------------

        bool EnsureOverlay()
        {
            if (overlayUsable)
            {
                // rebuild when the wallpaper changed (signature check ~1/s)
                DateTime now = DateTime.Now;
                if (now < nextSigCheck) return true;
                nextSigCheck = now.AddSeconds(1);

                if (Wallpaper.Signature() == wpSig) return true;

                int keepCover = cover;
                bool wasShown = overlayShown;
                DisposeOverlays();
                if (!CreateOverlay())
                {
                    cover = COVER_MIN;
                    return false;
                }
                if (wasShown) SetCover(keepCover);   // stay covered with the new image
                return true;
            }

            // retry every two seconds: the user may switch the background to
            // a plain picture while the program is running
            DateTime n2 = DateTime.Now;
            if (n2 < overlayRetryAt) return false;
            overlayRetryAt = n2.AddSeconds(2);
            return CreateOverlay();
        }

        bool CreateOverlay()
        {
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
                wpSig = Wallpaper.Signature();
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
            overlayShown = false;
            wpSig = "";
        }

        // ---------------- double-click lock ----------------

        void InstallMouseHook()
        {
            try
            {
                mouseProc = MouseHookProc;   // keep the delegate alive
                mouseHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, mouseProc,
                                                    Native.GetModuleHandle(null), 0);
            }
            catch (Exception ex) { mouseHook = IntPtr.Zero; LogError(ex); }
        }

        // Called for every mouse event system-wide; keep it tiny and never do
        // heavy work here (the real handling runs later in ProcessClick).
        IntPtr MouseHookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && wParam == (IntPtr)Native.WM_LBUTTONDOWN)
            {
                try
                {
                    Native.MSLLHOOKSTRUCT s = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(
                        lParam, typeof(Native.MSLLHOOKSTRUCT));
                    clickPt = s.pt;
                    clickTime = DateTime.Now;
                    clickPending = true;
                }
                catch { }
            }
            return Native.CallNextHookEx(mouseHook, nCode, wParam, lParam);
        }

        // Handles a queued left-button click on the UI thread.
        // A double-click on BLANK desktop space, with no application window
        // open, toggles the forced lock: visible -> forced hidden, hidden ->
        // forced shown. The forced state ignores the automatic cursor logic
        // until the next double-click (or tray show/hide/reset, or exit).
        void ProcessClick()
        {
            if (!clickPending) return;
            clickPending = false;

            Native.POINT p = clickPt;
            DateTime t = clickTime;

            if (!Desktop.PointOnDesktop(p)) { lastBlankClick = DateTime.MinValue; return; }
            if (Desktop.HasOtherWindows()) { lastBlankClick = DateTime.MinValue; return; }

            bool visiblyShown = animating ? (animTarget == COVER_MIN) : iconsShown;
            if (visiblyShown && Desktop.PointHitsIcon(p)) { lastBlankClick = DateTime.MinValue; return; }

            int cx = Native.GetSystemMetrics(Native.SM_CXDOUBLECLK);
            int cy = Native.GetSystemMetrics(Native.SM_CYDOUBLECLK);
            if (cx < 1) cx = 4;
            if (cy < 1) cy = 4;

            if (lastBlankClick != DateTime.MinValue
                && (t - lastBlankClick).TotalMilliseconds <= Native.GetDoubleClickTime()
                && Math.Abs(p.X - lastBlankPt.X) <= cx
                && Math.Abs(p.Y - lastBlankPt.Y) <= cy)
            {
                lastBlankClick = DateTime.MinValue;
                ToggleIconLock();
            }
            else
            {
                lastBlankClick = t;
                lastBlankPt = p;
            }
        }

        void ToggleIconLock()
        {
            bool shownNow = animating ? (animTarget == COVER_MIN) : iconsShown;
            manualLock = shownNow ? 1 : 2;

            forceShowUntil = DateTime.MinValue;
            forceHideUntil = DateTime.MinValue;
            pendingShow = false;
            pendingHide = false;
            showAt = DateTime.Now;
            hideAt = DateTime.Now;

            // mid-animation: reverse the running fade immediately
            if (animating)
                animTarget = (manualLock == 1) ? COVER_MAX : COVER_MIN;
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
                        "\u51FA\u73B0\u9519\u8BEF\uFF0C\u5DF2\u9000\u56DE\u77AC\u95F4\u9690\u85CF",
                        ToolTipIcon.Warning);
                }
                catch { }
            }
        }

        void Tick()
        {
            // --reset from another process: restore and quit
            if (resetEvent != null && resetEvent.WaitOne(0))
            {
                resetEvent.Reset();
                RestoreAll();
                ExitThread();
                return;
            }

            if (hIcon == IntPtr.Zero || !Native.IsWindow(hIcon))
            {
                // Explorer restarted: the icon view handle is gone. Never leave
                // the cover sitting on screen at full opacity.
                if (overlayShown) HideOverlays();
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

            ProcessClick();

            bool wantShow;
            bool neutral = false;
            DateTime now = DateTime.Now;
            bool forcedShow = now < forceShowUntil || manualLock == 2;
            bool forcedHide = now < forceHideUntil || manualLock == 1;
            if (forcedShow) wantShow = true;
            else if (forcedHide) wantShow = false;
            else if (!enabled) wantShow = true;
            else if (Desktop.CursorOnDesktop()) wantShow = true;
            else if (Desktop.CursorOnTaskbar())
            {
                // neutral zone: keep whatever state the icons are in
                neutral = true;
                wantShow = iconsShown;
            }
            else wantShow = false;

            // The cursor must DWELL on the desktop for showDelay before icons
            // appear, and stay off the desktop for hideDelay before they go.
            // Menu "show / hide now" and disabling auto-hide bypass the wait.
            if (neutral)
            {
                pendingHide = false;
                pendingShow = false;
                showAt = now;
                hideAt = now;
            }
            else if (wantShow)
            {
                pendingHide = false;
                if (!pendingShow)
                {
                    pendingShow = true;
                    showAt = (forcedShow || !enabled) ? now : now.AddSeconds(showDelay);
                }
            }
            else
            {
                pendingShow = false;
                if (!pendingHide)
                {
                    pendingHide = true;
                    hideAt = forcedHide ? now : now.AddSeconds(hideDelay);
                }
            }
            bool allowShow = wantShow && now >= showAt;
            bool allowHide = !wantShow && now >= hideAt;

            bool useFade = fadeMode && EnsureOverlay();

            if (!useFade)
            {
                // instant mode: plain show/hide, overlay parked
                if (animating) { animating = false; cover = COVER_MIN; }
                if (overlayShown) HideOverlays();
                if (wantShow && !iconsShown)
                {
                    if (!allowShow) return;   // still dwelling on the desktop
                    Desktop.ShowNative(hIcon);
                    iconsShown = true;
                    pendingShow = false;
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
            if (wantShow && !allowShow) return;    // still dwelling on the desktop
            if (!wantShow && !allowHide) return;   // still waiting out the delay

            pendingHide = false;
            pendingShow = false;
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
            pendingHide = false;
            pendingShow = false;
            HideOverlays();
            Desktop.ShowNative(hIcon);
            iconsShown = true;
            forceHideUntil = DateTime.MinValue;
            manualLock = 0;
            lastBlankClick = DateTime.MinValue;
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
                string p = Path.Combine(dir, "error.log");
                try
                {
                    FileInfo fi = new FileInfo(p);
                    if (fi.Exists && fi.Length > 262144) fi.Delete();   // keep it capped
                }
                catch { }
                File.AppendAllText(p,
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
                    else if (k == "showdelay")
                    {
                        double d;
                        if (double.TryParse(v, System.Globalization.NumberStyles.Float,
                                            System.Globalization.CultureInfo.InvariantCulture, out d)
                            && d >= 0.0 && d <= 10.0) showDelay = d;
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
                    "delay=" + hideDelay.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "showdelay=" + showDelay.ToString(System.Globalization.CultureInfo.InvariantCulture)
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
                if (timer != null) { timer.Stop(); timer.Dispose(); timer = null; }
                if (mouseHook != IntPtr.Zero)
                {
                    try { Native.UnhookWindowsHookEx(mouseHook); }
                    catch { }
                    mouseHook = IntPtr.Zero;
                }
                animating = false;
                RestoreAll();
                DisposeOverlays();
                if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
                if (trayBitmap != null) { trayBitmap.Dispose(); trayBitmap = null; }
                if (resetEvent != null) { try { resetEvent.Close(); } catch { } resetEvent = null; }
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
                // ask a running instance to restore the desktop and quit,
                // otherwise it would hide the icons again on the next tick
                try
                {
                    using (EventWaitHandle ev = EventWaitHandle.OpenExisting("DesktopIconFade_Reset"))
                    {
                        ev.Set();
                    }
                    Thread.Sleep(700);   // let it unwind and close its overlays
                }
                catch { }
                Desktop.ShowNative(Desktop.Find());
                return;
            }

            try { Native.SetProcessDPIAware(); } catch { }   // overlay bounds in physical pixels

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
