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
        FileSystemWatcher watcher;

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

            // header: [calendar] date ........ [today]
            header.Dock = DockStyle.Top;
            header.Height = S(52);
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

            todo.Changed += delegate { MarkDirty(); LayoutContent(); };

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

            content.Controls.AddRange(new Control[] { todo, plus, addBox, divider, memo });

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
                if (DateTime.Today != lastToday) { lastToday = DateTime.Today; UpdateHeader(); }
            };
            lastToday = DateTime.Today;

            Application.AddMessageFilter(this);
            LoadDate(DateTime.Today);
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
                watcher.EnableRaisingEvents = true;
            }
            catch { watcher = null; }
            dayTimer.Start();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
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
            if (keyData == Keys.Escape && cal.Visible) { cal.Visible = false; return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // Close the calendar when clicking anywhere outside it.
        public bool PreFilterMessage(ref Message m)
        {
            if (cal.Visible && (m.Msg == 0x201 || m.Msg == 0x204 || m.Msg == 0xA1 || m.Msg == 0xA4))
            {
                Point p = Cursor.Position;
                if (!cal.RectangleToScreen(cal.ClientRectangle).Contains(p) &&
                    !calBtn.RectangleToScreen(calBtn.ClientRectangle).Contains(p))
                    cal.Visible = false;
            }
            return false;
        }

        // ---------- layout ----------

        void LayoutHeader()
        {
            int cy = header.Height / 2 + S(2);
            calBtn.Location = new Point(S(10), cy - calBtn.Height / 2);
            dateLabel.Location = new Point(calBtn.Right + S(10), cy - dateLabel.Height / 2);
            todayBtn.Location = new Point(header.Width - S(12) - todayBtn.Width, cy - todayBtn.Height / 2);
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
            todayBtn.Visible = current != DateTime.Today;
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
            MarkDirty();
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

            int y = -scroll.AutoScrollPosition.Y;
            LayoutContent();
            scroll.AutoScrollPosition = new Point(0, keepPosition ? y : 0);
        }

        void MarkDirty()
        {
            if (loading) return;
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
                string tmp = Path.Combine(dir, "." + key + ".md.tmp");
                File.WriteAllText(tmp, text, new UTF8Encoding(false));
                if (exists)
                {
                    try { File.Replace(tmp, path, null); }
                    catch (Exception) { File.Copy(tmp, path, true); File.Delete(tmp); }
                }
                else File.Move(tmp, path);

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
