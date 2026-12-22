using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DailyNote
{
    // One unfinished to-do from a past day's note.
    class PastItem
    {
        public DateTime Date;
        public TodoItem Item;
    }

    // Shown on today's page between the to-do list and the memo:
    // unfinished to-dos from past days. Checkbox completes it in its own file,
    // "오늘로 →" moves it into today, the date opens that day.
    class PastList : Control
    {
        const TextFormatFlags TextFlags = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix;
        const TextFormatFlags OneLine = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        const string MoveText = "오늘로 →";

        List<PastItem> items = new List<PastItem>();
        readonly List<Rectangle> rows = new List<Rectangle>();
        readonly int lineH;
        int hoverRow = -1, hoverPart; // part: 1 checkbox, 2 move, 3 date, 4 move-all (header)

        public event Action<PastItem> Complete, MoveToToday;
        public event Action<DateTime> OpenDate;
        public event Action MoveAllToToday;
        const string MoveAllText = "모두 오늘로 →";

        public PastList()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
            lineH = TextRenderer.MeasureText("가Ag", Theme.UiFont, new Size(1000, 1000), TextFlags).Height;
        }

        public List<PastItem> Items
        {
            get { return items; }
            set { items = value; hoverRow = -1; Measure(Width); Invalidate(); }
        }

        int PadX { get { return Theme.S(8); } }
        int PadY { get { return Theme.S(3); } }
        int Cb { get { return Theme.S(15); } }
        int TextLeft { get { return PadX + Cb + Theme.S(10); } }
        int HeadH { get { return Theme.S(28); } }

        Rectangle MoveAllRect()
        {
            int w = TextRenderer.MeasureText(MoveAllText, Theme.TinyFont).Width + Theme.S(12);
            return new Rectangle(Width - PadX - w, (HeadH - MoveH) / 2, w, MoveH);
        }
        int DateW { get { return TextRenderer.MeasureText("00-00", Theme.TinyFont).Width + Theme.S(6); } }
        int MoveW { get { return TextRenderer.MeasureText(MoveText, Theme.TinyFont).Width + Theme.S(10); } }
        int MoveH { get { return Theme.S(20); } }
        // Room for the date and priority square only; the "오늘로" button is drawn over the text on hover.
        int TextW(int w) { return Math.Max(Theme.S(40), w - PadX - DateW - Theme.S(18) - TextLeft); }

        Rectangle DateRect(int i)
        {
            var r = rows[i];
            return new Rectangle(Width - PadX - DateW, r.Y + PadY, DateW, lineH);
        }

        Rectangle MoveRect(int i)
        {
            var r = rows[i];
            return new Rectangle(DateRect(i).X - Theme.S(8) - MoveW, r.Y + PadY + (lineH - MoveH) / 2, MoveW, MoveH);
        }

        int Measure(int width)
        {
            rows.Clear();
            if (items.Count == 0 || width <= 0) return 0;
            int tw = TextW(width);
            int y = HeadH;
            foreach (var p in items)
            {
                string t = p.Item.Text.Length == 0 ? " " : p.Item.Text;
                int th = TextRenderer.MeasureText(t, Theme.UiFont, new Size(tw, int.MaxValue), TextFlags).Height;
                int h = Math.Max(lineH, th) + PadY * 2;
                rows.Add(new Rectangle(0, y, width, h));
                y += h;
            }
            return y;
        }

        public int PreferredHeightFor(int width) { return Measure(width); }

        protected override void OnResize(EventArgs e) { Measure(Width); base.OnResize(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Bg);
            if (items.Count == 0) return;
            if (rows.Count != items.Count) Measure(Width);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            TextRenderer.DrawText(g, "지난 할 일 " + items.Count, Theme.TinyFont,
                new Rectangle(PadX, 0, Width - PadX * 2, HeadH), Theme.TextDone, OneLine | TextFormatFlags.Left);
            {
                var ar = MoveAllRect();
                var af = new RectangleF(ar.X + 0.5f, ar.Y + 0.5f, ar.Width - 1, ar.Height - 1);
                bool ah = hoverPart == 4;
                if (ah) Theme.FillRound(g, Theme.BgButtonHover, af, Theme.S(5));
                Theme.DrawRound(g, Theme.Border, 1f, af, Theme.S(5));
                TextRenderer.DrawText(g, MoveAllText, Theme.TinyFont, ar, ah ? Color.White : Theme.TextDim,
                    OneLine | TextFormatFlags.HorizontalCenter);
            }

            int tw = TextW(Width);
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i].Item;
                var r = rows[i];
                bool hv = i == hoverRow;
                if (hv) Theme.FillRound(g, Theme.BgHover, r, Theme.S(5));

                int cy = r.Y + PadY + (lineH - Cb) / 2;
                var cb = new RectangleF(PadX + 0.75f, cy + 0.75f, Cb - 1.5f, Cb - 1.5f);
                Theme.DrawRound(g, hv && hoverPart == 1 ? Theme.Accent : Theme.TextDone, 1.5f * Theme.Scale, cb, Theme.S(4));

                var tr = new Rectangle(TextLeft, r.Y + PadY, tw, r.Height - PadY * 2);
                TextRenderer.DrawText(g, it.Text, Theme.UiFont, tr, Theme.Gauge[2], TextFlags); // past-due: red

                var dr = DateRect(i);
                TextRenderer.DrawText(g, items[i].Date.ToString("MM-dd"), Theme.TinyFont, dr,
                    hv && hoverPart == 3 ? Theme.Accent : Theme.TextFaint, OneLine | TextFormatFlags.Right);
                if (it.Priority > 0)
                {
                    int sq = Theme.S(7);
                    var s = new RectangleF(dr.X - sq + Theme.S(2), r.Y + PadY + (lineH - sq) / 2f, sq, sq);
                    if (!hv) Theme.FillRound(g, Theme.Gauge[it.Priority - 1], s, Theme.S(2));
                }

                if (hv)
                {
                    var mr = MoveRect(i);
                    var mf = new RectangleF(mr.X + 0.5f, mr.Y + 0.5f, mr.Width - 1, mr.Height - 1);
                    // cover the text underneath with the row's hover color
                    using (var cover = new SolidBrush(Theme.BgHover))
                        g.FillRectangle(cover, mr.X - Theme.S(10), mr.Y, mr.Width + Theme.S(10), mr.Height);
                    bool mh = hoverPart == 2;
                    if (mh) Theme.FillRound(g, Theme.BgButtonHover, mf, Theme.S(5));
                    Theme.DrawRound(g, Theme.Border, 1f, mf, Theme.S(5));
                    TextRenderer.DrawText(g, MoveText, Theme.TinyFont, mr, mh ? Color.White : Theme.TextDim,
                        OneLine | TextFormatFlags.HorizontalCenter);
                }
            }
        }

        void Hit(Point p, out int row, out int part)
        {
            row = -1; part = 0;
            if (items.Count > 0 && MoveAllRect().Contains(p)) { part = 4; return; }
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].Contains(p)) { row = i; break; }
            if (row < 0) return;
            if (p.X < TextLeft - Theme.S(4)) part = 1;
            else if (MoveRect(row).Contains(p)) part = 2;
            else if (DateRect(row).Contains(p)) part = 3;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int row, part;
            Hit(e.Location, out row, out part);
            if (row != hoverRow || part != hoverPart) { hoverRow = row; hoverPart = part; Invalidate(); }
            Cursor = part > 0 ? Cursors.Hand : Cursors.Default;
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hoverRow = -1; hoverPart = 0; Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            int row, part;
            Hit(e.Location, out row, out part);
            if (e.Button == MouseButtons.Left && part == 4 && MoveAllToToday != null) MoveAllToToday();
            else if (e.Button == MouseButtons.Left && row >= 0)
            {
                var p = items[row];
                if (part == 1 && Complete != null) Complete(p);
                else if (part == 2 && MoveToToday != null) MoveToToday(p);
                else if (part == 3 && OpenDate != null) OpenDate(p.Date);
            }
            base.OnMouseClick(e);
        }
    }
}
