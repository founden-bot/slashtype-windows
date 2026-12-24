using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using static Slashtype.Words;

namespace Slashtype
{
    /// <summary>Finds a snippet over any app and puts it in where the person was typing.</summary>
    public partial class QuickSearch : Window
    {
        private readonly Library library;
        private readonly Engine engine;
        private IntPtr before;
        private readonly System.Windows.Threading.DispatcherTimer front = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        private int opened;
        /// <summary>Milliseconds since it opened.</summary>
        private int SinceOpen => unchecked(Environment.TickCount - opened);

        internal QuickSearch(Library library, Engine engine)
        {
            this.library = library; this.engine = engine;
            InitializeComponent();
            Into(this);
            Deactivated += (s, e) =>
            {
                if (!IsVisible) return;
                if (SinceOpen > 700) { Leave(); return; }
                Log.Write("Quick Search: " + Native.ProcessName(Native.GetForegroundWindow()) + " took the keyboard back"); // the timer takes it again
            };
            PreviewKeyDown += OnKeys;
            // An app that is just opening can keep the keyboard: ask again, and never stand there without it.
            front.Tick += (s, e) =>
            {
                if (!IsVisible) { front.Stop(); return; }
                if (HasKeyboard) { Query.Focus(); engine.SearchIsReady(); if (SinceOpen > 700) front.Stop(); return; }
                if (SinceOpen > 1500) { front.Stop(); Log.Write("Quick Search did not get the keyboard"); Leave(); return; }
                Native.TakeKeyboard(new WindowInteropHelper(this).Handle);
                Activate(); Query.Focus();
            };
        }

        private bool HasKeyboard => Native.GetForegroundWindow() == new WindowInteropHelper(this).Handle;

        internal void Open()
        {
            if (IsVisible) { Leave(); return; }
            engine.WaitForSearch();
            before = Native.GetForegroundWindow(); opened = Environment.TickCount;
            Query.Text = ""; Fill();
            var screen = System.Windows.Forms.Screen.FromHandle(before).WorkingArea;
            Show();
            var source = PresentationSource.FromVisual(this);
            double scale = source?.CompositionTarget?.TransformToDevice.M11 ?? 1;
            Left = screen.Left / scale + (screen.Width / scale - Width) / 2;
            Top = screen.Top / scale + screen.Height / scale * 0.16;
            Activate();
            Native.TakeKeyboard(new WindowInteropHelper(this).Handle);
            Query.Focus();
            engine.Editing = true;
            if (HasKeyboard) engine.SearchIsReady();
            front.Start();
        }

        private void Leave() { front.Stop(); engine.Editing = false; Hide(); engine.SearchIsReady(); }

        /// <summary>Builds the panel out of sight once, so that its first opening is as quick as the next.</summary>
        internal void Warm() { ShowActivated = false; Left = -20000; Show(); Hide(); ShowActivated = true; }

        internal void Fill()
        {
            var rows = SnippetSearch.Find(Query.Text, library.All).Take(60).Select(s => new Row { Snippet = s }).ToList();
            List.ItemsSource = rows;
            if (rows.Count > 0) { List.SelectedIndex = 0; List.ScrollIntoView(rows[0]); }
            Foot.Text = string.Join("    ", rows.Count > 0 ? new[] { T("Enter puts it in"), T("Ctrl+Enter copies it"), T("Esc closes") } : new[] { library.Count == 0 ? T("No snippets yet.") : T("No snippet matches."), T("Esc closes") });
        }

        private void OnQuery(object sender, TextChangedEventArgs e) => Fill();
        private void OnClick(object sender, MouseButtonEventArgs e) => Take(false);

        private void OnKeys(object sender, KeyEventArgs e)
        {
            int count = List.Items.Count;
            if (e.Key == Key.Escape) { Leave(); if (before != IntPtr.Zero) Native.SetForegroundWindow(before); }
            else if (e.Key == Key.Down && count > 0) List.SelectedIndex = (List.SelectedIndex + 1) % count;
            else if (e.Key == Key.Up && count > 0) List.SelectedIndex = (List.SelectedIndex - 1 + count) % count;
            else if (e.Key == Key.Enter) Take(Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
            else return;
            if (List.SelectedItem != null) List.ScrollIntoView(List.SelectedItem);
            e.Handled = true;
        }

        private void Take(bool copy)
        {
            if (!(List.SelectedItem is Row row)) return;
            Leave();
            if (!copy) { engine.Insert(row.Snippet, before); return; }
            var text = Placeholders.Fill(row.Snippet.Text, DateTime.Now, Placeholders.NeedsClipboard(row.Snippet.Text) ? engine.ClipboardText() : "", System.Globalization.CultureInfo.CurrentCulture).Text;
            try { System.Windows.Clipboard.SetDataObject(text.Replace("\r\n", "\n").Replace("\n", "\r\n"), true); library.Count1(row.Snippet, false); }
            catch (System.Runtime.InteropServices.COMException) { Log.Write("another program held the clipboard, nothing copied"); }
            if (before != IntPtr.Zero) Native.SetForegroundWindow(before);
        }
    }
}
