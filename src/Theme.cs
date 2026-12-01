using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DailyNote
{
    static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(0x1e, 0x1e, 0x1e);
        public static readonly Color BgHover = Color.FromArgb(0x26, 0x26, 0x26);
        public static readonly Color BgPopup = Color.FromArgb(0x25, 0x25, 0x26);
        public static readonly Color BgButtonHover = Color.FromArgb(0x33, 0x33, 0x33);
        public static readonly Color Border = Color.FromArgb(0x3a, 0x3a, 0x3a);
        public static readonly Color Divider = Color.FromArgb(0x2e, 0x2e, 0x2e);
        public static readonly Color Text = Color.FromArgb(0xd4, 0xd4, 0xd4);
        public static readonly Color TextStrong = Color.FromArgb(0xe8, 0xe8, 0xe8);
        public static readonly Color TextDim = Color.FromArgb(0x9a, 0x9a, 0x9a);
        public static readonly Color TextDone = Color.FromArgb(0x6a, 0x6a, 0x6a);
        public static readonly Color TextFaint = Color.FromArgb(0x5a, 0x5a, 0x5a);
        public static readonly Color Accent = Color.FromArgb(0x4a, 0x9e, 0xff);
        public static readonly Color Danger = Color.FromArgb(0xf0, 0x80, 0x80);
        public static readonly Color GaugeOff = Color.FromArgb(0x3a, 0x3a, 0x3a);
        // Gauge squares have fixed colors: 1st yellow, 2nd green, 3rd red.
        public static readonly Color[] Gauge =
        {
            Color.FromArgb(0xe5, 0xc0, 0x7b),
            Color.FromArgb(0x98, 0xc3, 0x79),
            Color.FromArgb(0xe0, 0x6c, 0x75),
        };

        public static readonly string[] DayNames = { "일", "월", "화", "수", "목", "금", "토" };

        public static float Scale = 1f;
        public static Font UiFont, DateFont, SmallFont, TinyFont, IconFont, IconSmall;

        public static int S(float px) { return (int)Math.Round(px * Scale); }

        public static void Init(float dpi)
        {
            Scale = dpi / 96f;
            UiFont = new Font("Malgun Gothic", 10f);
            DateFont = new Font("Malgun Gothic", 12f);
            SmallFont = new Font("Malgun Gothic", 9f);
            TinyFont = new Font("Malgun Gothic", 8.25f);
            IconFont = PickIconFont(12f);
            IconSmall = PickIconFont(8f);
        }

        static Font PickIconFont(float size)
        {
            foreach (string name in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
            {
                var f = new Font(name, size);
                if (f.Name == name) return f;
                f.Dispose();
            }
            return null;
        }

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = radius * 2;
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, Color c, RectangleF r, float radius)
        {
            using (var b = new SolidBrush(c))
            using (var p = RoundRect(r, radius))
                g.FillPath(b, p);
        }

        public static void DrawRound(Graphics g, Color c, float width, RectangleF r, float radius)
        {
            using (var pen = new Pen(c, width))
            using (var p = RoundRect(r, radius))
                g.DrawPath(pen, p);
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hwnd, string appName, string idList);

        public static void DarkTitleBar(IntPtr hwnd)
        {
            try
            {
                int on = 1;
                if (DwmSetWindowAttribute(hwnd, 20, ref on, 4) != 0)
                    DwmSetWindowAttribute(hwnd, 19, ref on, 4);
            }
            catch { }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern uint ExtractIconEx(string file, int index, out IntPtr large, out IntPtr small, uint count);

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        // The icon embedded in the exe (/win32icon), reused for the window so the .ico isn't stored twice.
        static IntPtr exeIconLarge, exeIconSmall;

        public static Icon ExeIcon()
        {
            try
            {
                if (exeIconLarge == IntPtr.Zero)
                    ExtractIconEx(Application.ExecutablePath, 0, out exeIconLarge, out exeIconSmall, 1);
                return exeIconLarge != IntPtr.Zero ? Icon.FromHandle(exeIconLarge) : null;
            }
            catch { return null; }
        }

        // WinForms derives the title-bar icon by shrinking the large one; send the real 16px one instead.
        public static void ApplySmallExeIcon(IntPtr hwnd)
        {
            if (exeIconSmall != IntPtr.Zero) SendMessage(hwnd, 0x0080, IntPtr.Zero, exeIconSmall); // WM_SETICON, ICON_SMALL
        }

        public static void DarkScrollBars(IntPtr hwnd)
        {
            try { SetWindowTheme(hwnd, "DarkMode_Explorer", null); } catch { }
        }
    }

    class DarkMenuColors : ProfessionalColorTable
    {
        public override Color MenuItemSelected { get { return Theme.BgButtonHover; } }
        public override Color MenuItemBorder { get { return Theme.BgButtonHover; } }
        public override Color MenuBorder { get { return Theme.Border; } }
        public override Color ToolStripDropDownBackground { get { return Theme.BgPopup; } }
        public override Color ImageMarginGradientBegin { get { return Theme.BgPopup; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.BgPopup; } }
        public override Color ImageMarginGradientEnd { get { return Theme.BgPopup; } }
    }

    // Borderless button with hover fill; optional 1px rounded border.
    class FlatButton : Control
    {
        public bool Bordered;
        bool hover;

        public FlatButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            ForeColor = Theme.TextDim;
            BackColor = Theme.Bg;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            if (hover) Theme.FillRound(g, Theme.BgButtonHover, r, Theme.S(6));
            if (Bordered) Theme.DrawRound(g, Theme.Border, 1f, r, Theme.S(6));
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, hover ? Color.White : ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    // TextBox that forwards mouse wheel to the scrolling panel, supports Ctrl+A and a placeholder.
    class DarkTextBox : TextBox
    {
        public Control WheelTarget;
        string cue;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        public string Cue
        {
            set { cue = value; ApplyCue(); }
        }

        void ApplyCue()
        {
            if (cue != null && IsHandleCreated) SendMessage(Handle, 0x1501, (IntPtr)1, cue);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyCue();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x020A && WheelTarget != null && WheelTarget.IsHandleCreated)
            {
                SendMessage(WheelTarget.Handle, m.Msg, m.WParam, m.LParam);
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.A)
            {
                SelectAll();
                e.SuppressKeyPress = true;
                return;
            }
            base.OnKeyDown(e);
        }
    }

    // Panel that does not jump when a child gets focus.
    class ScrollPanel : Panel
    {
        protected override Point ScrollToControl(Control activeControl)
        {
            return DisplayRectangle.Location;
        }
    }
}
