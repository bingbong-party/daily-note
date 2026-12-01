using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace DailyNote
{
    class TodoItem
    {
        public string Text = "";
        public bool Done;
        public int Priority; // 0 = none, 1 = low, 2 = medium, 3 = high
        public int Order;    // insertion order, used as tie-breaker when sorting
    }

    class Note
    {
        public List<TodoItem> Todos = new List<TodoItem>();
        public string Memo = "";

        public bool IsEmpty
        {
            get { return Todos.Count == 0 && Memo.Trim().Length == 0; }
        }
    }

    // Reads and writes the Obsidian-compatible markdown format:
    //
    //   # 2026-11-27
    //
    //   ## To do
    //   - [ ] task text ⏫
    //   - [x] done task 🔽
    //
    //   ## Memo
    //   free text
    //
    // Priority markers follow the Obsidian Tasks plugin: ⏫ high, 🔼 medium, 🔽 low.
    static class NoteFile
    {
        const string High = "⏫";
        const string Highest = "\U0001F53A";
        const string Medium = "\U0001F53C";
        const string Low = "\U0001F53D";

        static readonly Regex TaskRe = new Regex(@"^\s*[-*+]\s+\[([ xX])\]\s?(.*)$");

        public static string Key(DateTime d)
        {
            return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        public static Note Parse(string text)
        {
            var note = new Note();
            if (string.IsNullOrEmpty(text)) return note;

            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            int section = 0; // 0 = before any section, 1 = to do, 2 = memo
            var extra = new List<string>();
            var memo = new List<string>();
            int order = 0;

            foreach (string line in lines)
            {
                string t = line.Trim();
                if (section != 2 && t.StartsWith("## "))
                {
                    string h = t.Substring(3).Trim().ToLowerInvariant().Replace(" ", "");
                    if (h == "todo") { section = 1; continue; }
                    if (h == "memo") { section = 2; continue; }
                }
                if (section == 2) { memo.Add(line); continue; }
                if (section == 0 && t.StartsWith("# ")) continue; // title line

                Match m = TaskRe.Match(line);
                if (m.Success)
                {
                    var it = new TodoItem();
                    it.Done = m.Groups[1].Value != " ";
                    it.Text = ExtractPriority(m.Groups[2].Value, out it.Priority);
                    it.Order = order++;
                    note.Todos.Add(it);
                    continue;
                }
                // Lines that aren't tasks (e.g. typed in Obsidian) are kept in the memo so nothing is lost.
                if (t.Length > 0) extra.Add(line);
            }

            var all = new List<string>(extra);
            if (extra.Count > 0 && memo.Any(l => l.Trim().Length > 0)) all.Add("");
            all.AddRange(memo);
            note.Memo = TrimBlankLines(all);
            Sort(note);
            return note;
        }

        public static string Serialize(DateTime d, Note n)
        {
            var sb = new StringBuilder();
            sb.Append("# ").Append(Key(d)).Append("\n\n## To do\n");
            foreach (var it in n.Todos)
            {
                sb.Append("- [").Append(it.Done ? "x" : " ").Append("] ");
                sb.Append(it.Text.Replace("\r", " ").Replace("\n", " "));
                string mark = it.Priority == 3 ? High : it.Priority == 2 ? Medium : it.Priority == 1 ? Low : null;
                if (mark != null) sb.Append(' ').Append(mark);
                sb.Append('\n');
            }
            sb.Append("\n## Memo\n");
            string memo = n.Memo.Replace("\r\n", "\n").TrimEnd();
            if (memo.Length > 0) sb.Append(memo).Append('\n');
            return sb.ToString();
        }

        // Unfinished first, done last; within each: high → medium → low → none, then insertion order.
        public static void Sort(Note n)
        {
            n.Todos = n.Todos.OrderBy(x => x.Done).ThenByDescending(x => x.Priority).ThenBy(x => x.Order).ToList();
        }

        public static int NextOrder(Note n)
        {
            return n.Todos.Count == 0 ? 0 : n.Todos.Max(x => x.Order) + 1;
        }

        static string ExtractPriority(string s, out int priority)
        {
            priority = 0;
            if (s.Contains(Highest) || s.Contains(High)) priority = 3;
            else if (s.Contains(Medium)) priority = 2;
            else if (s.Contains(Low)) priority = 1;
            s = s.Replace(Highest, "").Replace(High, "").Replace(Medium, "").Replace(Low, "").Replace("️", "");
            while (s.Contains("  ")) s = s.Replace("  ", " ");
            return s.Trim();
        }

        static string TrimBlankLines(List<string> lines)
        {
            int a = 0, b = lines.Count - 1;
            while (a <= b && lines[a].Trim().Length == 0) a++;
            while (b >= a && lines[b].Trim().Length == 0) b--;
            if (a > b) return "";
            return string.Join("\n", lines.Skip(a).Take(b - a + 1).Select(l => l.TrimEnd()).ToArray());
        }
    }
}
