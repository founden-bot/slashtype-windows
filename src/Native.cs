using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Slashtype
{
    /// <summary>The Windows calls the app makes, in one place.</summary>
    internal static class Native
    {
        public const int WH_KEYBOARD_LL = 13, WM_KEYUP = 0x101, WM_SYSKEYUP = 0x105, WM_HOTKEY = 0x312, WM_TIMER = 0x113;
        public const int WM_RENDERFORMAT = 0x305, WM_RENDERALLFORMATS = 0x306, WM_DESTROYCLIPBOARD = 0x307;
        public const uint CF_UNICODETEXT = 13, GMEM_MOVEABLE = 2;
        public const uint KEYEVENTF_EXTENDEDKEY = 1, KEYEVENTF_KEYUP = 2, KEYEVENTF_UNICODE = 4, KEYEVENTF_SCANCODE = 8;
        public const ushort VK_BACK = 8, VK_TAB = 9, VK_RETURN = 13, VK_SHIFT = 16, VK_CONTROL = 17, VK_MENU = 18, VK_CAPITAL = 20,
            VK_ESCAPE = 27, VK_SPACE = 32, VK_PRIOR = 33, VK_DOWN = 40, VK_LEFT = 37, VK_INSERT = 45, VK_DELETE = 46, VK_LWIN = 91, VK_RWIN = 92,
            VK_F1 = 112, VK_F24 = 135, VK_NUMLOCK = 144, VK_SCROLL = 145, VK_LSHIFT = 160, VK_RSHIFT = 161, VK_LCONTROL = 162,
            VK_RCONTROL = 163, VK_LMENU = 164, VK_RMENU = 165, VK_PACKET = 231, VK_V = 0x56;

        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Explicit)]
        public struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT { public uint type; public INPUTUNION u; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        public delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
        [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint count, INPUT[] inputs, int size);
        [DllImport("user32.dll")] public static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
        [DllImport("user32.dll")] public static extern bool PostThreadMessage(uint thread, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] public static extern IntPtr SetTimer(IntPtr hwnd, IntPtr id, uint elapse, IntPtr proc);
        [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] public static extern short GetKeyState(int vk);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] public static extern IntPtr GetKeyboardLayout(uint thread);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int ToUnicodeEx(uint vk, uint scan, byte[] state, StringBuilder buffer, int size, uint flags, IntPtr layout);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern short VkKeyScanEx(char c, IntPtr layout);
        [DllImport("user32.dll")] public static extern uint MapVirtualKeyEx(uint code, uint type, IntPtr layout);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);

        [DllImport("user32.dll", SetLastError = true)] public static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll")] public static extern bool CloseClipboard();
        [DllImport("user32.dll")] public static extern bool EmptyClipboard();
        [DllImport("user32.dll")] public static extern IntPtr GetClipboardData(uint format);
        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetClipboardData(uint format, IntPtr data);
        [DllImport("user32.dll")] public static extern uint EnumClipboardFormats(uint format);
        [DllImport("user32.dll")] public static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll")] public static extern IntPtr GetOpenClipboardWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterClipboardFormat(string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClipboardFormatName(uint format, StringBuilder name, int max);
        [DllImport("kernel32.dll")] public static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
        [DllImport("kernel32.dll")] public static extern IntPtr GlobalLock(IntPtr mem);
        [DllImport("kernel32.dll")] public static extern bool GlobalUnlock(IntPtr mem);
        [DllImport("kernel32.dll")] public static extern UIntPtr GlobalSize(IntPtr mem);
        [DllImport("kernel32.dll")] public static extern IntPtr GlobalFree(IntPtr mem);

        [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern int SetCurrentProcessExplicitAppUserModelID(string id);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern int GetCurrentPackageFullName(ref int length, StringBuilder name);

        [DllImport("imm32.dll")] public static extern IntPtr ImmGetDefaultIMEWnd(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);

        [StructLayout(LayoutKind.Sequential)] private struct GUITHREADINFO { public int size, flags; public IntPtr active, focus, capture, menu, move, caret; public int l, t, r, b; }
        [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);
        /// <summary>The text field in front when it is the one of Windows 11's Notepad, which looks at Ctrl and Shift later
        /// than the keys they were pressed with (a paste became a bare v, a capital a small letter); else zero.</summary>
        public static IntPtr LateField(IntPtr front) => Focused(front, name => name.StartsWith("RichEditD2D", StringComparison.Ordinal));
        /// <summary>The field with the keyboard, when it is one of Windows' own text boxes, or a copy of one, that says where
        /// its cursor stands when it is asked directly; many of them say nothing to UI Automation.</summary>
        public static IntPtr EditField(IntPtr front) => Focused(front, name => name.IndexOf("edit", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("memo", StringComparison.OrdinalIgnoreCase) >= 0);
        private static IntPtr Focused(IntPtr front, Func<string, bool> kind)
        {
            var info = new GUITHREADINFO { size = Marshal.SizeOf(typeof(GUITHREADINFO)) };
            if (!GetGUIThreadInfo(GetWindowThreadProcessId(front, out _), ref info) || info.focus == IntPtr.Zero) return IntPtr.Zero;
            var name = new System.Text.StringBuilder(64); GetClassName(info.focus, name, 64);
            return kind(name.ToString()) ? info.focus : IntPtr.Zero;
        }
        [DllImport("user32.dll")] public static extern int GetMessageTime();
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "PostMessageW")] public static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint thread, uint to, bool attach);
        private static readonly uint self = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        /// <summary>Whether a window is one of Slashtype's own.</summary>
        public static bool IsOwn(IntPtr hwnd) { GetWindowThreadProcessId(hwnd, out uint pid); return pid == self; }
        /// <summary>Brings a window to the front with the keyboard, also when the app in front holds on to it.</summary>
        public static void TakeKeyboard(IntPtr hwnd)
        {
            var front = GetForegroundWindow();
            if (front == hwnd) return;
            uint mine = GetCurrentThreadId(), theirs = GetWindowThreadProcessId(front, out _);
            bool joined = theirs != 0 && theirs != mine && AttachThreadInput(mine, theirs, true);
            SetForegroundWindow(hwnd);
            if (joined) AttachThreadInput(mine, theirs, false);
        }
        public static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

        public static string ProcessName(IntPtr hwnd)
        {
            GetWindowThreadProcessId(hwnd, out uint pid);
            return ProcessName(pid);
        }

        public static string ProcessName(uint pid)
        {
            if (pid == 0) return "";
            try { using (var p = System.Diagnostics.Process.GetProcessById((int)pid)) return p.ProcessName.ToLowerInvariant(); }
            catch { return ""; }
        }
    }
}
