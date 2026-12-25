using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Slashtype
{
    /// <summary>
    /// Windows 11's Notepad. Its text field looks at Ctrl and Shift later than the keys, and on a busy PC it loses a
    /// Backspace, so there the keyword is not erased with keys and the text is not pasted: the field itself is asked to
    /// put the text in place of the keyword, in one step (one Ctrl+Z takes it back). The person's clipboard stays theirs.
    /// </summary>
    internal static class NotepadField
    {
        private const uint EM_GETSEL = 0xB0, EM_SETSEL = 0xB1, EM_LINEINDEX = 0xBB, EM_SCROLLCARET = 0xB7, EM_LINELENGTH = 0xC1, EM_REPLACESEL = 0xC2, EM_GETLINE = 0xC4, EM_LINEFROMCHAR = 0xC9;
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")] private static extern IntPtr Ask(IntPtr hwnd, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")] private static extern IntPtr Ask(IntPtr hwnd, uint msg, out int start, out int end, uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")] private static extern IntPtr Ask(IntPtr hwnd, uint msg, IntPtr w, string l, uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")] private static extern IntPtr Ask(IntPtr hwnd, uint msg, IntPtr w, [In, Out] char[] l, uint flags, uint timeout, out IntPtr result);
        private const uint Wait = 6000;

        /// <summary>False when the field did not answer as expected and nothing was changed.</summary>
        public static bool Put(IntPtr field, string keyword, string text, int back)
        {
            int from, to;
            if (keyword.Length == 0)
            {
                if (!Selection(field, out from, out to)) return false;
            }
            else
            {
                // The keyword's last letters may still be on their way into the field.
                int found = 0, same = 0; from = to = 0;
                Thread.Sleep(50);
                for (int i = 0; i < 60; i++)
                {
                    if (!Selection(field, out int start, out to)) return false;
                    if (start != to) return false;
                    var before = Before(field, to);
                    if (before == null) return false;
                    int now = Typed(before, keyword);
                    if (now == keyword.Length) { found = now; break; }
                    same = now == found ? same + 1 : 0; found = now;
                    if (same >= 30) break; // 1.2 s without a change: it lost a letter: what it has of the keyword is what goes
                    Thread.Sleep(40);
                }
                from = to - found;
                if (Ask(field, EM_SETSEL, (IntPtr)from, (IntPtr)to, 2, Wait, out _) == IntPtr.Zero) return false;
            }
            if (Ask(field, EM_REPLACESEL, (IntPtr)1, text.Replace("\r\n", "\r").Replace('\n', '\r'), 0, 10_000, out _) == IntPtr.Zero)
            {
                Log.Write("Notepad did not answer in 10 s"); // it is late, not refused: asking twice would put it in twice
                return true;
            }
            if (back > 0) { int at = from + text.Length - back; Ask(field, EM_SETSEL, (IntPtr)at, (IntPtr)at, 2, Wait, out _); }
            return true;
        }

        /// <summary>How many characters right before the cursor are the keyword as typed, also when the field lost some.</summary>
        internal static int Typed(string before, string keyword)
        {
            int j = before.Length - 1;
            for (int i = keyword.Length - 1; i >= 0 && j >= 0; i--) if (SameKey(before[j], keyword[i])) j--;
            return before.Length - 1 - j;
        }

        /// <summary>A field that looks at Shift late writes ? for the / that came just before a capital.</summary>
        private static bool SameKey(char a, char b)
        {
            if (a == b || char.ToUpperInvariant(a) == char.ToUpperInvariant(b)) return true;
            short one = Native.VkKeyScanEx(a, Layout), two = Native.VkKeyScanEx(b, Layout);
            return one != -1 && two != -1 && (one & 0xFF) == (two & 0xFF);
        }
        private static IntPtr Layout => Native.GetKeyboardLayout(Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out _));

        internal static bool Selection(IntPtr field, out int start, out int end) => Ask(field, EM_GETSEL, out start, out end, 2, Wait, out _) != IntPtr.Zero;

        /// <summary>The characters from one place on, read from their own line alone (a long line is several where it wraps);
        /// null when the line ends before.</summary>
        internal static string Read(IntPtr field, int at, int length)
        {
            var text = new StringBuilder();
            if (at < 0 || Ask(field, EM_LINEFROMCHAR, (IntPtr)at, IntPtr.Zero, 2, Wait, out var line) == IntPtr.Zero) return null;
            for (long l = line.ToInt64(); text.Length < length; l++)
            {
                if (Ask(field, EM_LINEINDEX, (IntPtr)l, IntPtr.Zero, 2, Wait, out var first) == IntPtr.Zero) return null;
                int from = at + text.Length - (int)first.ToInt64();
                if (first.ToInt64() < 0 || from < 0 || (text.Length > 0 && from != 0)) return null;
                if (Ask(field, EM_LINELENGTH, first, IntPtr.Zero, 2, Wait, out var all) == IntPtr.Zero || all.ToInt64() > 30000) return null;
                var part = new char[Math.Max((int)all.ToInt64() + 8, 256)]; part[0] = (char)(part.Length - 1);
                if (Ask(field, EM_GETLINE, (IntPtr)l, part, 2, Wait, out var got) == IntPtr.Zero) return null;
                int take = Math.Min(length - text.Length, (int)got.ToInt64() - from);
                if (take <= 0) return null;
                text.Append(part, from, take);
            }
            return text.ToString();
        }

        /// <summary>Puts a letter in place of what is selected; false when nothing is. Such a letter sent as one (WM_CHAR) right
        /// after the selection was made is lost now and then ("tress" for "stress", 25 Dec 2026). Only for that one letter: it is
        /// there at once, before letters that are still on their way.</summary>
        internal static bool TypeOver(IntPtr field, string letter)
        {
            if (!Selection(field, out int from, out int to) || from == to) return false;
            Ask(field, EM_REPLACESEL, (IntPtr)1, letter, 2, Wait, out _);
            return true;
        }

        /// <summary>Selects, and shows the place.</summary>
        internal static bool Select(IntPtr field, int from, int to)
        {
            if (Ask(field, EM_SETSEL, (IntPtr)from, (IntPtr)to, 2, Wait, out _) == IntPtr.Zero) return false;
            Ask(field, EM_SCROLLCARET, IntPtr.Zero, IntPtr.Zero, 2, Wait, out _);
            return Selection(field, out int start, out int end) && start == from && end == to;
        }

        /// <summary>The text between the start of the line and the cursor.</summary>
        private static string Before(IntPtr field, int cursor)
        {
            if (Ask(field, EM_LINEFROMCHAR, (IntPtr)cursor, IntPtr.Zero, 2, Wait, out var line) == IntPtr.Zero) return null;
            if (Ask(field, EM_LINEINDEX, line, IntPtr.Zero, 2, Wait, out var first) == IntPtr.Zero) return null;
            int length = cursor - (int)first.ToInt64();
            if (length < 0 || length > 30000) return null;
            var line_ = new char[Math.Max(length + 8, 256)]; line_[0] = (char)(line_.Length - 1);
            if (Ask(field, EM_GETLINE, line, line_, 2, Wait, out var got) == IntPtr.Zero) return null;
            return (int)got.ToInt64() < length ? null : new string(line_, 0, length);
        }
    }
}
