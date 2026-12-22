using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace DailyNote
{
    class MainForm : Form, IMessageFilter
    {
        public const string TitleText = "Daily note";

        readonly string dir;
        readonly bool rememberWindow;

        DateTime current;
        Note note = new Note();
        bool dirty, loading, inLayout;
        DateTime knownWriteUtc = DateTime.MinValue; // last write time of the file as we last read/wrote it
        string lastSavedText;
        DateTime lastToday;

        readonly Timer saveTimer = new Timer();
        readonly Timer watchTimer = new Timer();
        readonly Timer dayTimer = new Timer();
        readonly Timer rescanTimer = new Timer();
        FileSystemWatcher watcher;

        // Unfinished to-dos from past days, shown on today's page.
        List<PastItem> pastItems = new List<PastItem>();
        readonly PastList past = new PastList();

        // Undo: each step holds the note text of every file it touched, as it was before the change
        // (null = the file did not exist). Cleared when another day is opened or the file reloads.
        class UndoStep
        {
            public List<KeyValuePair<DateTime, string>> Files = new List<KeyValuePair<DateTime, string>>();
            public bool Memo;
            public DateTime At;
        }
        readonly List<UndoStep> undoSteps = new List<UndoStep>(), redoSteps = new List<UndoStep>();
        string snapshot;                                   // current note as of the last recorded change
        List<KeyValuePair<DateTime, string>> extraFiles;   // other files touched by the change in progress
        bool restoring;
        const int MaxUndo = 200;
        // Wanted visibility; Control.Visible reads false until the form itself is shown.
        bool showToday, showPast;

        readonly Panel header = new Panel();
        readonly Panel statusBar = new Panel();
        readonly FlatButton calBtn = new FlatButton();
        readonly FlatButton todayBtn = new FlatButton();
        readonly Label dateLabel = new Label();
        readonly Label fileLabel = new Label();
        readonly Label stateLabel = new Label();
        readonly ScrollPanel scroll = new ScrollPanel();
        readonly Panel content = new Panel();
        readonly TodoList todo = new TodoList();
        readonly Label plus = new Label();
        readonly DarkTextBox addBox = new DarkTextBox();
        readonly Panel divider = new Panel();
        readonly DarkTextBox memo = new DarkTextBox();
        readonly CalendarPopup cal = new CalendarPopup();

        static int S(float px) { return Theme.S(px); }

        public MainForm(string notesDir, bool rememberWindow)
        {
            dir = notesDir;
            this.rememberWindow = rememberWindow;

            Text = TitleText;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.UiFont;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(S(400), S(640));
            MinimumSize = new Size(S(300), S(360));
            KeyPreview = true;
            Icon exeIcon = Theme.ExeIcon();
            if (exeIcon != null) Icon = exeIcon;

            // header: [calendar] date ........ [today]
            header.Dock = DockStyle.Top;
            header.Height = S(56);
            header.BackColor = Theme.Bg;
            calBtn.Font = Theme.IconFont ?? Theme.UiFont;
            calBtn.Text = Theme.IconFont != null ? "" : "달력";
            calBtn.Size = new Size(S(36), S(32));
            calBtn.Click += delegate { ToggleCalendar(); };
            dateLabel.AutoSize = true;
            dateLabel.Font = Theme.DateFont;
            dateLabel.ForeColor = Theme.TextStrong;
            dateLabel.BackColor = Theme.Bg;
            todayBtn.Text = "오늘";
            todayBtn.Font = Theme.SmallFont;
            todayBtn.Bordered = true;
            todayBtn.Size = new Size(S(48), S(26));
            todayBtn.Click += delegate { LoadDate(DateTime.Today); };
            header.Controls.Add(calBtn);
            header.Controls.Add(dateLabel);
            header.Controls.Add(todayBtn);
            header.Resize += delegate { LayoutHeader(); };

            // status bar: file name ........ save state
            statusBar.Dock = DockStyle.Bottom;
            statusBar.Height = S(24);
            statusBar.BackColor = Theme.Bg;
            statusBar.Paint += (s, e) =>
            {
                using (var p = new Pen(Theme.Divider)) e.Graphics.DrawLine(p, 0, 0, statusBar.Width, 0);
            };
            foreach (var l in new[] { fileLabel, stateLabel })
            {
                l.AutoSize = true;
                l.Font = Theme.TinyFont;
                l.ForeColor = Theme.TextFaint;
                l.BackColor = Theme.Bg;
                statusBar.Controls.Add(l);
            }
            statusBar.Resize += delegate { LayoutStatus(); };

            // scrolling body: to-do list, add box, divider, memo
            scroll.Dock = DockStyle.Fill;
            scroll.AutoScroll = true;
            scroll.BackColor = Theme.Bg;
            content.BackColor = Theme.Bg;
            content.Location = Point.Empty;
            scroll.Controls.Add(content);
            scroll.Resize += delegate { LayoutContent(); };

            todo.Changed += delegate { MarkDirty(false); LayoutContent(); };
            todo.MoveToToday += MoveItemToToday;

            plus.Text = "+";
            plus.ForeColor = Theme.TextFaint;
            plus.BackColor = Theme.Bg;
            plus.TextAlign = ContentAlignment.MiddleCenter;
            plus.Font = Theme.UiFont;

            addBox.BorderStyle = BorderStyle.None;
            addBox.BackColor = Theme.Bg;
            addBox.ForeColor = Theme.Text;
            addBox.Font = Theme.UiFont;
            addBox.Cue = "할 일 추가 후 Enter";
            addBox.WheelTarget = scroll;
            addBox.KeyDown += AddBox_KeyDown;

            divider.BackColor = Theme.Divider;

            memo.Multiline = true;
            memo.AcceptsReturn = true;
            memo.WordWrap = true;
            memo.ScrollBars = ScrollBars.None;
            memo.BorderStyle = BorderStyle.None;
            memo.BackColor = Theme.Bg;
            memo.ForeColor = Theme.Text;
            memo.Font = Theme.UiFont;
            memo.Cue = "자유롭게 메모";
            memo.WheelTarget = scroll;
            memo.TextChanged += Memo_TextChanged;
            memo.KeyUp += delegate { EnsureCaretVisible(); };

            past.Visible = false;
            past.Complete += CompletePast;
            past.MoveToToday += MovePastToToday;
            past.MoveAllToToday += MoveAllPastToToday;
            past.OpenDate += d => LoadDate(d);

            content.Controls.AddRange(new Control[] { todo, plus, addBox, past, divider, memo });

            // calendar popup floats above everything
            cal.LoadNoteDays = LoadNoteDays;
            cal.DateChosen += d => { cal.Visible = false; LoadDate(d); };

            // Fill first so Top/Bottom docks take their space first.
            Controls.Add(scroll);
            Controls.Add(header);
            Controls.Add(statusBar);
            Controls.Add(cal);

            saveTimer.Interval = 800;
            saveTimer.Tick += delegate { SaveNow(); };
            watchTimer.Interval = 400;
            watchTimer.Tick += delegate { watchTimer.Stop(); CheckExternal(); };
            dayTimer.Interval = 30000;
            dayTimer.Tick += delegate
            {
                // After midnight yesterday becomes a past day: refresh the past list too.
                if (DateTime.Today != lastToday) { lastToday = DateTime.Today; UpdateHeader(); RescanPending(); }
            };
            lastToday = DateTime.Today;
            rescanTimer.Interval = 600;
            rescanTimer.Tick += delegate { rescanTimer.Stop(); RescanPending(); };

            Application.AddMessageFilter(this);
            LoadDate(MostRecentNoteDate());
        }

        // ---------- unfinished past to-dos ----------

        // Reads every past note once. Cloud-only OneDrive files are skipped so the scan
        // never forces downloads. The list is shown only while today's note is open.
        void RescanPending()
        {
            var list = new List<PastItem>();
            DateTime today = DateTime.Today;
            try
            {
                var files = Directory.GetFiles(dir, "????-??-??.md");
                Array.Sort(files);
                Array.Reverse(files); // newest day first
                foreach (string f in files)
                {
                    DateTime d;
                    if (!DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f), "yyyy-MM-dd",
                            CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) continue;
                    if (d >= today) continue;
                    FileAttributes a = File.GetAttributes(f);
                    if (((int)a & 0x400000) != 0 || (a & FileAttributes.Offline) != 0) continue;
                    string text = d == current && note != null ? null : ReadText(f);
                    Note n = text != null ? NoteFile.Parse(text) : (d == current ? note : null);
                    if (n == null) continue;
                    foreach (var t in n.Todos)
                        if (!t.Done) { var p = new PastItem(); p.Date = d; p.Item = t; list.Add(p); }
                }
            }
            catch { }
            pastItems = list;
            UpdatePast();
        }

        void UpdatePast()
        {
            bool show = current == DateTime.Today && pastItems.Count > 0;
            past.Items = show ? pastItems : new List<PastItem>();
            if (show != showPast) { showPast = show; past.Visible = show; }
            LayoutContent();
        }

        // Applies a change to a past day's file on disk: finds the same unfinished item by text.
        bool EditPastFile(PastItem p, Action<Note, TodoItem> change, out string before)
        {
            string path = PathFor(p.Date);
            string t = File.Exists(path) ? ReadText(path) : null;
            before = t;
            if (t == null) { SetState("지난 노트를 읽지 못했습니다"); return false; }
            Note n = NoteFile.Parse(t);
            TodoItem found = null;
            foreach (var x in n.Todos)
                if (!x.Done && x.Text == p.Item.Text) { found = x; break; }
            if (found == null) { RescanPending(); return false; }
            change(n, found);
            NoteFile.Sort(n);
            try { WriteAtomic(path, NoteFile.Serialize(p.Date, n)); }
            catch (Exception ex) { SetState("저장 못함: " + ex.Message); return false; }
            return true;
        }

        void CompletePast(PastItem p)
        {
            string before;
            if (!EditPastFile(p, (n, it) => it.Done = true, out before)) return;
            var step = new UndoStep();
            step.Files.Add(new KeyValuePair<DateTime, string>(p.Date, before));
            PushUndo(step);
            RescanPending();
        }

        void MovePastToToday(PastItem p)
        {
            if (current != DateTime.Today) return;
            string before;
            if (!EditPastFile(p, (n, it) => n.Todos.Remove(it), out before)) return;
            extraFiles = new List<KeyValuePair<DateTime, string>> { new KeyValuePair<DateTime, string>(p.Date, before) };
            todo.AddItem(p.Item.Text, p.Item.Priority);
            RescanPending();
        }

        // "모두 오늘로 →": every listed past item goes into today; each past file is rewritten once,
        // and the whole move is one undo step.
        void MoveAllPastToToday()
        {
            if (current != DateTime.Today || pastItems.Count == 0) return;
            var byDate = new SortedDictionary<DateTime, List<PastItem>>(); // oldest day first
            foreach (var p in pastItems)
            {
                List<PastItem> l;
                if (!byDate.TryGetValue(p.Date, out l)) { l = new List<PastItem>(); byDate[p.Date] = l; }
                l.Add(p);
            }

            var moved = new List<TodoItem>();
            var files = new List<KeyValuePair<DateTime, string>>();
            int failed = 0;
            foreach (var kv in byDate)
            {
                string path = PathFor(kv.Key);
                string before = File.Exists(path) ? ReadText(path) : null;
                if (before == null) { failed += kv.Value.Count; continue; }
                Note n = NoteFile.Parse(before);
                var take = new List<TodoItem>();
                foreach (var p in kv.Value)
                {
                    TodoItem found = null;
                    foreach (var x in n.Todos)
                        if (!x.Done && x.Text == p.Item.Text && !take.Contains(x)) { found = x; break; }
                    if (found != null) take.Add(found);
                }
                if (take.Count == 0) continue;
                foreach (var x in take) n.Todos.Remove(x);
                try { WriteAtomic(path, NoteFile.Serialize(kv.Key, n)); }
                catch { failed += take.Count; continue; }
                files.Add(new KeyValuePair<DateTime, string>(kv.Key, before));
                moved.AddRange(take);
            }

            if (moved.Count > 0)
            {
                extraFiles = files;
                todo.AddItems(moved);
            }
            RescanPending();
            SetState(failed > 0 ? moved.Count + "개 옮김, " + failed + "개 실패" : moved.Count + "개 옮김");
        }

        // "오늘로 →": append the item to today's note on disk, then remove it from this past day.
        void MoveItemToToday(TodoItem it)
        {
            DateTime today = DateTime.Today;
            if (current >= today) return;
            string path = PathFor(today);
            Note tn;
            string todayBefore = null;
            if (File.Exists(path))
            {
                string t = ReadText(path);
                todayBefore = t;
                if (t == null) { SetState("오늘 노트를 읽지 못해 옮기지 않았습니다"); return; }
                tn = NoteFile.Parse(t);
            }
            else tn = new Note();

            var copy = new TodoItem();
            copy.Text = it.Text;
            copy.Priority = it.Priority;
            copy.Order = NoteFile.NextOrder(tn);
            tn.Todos.Add(copy);
            NoteFile.Sort(tn);
            try { WriteAtomic(path, NoteFile.Serialize(today, tn)); }
            catch (Exception ex) { SetState("옮기지 못함: " + ex.Message); return; }

            extraFiles = new List<KeyValuePair<DateTime, string>> { new KeyValuePair<DateTime, string>(today, todayBefore) };
            todo.RemoveItem(it); // marks this day dirty → saved shortly
        }

        // On startup open the most recently edited note instead of an empty "today".
        // Falls back to today when the folder has no notes yet.
        DateTime MostRecentNoteDate()
        {
            DateTime best = DateTime.Today, bestWrite = DateTime.MinValue;
            try
            {
                foreach (string f in Directory.GetFiles(dir, "????-??-??.md"))
                {
                    DateTime d;
                    if (!DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f), "yyyy-MM-dd",
                            CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) continue;
                    DateTime w = File.GetLastWriteTimeUtc(f);
                    if (w > bestWrite) { bestWrite = w; best = d; }
                }
            }
            catch { }
            return best;
        }

        // ---------- window lifecycle ----------

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.DarkTitleBar(Handle);
            Theme.DarkScrollBars(scroll.Handle);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (rememberWindow) RestoreWindow();
            try
            {
                watcher = new FileSystemWatcher(dir, "*.md");
                watcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size;
                watcher.SynchronizingObject = this;
                watcher.Changed += Watcher_Event;
                watcher.Created += Watcher_Event;
                watcher.Renamed += Watcher_Event;
                watcher.Deleted += Watcher_Event;
                watcher.EnableRaisingEvents = true;
            }
            catch { watcher = null; }
            dayTimer.Start();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Theme.ApplySmallExeIcon(Handle);
            addBox.Focus();
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            CheckExternal();
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            cal.Visible = false;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            todo.CommitEdit();
            SaveNow();
            if (dirty)
            {
                var r = MessageBox.Show(this, "저장하지 못한 변경 사항이 있습니다. 그래도 닫을까요?", TitleText,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (r == DialogResult.No) { e.Cancel = true; return; }
            }
            if (rememberWindow) SaveWindow();
            Application.RemoveMessageFilter(this);
            if (watcher != null) watcher.Dispose();
            base.OnFormClosing(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Alt | Keys.Left)) { LoadDate(current.AddDays(-1)); return true; }
            if (keyData == (Keys.Alt | Keys.Right)) { LoadDate(current.AddDays(1)); return true; }
            if (keyData == (Keys.Alt | Keys.Home)) { LoadDate(DateTime.Today); return true; }
            bool isUndo = keyData == (Keys.Control | Keys.Z);
            bool isRedo = keyData == (Keys.Control | Keys.Y) || keyData == (Keys.Control | Keys.Shift | Keys.Z);
            // The inline editor and a half-typed add box keep their own text-box undo.
            if ((isUndo || isRedo) && !todo.IsEditing && !(addBox.Focused && addBox.TextLength > 0))
            {
                if (isUndo) Undo(); else Redo();
                return true;
            }
            if (keyData == Keys.Escape && cal.Visible)
            {
                cal.Visible = false;
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // Close popups when clicking anywhere outside them (or their button).
        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg == 0x201 || m.Msg == 0x204 || m.Msg == 0xA1 || m.Msg == 0xA4)
            {
                // Use the click's own position (client coords, or screen coords for non-client clicks).
                long lp = m.LParam.ToInt64();
                var pt = new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF));
                Point p;
                if (m.Msg == 0xA1 || m.Msg == 0xA4) p = pt;
                else
                {
                    Control c = Control.FromHandle(m.HWnd);
                    p = c != null ? c.PointToScreen(pt) : Cursor.Position;
                }
                if (cal.Visible && !OnScreen(cal, p) && !OnScreen(calBtn, p)) cal.Visible = false;
            }
            return false;
        }

        static bool OnScreen(Control c, Point screen)
        {
            return c.RectangleToScreen(c.ClientRectangle).Contains(screen);
        }

        // ---------- layout ----------

        void LayoutHeader()
        {
            int cy = header.Height / 2 + S(2);
            calBtn.Location = new Point(S(10), cy - calBtn.Height / 2);
            dateLabel.Location = new Point(calBtn.Right + S(10), cy - dateLabel.Height / 2);
            int right = header.Width - S(12);
            if (showToday)
            {
                todayBtn.Location = new Point(right - todayBtn.Width, cy - todayBtn.Height / 2);
            }
        }

        void LayoutStatus()
        {
            fileLabel.Location = new Point(S(14), (statusBar.Height - fileLabel.Height) / 2 + 1);
            stateLabel.Location = new Point(statusBar.Width - S(14) - stateLabel.Width, (statusBar.Height - stateLabel.Height) / 2 + 1);
        }

        void LayoutContent()
        {
            if (inLayout || scroll.Width <= 0) return;
            inLayout = true;
            try
            {
                int full = scroll.Width;
                int h = LayoutAt(full);
                if (h > scroll.Height) LayoutAt(full - SystemInformation.VerticalScrollBarWidth);
            }
            finally { inLayout = false; }
        }

        int LayoutAt(int w)
        {
            int m = S(12);
            int inner = Math.Max(S(100), w - m * 2);
            int y = S(8);

            int th = todo.PreferredHeightFor(inner);
            todo.SetBounds(m, y, inner, th);
            y += th;

            int rowH = Math.Max(S(28), addBox.PreferredHeight + S(8));
            int boxX = m + S(8) + S(15) + S(10);
            plus.SetBounds(m + S(8), y, S(15), rowH);
            addBox.SetBounds(boxX, y + (rowH - addBox.PreferredHeight) / 2, inner + m - boxX - S(8), addBox.PreferredHeight);
            y += rowH + S(12);

            if (showPast)
            {
                int ph = past.PreferredHeightFor(inner);
                past.SetBounds(m, y, inner, ph);
                y += ph + S(12);
            }

            divider.SetBounds(S(20), y, Math.Max(1, w - S(40)), 1);
            y += 1 + S(12);

            int mw = inner - S(16);
            int need = MeasureMemo(mw);
            int fill = scroll.Height - y - S(16);
            int mh = Math.Max(need, Math.Max(fill, S(80)));
            memo.SetBounds(m + S(8), y, mw, mh);
            y += mh + S(16);

            content.Size = new Size(w, y);
            return y;
        }

        int MeasureMemo(int width)
        {
            string t = memo.Text;
            if (t.Length == 0 || t.EndsWith("\n")) t += " ";
            var sz = TextRenderer.MeasureText(t, memo.Font, new Size(Math.Max(10, width - S(8)), int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix);
            return sz.Height + memo.Font.Height;
        }

        void EnsureCaretVisible()
        {
            if (!memo.Focused) return;
            int lh = memo.Font.Height;
            Point p;
            int len = memo.TextLength;
            if (memo.SelectionStart >= len && len > 0)
            {
                p = memo.GetPositionFromCharIndex(len - 1);
                if (memo.Text[len - 1] == '\n') p = new Point(0, p.Y + lh);
            }
            else p = memo.GetPositionFromCharIndex(memo.SelectionStart);

            Point sp = scroll.PointToClient(memo.PointToScreen(p));
            int vis = scroll.ClientSize.Height;
            int cur = -scroll.AutoScrollPosition.Y;
            if (sp.Y + lh + S(8) > vis) scroll.AutoScrollPosition = new Point(0, cur + sp.Y + lh + S(8) - vis);
            else if (sp.Y < 0) scroll.AutoScrollPosition = new Point(0, Math.Max(0, cur + sp.Y - S(8)));
        }

        void UpdateHeader()
        {
            dateLabel.Text = NoteFile.Key(current) + " (" + Theme.DayNames[(int)current.DayOfWeek] + ")";
            showToday = current != DateTime.Today;
            todayBtn.Visible = showToday;
            todo.ShowMoveToToday = current < DateTime.Today;
            fileLabel.Text = FileName(current);
            LayoutHeader();
            LayoutStatus();
        }

        void SetState(string s)
        {
            stateLabel.Text = s;
            LayoutStatus();
        }

        void ToggleCalendar()
        {
            if (cal.Visible) { cal.Visible = false; return; }
            cal.Location = new Point(S(12), header.Bottom - S(6));
            cal.Open(current);
        }

        // ---------- input ----------

        void AddBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            e.Handled = true;
            string t = addBox.Text.Trim();
            if (t.Length == 0) return;
            todo.AddItem(t);
            addBox.Text = "";
        }

        void Memo_TextChanged(object sender, EventArgs e)
        {
            if (loading) return;
            note.Memo = memo.Text.Replace("\r\n", "\n");
            MarkDirty(true);
            LayoutContent();
            EnsureCaretVisible();
        }

        // ---------- files ----------

        static string FileName(DateTime d) { return NoteFile.Key(d) + ".md"; }
        string PathFor(DateTime d) { return Path.Combine(dir, FileName(d)); }

        void LoadDate(DateTime d)
        {
            todo.CommitEdit();
            SaveNow();
            current = d.Date;
            string path = PathFor(current);
            string text = File.Exists(path) ? ReadText(path) : null;
            if (text != null) ApplyNote(NoteFile.Parse(text), File.GetLastWriteTimeUtc(path), text, false);
            else ApplyNote(new Note(), DateTime.MinValue, null, false);
            UpdateHeader();
            SetState("");
        }

        void ApplyNote(Note n, DateTime writeUtc, string text, bool keepPosition)
        {
            loading = true;
            note = n;
            knownWriteUtc = writeUtc;
            lastSavedText = text;
            dirty = false;
            todo.Note = n;
            int sel = memo.SelectionStart;
            memo.Text = n.Memo.Replace("\n", "\r\n");
            if (keepPosition) memo.SelectionStart = Math.Min(sel, memo.TextLength);
            loading = false;
            snapshot = NoteFile.Serialize(current, n);
            if (!restoring) { undoSteps.Clear(); redoSteps.Clear(); extraFiles = null; }

            int y = -scroll.AutoScrollPosition.Y;
            LayoutContent();
            scroll.AutoScrollPosition = new Point(0, keepPosition ? y : 0);
            if (current == DateTime.Today && !keepPosition) RescanPending();
            else UpdatePast();
        }

        // ---------- undo ----------

        void RecordUndo(bool memoEdit)
        {
            if (restoring) return;
            string now = NoteFile.Serialize(current, note);
            if (now == snapshot && extraFiles == null) return;
            UndoStep top = undoSteps.Count > 0 ? undoSteps[undoSteps.Count - 1] : null;
            // Typing in the memo is grouped: one step per burst (a 1.5s pause starts a new one).
            if (memoEdit && extraFiles == null && top != null && top.Memo && (DateTime.Now - top.At).TotalSeconds < 1.5)
                top.At = DateTime.Now;
            else
            {
                var step = new UndoStep();
                step.Files.Add(new KeyValuePair<DateTime, string>(current, snapshot));
                if (extraFiles != null) step.Files.AddRange(extraFiles);
                step.Memo = memoEdit;
                PushUndo(step);
            }
            snapshot = now;
            extraFiles = null;
        }

        void PushUndo(UndoStep step)
        {
            step.At = DateTime.Now;
            undoSteps.Add(step);
            if (undoSteps.Count > MaxUndo) undoSteps.RemoveAt(0);
            redoSteps.Clear();
        }

        void Undo() { Restore(undoSteps, redoSteps, "되돌림"); }
        void Redo() { Restore(redoSteps, undoSteps, "다시 실행"); }

        // Pops a step, records the present state of the same files on the other list, then restores them.
        void Restore(List<UndoStep> from, List<UndoStep> to, string state)
        {
            if (from.Count == 0) return;
            todo.CommitEdit();
            var step = from[from.Count - 1];
            from.RemoveAt(from.Count - 1);

            var inverse = new UndoStep();
            inverse.At = DateTime.Now;
            foreach (var f in step.Files)
            {
                string present;
                if (f.Key == current) present = NoteFile.Serialize(current, note);
                else present = File.Exists(PathFor(f.Key)) ? ReadText(PathFor(f.Key)) : null;
                inverse.Files.Add(new KeyValuePair<DateTime, string>(f.Key, present));
            }
            to.Add(inverse);

            try
            {
                foreach (var f in step.Files)
                {
                    if (f.Key == current)
                    {
                        restoring = true;
                        try { ApplyNote(NoteFile.Parse(f.Value ?? ""), knownWriteUtc, lastSavedText, true); }
                        finally { restoring = false; }
                        dirty = true;
                        saveTimer.Stop();
                        saveTimer.Start();
                    }
                    else if (f.Value == null) { if (File.Exists(PathFor(f.Key))) File.Delete(PathFor(f.Key)); }
                    else WriteAtomic(PathFor(f.Key), f.Value);
                }
                SetState(state);
            }
            catch (Exception ex) { SetState(state + " 실패: " + ex.Message); }
            if (current == DateTime.Today) RescanPending();
        }

        void MarkDirty(bool memoEdit)
        {
            if (loading) return;
            RecordUndo(memoEdit);
            dirty = true;
            SetState("저장 중…");
            saveTimer.Stop();
            saveTimer.Start();
        }

        void SaveNow()
        {
            saveTimer.Stop();
            if (!dirty) return;
            string key = NoteFile.Key(current);
            string path = PathFor(current);
            bool exists = File.Exists(path);
            if (!exists && note.IsEmpty)
            {
                // Don't create empty files just for visiting a day.
                dirty = false;
                SetState("");
                return;
            }
            try
            {
                // The file changed on disk (another device) since we read it: keep that version as a copy.
                if (exists && File.GetLastWriteTimeUtc(path) != knownWriteUtc)
                {
                    string disk = ReadText(path);
                    if (disk != null && disk != lastSavedText)
                    {
                        string backup = Path.Combine(dir, key + " (conflict " +
                            DateTime.Now.ToString("HHmmss", CultureInfo.InvariantCulture) + ").md");
                        File.WriteAllText(backup, disk, new UTF8Encoding(false));
                    }
                }

                string text = NoteFile.Serialize(current, note);
                WriteAtomic(path, text);

                knownWriteUtc = File.GetLastWriteTimeUtc(path);
                lastSavedText = text;
                dirty = false;
                SetState("저장됨");
            }
            catch (Exception ex)
            {
                SetState("저장 실패: " + ex.Message);
                saveTimer.Start(); // retry
            }
        }

        // Write to a hidden temp file first, then swap it in, so a sync never sees a half-written note.
        void WriteAtomic(string path, string text)
        {
            string tmp = Path.Combine(dir, "." + Path.GetFileName(path) + ".tmp");
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            if (File.Exists(path))
            {
                try { File.Replace(tmp, path, null); }
                catch (Exception) { File.Copy(tmp, path, true); File.Delete(tmp); }
            }
            else File.Move(tmp, path);
        }

        static string ReadText(string path)
        {
            for (int i = 0; i < 3; i++)
            {
                try
                {
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var sr = new StreamReader(fs, Encoding.UTF8, true))
                        return sr.ReadToEnd();
                }
                catch (IOException) { System.Threading.Thread.Sleep(60); }
                catch (UnauthorizedAccessException) { return null; }
            }
            return null;
        }

        void Watcher_Event(object sender, FileSystemEventArgs e)
        {
            if (string.Equals(e.Name, FileName(current), StringComparison.OrdinalIgnoreCase))
            {
                watchTimer.Stop();
                watchTimer.Start();
            }
            else
            {
                // Another day's note changed (other device, or "오늘로"): refresh the past list.
                rescanTimer.Stop();
                rescanTimer.Start();
            }
        }

        // Reload when another device (OneDrive sync) changed the current note and we have no unsaved edits.
        void CheckExternal()
        {
            if (loading) return;
            string path = PathFor(current);
            if (!File.Exists(path)) return;
            DateTime mt;
            try { mt = File.GetLastWriteTimeUtc(path); } catch { return; }
            if (mt == knownWriteUtc) return;
            string text = ReadText(path);
            if (text == null) return;
            if (text == lastSavedText) { knownWriteUtc = mt; return; }
            if (dirty) return; // our save will keep the disk version as a conflict copy
            todo.CommitEdit();
            ApplyNote(NoteFile.Parse(text), mt, text, true);
            SetState("다른 기기에서 갱신됨");
        }

        HashSet<int> LoadNoteDays(DateTime month)
        {
            var set = new HashSet<int>();
            try
            {
                string prefix = month.ToString("yyyy-MM", CultureInfo.InvariantCulture);
                foreach (string f in Directory.GetFiles(dir, prefix + "-*.md"))
                {
                    DateTime d;
                    if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f), "yyyy-MM-dd",
                            CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
                        set.Add(d.Day);
                }
            }
            catch { }
            if (month.Year == current.Year && month.Month == current.Month)
            {
                if (note.IsEmpty) set.Remove(current.Day);
                else set.Add(current.Day);
            }
            return set;
        }

        // ---------- window position ----------

        static string WindowFile
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "DailyNote", "window.txt");
            }
        }

        void RestoreWindow()
        {
            try
            {
                if (!File.Exists(WindowFile)) return;
                string[] p = File.ReadAllText(WindowFile).Split(' ');
                var r = new Rectangle(int.Parse(p[0]), int.Parse(p[1]), int.Parse(p[2]), int.Parse(p[3]));
                foreach (var s in Screen.AllScreens)
                {
                    if (s.WorkingArea.IntersectsWith(r))
                    {
                        StartPosition = FormStartPosition.Manual;
                        Bounds = r;
                        return;
                    }
                }
            }
            catch { }
        }

        void SaveWindow()
        {
            try
            {
                Rectangle r = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                Directory.CreateDirectory(Path.GetDirectoryName(WindowFile));
                File.WriteAllText(WindowFile, r.X + " " + r.Y + " " + r.Width + " " + r.Height);
            }
            catch { }
        }
    }
}
