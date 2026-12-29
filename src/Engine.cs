using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Slashtype
{
    /// <summary>
    /// Watches for a keyword and replaces it with the snippet's text, in any app.
    ///
    /// A low-level keyboard hook, on a thread of its own that does nothing else, reads each key as the app in front will
    /// (that app's keyboard layout) and hands it to the Matcher, which remembers at most the last 96 characters, in
    /// memory only. When a keyword is complete its last key never reaches the app; the keys pressed while the text goes
    /// in are held back and typed after it, in order.
    ///
    /// The text is pasted, so no autocorrect, bracket-closing or auto-indent of the app changes it and a line break never
    /// sends a chat message. It is typed key by key instead where a paste cannot work: a plain number, a window that
    /// controls another computer (that computer has its own clipboard), and when the clipboard cannot be used.
    /// </summary>
    internal sealed class Engine
    {
        /// <summary>On every key this app sends, so the hook never reads its own typing.</summary>
        private static readonly IntPtr Own = new IntPtr(0x51A57);

        private struct Key { public ushort Vk; public uint Scan, Flags; public bool Up => (Flags & 0x80) != 0; public bool Extended => (Flags & 1) != 0; }
        private class Job { }
        private sealed class Expansion : Job { public Matcher.Match Match; public Key Trigger; public bool Passed; }
        private sealed class Insertion : Job { public Snippet Snippet; public IntPtr Into; }
        private sealed class NextBlank : Job { public Key Tab; }

        private readonly object gate = new object();
        private readonly Matcher matcher = new Matcher();
        private Dictionary<string, Snippet> library = new Dictionary<string, Snippet>(StringComparer.Ordinal);
        private readonly Queue<Key> held = new Queue<Key>();
        private bool holding;
        private IntPtr window;
        private char dead;
        private readonly BlockingCollection<Job> jobs = new BlockingCollection<Job>();
        private readonly ClipboardLender clipboard = new ClipboardLender();
        private Native.HookProc proc;
        private IntPtr hook;
        private uint hookThread;

        /// <summary>Set while the person writes a keyword or a snippet in Slashtype's own editor.</summary>
        public volatile bool Editing;
        public volatile bool Paused;
        /// <summary>A snippet went in: which one, and whether its keyword was typed (on a background thread).</summary>
        public event Action<Snippet, bool> Used;
        /// <summary>When a key was last pressed, for the sync's pace.</summary>
        public int LastKey = Environment.TickCount;

        public void SetLibrary(IEnumerable<Snippet> snippets)
        {
            var next = new Dictionary<string, Snippet>(StringComparer.Ordinal);
            foreach (var s in snippets) if (!next.ContainsKey(s.Keyword)) next[s.Keyword] = s;
            bool blanks = next.Values.Any(s => Blanks.In(s.Text).Count > 0);
            lock (gate) { library = next; matcher.SetKeywords(next.Keys); hasBlanks = blanks; awake = IntPtr.Zero; }
        }

        public void Start()
        {
            // As high as the hook: it holds the gate the hook waits at, and Windows waits only so long for the hook.
            new Thread(Work) { IsBackground = true, Name = "expander", Priority = ThreadPriority.Highest }.Start();
            new Thread(Watch) { IsBackground = true, Name = "keys", Priority = ThreadPriority.Highest }.Start();
        }

        public void Stop()
        {
            if (hookThread != 0) Native.PostThreadMessage(hookThread, 0x12, IntPtr.Zero, IntPtr.Zero);
            clipboard.GiveBackNow();
        }

        /// <summary>A snippet with blanks went in and the person is filling them in (Blanks.cs): Tab and Escape are Slashtype's
        /// as long as this is not null. Under the gate.</summary>
        private BlankRun run;
        private enum Meaning { Ordinary, Next, Leave }

        private bool opening; private int openingSince;
        /// <summary>From the search shortcut until its panel has the keyboard, keys wait: what is typed right after the
        /// shortcut belongs to the search, not to the app behind it. Never longer than 1.2 seconds, whatever happens.</summary>
        public void WaitForSearch() { lock (gate) { if (holding) return; opening = true; openingSince = Environment.TickCount; } }
        public void SearchIsReady() { lock (gate) { if (!opening) return; opening = false; holding = true; } jobs.Add(new Job()); }

        public void Insert(Snippet snippet, IntPtr into) => jobs.Add(new Insertion { Snippet = snippet, Into = into });
        public string ClipboardText() => clipboard.Text();

        // ---- Reading keys ----------------------------------------------------------------------------------------

        /// <summary>
        /// How long Windows waits for this hook's answer, less one tick of its clock: 300 ms unless the PC says otherwise
        /// (tests/HookTimeout.cs measures it). After that the key has gone to the app whatever the hook answers, so a key
        /// kept back then would be typed twice.
        /// </summary>
        private static readonly int Patience = Math.Min(Setting("LowLevelHooksTimeout", 300), 1000) - 20;
        private int answered = Environment.TickCount;

        private static int Setting(string name, int otherwise)
        {
            try { using (var desktop = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop")) return int.TryParse(desktop?.GetValue(name)?.ToString(), out int ms) && ms >= 50 ? ms : otherwise; }
            catch (Exception) { return otherwise; }
        }

        /// <summary>Whether Windows has waited for this key's answer too long. It asks about one key at a time, so its wait
        /// began when the key was pressed or when the key before it was answered, whichever came last.</summary>
        internal static bool TooLate(int pressed, int answered, int now, int patience)
        {
            int waited = Math.Min(unchecked(now - pressed), Math.Max(0, unchecked(now - answered)));
            return waited >= patience;
        }

        private void Watch()
        {
            // The first key held back must not wait for this code to be compiled.
            lock (gate) { held.Enqueue(default); held.Dequeue(); matcher.Typed('a'); matcher.Reset(); TooLate(0, 0, 0, 1); }
            hookThread = Native.GetCurrentThreadId();
            proc = OnKey;
            var module = Native.GetModuleHandle(null);
            hook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, proc, module, 0);
            Log.Write(hook != IntPtr.Zero ? "watching keys" : "keys cannot be watched: " + Marshal.GetLastWin32Error());
            // Windows drops a hook that once answered too slowly (a PC under load, waking up) and never says so.
            Native.SetTimer(IntPtr.Zero, IntPtr.Zero, 60_000, IntPtr.Zero);
            while (Native.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.message != Native.WM_TIMER) continue;
                var fresh = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, proc, module, 0);
                if (fresh == IntPtr.Zero) continue;
                Native.UnhookWindowsHookEx(hook);
                hook = fresh;
            }
            Native.UnhookWindowsHookEx(hook);
        }

        private IntPtr OnKey(int code, IntPtr wParam, IntPtr lParam)
        {
            try { return Answer(code, wParam, lParam); } finally { answered = Environment.TickCount; }
        }

        private IntPtr Answer(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code == 0)
            {
                var k = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.KBDLLHOOKSTRUCT));
                if (k.dwExtraInfo != Own)
                {
                    LastKey = Environment.TickCount;
                    var key = new Key { Vk = (ushort)k.vkCode, Scan = k.scanCode, Flags = k.flags };
                    lock (gate)
                    {
                        if (TooLate(unchecked((int)k.time), answered, Environment.TickCount, Patience))
                        {
                            ThreadPool.QueueUserWorkItem(_ => Log.Write("this PC was too busy to keep a key back"));
                            if (opening || holding) return Native.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
                            if (Means(key) != Meaning.Ordinary) run = null; // the app has this Tab: it went on by itself
                            // The app has the keyword's last key too: it is erased with the rest. A key that only ends a keyword stays.
                            var passed = Read(key);
                            if (passed.Expands && passed.Replay) matcher.Reset();
                            else if (passed.Expands) { holding = true; jobs.Add(new Expansion { Match = passed, Trigger = key, Passed = true }); }
                            return Native.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
                        }
                        if (opening)
                        {
                            held.Enqueue(key);
                            if (unchecked(Environment.TickCount - openingSince) > 1200) { opening = false; holding = true; jobs.Add(new Job()); }
                            return (IntPtr)1;
                        }
                        if (holding) { held.Enqueue(key); return (IntPtr)1; }
                        var meaning = Means(key);
                        if (meaning == Meaning.Next) { holding = true; jobs.Add(new NextBlank { Tab = key }); return (IntPtr)1; }
                        if (meaning == Meaning.Leave) return (IntPtr)1;
                        var match = Read(key);
                        if (match.Expands) { holding = true; jobs.Add(new Expansion { Match = match, Trigger = key }); return (IntPtr)1; }
                    }
                }
            }
            return Native.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        /// <summary>What a key is while the blanks of a snippet are being filled in. Under the gate.</summary>
        private Meaning Means(Key key)
        {
            if (run == null || key.Up || IsModifier(key.Vk)) return Meaning.Ordinary;
            var front = Native.GetForegroundWindow();
            // The person paused Slashtype, went to another window or clicked: the blanks left stay as they are.
            if (Paused || front != window || Clicked()) { run = null; window = front; matcher.Reset(); dead = '\0'; return Meaning.Ordinary; }
            bool ctrl = Native.Down(Native.VK_CONTROL), alt = Native.Down(Native.VK_MENU), shift = Native.Down(Native.VK_SHIFT), win = Native.Down(Native.VK_LWIN) || Native.Down(Native.VK_RWIN);
            bool plain = !ctrl && !alt && !shift && !win;
            if (plain && key.Vk == Native.VK_TAB) return Meaning.Next;
            if (plain && key.Vk == Native.VK_ESCAPE) { run = null; matcher.Reset(); dead = '\0'; return Meaning.Leave; }
            bool moves = key.Vk == Native.VK_TAB || key.Vk == Native.VK_ESCAPE || key.Vk == Native.VK_RETURN || (key.Vk >= Native.VK_PRIOR && key.Vk <= Native.VK_DOWN);
            bool copies = ctrl && !alt && (key.Vk == 0x43 || key.Vk == Native.VK_V);
            if (moves || (!copies && (win || ctrl != alt))) run = null; // Ctrl and Alt together are AltGr, which types
            return Meaning.Ordinary;
        }

        private static bool Clicked() => ((Native.GetAsyncKeyState(1) | Native.GetAsyncKeyState(2) | Native.GetAsyncKeyState(4)) & 1) != 0;

        /// <summary>One key, as the app in front is about to get it. Under the gate.</summary>
        private Matcher.Match Read(Key key)
        {
            var none = default(Matcher.Match);
            ushort vk = key.Vk;
            if (key.Up || (vk >= Native.VK_SHIFT && vk <= Native.VK_CAPITAL) || (vk >= Native.VK_LSHIFT && vk <= Native.VK_RMENU) || vk == Native.VK_NUMLOCK || vk == Native.VK_SCROLL) return none;
            var front = Native.GetForegroundWindow();
            bool clicked = Clicked();
            // Editing speaks of Slashtype's own windows only: whatever they say, another app in front always expands.
            bool rest = Paused || (Editing && Native.IsOwn(front));
            if (rest || front != window || clicked) { window = front; matcher.Reset(); dead = '\0'; if (rest) return none; }
            // A browser that just started needs seconds for its first answer: it is asked at the first key, not at the first blank.
            if (hasBlanks && front != awake) { awake = front; if (IsBrowser(front)) TextField.Wake(); }
            bool ctrl = Native.Down(Native.VK_CONTROL), alt = Native.Down(Native.VK_MENU);
            if (vk == Native.VK_LWIN || vk == Native.VK_RWIN || Native.Down(Native.VK_LWIN) || Native.Down(Native.VK_RWIN) || ctrl != alt) { matcher.Reset(); dead = '\0'; return none; }
            // The keys that turn a Japanese, Chinese or Korean input method on or off: what follows begins a word.
            if (vk == 0x15 || vk == 0x16 || vk == 0x19 || vk == 0x1A || (vk >= 0xF0 && vk <= 0xF5)) { matcher.Reset(); dead = '\0'; return none; }
            if (vk == Native.VK_BACK) { if (dead != '\0') dead = '\0'; else matcher.Backspace(); return none; }
            if ((vk >= Native.VK_PRIOR && vk <= Native.VK_DOWN) || vk == Native.VK_DELETE || vk == Native.VK_INSERT || vk == Native.VK_ESCAPE || (vk >= Native.VK_F1 && vk <= Native.VK_F24)) { matcher.Reset(); dead = '\0'; return none; }

            string text;
            if (vk == Native.VK_PACKET) text = ((char)key.Scan).ToString();
            else
            {
                text = Translate(key, ctrl, alt, front, out bool isDead);
                if (isDead) { dead = text.Length > 0 ? text[0] : '\0'; return none; }
                if (text.Length == 0) { if (ctrl) matcher.Reset(); return none; }
                if (dead != '\0') { text = Combine(dead, text); dead = '\0'; }
            }
            var match = none;
            foreach (var c in text) { match = matcher.Typed(c == '\r' ? '\n' : c); if (match.Expands) break; }
            return match;
        }

        private static readonly byte[] state = new byte[256];
        private static string Translate(Key key, bool ctrl, bool alt, IntPtr front, out bool isDead)
        {
            Array.Clear(state, 0, state.Length);
            if (Native.Down(Native.VK_SHIFT)) state[Native.VK_SHIFT] = 0x80;
            if (ctrl) state[Native.VK_CONTROL] = 0x80;
            if (alt) state[Native.VK_MENU] = 0x80;
            if ((Native.GetKeyState(Native.VK_CAPITAL) & 1) != 0) state[Native.VK_CAPITAL] = 1;
            if ((Native.GetKeyState(Native.VK_NUMLOCK) & 1) != 0) state[Native.VK_NUMLOCK] = 1;
            var buffer = new StringBuilder(8);
            uint thread = Native.GetWindowThreadProcessId(front, out _);
            // 4: leave the keyboard's own accent state alone, it belongs to the app.
            int n = Native.ToUnicodeEx(key.Vk, key.Scan, state, buffer, 8, 4, Native.GetKeyboardLayout(thread));
            isDead = n < 0;
            if (n == 0) return "";
            var text = buffer.ToString();
            return text.Length > Math.Abs(n) ? text.Substring(0, Math.Abs(n)) : text;
        }

        /// <summary>An accent key and the letter after it, as Windows joins them (´ then e: é).</summary>
        private static string Combine(char accent, string next)
        {
            const string spacing = "`´^~¨'\"°¸ˇ˘˙˛˝", combining = "\u0300\u0301\u0302\u0303\u0308\u0301\u0308\u030A\u0327\u030C\u0306\u0307\u0328\u030B";
            int i = spacing.IndexOf(accent);
            if (next == " ") return accent.ToString();
            if (i < 0) return next;
            var joined = (next + combining[i]).Normalize(NormalizationForm.FormC);
            return joined.Length == 1 ? joined : accent + next;
        }

        // ---- Putting the text in -----------------------------------------------------------------------------------

        private void Work()
        {
            foreach (var job in jobs.GetConsumingEnumerable())
            {
                try
                {
                    lock (gate) holding = true;
                    if (job is Expansion e) Expand(e.Match, e.Trigger, e.Passed);
                    else if (job is Insertion i) InsertNow(i);
                    else if (job is NextBlank n) GoOn(n.Tab);
                }
                catch (Exception error) { Log.Write("a snippet could not go in: " + error.GetType().Name); }
                Drain();
            }
        }

        /// <summary>Types the keys pressed meanwhile, in order; one of them may complete the next keyword.</summary>
        private void Drain()
        {
            while (true)
            {
                Key key; Matcher.Match match; bool accent; Meaning meaning;
                Linger();
                lock (gate)
                {
                    if (held.Count == 0) { holding = false; return; }
                    key = held.Dequeue();
                    accent = dead != '\0';
                    meaning = Means(key);
                    match = meaning == Meaning.Ordinary ? Read(key) : default;
                }
                if (meaning == Meaning.Leave) continue;
                if (meaning == Meaning.Next) { try { GoOn(key); } catch (Exception error) { Log.Write("the next blank: " + error.GetType().Name); } continue; }
                if (!match.Expands)
                {
                    bool modifier = IsModifier(key.Vk);
                    if (modifier && key.Up && Native.LateField(Native.GetForegroundWindow()) != IntPtr.Zero) Thread.Sleep(45);
                    PassOn(key, accent);
                    continue;
                }
                try { Expand(match, key); } catch (Exception error) { Log.Write("a snippet could not go in: " + error.GetType().Name); }
            }
        }

        private readonly HashSet<ushort> posted = new HashSet<ushort>();
        private static bool IsModifier(ushort vk) => (vk >= Native.VK_SHIFT && vk <= Native.VK_MENU) || (vk >= Native.VK_LSHIFT && vk <= Native.VK_RMENU);
        private int letterAt; private bool letters;
        private bool overBlank; // a blank was just selected, and the next letter takes its place
        /// <summary>A key pressed right behind a letter given to Notepad's field can overtake it ("onw" for "now"): the keys
        /// stay in this line until none has come for a moment.</summary>
        private void Linger()
        {
            while (letters)
            {
                lock (gate) if (held.Count > 0) return;
                if (unchecked(Environment.TickCount - letterAt) >= Settle) { letters = false; return; }
                Thread.Sleep(5);
            }
        }

        /// <summary>One key that waited, to the app in front. Windows 11's Notepad loses keys that come right after a word
        /// ends (by itself too, with Slashtype closed, when they come without a pause), so there a letter goes to its field
        /// as a letter: that always arrives, and in order. A letter that joins an accent stays a key.</summary>
        private void PassOn(Key key, bool accent = false)
        {
            var front = Native.GetForegroundWindow();
            var late = Native.LateField(front);
            if (late == IntPtr.Zero) { Send(new List<Native.INPUT> { Again(key) }); return; }
            if (key.Up && posted.Remove(key.Vk)) return;
            if (!key.Up && !accent && dead == '\0' && key.Vk != Native.VK_PACKET && !Native.Down(Native.VK_CONTROL) && !Native.Down(Native.VK_MENU) && !Native.Down(Native.VK_LWIN) && !Native.Down(Native.VK_RWIN))
            {
                var text = Translate(key, false, false, front, out bool isDead);
                if (!isDead && text.Length == 1 && text[0] >= ' ' && text[0] != 127)
                {
                    posted.Add(key.Vk);
                    bool first = overBlank; overBlank = false;
                    if (!first || !NotepadField.TypeOver(late, text)) Native.PostMessage(late, 0x102, (IntPtr)text[0], (IntPtr)(1 | (int)(key.Scan << 16)));
                    letters = true; letterAt = Environment.TickCount;
                    Thread.Sleep(5);
                    return;
                }
            }
            posted.Remove(key.Vk);
            // A key that does something (Return, an arrow) comes after the letters before it and before the letters after it.
            bool acts = !key.Up && !IsModifier(key.Vk);
            if (acts) overBlank = false;
            if (acts && letters) Thread.Sleep(Math.Max(0, Settle - unchecked(Environment.TickCount - letterAt)));
            Send(new List<Native.INPUT> { Again(key) });
            if (!key.Up) Thread.Sleep(acts ? Late : Pace);
        }

        private void Expand(Matcher.Match match, Key trigger, bool passed = false)
        {
            if (passed) { Thread.Sleep(30); match.Erase = match.Typed.Length; } // its last key is on its way into the app
            Snippet snippet;
            lock (gate) if (!library.TryGetValue(match.Keyword, out snippet)) { matcher.Reset(); snippet = null; }
            if (snippet != null && Composing(Native.GetForegroundWindow())) { lock (gate) matcher.Reset(); snippet = null; }
            if (snippet == null) { if (!passed) Send(new List<Native.INPUT> { Again(trigger) }); return; }
            int erase = match.Erase == 0 ? 0 : new StringInfo(match.Typed.Substring(0, match.Erase)).LengthInTextElements;
            var used = snippet;
            if (match.Capital) snippet = snippet.WithText(Matcher.Capitalized(snippet.Text));
            var text = Put(snippet, erase, match.Typed.Substring(0, match.Erase), match.Replay ? trigger : (Key?)null, out bool selected, out bool replayed);
            char? last = text.Length > 0 ? text[text.Length - 1] : (char?)null;
            lock (gate) { if (selected) matcher.Reset(); else matcher.Expanded(replayed ? ' ' : last); }
            if (match.Replay && !replayed)
            {
                PassOn(trigger);
                lock (gate) matcher.Expanded(' ');
            }
            Used?.Invoke(used, true);
        }

        /// <summary>A Japanese, Chinese or Korean input method is composing: its letters are not in the app yet.</summary>
        private static bool Composing(IntPtr front)
        {
            var ime = Native.ImmGetDefaultIMEWnd(front);
            if (ime == IntPtr.Zero) return false;
            Native.SendMessageTimeout(ime, 0x283, (IntPtr)5, IntPtr.Zero, 2, 80, out var open);
            if (open == IntPtr.Zero) return false;
            Native.SendMessageTimeout(ime, 0x283, (IntPtr)1, IntPtr.Zero, 2, 80, out var mode);
            return (mode.ToInt64() & 1) != 0;
        }

        private void InsertNow(Insertion job)
        {
            if (job.Into != IntPtr.Zero && Native.IsWindow(job.Into))
            {
                Native.SetForegroundWindow(job.Into);
                for (int i = 0; i < 40 && Native.GetForegroundWindow() != job.Into; i++) Thread.Sleep(10);
                Thread.Sleep(40); // the app puts its text cursor back
            }
            lock (gate) run = null;
            Put(job.Snippet, 0, "", null, out _, out _);
            lock (gate) matcher.Reset();
            Used?.Invoke(job.Snippet, false);
        }

        /// <summary>Selects the first blank of the snippet that just went in, once the app has it. False when it has none, or
        /// the app does not say where its text stands: the cursor then stays where it is.</summary>
        private bool FillIn(Placeholders.Filled filled, string typedAgain, BlankRun around, IntPtr front, IntPtr late)
        {
            var text = filled.Text + typedAgain; int after = filled.After > 0 ? filled.After + typedAgain.Length : 0;
            BlankRun next = around;
            bool selected = false;
            if (filled.Blanks.Count > 0)
            {
                if (late != IntPtr.Zero) Thread.Sleep(Late);
                var first = filled.Blanks[0]; Native.GetWindowThreadProcessId(front, out uint pid);
                int asked = Environment.TickCount, began = 0; TextField.Answer answer; bool waking = IsBrowser(front);
                do
                {
                    answer = TextField.First(text.Substring(first.At, first.Length), text.Substring(first.End));
                    if (began == 0) began = Environment.TickCount; // the app's own time for its first answer does not count
                    if (answer == TextField.Answer.Done) { selected = true; break; }
                    if (answer == TextField.Answer.Refused) break;
                    // An app that said nothing before is not waited for again; a browser gets ready when it is first asked.
                    if (answer == TextField.Answer.Silent && pid == silent) break;
                    Thread.Sleep(15);
                }
                while (unchecked(Environment.TickCount - began) < (answer != TextField.Answer.Silent ? 900 : waking ? 3000 : 600) && Native.GetForegroundWindow() == front);
                if (answer == TextField.Answer.Silent) silent = pid; else if (pid == silent) silent = 0;
                int took = unchecked(Environment.TickCount - asked);
                if (took > 1000) Log.Write("the app in front took " + took + " ms to say where its text stands");
                overBlank = selected;
                if (selected)
                {
                    next = new BlankRun(text, filled.Blanks, after);
                    if (around != null) next.Then(around, text.Substring(filled.Blanks[filled.Blanks.Count - 1].End));
                }
                else Log.Write("the first of " + filled.Blanks.Count + " blanks was not found in the app (" + answer + ")");
            }
            if (!selected && around != null) around.Shift(text.Substring(text.Length - after));
            lock (gate) { run = next != null && next.Steps.Count > 0 ? next : null; window = Native.GetForegroundWindow(); }
            return selected;
        }
        private uint silent;
        private bool hasBlanks; private IntPtr awake; // under the gate

        /// <summary>Tab: on to the next blank, or past the last one; with none to go to, the Tab is the app's.</summary>
        private void GoOn(Key tab)
        {
            BlankRun now; lock (gate) now = run;
            var front = Native.GetForegroundWindow(); bool there = false;
            if (now != null && !Composing(front))
            {
                // The last letters typed into the blank must be in the app before its cursor is asked for.
                int quiet = Native.LateField(front) == IntPtr.Zero ? 70 : Settle + Late;
                Thread.Sleep(quiet);
                for (int i = 0; i < 12 && !there; i++)
                {
                    var answer = TextField.Next(now.Steps[0]);
                    there = answer == TextField.Answer.Done;
                    if (answer == TextField.Answer.Silent || answer == TextField.Answer.Refused) break;
                    if (!there) Thread.Sleep(20);
                }
            }
            lock (gate)
            {
                matcher.Reset(); dead = '\0';
                if (there) { overBlank = now.Steps[0].Selects; now.Steps.RemoveAt(0); }
                if (!there || now.Steps.Count == 0) run = null;
            }
            if (!there) Send(new List<Native.INPUT> { Again(tab) });
        }

        /// <summary>Edge, Chrome and the apps built with them prepare their answers when they are first asked. Firefox gives
        /// none (24 Dec 2026): there its Slashtype add-on fills in the blanks.</summary>
        private static bool IsBrowser(IntPtr front)
        {
            var name = new StringBuilder(64); Native.GetClassName(front, name, 64);
            return name.ToString().StartsWith("Chrome_WidgetWin", StringComparison.Ordinal);
        }

        /// <summary>Windows of a command line, where a selection is not what typing replaces.</summary>
        private static bool IsTerminal(IntPtr front, string app)
        {
            var name = new StringBuilder(64); Native.GetClassName(front, name, 64);
            return name.ToString() == "ConsoleWindowClass" || name.ToString() == "CASCADIA_HOSTING_WINDOW_CLASS" || ShiftInsert.Contains(app);
        }

        private string Put(Snippet snippet, int erase, string keyword, Key? again, out bool selected, out bool replayed)
        {
            BlankRun around; lock (gate) { around = run; run = null; }
            selected = replayed = false;
            var copied = Placeholders.NeedsClipboard(snippet.Text) ? clipboard.Text() : "";
            var filled = Placeholders.Fill(snippet.Text.Replace("\r\n", "\n"), DateTime.Now, copied, CultureInfo.CurrentCulture);
            var text = filled.Text;
            var front = Native.GetForegroundWindow();
            var app = Native.ProcessName(front);
            var late = Native.LateField(front);
            bool remote = Remote.Contains(app), number = IsNumber(text);
            bool blanks = filled.Blanks.Count > 0 && !remote && !IsTerminal(front, app);
            if (!blanks) filled.Blanks.Clear();
            if (late != IntPtr.Zero && NotepadField.Put(late, keyword, text, blanks ? 0 : filled.CursorBack))
            {
                Thread.Sleep(Late);
                var after = blanks ? TypeAgain(again, front, out replayed) : "";
                selected = FillIn(filled, after, around, front, late);
                if (blanks && !selected) GoBack(filled, after);
                return text;
            }
            var modifiers = HeldModifiers();
            var start = new List<Native.INPUT>();
            foreach (var m in modifiers) start.Add(Press(m, true));
            for (int i = 0; i < erase; i++) { start.Add(Press(Native.VK_BACK, false)); start.Add(Press(Native.VK_BACK, true)); }

            // There the keyword's last letters can still be on their way when a Backspace is already carried out.
            if (late != IntPtr.Zero && erase > 0) Thread.Sleep(40);
            if (start.Count > 0) Send(start);
            if (remote || number || !Lend(text.Replace("\n", "\r\n")))
            {
                var layout = Native.GetKeyboardLayout(Native.GetWindowThreadProcessId(front, out _));
                var typed = new List<Native.INPUT>();
                foreach (var c in text)
                {
                    if (number && !remote) { Digit(typed, c, layout); continue; }
                    Type(typed, c, remote ? layout : IntPtr.Zero);
                    if (!remote && late != IntPtr.Zero) { Send(typed); typed.Clear(); Thread.Sleep(12); }
                }
                Send(typed);
            }
            else
            {
                bool insertKey = ShiftInsert.Contains(app);
                ushort with = insertKey ? Native.VK_SHIFT : Native.VK_CONTROL, key = insertKey ? Native.VK_INSERT : Native.VK_V;
                // The keyword is gone before Ctrl goes down, and Ctrl stays down until the app has read the text: an app that
                // looks at Ctrl late would otherwise erase whole words or type a bare v.
                if (erase > 0 || modifiers.Count > 0) Thread.Sleep(late == IntPtr.Zero ? 10 : Late);
                bool early = clipboard.Read; // something read it before the paste was even asked for: that was not the paste
                Send(new List<Native.INPUT> { Press(with, false), Press(key, false), Press(key, true) });
                // Notepad on a busy PC: Ctrl stays down as long as it needs, or it meets the V without it and the next letter with it.
                bool taken = clipboard.WaitTaken(1500);
                for (int i = 0; i < 40 && !taken && late != IntPtr.Zero && Native.GetForegroundWindow() == front; i++) taken = clipboard.WaitTaken(100);
                if (late != IntPtr.Zero && (early || !taken)) Thread.Sleep(60);
                Send(new List<Native.INPUT> { Press(with, true) });
                if (late != IntPtr.Zero) Thread.Sleep(Late); // the next letters must not meet a Ctrl it still sees as down
                if (!taken) taken = clipboard.WaitTaken(2500);
                if (early) Thread.Sleep(400); else if (taken) Thread.Sleep(25);
                else Log.Write("the app has not read the snippet in time" + (Native.GetForegroundWindow() == front ? "" : ", another window came in front"));
                clipboard.GiveBackIn(early ? 3000 : taken ? 400 : 10_000);
            }
            var typedAgain = blanks ? TypeAgain(again, front, out replayed) : "";
            if (blanks || around != null) selected = FillIn(filled, typedAgain, around, front, late);
            if (!selected) GoBack(filled, typedAgain);
            var end = new List<Native.INPUT>();
            foreach (var m in modifiers) end.Add(Press(m, false)); // still held: its release is among the keys that waited
            if (end.Count > 0) Send(end);
            return text;
        }

        /// <summary>The key that ended the keyword, typed behind the snippet before its first blank is selected. Returns its text.</summary>
        private string TypeAgain(Key? again, IntPtr front, out bool replayed)
        {
            replayed = again != null;
            if (again == null) return "";
            var text = again.Value.Vk == Native.VK_PACKET ? ((char)again.Value.Scan).ToString() : Translate(again.Value, false, false, front, out _);
            PassOn(again.Value);
            return text.Replace('\r', '\n');
        }

        /// <summary>The cursor goes back to {cursor}.</summary>
        private static void GoBack(Placeholders.Filled filled, string typedAgain)
        {
            if (filled.CursorBack == 0) return;
            var keys = new List<Native.INPUT>();
            for (int i = 0; i < filled.CursorBack + typedAgain.Length; i++) { keys.Add(Press(Native.VK_LEFT, false)); keys.Add(Press(Native.VK_LEFT, true)); }
            Send(keys);
        }

        /// <summary>Another program may be reading the clipboard at this very moment: it is asked for again before typing.</summary>
        private bool Lend(string text)
        {
            for (int i = 0; i < 3; i++) { if (clipboard.Lend(text)) return true; Thread.Sleep(60); }
            return false;
        }

        /// <summary>How long Windows 11's Notepad gets to notice a key before the next one changes what it means. Asking the
        /// field itself whether it is done is worse: letters on their way into it go missing.</summary>
        private const int Late = 90;
        /// <summary>Between two keys that waited, in Windows 11's Notepad. By itself, with Slashtype closed, it loses letters
        /// that come without a pause (6 of 105 lines, 23 Dec 2026) and none that come 35 ms apart (0 of 105).</summary>
        private const int Pace = 35;
        /// <summary>How long after a letter given to its field the next real key can no longer overtake it.</summary>
        private const int Settle = 150;

        /// <summary>A digit by its own key: the one above the letters, or the number pad's where that needs Shift (French).
        /// Never as a loose character, which Windows 11's Notepad repeats (7777777 for 0201237).</summary>
        private static void Digit(List<Native.INPUT> to, char c, IntPtr layout)
        {
            short scan = Native.VkKeyScanEx(c, layout);
            ushort vk = scan != -1 && (scan >> 8) == 0 ? (ushort)(scan & 0xFF) : (ushort)(0x60 + (c - '0'));
            to.Add(Press(vk, false)); to.Add(Press(vk, true));
        }

        internal static bool IsNumber(string text) => text.Length > 0 && text.Length <= 40 && text.All(c => c >= '0' && c <= '9');

        /// <summary>Terminals that paste with Shift+Insert, where Ctrl+V is a character of its own.</summary>
        private static readonly HashSet<string> ShiftInsert = new HashSet<string> { "mintty", "putty", "kitty", "alacritty", "wezterm-gui", "gitbash" };
        /// <summary>Windows onto another computer, which pastes its own clipboard.</summary>
        private static readonly HashSet<string> Remote = new HashSet<string> { "mstsc", "msrdc", "msrdcw", "windowsapp", "teamviewer", "anydesk", "parsecd", "vmconnect", "vmware", "vmware-view", "virtualboxvm", "vncviewer", "tvnviewer", "rustdesk", "jumpdesktop", "splashtop", "strwinclt", "wfica32", "cdviewer", "nxplayer.bin", "moonlight" };

        private static List<ushort> HeldModifiers()
        {
            var list = new List<ushort>();
            foreach (var vk in new[] { Native.VK_LSHIFT, Native.VK_RSHIFT, Native.VK_LCONTROL, Native.VK_RMENU, Native.VK_LMENU, Native.VK_RCONTROL }) if (Native.Down(vk)) list.Add(vk);
            return list;
        }

        private static readonly HashSet<ushort> ExtendedKeys = new HashSet<ushort> { Native.VK_LEFT, Native.VK_INSERT, Native.VK_DELETE, Native.VK_RCONTROL, Native.VK_RMENU, 38, 39, 40, 33, 34, 35, 36 };

        private static Native.INPUT Press(ushort vk, bool up) => Input(vk, (ushort)Native.MapVirtualKeyEx(vk, 0, IntPtr.Zero),
            (up ? Native.KEYEVENTF_KEYUP : 0) | (ExtendedKeys.Contains(vk) ? Native.KEYEVENTF_EXTENDEDKEY : 0));

        private static Native.INPUT Again(Key key) => key.Vk == Native.VK_PACKET
            ? Input(0, (ushort)key.Scan, Native.KEYEVENTF_UNICODE | (key.Up ? Native.KEYEVENTF_KEYUP : 0))
            : Input(key.Vk, (ushort)key.Scan, (key.Up ? Native.KEYEVENTF_KEYUP : 0) | (key.Extended ? Native.KEYEVENTF_EXTENDEDKEY : 0));

        private static Native.INPUT Input(ushort vk, ushort scan, uint flags) =>
            new Native.INPUT { type = 1, u = new Native.INPUTUNION { ki = new Native.KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags, dwExtraInfo = Own } } };

        private static void Type(List<Native.INPUT> to, char c, IntPtr layout)
        {
            if (c == '\n' || c == '\t') { ushort k = c == '\n' ? Native.VK_RETURN : Native.VK_TAB; to.Add(Press(k, false)); to.Add(Press(k, true)); return; }
            if (layout != IntPtr.Zero)
            {
                short scan = Native.VkKeyScanEx(c, layout);
                int shifts = (scan >> 8) & 0xFF;
                if (scan != -1 && (shifts & ~7) == 0)
                {
                    ushort vk = (ushort)(scan & 0xFF);
                    var with = new List<ushort>();
                    if ((shifts & 1) != 0) with.Add(Native.VK_LSHIFT);
                    if ((shifts & 2) != 0) with.Add(Native.VK_LCONTROL);
                    if ((shifts & 4) != 0) with.Add(Native.VK_RMENU);
                    foreach (var w in with) to.Add(Press(w, false));
                    to.Add(Press(vk, false)); to.Add(Press(vk, true));
                    with.Reverse();
                    foreach (var w in with) to.Add(Press(w, true));
                    return;
                }
            }
            to.Add(Input(0, c, Native.KEYEVENTF_UNICODE)); to.Add(Input(0, c, Native.KEYEVENTF_UNICODE | Native.KEYEVENTF_KEYUP));
        }

        private static void Send(List<Native.INPUT> keys)
        {
            for (int i = 0; i < keys.Count; i += 400)
            {
                var part = keys.GetRange(i, Math.Min(400, keys.Count - i)).ToArray();
                uint sent = Native.SendInput((uint)part.Length, part, Marshal.SizeOf(typeof(Native.INPUT)));
                if (sent != part.Length) { Log.Write("Windows took " + sent + " of " + part.Length + " keys"); return; }
                if (keys.Count > 400) Thread.Sleep(5);
            }
        }
    }
}
