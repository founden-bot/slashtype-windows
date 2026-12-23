using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Slashtype
{
    /// <summary>
    /// Lends the clipboard to a snippet and gives the person's own back.
    ///
    /// The snippet is a promise (delayed rendering): Windows asks this window for the text only when an app reads it, so
    /// the app is known to have it before anything else is typed and before the clipboard goes back. The snippet is
    /// marked so that clipboard history (Win+V), cloud clipboard and clipboard managers leave it alone. Everything runs
    /// on one thread of its own; when it cannot answer in time (another program holds the clipboard, or promised data it
    /// never hands over), the caller types the snippet instead, so nothing is ever lost.
    /// </summary>
    internal sealed class ClipboardLender
    {
        private sealed class Window : NativeWindow
        {
            private readonly ClipboardLender owner;
            public Window(ClipboardLender owner) { this.owner = owner; CreateHandle(new CreateParams { Caption = "Slashtype clipboard" }); }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == Native.WM_RENDERFORMAT) { owner.Render((uint)m.WParam.ToInt64()); return; }
                if (m.Msg == Native.WM_RENDERALLFORMATS)
                {
                    if (Native.OpenClipboard(Handle)) { if (Native.GetClipboardOwner() == Handle) owner.Render(Native.CF_UNICODETEXT); Native.CloseClipboard(); }
                    return;
                }
                base.WndProc(ref m);
            }
        }

        /// <summary>Programs that copy whatever lands on the clipboard: their read is not the app's.</summary>
        private static readonly string[] Watchers = { "rdpclip", "ditto", "copyq", "textinputhost", "vmtoolsd", "vboxtray", "clipboardfusion", "clipclip", "clipdiary", "powertoys", "phraseexpress", "parsecd", "teamviewer", "anydesk", "svchost", "explorer_clipboard" };
        private static readonly uint Exclude = Native.RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
        private static readonly uint History = Native.RegisterClipboardFormat("CanIncludeInClipboardHistory");
        private static readonly uint Cloud = Native.RegisterClipboardFormat("CanUploadToCloudClipboard");
        private static readonly uint Ignore = Native.RegisterClipboardFormat("Clipboard Viewer Ignore");

        private Control thread;
        private Window window;
        private string lent;
        private List<KeyValuePair<uint, byte[]>> kept;
        private readonly ManualResetEventSlim taken = new ManualResetEventSlim(), watched = new ManualResetEventSlim();
        private System.Windows.Forms.Timer giveBack;

        public ClipboardLender()
        {
            var ready = new ManualResetEventSlim();
            var t = new Thread(() =>
            {
                thread = new Control(); _ = thread.Handle;
                window = new Window(this);
                giveBack = new System.Windows.Forms.Timer();
                giveBack.Tick += (s, e) => GiveBack();
                ready.Set();
                Application.Run();
            }) { IsBackground = true, Name = "clipboard" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            ready.Wait();
        }

        private bool On(Action work, int milliseconds)
        {
            try { var done = thread.BeginInvoke(work); return done.AsyncWaitHandle.WaitOne(milliseconds); }
            catch (InvalidOperationException) { return false; }
        }

        /// <summary>What the person has copied, as text (what they copied before a snippet borrowed the clipboard).</summary>
        public string Text()
        {
            string text = "";
            On(() =>
            {
                if (kept != null && Native.GetClipboardOwner() == window.Handle)
                {
                    foreach (var k in kept) if (k.Key == Native.CF_UNICODETEXT) text = Encoding.Unicode.GetString(k.Value).Split('\0')[0];
                    return;
                }
                bool open = false; // another program can have it open for a moment: up to 2.4 seconds
                for (int i = 0; i < 8 && !open; i++) open = Open();
                if (!open) { Log.Write("clipboard: another program kept it open"); return; }
                try { var h = Native.GetClipboardData(Native.CF_UNICODETEXT); if (h != IntPtr.Zero) text = Encoding.Unicode.GetString(Copy(h)).Split('\0')[0]; }
                finally { Native.CloseClipboard(); }
            }, 3000);
            return text;
        }

        /// <summary>Puts the snippet on the clipboard; false when that did not work in time.</summary>
        public bool Lend(string text)
        {
            bool ok = false, late = false;
            taken.Reset(); watched.Reset();
            bool answered = On(() =>
            {
                if (Volatile.Read(ref late)) return; // the snippet was typed meanwhile
                giveBack.Stop();
                bool ours = kept != null && Native.GetClipboardOwner() == window.Handle;
                if (!Open()) return;
                try
                {
                    if (!ours && !Keep()) return;
                    lent = text;
                    Native.EmptyClipboard();
                    Native.SetClipboardData(Native.CF_UNICODETEXT, IntPtr.Zero);
                    MarkPrivate();
                    ok = true;
                    giveBack.Interval = 15_000; giveBack.Start(); // whatever happens next, it is only lent
                }
                finally { Native.CloseClipboard(); }
            }, 1200);
            Volatile.Write(ref late, true);
            if (!answered) Log.Write("clipboard: no answer in time, typing instead");
            return answered && ok;
        }

        /// <summary>Whether anything has read the snippet yet.</summary>
        public bool Read => taken.IsSet || watched.IsSet;

        /// <summary>Waits until the app has read the snippet. A clipboard manager's read counts only as a hint.</summary>
        public bool WaitTaken(int milliseconds)
        {
            int which = WaitHandle.WaitAny(new[] { taken.WaitHandle, watched.WaitHandle }, milliseconds);
            if (which == 0) return true;
            if (which == 1) { Thread.Sleep(350); return true; }
            return false;
        }

        /// <summary>Gives the person's clipboard back in a moment (unless they copy something first).</summary>
        public void GiveBackIn(int milliseconds) => On(() => { giveBack.Stop(); giveBack.Interval = Math.Max(1, milliseconds); giveBack.Start(); }, 200);
        public void GiveBackNow() { for (int i = 0; i < 5; i++) { On(GiveBack, 500); if (kept == null) return; } }

        private void GiveBack()
        {
            giveBack.Stop();
            if (kept == null || Native.GetClipboardOwner() != window.Handle) { kept = null; lent = null; return; }
            // Another program has it open right now: the person's copy waits here until it can go back.
            if (!Open()) { giveBack.Interval = 250; giveBack.Start(); return; }
            var back = kept; kept = null; lent = null;
            try
            {
                if (Native.GetClipboardOwner() != window.Handle) return;
                Native.EmptyClipboard();
                foreach (var k in back) Put(k.Key, k.Value);
                if (back.Count > 0) MarkPrivate(); // it is in the history already, from when the person copied it
            }
            finally { Native.CloseClipboard(); }
        }

        private void Render(uint format)
        {
            if (format != Native.CF_UNICODETEXT || lent == null) return;
            var reader = Native.GetOpenClipboardWindow();
            Put(Native.CF_UNICODETEXT, Encoding.Unicode.GetBytes(lent + "\0"));
            uint pid = 0;
            if (reader != IntPtr.Zero) Native.GetWindowThreadProcessId(reader, out pid);
            var name = Native.ProcessName(pid);
            foreach (var w in Watchers) if (name.StartsWith(w, StringComparison.Ordinal)) { watched.Set(); return; }
            taken.Set();
        }

        private bool Open()
        {
            for (int i = 0; i < 20; i++) { if (Native.OpenClipboard(window.Handle)) return true; Thread.Sleep(15); }
            return false;
        }

        private static void MarkPrivate()
        {
            var no = BitConverter.GetBytes(0);
            Put(Exclude, no); Put(Ignore, no); Put(History, no); Put(Cloud, no);
        }

        private static void Put(uint format, byte[] bytes)
        {
            var h = Native.GlobalAlloc(Native.GMEM_MOVEABLE, (UIntPtr)(uint)Math.Max(1, bytes.Length));
            if (h == IntPtr.Zero) return;
            var p = Native.GlobalLock(h);
            Marshal.Copy(bytes, 0, p, bytes.Length);
            Native.GlobalUnlock(h);
            if (Native.SetClipboardData(format, h) == IntPtr.Zero) Native.GlobalFree(h);
        }

        private static byte[] Copy(IntPtr h)
        {
            var size = (long)Native.GlobalSize(h).ToUInt64();
            var p = Native.GlobalLock(h);
            if (p == IntPtr.Zero || size <= 0) return new byte[0];
            try { var bytes = new byte[size]; Marshal.Copy(p, bytes, 0, bytes.Length); return bytes; }
            finally { Native.GlobalUnlock(h); }
        }

        private static readonly HashSet<uint> NotMemory = new HashSet<uint> { 2, 3, 9, 14, 0x80, 0x82, 0x83, 0x8E };
        private static readonly HashSet<string> OleOnly = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "DataObject", "Ole Private Data", "Object Descriptor", "Link Source", "Link Source Descriptor", "Embed Source", "Embedded Object", "OwnerLink", "ObjectLink", "Native" };

        /// <summary>Keeps every format of the person's clipboard that can be given back. False when what they copied
        /// cannot be kept (then the snippet is typed, and their clipboard stays as it is).</summary>
        private bool Keep()
        {
            var all = new List<KeyValuePair<uint, byte[]>>();
            long bytes = 0; bool any = false, picture = false;
            var clock = Stopwatch.StartNew();
            for (uint f = Native.EnumClipboardFormats(0); f != 0; f = Native.EnumClipboardFormats(f))
            {
                any = true;
                if (NotMemory.Contains(f) || f == 1 || f == 7 || (f >= 0x200 && f <= 0x3FF)) continue; // not memory, or made by Windows from another format
                if (f == 8 || f == 17) { if (picture) continue; picture = true; }
                if (f >= 0xC000)
                {
                    var name = new StringBuilder(128); Native.GetClipboardFormatName(f, name, 128);
                    if (OleOnly.Contains(name.ToString()) || f == Exclude || f == Ignore || f == History || f == Cloud) continue;
                }
                if (clock.ElapsedMilliseconds > 700 || bytes > 80_000_000) break;
                var h = Native.GetClipboardData(f);
                if (h == IntPtr.Zero) continue;
                var data = Copy(h);
                if (data.Length == 0) continue;
                bytes += data.Length;
                all.Add(new KeyValuePair<uint, byte[]>(f, data));
            }
            if (any && all.Count == 0) return false;
            kept = all;
            return true;
        }
    }
}
