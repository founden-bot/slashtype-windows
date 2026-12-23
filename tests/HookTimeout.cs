using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

/// <summary>A hook that swallows every key, on a thread that is busy for a while: which keys reach the text box all the
/// same, and whether the hook is still asked about them afterwards.</summary>
public static class HookTimeout
{
    [StructLayout(LayoutKind.Sequential)] struct Kbd { public int vk, scan, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct Ki { public ushort vk, scan; public uint flags, time; public IntPtr extra; public int p1, p2; }
    [StructLayout(LayoutKind.Sequential)] struct Input { public int type; public Ki ki; }
    delegate IntPtr Proc(int code, IntPtr w, IntPtr l);
    [DllImport("user32")] static extern IntPtr SetWindowsHookEx(int id, Proc p, IntPtr m, uint t);
    [DllImport("user32")] static extern IntPtr CallNextHookEx(IntPtr h, int c, IntPtr w, IntPtr l);
    [DllImport("user32")] static extern uint SendInput(uint n, Input[] i, int size);
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string n);
    static readonly List<string> calls = new List<string>();
    static Proc keep; static volatile int slow; static volatile bool swallow; static Control pump;

    static IntPtr On(int code, IntPtr w, IntPtr l)
    {
        if (code == 0 && swallow)
        {
            var k = (Kbd)Marshal.PtrToStructure(l, typeof(Kbd));
            if ((k.flags & 0x80) == 0) lock (calls) calls.Add(((char)k.vk) + " asked " + (Environment.TickCount - k.time) + " ms after it was pressed");
            if (slow > 0 && (k.flags & 0x80) == 0) Thread.Sleep(slow);
            return (IntPtr)1;
        }
        return CallNextHookEx(IntPtr.Zero, code, w, l);
    }

    static void Key(ushort vk) { foreach (uint f in new uint[] { 0, 2 }) SendInput(1, new[] { new Input { type = 1, ki = new Ki { vk = vk, flags = f } } }, Marshal.SizeOf(typeof(Input))); }

    public static void Run()
    {
        var ready = new ManualResetEvent(false);
        var t = new Thread(() => { pump = new Control(); pump.CreateControl(); var h = pump.Handle; keep = On; SetWindowsHookEx(13, keep, GetModuleHandle(null), 0); ready.Set(); Application.Run(); });
        t.SetApartmentState(ApartmentState.STA); t.IsBackground = true; t.Start(); ready.WaitOne();
        Form form = null; TextBox box = null; var shown = new ManualResetEvent(false);
        var ui = new Thread(() => { form = new Form { TopMost = true, Width = 400, Height = 200 }; box = new TextBox { Dock = DockStyle.Fill, Multiline = true }; form.Controls.Add(box); form.Shown += (s, e) => { form.Activate(); box.Focus(); shown.Set(); }; Application.Run(form); });
        ui.SetApartmentState(ApartmentState.STA); ui.IsBackground = true; ui.Start(); shown.WaitOne(); Thread.Sleep(800);
        form.Invoke((Action)(() => SetForegroundWindow(form.Handle)));
        Key(0x58); Thread.Sleep(300); Console.WriteLine("the box gets keys: " + form.Invoke((Func<string>)(() => box.Text)));
        foreach (int ms in new[] { 100, 200, 260, 280, 300, 320, 350, 500 })
        {
            form.Invoke((Action)(() => box.Clear())); lock (calls) calls.Clear(); swallow = true; slow = ms;
            Key(0x41); Thread.Sleep(ms + 300); swallow = false; slow = 0;
            Console.WriteLine("answered after " + ms + " ms: the box got '" + form.Invoke((Func<string>)(() => box.Text)) + "'");
        }
        foreach (int ms in new[] { 100, 200, 280, 330, 400, 600, 900, 1100, 1600, 2500 })
        {
            form.Invoke((Action)(() => box.Clear())); lock (calls) calls.Clear(); swallow = true;
            pump.BeginInvoke((Action)(() => Thread.Sleep(ms))); Thread.Sleep(5);
            int from = Environment.TickCount; Key(0x41); int a = Environment.TickCount - from; Key(0x42); int b = Environment.TickCount - from;
            Thread.Sleep(ms + 400); swallow = false;
            lock (calls) Console.WriteLine("busy " + ms + " ms: the box got '" + form.Invoke((Func<string>)(() => box.Text)) + "'; pressing took " + a + " and " + b + " ms; " + string.Join(", ", calls));
        }
    }
}
