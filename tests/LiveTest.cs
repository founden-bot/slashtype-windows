using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

/// <summary>
/// Types real keys into real apps on a real Windows desktop, with Slashtype running, and reads back what each app holds.
/// LiveTest.exe &lt;Slashtype.exe or "store"&gt; &lt;folder for the report&gt;. The snippets are invented.
/// </summary>
internal static partial class LiveTest
{
    [StructLayout(LayoutKind.Sequential)] struct KEY { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSE { public int dx, dy; public uint data, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Explicit)] struct U { [FieldOffset(0)] public MOUSE m; [FieldOffset(0)] public KEY k; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public U u; }
    [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] i, int size);
    [DllImport("user32.dll")] static extern short VkKeyScan(char c);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int how);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int max);
    [DllImport("user32.dll", EntryPoint = "SendMessageW", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageText(IntPtr h, uint m, IntPtr w, string l);
    [DllImport("user32.dll", EntryPoint = "SendMessageW", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageBuf(IntPtr h, uint m, IntPtr w, StringBuilder l);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);

    static readonly StringBuilder report = new StringBuilder();
    static int bad;
    static string folder;
    static void Say(string s) { Console.WriteLine(s); report.AppendLine(s); }

    static INPUT K(ushort vk, bool up) => new INPUT { type = 1, u = new U { k = new KEY { vk = vk, scan = (ushort)MapVirtualKey(vk, 0), flags = up ? 2u : 0u } } };
    /// <summary>How long Ctrl and Shift stay down after their key: Windows 11's Notepad looks at them late.</summary>
    static int hold;
    static void Press(ushort vk, int gap) { SendInput(1, new[] { K(vk, false) }, Marshal.SizeOf(typeof(INPUT))); if (gap > 0) Thread.Sleep(gap / 3); SendInput(1, new[] { K(vk, true) }, Marshal.SizeOf(typeof(INPUT))); if (gap > 0) Thread.Sleep(gap); }
    static void Hold(ushort vk, bool down) => SendInput(1, new[] { K(vk, !down) }, Marshal.SizeOf(typeof(INPUT)));
    static void Type(string text, int gap)
    {
        foreach (var c in text)
        {
            if (c == '\n') { Press(13, gap); continue; }
            if (c == '\x18') { Press(38, gap); continue; }
            short s = VkKeyScan(c); bool shift = (s & 0x100) != 0;
            if (shift) Hold(16, true);
            Press((ushort)(s & 0xFF), gap);
            if (shift) { if (hold > 0) Thread.Sleep(hold); Hold(16, false); }
        }
    }
    static void Chord(ushort[] with, ushort key) { foreach (var w in with) Hold(w, true); Thread.Sleep(30); Press(key, 10); Thread.Sleep(hold); foreach (var w in with.Reverse()) Hold(w, false); }

    static string Show(string s) => (s ?? "null").Replace("\r\n", "\\n").Replace("\n", "\\n").Replace("\r", "\\n");
    static void Check(string what, string got, string want)
    {
        string a = (got ?? "").Replace("\r\n", "\n").Replace("\r", "\n"), b = want.Replace("\r\n", "\n");
        bool ok = a == b; if (!ok) bad++;
        Say((ok ? "ok      " : "WRONG   ") + what + (ok ? "" : ": got <" + Show(a) + "> want <" + Show(b) + ">"));
    }

    static string clip;
    static void Sta(Action a) { var t = new Thread(() => a()); t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join(); }
    static void Copy(string s) => Sta(() => Clipboard.SetDataObject(s, true, 10, 50));
    static string Pasteboard() { Sta(() => { try { clip = Clipboard.GetText(); } catch (Exception e) { clip = e.GetType().Name; } }); return clip; }

    /// <summary>An app the test can clear and read.</summary>
    sealed class Target { public string Name; public Action Clear; public Func<string> Read; public IntPtr Window; public bool Multiline = true; }

    const string Sig = "Kind regards,\nSam Rivera", Long = "It's \"done\": teh npm i -D (a[0]) omw -- 50% & more\n- one\n- two";

    static int lostAt;
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GUI info);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [StructLayout(LayoutKind.Sequential)] struct GUI { public int size, flags; public IntPtr active, focus, capture, menu, move, caret; public int l, t, r, b; }
    static IntPtr noteField;
    /// <summary>Which window has the keyboard when a field that should have text has none.</summary>
    static string Where(Target t)
    {
        var info = new GUI { size = Marshal.SizeOf(typeof(GUI)) }; var front = GetForegroundWindow();
        GetGUIThreadInfo(GetWindowThreadProcessId(front, out _), ref info);
        var name = new StringBuilder(80); if (info.focus != IntPtr.Zero) GetClassName(info.focus, name, 80);
        return "in front: " + (front == t.Window ? "the app" : Title(front)) + "; keyboard: " + info.focus + " " + name + "; the field read: " + noteField + " exists " + IsWindow(noteField) + " visible " + IsWindowVisible(noteField);
    }

    static void Front(Target t)
    {
        // A fresh machine can have its Start menu open: close it and click into the app, as a person would.
        for (int i = 0; i < 12 && (i == 0 || GetForegroundWindow() != t.Window); i++)
        {
            if (GetForegroundWindow() != t.Window) { Press(27, 20); SetForegroundWindow(t.Window); Thread.Sleep(250); }
            if (GetForegroundWindow() != t.Window) { ShowWindow(t.Window, 6); Thread.Sleep(300); ShowWindow(t.Window, 9); Thread.Sleep(500); }
            GetWindowRect(t.Window, out var r); SetCursorPos((r.Left + r.Right) / 2, r.Top + (r.Bottom - r.Top) * 45 / 100);
            SendInput(1, new[] { new INPUT { type = 0, u = new U { m = new MOUSE { flags = 2 } } } }, Marshal.SizeOf(typeof(INPUT)));
            SendInput(1, new[] { new INPUT { type = 0, u = new U { m = new MOUSE { flags = 4 } } } }, Marshal.SizeOf(typeof(INPUT)));
            Thread.Sleep(400);
        }
        if (GetForegroundWindow() != t.Window) Say("in front instead: " + Title(GetForegroundWindow()));
    }

    static void Run(Target t)
    {
        Say("== " + t.Name);
        Front(t);
        void Case(string what, string keys, string want, int gap)
        {
            string got = null;
            for (int round = 0; round < 3; round++)
            {
                t.Clear(); Thread.Sleep(120 + 2 * hold);
                string over = null; bool watching = true;
                var watch = new Thread(() => { while (watching) { var f = GetForegroundWindow(); if (f != t.Window) over = Title(f) + " "; Thread.Sleep(8); } }) { IsBackground = true }; watch.Start();
                Type(keys, gap);
                var clock = Stopwatch.StartNew(); bool same = false;
                if (hold > 0) Thread.Sleep(1500); // asked for its text while keys are on their way, this field drops them
                while (!same && clock.ElapsedMilliseconds < 5000) { Thread.Sleep(hold > 0 ? 600 : 80); got = t.Read(); same = (got ?? "").Replace("\r\n", "\n").Replace("\r", "\n") == want; }
                watching = false; watch.Join();
                if (same || over == null) break;
                Say("        (" + what + ": once more, " + over.Trim() + " came in front)"); if (GetForegroundWindow() != t.Window) Shot("in-front"); SetForegroundWindow(t.Window); Thread.Sleep(700); if (Title(GetForegroundWindow()) == "Open") Press(27, 60); Thread.Sleep(800);
            }
            Check(what + (gap == 0 ? " (burst)" : ""), got, want);
            if (hold > 0 && got != null && got.Length == 0) { Say("        " + Where(t)); if (lostAt++ < 2) Shot("lost-" + lostAt); }
        }
        Copy("the person's own copy");
        foreach (var gap in new[] { 35, 0 })
        {
            Case("one line, words after it", "Call /thanks now please", "Call Thank you, talk soon. now please", gap);
            Case("two in a row", "/thanks /thanks!", "Thank you, talk soon. Thank you, talk soon.!", gap);
            Case("a number", "call /phone today", "call 0201234567 today", gap);
            Case("shorter keyword and a space", "see /mo ok", "see month ok", gap);
            Case("longer keyword", "see /monitor ok", "see the monitor ok", gap);
            Case("ends with Shift held", "Hey /A? yes", "Hey Any questions yes", gap);
            Case("not in a word", "a/thanks", "a/thanks", gap);
            Case("a plain word, and with a capital", "Btw, so btw ok btwo", "By the way, so by the way ok btwo", gap);
            Case("a mark in brackets", "so /ina, then", "so [inaudible], then", gap);
            if (t.Multiline) Case("two lines", "Bye /sig end", "Bye " + Sig + " end", gap);
            if (t.Multiline) Case("autocorrect bait", "x /long y", "x " + Long + " y", gap);
        }
        // Blanks: typed over one after the other, with Tab between them; \x1b is Escape. Firefox tells no other program where its text stands.
        if (!t.Name.StartsWith("Firefox"))
        {
            foreach (var gap in new[] { 60, 25 })
            {
                Case("blanks, on one line, " + gap, "/see" + "Mia\tMonday\t Ok", "Dear Mia, see you on Monday. Ok", gap);
                if (t.Multiline) Case("blanks, on several lines, " + gap, "x /note" + "stress\tlow\t5\t Ok", "x Client reports stress this week.\n\nMood: low, sleep 5 hours.\n\nPlan: continue. Ok", gap);
                if (t.Multiline) Case("blanks that open a line, " + gap, "x /plan" + "rest\twalk\tMonday\t Ok", "x Goal: rest\nwalk next\n\nMonday review. Done Ok", gap);
                // The blanks end their lines, one before an empty line, and the person's own next line stands below: \x18 is the arrow up.
                if (t.Multiline) Case("blanks that end a line, " + gap, "top\nend\x18 /said" + "a\tb\tc\td\t Ok", "top Said: a\nSeen: b\n\nPlan: c\nd\nDone Ok\nend", gap);
            }
            Case("a blank left as it is", "/seeMia\t\t Ok", "Dear Mia, see you on [day]. Ok", 60);
            Case("Escape leaves the rest", "/seeMia\x1b x", "Dear Mia x, see you on [day].", 60);
            Case("a snippet inside a blank", "/see/phone\tMonday\t Ok", "Dear 0201234567, see you on Monday. Ok", 60);
            Case("a blank after a waiting keyword", "/ha Mia\tOk", "Hi Mia, hello Ok", 60);
        }
        Case("the cursor goes back", "/dearDana", "Dear Dana, thank you.", 35);
        Case("what was copied", "saw /clip ok", "saw <the person's own copy> ok", 35);
        Thread.Sleep(900);
        Check("the clipboard came back", Pasteboard(), "the person's own copy");
        // Quick Search over this app
        t.Clear(); Type("Say ", 30);
        Chord(new ushort[] { 17, 18 }, 0xBF); Thread.Sleep(900);
        Shot(t.Name.Split(' ')[0] + "-search");
        Type("talk soon", 30); Thread.Sleep(200); Press(13, 30); if (hold > 0) Thread.Sleep(1500);
        for (int i = 0; i < 50 && t.Read() != "Say Thank you, talk soon."; i++) Thread.Sleep(hold > 0 ? 600 : 100);
        Check("Quick Search puts it in", t.Read(), "Say Thank you, talk soon.");
        Shot(t.Name.Split(' ')[0]);
    }

    /// <summary>A long snippet and a letter right after it, again and again: how long until Notepad shows the letter.</summary>
    static void LongOnes(Target t)
    {
        Say("== " + t.Name + ", a long snippet and a letter"); Front(t);
        int late = 0, rounds = 0; long worst = 0; string want = "x " + Long + " y";
        for (int i = 0; i < 24; i++)
        {
            if (GetForegroundWindow() != t.Window) { Front(t); if (GetForegroundWindow() != t.Window) continue; }
            t.Clear(); Thread.Sleep(300); Type("x /long y", 35);
            var clock = Stopwatch.StartNew(); Thread.Sleep(1500); string got = "";
            while (clock.ElapsedMilliseconds < 9000) { got = (t.Read() ?? "").Replace("\r\n", "\n").Replace("\r", "\n"); if (got == want) break; Thread.Sleep(600); }
            rounds++; long took = clock.ElapsedMilliseconds; worst = Math.Max(worst, took);
            if (took > 4900) { late++; bad++; Say("long    " + took + " ms, " + (got == want ? "it came" : "got <" + Show(got) + ">")); }
        }
        Say("long: late or wrong in " + late + " of " + rounds + ", at most " + worst + " ms");
    }

    /// <summary>The same typing with Slashtype not running: what the app itself makes of it on this machine.</summary>
    static void Alone(Target t, Process app)
    {
        Say("== " + t.Name + " alone, Slashtype closed: " + app.HasExited);
        Front(t);
        int lost = 0, all = 0;
        foreach (var gap in new[] { 35, 0 }) for (int i = 0; i < 21; i++)
        {
            var keys = i % 3 == 0 ? "Call me now please" : i % 3 == 1 ? "a/thanks see you ok" : "call 0201234567 today";
            if (GetForegroundWindow() != t.Window) { SetForegroundWindow(t.Window); Thread.Sleep(900); if (GetForegroundWindow() != t.Window) { Say("alone   not in front"); continue; } } t.Clear(); Thread.Sleep(300); Type(keys, gap); Thread.Sleep(900); var got = t.Read(); all++;
            if (got != keys) { lost++; Say("alone   gap " + gap + ": got <" + got + "> want <" + keys + ">"); }
        }
        if (noteField != IntPtr.Zero)
        {
            // A long text put into the field, and a letter typed right after it: how long until Notepad shows that letter.
            int late = 0, rounds = 0; long worst = 0;
            for (int i = 0; i < 14; i++)
            {
                if (GetForegroundWindow() != t.Window) { Front(t); if (GetForegroundWindow() != t.Window) continue; }
                t.Clear(); Thread.Sleep(300); Type("x ", 35); Thread.Sleep(120);
                SendMessageText(noteField, 0xC2, (IntPtr)1, Long.Replace("\n", "\r")); Thread.Sleep(90); Type(" y", 35);
                var clock = Stopwatch.StartNew(); Thread.Sleep(1500); string got = "", want = "x " + Long + " y";
                while (clock.ElapsedMilliseconds < 12000) { got = (t.Read() ?? "").Replace("\r\n", "\n").Replace("\r", "\n"); if (got == want) break; Thread.Sleep(600); }
                rounds++; long took = clock.ElapsedMilliseconds; worst = Math.Max(worst, took);
                if (took > 4900) { late++; Say("alone   a letter after a long text: " + took + " ms, " + (got == want ? "it came" : "got <" + Show(got) + ">")); }
            }
            Say("alone: a letter after a long text took 5 s or more in " + late + " of " + rounds + ", at most " + worst + " ms");
        }
        Say("alone: " + lost + " of " + all + " came out wrong"); if (all == 0) bad++;
    }

    static void Shot(string name)
    {
        try
        {
            var b = Screen.PrimaryScreen.Bounds;
            using (var bmp = new Bitmap(b.Width, b.Height)) { using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(b.Location, Point.Empty, b.Size); bmp.Save(Path.Combine(folder, "shot-" + name + ".png")); }
        }
        catch (Exception e) { Say("no picture of " + name + ": " + e.GetType().Name); }
    }

    static AutomationElement Find(IntPtr window, params ControlType[] types)
    {
        for (int i = 0; i < 40; i++)
        {
            var root = AutomationElement.FromHandle(window);
            foreach (var type in types) { var e = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, type)); if (e != null) return e; }
            Thread.Sleep(250);
        }
        return null;
    }
    static string TextOf(AutomationElement e)
    {
        if (e.TryGetCurrentPattern(TextPattern.Pattern, out var t)) return ((TextPattern)t).DocumentRange.GetText(-1);
        if (e.TryGetCurrentPattern(ValuePattern.Pattern, out var v)) return ((ValuePattern)v).Current.Value;
        return null;
    }
    static void SelectAllDelete() { Chord(new ushort[] { 17 }, 0x41); Thread.Sleep(60); Press(46, 20); }

    static Target OwnForm(bool slow)
    {
        TextBox box = null; Form form = null; var ready = new ManualResetEvent(false);
        var t = new Thread(() =>
        {
            form = new Form { Text = slow ? "Slow app" : "Plain app", Width = 700, Height = 300, StartPosition = FormStartPosition.CenterScreen, TopMost = false };
            box = new TextBox { Multiline = true, Dock = DockStyle.Fill, Font = new Font("Segoe UI", 14), AcceptsReturn = true };
            if (slow) box.KeyDown += (s, e) => { if (e.KeyCode == Keys.ControlKey) Thread.Sleep(1200); };
            form.Controls.Add(box); form.Shown += (s, e) => { form.Activate(); ready.Set(); };
            Application.Run(form);
        });
        t.SetApartmentState(ApartmentState.STA); t.IsBackground = true; t.Start(); ready.WaitOne(8000);
        var handle = (IntPtr)form.Invoke(new Func<IntPtr>(() => form.Handle));
        return new Target { Name = slow ? "slow app (1.2 s behind on every paste)" : "plain text box", Window = handle, Clear = () => { form.Invoke(new Action(() => { box.Clear(); box.Focus(); box.SelectionStart = 0; })); Press(36, 20); }, Read = () => (string)form.Invoke(new Func<string>(() => box.Text)) };
    }

    static Target Notepad()
    {
        var file = Path.Combine(folder, "note.txt"); File.WriteAllText(file, "");
        var before = new HashSet<int>(Process.GetProcessesByName("notepad").Select(p => p.Id));
        Process.Start(new ProcessStartInfo("notepad.exe", "\"" + file + "\"") { UseShellExecute = true });
        IntPtr window = IntPtr.Zero;
        for (int i = 0; i < 60 && window == IntPtr.Zero; i++) { Thread.Sleep(250); foreach (var p in Process.GetProcessesByName("notepad")) if (p.MainWindowHandle != IntPtr.Zero) window = p.MainWindowHandle; }
        if (window == IntPtr.Zero) return null;
        SetForegroundWindow(window); Thread.Sleep(1200);
        var edit = Find(window, ControlType.Document, ControlType.Edit);
        if (edit == null) return null;
        edit.SetFocus();
        if (edit.Current.ClassName.StartsWith("RichEditD2D")) hold = 90;
        Say("Notepad's text field: " + edit.Current.ClassName);
        if (hold == 0) return new Target { Name = "Notepad", Window = window, Clear = SelectAllDelete, Read = () => TextOf(edit) };
        // Windows 11's: read from the field itself, and cleared by it, since it takes Ctrl+A late on a busy machine.
        var field = (IntPtr)edit.Current.NativeWindowHandle; noteField = field; Say("read from the field itself: " + (field != IntPtr.Zero)); Thread.Sleep(30000);
        return new Target { Name = "Notepad (Windows 11)", Window = window,
            Clear = () => { Thread.Sleep(300); SendMessageText(field, 0x000C, IntPtr.Zero, ""); Press(35, 60); Thread.Sleep(200); },
            Read = () => { var s = new StringBuilder(4000); SendMessageBuf(field, 0x000D, (IntPtr)4000, s); return s.ToString(); } };
    }

    /// <summary>A page in Edge that says in its title what its field holds.</summary>
    static Target Edge(bool rich, string which = "msedge", bool trace = false)
    {
        bool chrome = which == "chrome", firefox = which == "firefox";
        var exe = (firefox ? new[] { @"C:\Program Files\Mozilla Firefox\firefox.exe" } : chrome ? new[] { @"C:\Program Files\Google\Chrome\Application\chrome.exe", @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe" }
            : new[] { @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", @"C:\Program Files\Microsoft\Edge\Application\msedge.exe" }).FirstOrDefault(File.Exists);
        if (exe == null) return null;
        var mark = rich ? "R[" : "A[";
        var page = Path.Combine(folder, rich ? "rich.html" : "area.html");
        var field = rich ? "<div id=f contenteditable style='white-space:pre-wrap;min-height:200px;border:1px solid'></div>" : "<textarea id=f rows=9 cols=70></textarea>";
        // Observe input types in an isolated test page. This only uses the shipped example.
        var events = trace ? "const events=[];f.addEventListener('input',e=>events.push(e.inputType));" : "";
        var suffix = trace ? "+events.join(',')" : "";
        File.WriteAllText(page, "<!doctype html><meta charset=utf-8><title>start</title><body style='font:16px sans-serif'>" + field + "<script>const f=document.getElementById('f');const v=()=>f.value??f.innerText;" + events + "const s=()=>{document.title='" + (rich ? "R" : "A") + "['+encodeURIComponent(v())+']'" + suffix + "};f.oninput=s;f.focus();s();setInterval(()=>{s();if(document.activeElement!==f)f.focus()},60)</script>");
        var profile = Path.Combine(folder, which + "-" + rich); var url = "file:///" + page.Replace('\\', '/');
        if (firefox)
        {
            Directory.CreateDirectory(profile);
            File.WriteAllText(Path.Combine(profile, "user.js"), string.Join("\n", new[] { "browser.aboutwelcome.enabled", "browser.shell.checkDefaultBrowser", "datareporting.policy.dataSubmissionEnabled", "browser.sessionstore.resume_from_crash" }.Select(n => "user_pref(\"" + n + "\", false);")) + "\nuser_pref(\"browser.startup.homepage_override.mstone\", \"ignore\");\nuser_pref(\"termsofuse.bypassNotification\", true);\n");
        }
        Process.Start(new ProcessStartInfo(exe, firefox ? "-no-remote -profile \"" + profile + "\" -new-window \"" + url + "\"" : "--mute-audio --no-first-run --no-default-browser-check --disable-features=msEdgeSidebarV2 --user-data-dir=\"" + profile + "\" --app=\"" + url + "\"") { UseShellExecute = false });
        IntPtr window = IntPtr.Zero;
        for (int i = 0; i < 80 && window == IntPtr.Zero; i++) { Thread.Sleep(250); var front = GetForegroundWindow(); if (Title(front).StartsWith(mark)) window = front; else foreach (var p in Process.GetProcessesByName(which)) if (p.MainWindowTitle.StartsWith(mark)) window = p.MainWindowHandle; }
        if (window == IntPtr.Zero) return null;
        SetForegroundWindow(window); Thread.Sleep(1500);
        return new Target { Name = (firefox ? "Firefox" : chrome ? "Chrome" : "Edge") + (rich ? "-editor (rich text)" : "-textarea"), Window = window, Clear = SelectAllDelete, Read = () => { Thread.Sleep(90); var s = Title(window); int a = s.IndexOf('['), b = s.IndexOf(']'); return a < 0 || b < a ? s : Uri.UnescapeDataString(s.Substring(a + 1, b - a - 1)).Replace('\u00a0', ' ').TrimEnd('\n'); } };
    }
    static string Title(IntPtr h) { var s = new StringBuilder(4000); GetWindowText(h, s, 4000); return s.ToString(); }

    static void KeepDesktopFree()
    {
        if (Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") != "github-hosted") return;
        new Thread(() => { while (true) { foreach (var n in new[] { "wsl", "WindowsTerminal", "OpenConsole" }) foreach (var p in Process.GetProcessesByName(n)) try { p.Kill(); } catch (Exception) { } Thread.Sleep(400); } }) { IsBackground = true }.Start(); // the test machine's own update prompt
    }

    static int Main(string[] args)
    {
        folder = Path.GetFullPath(args[1]); Directory.CreateDirectory(folder);
        if (args.Length == 5 && args[2] == "--first-reply") return FirstReply(args[0], args[3], args[4]);
        var home = Path.Combine(folder, "home"); Environment.SetEnvironmentVariable("SLASHTYPE_HOME", home);
        string S(string k, string t) => "{\"id\":\"" + Guid.NewGuid() + "\",\"keyword\":\"" + k + "\",\"name\":\"\",\"text\":\"" + t.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\"}";
        File.WriteAllText(Path.Combine(folder, "seed.json"), "{\"snippets\":[" + string.Join(",", S("/thanks", "Thank you, talk soon."), S("/phone", "0201234567"), S("/mo", "month"), S("btw", "by the way"), S("/monitor", "the monitor"), S("/A?", "Any questions"), S("/sig", Sig), S("/long", Long), S("/dear", "Dear {cursor}, thank you."), S("/see", "Dear [name], see you on [day]."), S("/plan", "Goal: [goal]\n[step] next\n\n[review date] review. Done"), S("/said", "Said: [what was said]\nSeen: [what you saw]\n\nPlan: [next step]\n[when]\nDone"), S("/note", "Client reports [situation] this week.\n\nMood: [mood], sleep [hours] hours.\n\nPlan: continue."), S("/ha", "Hi [name], hello"), S("/ina", "[inaudible]"), S("/happy", "happy"), S("/clip", "<{clipboard}>")) + "]}");
        Process.Start(new ProcessStartInfo(args[0], "--seed \"" + Path.Combine(folder, "seed.json") + "\"") { UseShellExecute = false }).WaitForExit();
        var app = Process.Start(new ProcessStartInfo(args[0]) { UseShellExecute = false });
        // A slow machine takes its time to start it: its window, which opens with it, must be there before the other app is.
        for (int i = 0; i < 100; i++) { try { if (File.ReadAllText(Path.Combine(home, "Slashtype.log")).Contains("watching keys") && Process.GetProcessById(app.Id).MainWindowHandle != IntPtr.Zero) break; } catch (Exception) { } Thread.Sleep(250); }
        KeepDesktopFree();
        Thread.Sleep(4000);
        Say(Environment.OSVersion + ", " + RuntimeInformation.OSArchitecture + ", app as " + (Environment.Is64BitProcess ? "64-bit" : "32-bit") + ", memory " + (Process.GetProcessById(app.Id).PrivateMemorySize64 >> 20) + " MB");
        Shot("app");
        var all = new Dictionary<string, Func<Target>[]> { { "own", new Func<Target>[] { () => OwnForm(false) } }, { "slow", new Func<Target>[] { () => OwnForm(true) } }, { "notepad", new Func<Target>[] { Notepad } }, { "plain", new Func<Target>[] { Notepad } }, { "long", new Func<Target>[] { Notepad } }, { "edge", new Func<Target>[] { () => Edge(false) } }, { "editor", new Func<Target>[] { () => Edge(true) } }, { "chrome", new Func<Target>[] { () => Edge(false, "chrome") } }, { "chromeeditor", new Func<Target>[] { () => Edge(true, "chrome") } }, { "firefox", new Func<Target>[] { () => Edge(false, "firefox") } }, { "firefoxeditor", new Func<Target>[] { () => Edge(true, "firefox") } } };
        foreach (var make in args.Length > 2 ? all[args[2].TrimEnd('2', '3', '4', '5')] : all.Values.SelectMany(a => a).ToArray())
        {
            try { // Closed before the app opens: closing it afterwards took the other window out of the front.
                if (args.Length > 2 && args[2].StartsWith("plain")) { Process.Start(new ProcessStartInfo(args[0], "--quit") { UseShellExecute = false }).WaitForExit(9000); app.WaitForExit(5000); }
                var t = make(); if (t == null) { Say("== an app could not be opened"); bad++; continue; } if (args.Length > 2 && args[2].StartsWith("plain")) Alone(t, app); else if (args.Length > 2 && args[2].StartsWith("long")) LongOnes(t); else Run(t); }
            catch (Exception e) { Say("== stopped: " + e.GetType().Name + " " + e.Message); bad++; }
        }
        Say(bad == 0 ? "ALL RIGHT" : bad + " WRONG");
        Process.Start(new ProcessStartInfo(args[0], "--quit") { UseShellExecute = false }).WaitForExit(9000);
        Say("quits when asked: " + app.WaitForExit(3000));
        try { Say(File.ReadAllText(Path.Combine(home, "Slashtype.log"))); } catch (Exception) { }
        File.WriteAllText(Path.Combine(folder, "live.txt"), report.ToString());
        return bad == 0 ? 0 : 1;
    }
}
