using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DailyNote
{
    // Owner-drawn to-do list: checkbox, wrapped text, 3-square priority gauge
    // (always shown when a priority is set, on hover otherwise), right-click delete, click text to edit.
    class TodoList : Control
    {
        const TextFormatFlags TextFlags = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix;

        Note note;
        readonly List<Rectangle> rows = new List<Rectangle>();
        int hoverRow = -1, hoverLevel, menuRow = -1;
        // The item being edited is tracked by reference: sorting (e.g. checking a box) moves rows,
        // and an index would then point at a different item and copy the text onto it.
        TodoItem editItem;
        int editRow { get { return editItem == null || note == null ? -1 : note.Todos.IndexOf(editItem); } }
        public bool IsEditing { get { return editItem != null; } }
        bool hoverMove, showMove;
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly TextBox editor = new TextBox();
        readonly int lineH;
        const string MoveText = "오늘로 →";

        public event EventHandler Changed;
        public event Action<TodoItem> MoveToToday;

        // On past days, unfinished items get a "오늘로 →" button on hover.
        public bool ShowMoveToToday
        {
            get { return showMove; }
            set { if (showMove == value) return; showMove = value; Measure(Width); Invalidate(); }
        }

        public TodoList()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
            Font = Theme.UiFont;
            lineH = TextRenderer.MeasureText("가Ag", Theme.UiFont, new Size(1000, 1000), TextFlags).Height;

            menu.ShowImageMargin = false;
            menu.Renderer = new ToolStripProfessionalRenderer(new DarkMenuColors());
            menu.BackColor = Theme.BgPopup;
            menu.Font = Theme.UiFont;
            var del = new ToolStripMenuItem("삭제");
            del.ForeColor = Theme.Danger;
            del.Click += delegate { DeleteRow(menuRow); };
            menu.Items.Add(del);

            editor.BorderStyle = BorderStyle.None;
            editor.BackColor = Theme.BgHover;
            editor.ForeColor = Theme.TextStrong;
            editor.Font = Theme.UiFont;
            editor.Visible = false;
            editor.KeyDown += Editor_KeyDown;
            editor.LostFocus += delegate { EndEdit(true); };
            Controls.Add(editor);
        }

        public Note Note
        {
            get { return note; }
            set
            {
                EndEdit(false);
                note = value;
                hoverRow = -1;
                hoverLevel = 0;
                Measure(Width);
                Invalidate();
            }
        }

        // ---- geometry ----
        int PadX { get { return Theme.S(8); } }
        int PadY { get { return Theme.S(3); } }
        int Cb { get { return Theme.S(15); } }
        int TextLeft { get { return PadX + Cb + Theme.S(10); } }
        int Sq { get { return Theme.S(9); } }
        int SqGap { get { return Theme.S(3); } }
        int GaugeW { get { return Sq * 3 + SqGap * 2; } }
        int GaugeX { get { return Width - PadX - GaugeW; } }
        int MoveW { get { return TextRenderer.MeasureText(MoveText, Theme.TinyFont).Width + Theme.S(10); } }
        int MoveH { get { return Theme.S(20); } }
        // Only the gauge keeps space beside the text; the "오늘로" button is drawn over the text on hover.
        int ReservedRight { get { return Sq + Theme.S(10); } } // the one-square priority mark; the full gauge overlays on hover
        int TextWidthFor(int w) { return Math.Max(Theme.S(40), w - PadX - ReservedRight - TextLeft); }

        Rectangle MoveRect(int row)
        {
            var r = rows[row];
            return new Rectangle(GaugeX - Theme.S(8) - MoveW, r.Y + PadY + (lineH - MoveH) / 2, MoveW, MoveH);
        }

        bool HasMove(int row)
        {
            return showMove && row >= 0 && row < note.Todos.Count && !note.Todos[row].Done;
        }

        int Measure(int width)
        {
            rows.Clear();
            if (note == null || width <= 0) return 0;
            int tw = TextWidthFor(width);
            int y = 0;
            foreach (var it in note.Todos)
            {
                string t = it.Text.Length == 0 ? " " : it.Text;
                int th = TextRenderer.MeasureText(t, Theme.UiFont, new Size(tw, int.MaxValue), TextFlags).Height;
                int h = Math.Max(lineH, th) + PadY * 2;
                rows.Add(new Rectangle(0, y, width, h));
                y += h;
            }
            return y;
        }

        public int PreferredHeightFor(int width)
        {
            return Measure(width);
        }

        protected override void OnResize(EventArgs e)
        {
            Measure(Width);
            base.OnResize(e);
        }

        // ---- painting ----
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Bg);
            if (note == null) return;
            if (rows.Count != note.Todos.Count) Measure(Width);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int tw = TextWidthFor(Width);
            for (int i = 0; i < note.Todos.Count; i++)
            {
                var it = note.Todos[i];
                var r = rows[i];
                if (i == hoverRow || i == editRow)
                    Theme.FillRound(g, Theme.BgHover, r, Theme.S(5));

                // checkbox
                int cy = r.Y + PadY + (lineH - Cb) / 2;
                var cb = new RectangleF(PadX + 0.75f, cy + 0.75f, Cb - 1.5f, Cb - 1.5f);
                if (it.Done)
                {
                    Theme.FillRound(g, Theme.Accent, cb, Theme.S(4));
                    using (var pen = new Pen(Theme.Bg, Math.Max(1.5f, 1.8f * Theme.Scale)))
                    {
                        pen.StartCap = pen.EndCap = LineCap.Round;
                        pen.LineJoin = LineJoin.Round;
                        g.DrawLines(pen, new[]
                        {
                            new PointF(cb.X + cb.Width * 0.24f, cb.Y + cb.Height * 0.52f),
                            new PointF(cb.X + cb.Width * 0.43f, cb.Y + cb.Height * 0.71f),
                            new PointF(cb.X + cb.Width * 0.77f, cb.Y + cb.Height * 0.31f),
                        });
                    }
                }
                else
                {
                    Theme.DrawRound(g, Theme.TextDone, 1.5f * Theme.Scale, cb, Theme.S(4));
                }

                // text
                if (i != editRow)
                {
                    var tr = new Rectangle(TextLeft, r.Y + PadY, tw, r.Height - PadY * 2);
                    TextRenderer.DrawText(g, it.Text, Theme.UiFont, tr,
                        it.Done ? Theme.TextDone : Theme.Text, TextFlags);
                }

                // priority gauge: always when set, otherwise only on the hovered row
                if (i != editRow && i != hoverRow && it.Priority > 0)
                {
                    // not hovered: one square in the priority's color, right-aligned
                    int gy0 = r.Y + PadY + (lineH - Sq) / 2;
                    var one = new RectangleF(GaugeX + 2 * (Sq + SqGap), gy0, Sq, Sq);
                    Theme.FillRound(g, Theme.Gauge[it.Priority - 1], one, Theme.S(2));
                }
                if (i != editRow && i == hoverRow)
                {
                    int level = hoverLevel > 0 ? hoverLevel : it.Priority;
                    int gy = r.Y + PadY + (lineH - Sq) / 2;
                    using (var cover = new SolidBrush(Theme.BgHover)) // hide text running under the gauge
                        g.FillRectangle(cover, GaugeX - Theme.S(8), r.Y + PadY, Width - GaugeX + Theme.S(8) - PadX / 2, lineH);
                    for (int j = 0; j < 3; j++)
                    {
                        var sq = new RectangleF(GaugeX + j * (Sq + SqGap), gy, Sq, Sq);
                        Theme.FillRound(g, j < level ? Theme.Gauge[j] : Theme.GaugeOff, sq, Theme.S(2));
                    }

                    if (i == hoverRow && HasMove(i))
                    {
                        var mr = MoveRect(i);
                        var mf = new RectangleF(mr.X + 0.5f, mr.Y + 0.5f, mr.Width - 1, mr.Height - 1);
                    // cover the text underneath with the row's hover color
                    using (var cover = new SolidBrush(Theme.BgHover))
                        g.FillRectangle(cover, mr.X - Theme.S(10), mr.Y, mr.Width + Theme.S(10), mr.Height);
                        if (hoverMove) Theme.FillRound(g, Theme.BgButtonHover, mf, Theme.S(5));
                        Theme.DrawRound(g, Theme.Border, 1f, mf, Theme.S(5));
                        TextRenderer.DrawText(g, MoveText, Theme.TinyFont, mr, hoverMove ? Color.White : Theme.TextDim,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                    }
                }
            }
        }

        // ---- hit testing ----
        int RowAt(Point p)
        {
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].Contains(p)) return i;
            return -1;
        }

        int GaugeAt(int row, Point p)
        {
            if (row < 0) return 0;
            var r = rows[row];
            int gy = r.Y + PadY + (lineH - Sq) / 2;
            for (int j = 0; j < 3; j++)
            {
                var hit = new Rectangle(GaugeX + j * (Sq + SqGap) - SqGap / 2, gy - Theme.S(5), Sq + SqGap, Sq + Theme.S(10));
                if (hit.Contains(p)) return j + 1;
            }
            return 0;
        }

        bool InCheckbox(Point p) { return p.X < TextLeft - Theme.S(4); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int row = RowAt(e.Location);
            int lv = GaugeAt(row, e.Location);
            bool mv = HasMove(row) && MoveRect(row).Contains(e.Location);
            if (row != hoverRow || lv != hoverLevel || mv != hoverMove)
            {
                hoverRow = row;
                hoverLevel = lv;
                hoverMove = mv;
                Invalidate();
            }
            Cursor = row < 0 ? Cursors.Default
                   : lv > 0 || mv || InCheckbox(e.Location) ? Cursors.Hand
                   : Cursors.IBeam;
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hoverRow = -1;
            hoverLevel = 0;
            hoverMove = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            // Any click elsewhere in the list finishes an open edit before rows can move.
            EndEdit(true);
            base.OnMouseDown(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) HandleClick(e.Location);
            base.OnMouseClick(e);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                int row = RowAt(e.Location);
                if (row >= 0 && (InCheckbox(e.Location) || GaugeAt(row, e.Location) > 0)) HandleClick(e.Location);
            }
            base.OnMouseDoubleClick(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                int row = RowAt(e.Location);
                if (row >= 0)
                {
                    menuRow = row;
                    menu.Show(this, e.Location);
                }
            }
            base.OnMouseUp(e);
        }

        void HandleClick(Point p)
        {
            int row = RowAt(p);
            if (row < 0) return;
            var it = note.Todos[row];
            if (HasMove(row) && MoveRect(row).Contains(p))
            {
                if (MoveToToday != null) MoveToToday(it);
                return;
            }
            int lv = GaugeAt(row, p);
            if (lv > 0)
            {
                it.Priority = it.Priority == lv ? 0 : lv;
                NoteFile.Sort(note);
                RaiseChanged();
            }
            else if (InCheckbox(p))
            {
                it.Done = !it.Done;
                NoteFile.Sort(note);
                RaiseChanged();
            }
            else BeginEdit(row);
        }

        // ---- editing ----
        public void AddItem(string text) { AddItem(text, 0); }

        public void AddItem(string text, int priority)
        {
            if (note == null) return;
            var it = new TodoItem();
            it.Text = text;
            it.Priority = priority;
            it.Order = NoteFile.NextOrder(note);
            note.Todos.Add(it);
            NoteFile.Sort(note);
            RaiseChanged();
        }

        // Adds several items as one change (one save, one undo step).
        public void AddItems(IList<TodoItem> src)
        {
            if (note == null || src.Count == 0) return;
            foreach (var x in src)
            {
                var it = new TodoItem();
                it.Text = x.Text;
                it.Priority = x.Priority;
                it.Order = NoteFile.NextOrder(note);
                note.Todos.Add(it);
            }
            NoteFile.Sort(note);
            RaiseChanged();
        }

        public void RemoveItem(TodoItem it)
        {
            if (note != null && note.Todos.Remove(it)) RaiseChanged();
        }

        void DeleteRow(int row)
        {
            if (note == null || row < 0 || row >= note.Todos.Count) return;
            note.Todos.RemoveAt(row);
            RaiseChanged();
        }

        void BeginEdit(int row)
        {
            EndEdit(true);
            if (row < 0 || row >= note.Todos.Count) return;
            editItem = note.Todos[row];
            var r = rows[row];
            editor.Bounds = new Rectangle(TextLeft, r.Y + PadY + Math.Max(0, (lineH - editor.PreferredHeight) / 2),
                TextWidthFor(Width), editor.PreferredHeight);
            editor.Text = note.Todos[row].Text;
            editor.Visible = true;
            editor.Focus();
            editor.SelectAll();
            Invalidate();
        }

        public void CommitEdit() { EndEdit(true); }

        void EndEdit(bool commit)
        {
            if (editItem == null) return;
            var item = editItem;
            editItem = null;
            string t = editor.Text.Trim();
            editor.Visible = false;
            if (commit && note != null && note.Todos.Contains(item) && t.Length > 0 && t != item.Text)
            {
                item.Text = t;
                RaiseChanged();
                return;
            }
            Invalidate();
        }

        void Editor_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; EndEdit(true); }
            else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; EndEdit(false); }
        }

        void RaiseChanged()
        {
            Measure(Width);
            if (IsHandleCreated)
            {
                Point p = PointToClient(Cursor.Position);
                hoverRow = ClientRectangle.Contains(p) ? RowAt(p) : -1;
                hoverLevel = GaugeAt(hoverRow, p);
                hoverMove = HasMove(hoverRow) && MoveRect(hoverRow).Contains(p);
            }
            Invalidate();
            if (Changed != null) Changed(this, EventArgs.Empty);
        }
    }
}
