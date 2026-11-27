using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace DailyNote
{
    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);

        // Usage: DailyNote.exe [--dir <notes folder>]
        // Without --dir the folder comes from daily_note.ini next to the exe (folder=...),
        // or defaults to %OneDrive%\obsidian\daily_note.
        [STAThread]
        static void Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }

            string argDir = null;
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "--dir") argDir = args[i + 1];

            Mutex mutex = null;
            if (argDir == null)
            {
                bool created;
                mutex = new Mutex(true, "DailyNote.SingleInstance", out created);
                if (!created)
                {
                    // Already running: bring that window to the front instead of opening a second writer.
                    IntPtr h = FindWindow(null, MainForm.TitleText);
                    if (h != IntPtr.Zero)
                    {
                        if (IsIconic(h)) ShowWindow(h, 9);
                        SetForegroundWindow(h);
                    }
                    return;
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            float dpi;
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiX;
            Theme.Init(dpi);

            string dir = argDir ?? ResolveNotesDir();
            try { Directory.CreateDirectory(dir); }
            catch (Exception ex)
            {
                MessageBox.Show("노트 폴더를 만들 수 없습니다.\n" + dir + "\n\n" + ex.Message, MainForm.TitleText);
                return;
            }

            Application.Run(new MainForm(dir, argDir == null));
            GC.KeepAlive(mutex);
        }

        static string ResolveNotesDir()
        {
            try
            {
                string ini = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "daily_note.ini");
                if (File.Exists(ini))
                {
                    foreach (string line in File.ReadAllLines(ini))
                    {
                        string t = line.Trim();
                        if (t.StartsWith("folder=", StringComparison.OrdinalIgnoreCase))
                        {
                            string v = Environment.ExpandEnvironmentVariables(t.Substring(7).Trim().Trim('"'));
                            if (v.Length > 0) return v;
                        }
                    }
                }
            }
            catch { }

            string root = Environment.GetEnvironmentVariable("OneDrive");
            if (string.IsNullOrEmpty(root)) root = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            return Path.Combine(root, "obsidian", "daily_note");
        }
    }
}
