using System;
using System.Text;
using DailyNote;

static class NoteFileTests
{
    static int fails;

    static void Check(bool ok, string name)
    {
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name);
        if (!ok) fails++;
    }

    static TodoItem Item(string text, int pr, bool done, int order)
    {
        var it = new TodoItem();
        it.Text = text; it.Priority = pr; it.Done = done; it.Order = order;
        return it;
    }

    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        var d = new DateTime(2026, 11, 27);

        // 1. sort + round trip
        var n = new Note();
        n.Todos.Add(Item("메일 회신", 2, false, 0));
        n.Todos.Add(Item("기획서 초안", 3, false, 1));
        n.Todos.Add(Item("회의록 정리", 1, true, 2));
        n.Todos.Add(Item("우선순위 없음", 0, false, 3));
        n.Todos.Add(Item("두 번째 중", 2, false, 4));
        n.Memo = "첫 줄\n\n셋째 줄";
        NoteFile.Sort(n);
        Check(n.Todos[0].Text == "기획서 초안" && n.Todos[1].Text == "메일 회신" && n.Todos[2].Text == "두 번째 중"
              && n.Todos[3].Text == "우선순위 없음" && n.Todos[4].Text == "회의록 정리", "sort: undone first, high > medium > low > none, stable");

        string s = NoteFile.Serialize(d, n);
        Console.WriteLine("---\n" + s + "---");
        var p = NoteFile.Parse(s);
        Check(NoteFile.Serialize(d, p) == s, "round trip is identical");
        Check(p.Todos.Count == 5 && p.Todos[4].Done && p.Todos[4].Priority == 1, "done + priority parsed");
        Check(p.Memo == "첫 줄\n\n셋째 줄", "memo blank lines preserved");

        // 2. file edited in Obsidian on a phone: CRLF, 🔺, a stray line, no memo section
        string ob = "# 2026-11-27\r\n\r\n## To do\r\n- [X] 폰에서 체크 \U0001F53A\r\n그냥 적은 줄\r\n- [ ] 새 할일\r\n";
        var q = NoteFile.Parse(ob);
        Check(q.Todos.Count == 2 && q.Todos[1].Done && q.Todos[1].Priority == 3 && q.Todos[1].Text == "폰에서 체크", "Obsidian edits parsed");
        Check(q.Memo == "그냥 적은 줄", "stray line moved to memo, not lost");

        // 3. free-form file with no sections
        var r = NoteFile.Parse("아무 형식 없는 메모\n- [ ] 할일 ⏫");
        Check(r.Memo == "아무 형식 없는 메모" && r.Todos.Count == 1 && r.Todos[0].Priority == 3, "free-form file");

        // 4. memo containing a '## To do' heading stays in memo
        var t = NoteFile.Parse("## Memo\n## To do\n- [ ] 메모 속 체크박스");
        Check(t.Todos.Count == 0 && t.Memo.Contains("메모 속 체크박스"), "memo section is never re-parsed");

        Check(new Note().IsEmpty, "new note is empty");
        Check(NoteFile.NextOrder(n) == 5, "next order");

        Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
        return fails;
    }
}
