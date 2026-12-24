using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using static Slashtype.Words;

namespace Slashtype
{
    /// <summary>The keys that open Quick Search, the person's choice.</summary>
    internal sealed class Shortcut
    {
        public string Id, Label; public uint Modifiers, Key;
        public static readonly Shortcut[] All =
        {
            new Shortcut { Id = "ctrl-alt-slash", Label = Apart(T("Ctrl") + " + Alt + " + SlashKey()), Modifiers = 3, Key = 0xBF },
            new Shortcut { Id = "ctrl-shift-space", Label = Apart(T("Ctrl") + " + " + T("Shift") + " + " + T("Space")), Modifiers = 6, Key = 0x20 },
            new Shortcut { Id = "alt-shift-s", Label = Apart("Alt + " + T("Shift") + " + S"), Modifiers = 5, Key = 0x53 },
            new Shortcut { Id = "off", Label = T("None") },
        };
        public static Shortcut Chosen => All.FirstOrDefault(s => s.Id == Settings.Now.Shortcut) ?? All[0];
        /// <summary>The key right of the full stop, as the person's own keyboard prints it.</summary>
        private static string SlashKey()
        {
            uint c = Native.MapVirtualKeyEx(0xBF, 2, Native.GetKeyboardLayout(0)) & 0xFFFF;
            return c > 32 ? ((char)c).ToString().ToUpperInvariant() : "/";
        }
    }

    /// <summary>Starting with Windows, for the app from the website. (The Store edition's is in its package.)</summary>
    internal static class Startup
    {
        private const string Path = @"Software\Microsoft\Windows\CurrentVersion\Run";
        internal static bool Pretend;
        public static bool On
        {
            get { if (Pretend) return true; try { using (var k = Registry.CurrentUser.OpenSubKey(Path)) return k?.GetValue("Slashtype") != null; } catch (Exception) { return false; } }
            set
            {
                try
                {
                    using (var k = Registry.CurrentUser.CreateSubKey(Path))
                        if (value) k.SetValue("Slashtype", "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\" --background"); else k.DeleteValue("Slashtype", false);
                }
                catch (Exception e) { Log.Write("startup: " + e.GetType().Name); }
            }
        }
    }

    public sealed class App : Application
    {
        private Engine engine;
        private Library library;
        private MainWindow window;
        private QuickSearch search;
        private Forms.NotifyIcon tray;
        private HwndSource keys;
        private readonly DispatcherTimer updates = new DispatcherTimer { Interval = TimeSpan.FromMinutes(3) };

        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length > 1 && args[0] == "--self-test") return SelfTest.Run(args[1]);
            if (args.Length > 2 && args[0] == "--read-snippets") return Import.Tell(args[1], args[2]);
            if (args.Length > 1 && args[0] == "--seed" && Environment.GetEnvironmentVariable("SLASHTYPE_HOME") != null) return Seed(args[1]);
            if (args.Length > 1 && args[0] == "--screens" && Environment.GetEnvironmentVariable("SLASHTYPE_HOME") != null) return Pictures.Screens(args[1]);
            if (args.Length > 1 && args[0] == "--pictures" && Environment.GetEnvironmentVariable("SLASHTYPE_HOME") != null) return Pictures.Make(args[1]);

            var who = Environment.UserName.ToLowerInvariant();
            using (var open = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\Slashtype-open-" + who))
            using (var quit = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\Slashtype-quit-" + who))
            using (var one = new Mutex(true, "Local\\Slashtype-" + who, out bool first))
            {
                if (args.Contains("--quit"))
                {
                    if (!first) { quit.Set(); try { one.WaitOne(6000); } catch (AbandonedMutexException) { } }
                    return 0;
                }
                // Windows starts the Store edition through a second name of the same file, so it opens no window at sign-in.
                bool background = args.Contains("--background") || Path.GetFileNameWithoutExtension(System.Reflection.Assembly.GetExecutingAssembly().Location).EndsWith("Startup", StringComparison.OrdinalIgnoreCase);
                if (!first) { if (!background) open.Set(); return 0; }
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("stopped: " + e.ExceptionObject.GetType().Name + " " + (e.ExceptionObject as Exception)?.StackTrace?.Split('\n').FirstOrDefault()?.Trim());
                var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.DispatcherUnhandledException += (s, e) => { Log.Write("error: " + e.Exception.GetType().Name + " " + e.Exception.StackTrace?.Split('\n').FirstOrDefault()?.Trim()); e.Handled = true; };
                app.Startup += (s, e) => app.Begin(background);
                app.Exit += (s, e) => app.End();
                new Thread(() => { while (true) { int w = WaitHandle.WaitAny(new WaitHandle[] { open, quit }); app.Dispatcher.BeginInvoke(w == 0 ? new Action(() => app.OpenWindow(false)) : app.Leave); if (w == 1) return; } }) { IsBackground = true }.Start();
                app.Run();
                one.ReleaseMutex();
                return 0;
            }
        }

        private static int Seed(string file)
        {
            Settings.Now.StartersMade = true; Settings.Now.Save();
            Store.WriteSecret("local.dat", Json.Read(File.ReadAllText(file)));
            return 0;
        }

        private void Begin(bool background)
        {
            Log.Write("Slashtype " + Edition.Version + (Edition.IsStore ? " (Store)" : "") + " on " + Store.OsVersion() + ", in " + Words.Language);
            engine = new Engine { Paused = Settings.Now.Paused };
            library = new Library(engine);
            engine.Used += (snippet, typed) => Dispatcher.BeginInvoke(new Action(() => library.Count1(snippet, typed)));
            keys = new HwndSource(new HwndSourceParameters("Slashtype keys") { ParentWindow = new IntPtr(-3) });
            keys.AddHook((IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled) => 
            {
                if (msg == Native.WM_HOTKEY)
                {
                    int waited = unchecked(Environment.TickCount - Native.GetMessageTime());
                    if (waited > 250) Log.Write("the search shortcut waited " + waited + " ms");
                    OpenSearch(); handled = true;
                } return IntPtr.Zero; });
            MakeTray();
            UseShortcut(Shortcut.Chosen);
            library.Start();
            engine.Start();
            SystemEvents.PowerModeChanged += OnPower;
            SessionEnding += (s, e) => Leave();
            updates.Tick += async (s, e) => { updates.Interval = TimeSpan.FromHours(24); await Updater.Check(Leave); };
            updates.Start();
            if (!Settings.Now.Welcomed)
            {
                Settings.Now.Welcomed = true; Settings.Now.Save();
                if (!Edition.IsStore && Environment.GetEnvironmentVariable("SLASHTYPE_HOME") == null) Slashtype.Startup.On = true;
            }
            if (!background) OpenWindow(false);
            Dispatcher.BeginInvoke(new Action(() => { if (search == null) { search = new QuickSearch(library, engine); search.Warm(); } }), DispatcherPriority.ApplicationIdle);
            var walk = Environment.GetEnvironmentVariable("SLASHTYPE_WALK");
            if (walk != null && Environment.GetEnvironmentVariable("SLASHTYPE_HOME") != null) _ = Walk.Run(library, walk);
        }

        private void OnPower(object sender, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Resume) Dispatcher.BeginInvoke(new Action(() => _ = library.Poll())); }

        private void End() { SystemEvents.PowerModeChanged -= OnPower; engine?.Stop(); if (tray != null) { tray.Visible = false; tray.Dispose(); } }
        private void Leave() { if (window != null) window.ReallyClose = true; Shutdown(); }

        internal static Icon AppIcon(int size)
        {
            using (var s = GetResourceStream(new Uri("pack://application:,,,/slashtype.ico")).Stream) return new Icon(s, size, size);
        }

        private void MakeTray()
        {
            tray = new Forms.NotifyIcon { Icon = AppIcon(Forms.SystemInformation.SmallIconSize.Width), Text = "Slashtype", Visible = true };
            tray.MouseClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) OpenWindow(false); };
            tray.BalloonTipClicked += (s, e) => OpenWindow(false);
            Menu();
        }

        private void Menu()
        {
            var menu = new Forms.ContextMenuStrip { RightToLeft = RightToLeft ? Forms.RightToLeft.Yes : Forms.RightToLeft.No };
            var find = new Forms.ToolStripMenuItem(T("Quick Search"), null, (s, e) => OpenSearch());
            if (Shortcut.Chosen.Key != 0) find.ShortcutKeyDisplayString = Shortcut.Chosen.Label.Replace(" ", "");
            menu.Items.Add(find);
            menu.Items.Add(T("New snippet"), null, (s, e) => { OpenWindow(false); window.OnNew(null, null); });
            menu.Items.Add(T("Open Slashtype"), null, (s, e) => OpenWindow(false));
            menu.Items.Add(T("Settings"), null, (s, e) => OpenWindow(true));
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(engine.Paused ? T("Type my snippets again") : T("Pause typing"), null, (s, e) => Pause(!engine.Paused));
            menu.Items.Add(T("Quit Slashtype"), null, (s, e) => Leave());
            var old = tray.ContextMenuStrip;
            tray.ContextMenuStrip = menu;
            old?.Dispose();
            tray.Text = engine.Paused ? T("Slashtype (paused)") : "Slashtype";
        }

        internal void Pause(bool paused) { engine.Paused = paused; Settings.Now.Paused = paused; Settings.Now.Save(); Menu(); window?.Show(window.SettingsView.IsVisible); }

        internal void UseShortcut(Shortcut shortcut)
        {
            Native.UnregisterHotKey(keys.Handle, 1);
            Settings.Now.Shortcut = shortcut.Id; Settings.Now.Save();
            if (shortcut.Key != 0 && !Native.RegisterHotKey(keys.Handle, 1, shortcut.Modifiers | 0x4000, shortcut.Key)) Log.Write("another program uses " + shortcut.Label);
            Menu();
            if (window != null && window.SettingsView.IsVisible) window.Show(true);
        }

        private void OpenSearch() { if (search == null) search = new QuickSearch(library, engine); search.Open(); }

        internal void OpenWindow(bool settings)
        {
            bool first = window == null;
            if (first) window = new MainWindow(library, engine);
            window.Show();
            if (first && !settings) window.LookAround();
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            if (settings) window.Show(true);
            window.Activate();
        }

        private bool said;
        internal void SaidGoodbye()
        {
            if (said || Store.Read("said.json") != null) return;
            said = true; Store.Write("said.json", new Dictionary<string, object> { ["said"] = true });
            tray.ShowBalloonTip(6000, T("Slashtype keeps typing for you"), T("It stays beside the clock. Click it to open your snippets again."), Forms.ToolTipIcon.None);
        }
    }
}
