using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DailyNote
{
    // Small month calendar shown under the calendar button. Days that have a note get a dot.
    class CalendarPopup : Control
    {
        const int None = int.MinValue, Prev = -1, Next = -2;

        DateTime month, selected;
        HashSet<int> noteDays = new HashSet<int>();
        int hover = None;

        public Func<DateTime, HashSet<int>> LoadNoteDays;
        public event Action<DateTime> DateChosen;

        int Pad { get { return Theme.S(8); } }
        int HeadH { get { return Theme.S(30); } }
        int CW { get { return Theme.S(30); } }
        int CH { get { return Theme.S(26); } }

        public CalendarPopup()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Visible = false;
            BackColor = Theme.BgPopup;
            Font = Theme.SmallFont;
            Size = new Size(Pad * 2 + CW * 7, Pad * 2 + HeadH + CH * 7);
        }

        public void Open(DateTime sel)
        {
            selected = sel.Date;
            SetMonth(new DateTime(sel.Year, sel.Month, 1));
            Visible = true;
            BringToFront();
        }

        void SetMonth(DateTime m)
        {
            month = m;
            noteDays = LoadNoteDays != null ? LoadNoteDays(m) : new HashSet<int>();
            hover = None;
            Invalidate();
        }

        Rectangle PrevRect { get { return new Rectangle(Pad, Pad, Theme.S(28), HeadH - Theme.S(4)); } }
        Rectangle NextRect { get { return new Rectangle(Width - Pad - Theme.S(28), Pad, Theme.S(28), HeadH - Theme.S(4)); } }

        Rectangle DayRect(int day)
        {
            int idx = (int)month.DayOfWeek + day - 1;
            return new Rectangle(Pad + (idx % 7) * CW, Pad + HeadH + CH * (idx / 7 + 1), CW, CH);
        }

        int HitTest(Point p)
        {
            if (PrevRect.Contains(p)) return Prev;
            if (NextRect.Contains(p)) return Next;
            int days = DateTime.DaysInMonth(month.Year, month.Month);
            for (int d = 1; d <= days; d++)
                if (DayRect(d).Contains(p)) return d;
            return None;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = HitTest(e.Location);
            if (h != hover) { hover = h; Invalidate(); }
            Cursor = h != None ? Cursors.Hand : Cursors.Default;
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hover = None;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            int h = HitTest(e.Location);
            if (h == Prev) SetMonth(month.AddMonths(-1));
            else if (h == Next) SetMonth(month.AddMonths(1));
            else if (h > 0 && DateChosen != null) DateChosen(new DateTime(month.Year, month.Month, h));
            base.OnMouseClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var outer = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Theme.FillRound(g, Theme.BgPopup, outer, Theme.S(8));
            Theme.DrawRound(g, Theme.Border, 1f, outer, Theme.S(8));

            const TextFormatFlags center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                                           TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

            // header
            if (hover == Prev) Theme.FillRound(g, Theme.BgButtonHover, PrevRect, Theme.S(4));
            if (hover == Next) Theme.FillRound(g, Theme.BgButtonHover, NextRect, Theme.S(4));
            Font arrowFont = Theme.IconSmall ?? Font;
            TextRenderer.DrawText(g, Theme.IconSmall != null ? "" : "<", arrowFont, PrevRect, Theme.TextDim, center);
            TextRenderer.DrawText(g, Theme.IconSmall != null ? "" : ">", arrowFont, NextRect, Theme.TextDim, center);
            TextRenderer.DrawText(g, month.Year + "년 " + month.Month + "월", Font,
                new Rectangle(Pad, Pad, Width - Pad * 2, HeadH - Theme.S(4)), Theme.TextStrong, center);

            // weekday names
            for (int i = 0; i < 7; i++)
                TextRenderer.DrawText(g, Theme.DayNames[i], Font,
                    new Rectangle(Pad + i * CW, Pad + HeadH, CW, CH), Theme.TextDone, center);

            // days
            DateTime today = DateTime.Today;
            int days = DateTime.DaysInMonth(month.Year, month.Month);
            for (int d = 1; d <= days; d++)
            {
                var r = DayRect(d);
                var date = new DateTime(month.Year, month.Month, d);
                bool isSel = date == selected;
                var inner = new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2);
                if (isSel) Theme.FillRound(g, Theme.Accent, inner, Theme.S(4));
                else if (hover == d) Theme.FillRound(g, Theme.BgButtonHover, inner, Theme.S(4));

                Color c = isSel ? Theme.Bg : date == today ? Theme.Accent : Theme.Text;
                TextRenderer.DrawText(g, d.ToString(), Font, r, c, center);

                if (noteDays.Contains(d))
                {
                    float ds = Math.Max(3f, 3f * Theme.Scale);
                    using (var b = new SolidBrush(isSel ? Theme.Bg : Theme.TextDim))
                        g.FillEllipse(b, r.X + (r.Width - ds) / 2f, r.Bottom - ds - Theme.S(2), ds, ds);
                }
            }
        }
    }
}
