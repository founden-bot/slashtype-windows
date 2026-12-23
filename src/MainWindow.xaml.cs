using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace Slashtype
{
    internal sealed class Row
    {
        public Snippet Snippet { get; set; }
        public string Keyword => Snippet.Keyword;
        public string Line => (Snippet.Name.Length > 0 ? Snippet.Name + " · " : "") + SnippetSearch.Preview(Snippet.Text);
    }

    public partial class MainWindow : Window
    {
        private readonly Library library;
        private readonly Engine engine;
        private Snippet editing;
        private bool loading, dirty;
        internal bool ReallyClose;

        internal MainWindow(Library library, Engine engine)
        {
            this.library = library; this.engine = engine;
            InitializeComponent();
            foreach (var (label, token) in new[] { ("Date", "{date}"), ("Time", "{time}"), ("Clipboard", "{clipboard}"), ("Cursor", "{cursor}") })
            {
                var chip = new Button { Content = label, Style = (Style)FindResource("Quiet"), Padding = new Thickness(9, 3, 9, 3), FontSize = 12.5, Margin = new Thickness(6, 0, 0, 0), ToolTip = null };
                chip.Click += (s, e) => { int at = TextBody.SelectionStart; TextBody.SelectedText = token; TextBody.Select(at + token.Length, 0); TextBody.Focus(); };
                System.Windows.Automation.AutomationProperties.SetName(chip, "Insert " + label.ToLowerInvariant());
                Chips.Children.Add(chip);
            }
            // A keyword typed while writing a snippet is part of the snippet; in the box below, it expands.
            foreach (var box in new[] { KeywordBox, NameBox, TextBody, Search })
            {
                box.GotKeyboardFocus += (s, e) => engine.Editing = true;
                box.LostKeyboardFocus += (s, e) => engine.Editing = false;
            }
            Deactivated += (s, e) => engine.Editing = false;
            Activated += async (s, e) =>
            {
                engine.Editing = new[] { KeywordBox, NameBox, TextBody, Search }.Any(b => b.IsKeyboardFocused);
                await library.Status(); await library.Poll();
            };
            library.SnippetsChanged += () => { Fill(); };
            library.Changed += Say;
            InputBindings.Add(new KeyBinding(new Command(() => OnNew(null, null)), Key.N, ModifierKeys.Control));
            InputBindings.Add(new KeyBinding(new Command(() => OnSave(null, null)), Key.S, ModifierKeys.Control));
            InputBindings.Add(new KeyBinding(new Command(() => { Show(false); Search.Focus(); Search.SelectAll(); }), Key.F, ModifierKeys.Control));
            Fill(); Say();
            if (List.Items.Count > 0) List.SelectedIndex = Math.Max(0, List.Items.Cast<Row>().ToList().FindIndex(r => r.Keyword == "/today")); else Edit(null);
        }

        private sealed class Command : ICommand
        {
            private readonly Action act; public Command(Action act) { this.act = act; }
            public event EventHandler CanExecuteChanged { add { } remove { } }
            public bool CanExecute(object p) => true;
            public void Execute(object p) => act();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            int round = 2; Native.DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref round, 4);
        }

        /// <summary>Closing the window leaves Slashtype typing; Quit is in its icon beside the clock.</summary>
        protected override void OnClosing(CancelEventArgs e)
        {
            if (!ReallyClose) { e.Cancel = true; Hide(); (Application.Current as App)?.SaidGoodbye(); }
            base.OnClosing(e);
        }

        private void Fill()
        {
            var keep = editing?.Id;
            loading = true;
            var rows = SnippetSearch.Find(Search.Text, library.All).Select(s => new Row { Snippet = s }).ToList();
            if (Search.Text.Trim().Length == 0) rows = library.All.Select(s => new Row { Snippet = s }).ToList();
            List.ItemsSource = rows;
            if (keep != null) List.SelectedItem = rows.FirstOrDefault(r => r.Snippet.Id == keep);
            Nothing.Text = Search.Text.Trim().Length > 0 ? "No snippet matches." : "No snippets yet.";
            Nothing.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            loading = false;
            // The library changed elsewhere: show the new text, unless this one is being written now.
            if (editing != null && !dirty && library.All.FirstOrDefault(s => s.Id == keep) is Snippet fresh && !ReferenceEquals(fresh, editing)) Edit(fresh);
        }

        private void Say()
        {
            int count = library.Count;
            bool free = library.Tier == "free";
            PlanLine.Text = library.Now == Library.State.Connected
                ? (library.SnippetLimit is int max ? count + " of " + max + " snippets" : count + (count == 1 ? " snippet" : " snippets")) + (library.Offline ? ", offline: typing from this PC's copy" : ", in sync with your library")
                : count + " of " + Rules.FreeSnippets + " snippets, on this PC only";
            UpgradeButton.Content = "Unlimited snippets" + (library.PriceOnce != null ? ": " + library.PriceOnce : "");
            UpgradeButton.Visibility = free ? Visibility.Visible : Visibility.Collapsed;
            LimitButton.Content = UpgradeButton.Content;

            AccountButtons.Children.Clear(); ShortcutButtons.Children.Clear(); PcButtons.Children.Clear();
            PairingBox.Visibility = library.Now == Library.State.Pairing && library.Code != null ? Visibility.Visible : Visibility.Collapsed;
            CodeText.Text = library.Code ?? "";
            if (library.Now == Library.State.Connected)
            {
                string plan = library.Tier == "personal" ? "Personal library: unlimited snippets on up to 5 computers." : library.Tier == "team" ? "Team library: unlimited snippets." : library.Tier == "founder" ? "Unlimited library."
                    : "Free library: " + Rules.FreeSnippets + " snippets on one computer." + Prices(" The Personal library has unlimited snippets on up to 5 computers, Windows or Mac: ");
                AccountLine.Text = "Connected as " + (library.Email ?? "your account") + ". " + plan + (library.WaitingHere > 0 ? " " + library.WaitingHere + (library.WaitingHere == 1 ? " snippet stays" : " snippets stay") + " on this PC only, because the library has no room for " + (library.WaitingHere == 1 ? "it" : "them") + " or already uses the keyword." : "");
                if (free) Add(AccountButtons, UpgradeButton.Content.ToString(), true, () => _ = library.Upgrade());
                Add(AccountButtons, "Open my library online", false, () => _ = library.Open("/app"));
                Add(AccountButtons, "Import from another app", false, () => _ = library.Open("/app/import"));
                Add(AccountButtons, "Disconnect this PC", false, () => { if (Ask("Disconnect this PC?", "Your library stays online. This PC forgets it and types only what was made here.")) library.Forget(); });
            }
            else if (library.Now == Library.State.Pairing)
            {
                AccountLine.Text = library.Code == null ? "Asking slashtype.co for a code…" : "";
                if (library.Code != null) Add(AccountButtons, "Open the page again", false, () => Browser.Open(library.CodePage));
                Add(AccountButtons, "Cancel", false, library.CancelConnect);
            }
            else
            {
                AccountLine.Text = (library.Problem != null ? library.Problem + "\n\n" : "") + "Your snippets are on this PC only. Connect a free account to keep them online, import from another app, and use them on a Mac or iPhone too." + Prices(" Unlimited snippets on up to 5 computers, Windows or Mac: ");
                Add(AccountButtons, "Connect an account", true, () => _ = library.Connect());
                Add(AccountButtons, UpgradeButton.Content.ToString(), false, () => _ = library.Upgrade());
            }

            foreach (var s in Shortcut.All)
            {
                var b = Add(ShortcutButtons, s.Label, false, () => (Application.Current as App)?.UseShortcut(s));
                if (s.Id == Settings.Now.Shortcut) { b.BorderBrush = (System.Windows.Media.Brush)FindResource("Ink"); System.Windows.Automation.AutomationProperties.SetName(b, s.Label + ", chosen"); }
            }

            bool starts = Startup.On;
            StartLine.Text = Edition.IsStore ? "Slashtype starts with Windows, so your keywords always work. You can change that in Windows Settings, under Apps, Startup."
                : starts ? "Slashtype starts with Windows, so your keywords always work." : "Slashtype does not start with Windows: your keywords work only while it is open.";
            if (Edition.IsStore) Add(PcButtons, "Windows startup settings", false, () => Browser.Open("ms-settings:startupapps"));
            else Add(PcButtons, starts ? "Do not start with Windows" : "Start with Windows", false, () => { Startup.On = !starts; Say(); });
            Add(PcButtons, engine.Paused ? "Type my snippets again" : "Pause typing", false, () => (Application.Current as App)?.Pause(!engine.Paused));
            AboutLine.Text = "Slashtype " + Edition.Version + " for Windows, by O-mega Enterprise, Inc. Help: hello@slashtype.co. Privacy: slashtype.co/legal/privacy";
        }

        private string Prices(string before) => library.PriceOnce == null ? "" : before + library.PriceOnce + (library.PriceYear != null ? ", or " + library.PriceYear : "") + ".";

        private Button Add(Panel to, string label, bool main, Action act)
        {
            var b = new Button { Content = label, Style = (Style)FindResource(main ? "Main" : "Quiet"), Margin = new Thickness(0, 0, 8, 8) };
            b.Click += (s, e) => act();
            to.Children.Add(b);
            return b;
        }

        private bool Ask(string title, string text) => new AskWindow(this, title, text).ShowDialog() == true;

        internal void Show(bool settings)
        {
            SettingsView.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
            EditorView.Visibility = settings ? Visibility.Collapsed : Visibility.Visible;
            if (settings) Say();
        }

        internal void Edit(Snippet snippet)
        {
            loading = true;
            editing = snippet; dirty = false;
            KeywordBox.Text = snippet?.Keyword ?? ""; NameBox.Text = snippet?.Name ?? ""; TextBody.Text = (snippet?.Text ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n");
            DeleteButton.Visibility = snippet == null ? Visibility.Collapsed : Visibility.Visible;
            SaveButton.IsEnabled = false; Said.Text = "";
            Trouble.Visibility = LimitButton.Visibility = Visibility.Collapsed;
            if (snippet == null) List.SelectedItem = null;
            TryBox.Tag = "Type " + (snippet?.Keyword ?? library.All.FirstOrDefault()?.Keyword ?? "/today") + " here";
            loading = false;
        }

        internal void OnNew(object sender, RoutedEventArgs e) { Show(false); Edit(null); KeywordBox.Text = "/"; dirty = false; KeywordBox.Focus(); KeywordBox.CaretIndex = 1; }
        private void OnSettings(object sender, RoutedEventArgs e) => Show(SettingsView.Visibility != Visibility.Visible);
        private void OnBack(object sender, RoutedEventArgs e) => Show(false);
        private void OnSearch(object sender, TextChangedEventArgs e) { if (!loading) Fill(); }
        private void OnPick(object sender, SelectionChangedEventArgs e)
        {
            if (loading || !(List.SelectedItem is Row row)) return;
            Show(false); Edit(row.Snippet);
        }

        private void OnEdited(object sender, TextChangedEventArgs e)
        {
            if (loading) return;
            dirty = true; Said.Text = "";
            SaveButton.IsEnabled = KeywordBox.Text.Trim().Length > 1 && TextBody.Text.Length > 0;
        }

        private async void OnSave(object sender, RoutedEventArgs e)
        {
            if (!SaveButton.IsEnabled) return;
            SaveButton.IsEnabled = false;
            var keyword = KeywordBox.Text.Trim();
            var (error, limited) = await library.Save(editing, keyword, NameBox.Text, TextBody.Text);
            Trouble.Text = error ?? ""; Trouble.Visibility = error == null ? Visibility.Collapsed : Visibility.Visible;
            LimitButton.Visibility = limited && library.Tier == "free" ? Visibility.Visible : Visibility.Collapsed;
            if (error != null) { SaveButton.IsEnabled = true; return; }
            dirty = false;
            editing = library.All.FirstOrDefault(s => s.Keyword == keyword);
            Search.Text = ""; Fill(); Edit(editing);
            loading = true; List.SelectedItem = List.Items.Cast<Row>().FirstOrDefault(r => r.Keyword == keyword); if (List.SelectedItem != null) List.ScrollIntoView(List.SelectedItem); loading = false;
            Said.Text = "Saved. Type " + keyword + " in any app.";
        }

        private async void OnDelete(object sender, RoutedEventArgs e)
        {
            if (editing == null || !Ask("Delete " + editing.Keyword + "?", editing.Local ? "It is removed from this PC." : "It is removed from your library, on every computer.")) return;
            var error = await library.Delete(editing);
            if (error != null) { Trouble.Text = error; Trouble.Visibility = Visibility.Visible; return; }
            editing = null; Fill();
            if (List.Items.Count > 0) List.SelectedIndex = 0; else Edit(null);
        }

        private void OnUpgrade(object sender, RoutedEventArgs e) { Show(true); _ = library.Upgrade(); }
    }

    /// <summary>A yes-or-no question in the app's own look.</summary>
    internal sealed class AskWindow : Window
    {
        public AskWindow(Window owner, string title, string text)
        {
            Owner = owner; Title = title; Width = 420; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = System.Windows.Media.Brushes.White;
            var yes = new Button { Content = title.Split(' ')[0], Style = (Style)owner.FindResource("Main"), MinWidth = 96, IsDefault = true };
            var no = new Button { Content = "Cancel", Style = (Style)owner.FindResource("Quiet"), MinWidth = 96, Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
            yes.Click += (s, e) => DialogResult = true;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
            buttons.Children.Add(yes); buttons.Children.Add(no);
            var all = new StackPanel { Margin = new Thickness(22) };
            all.Children.Add(new TextBlock { Text = title, Style = (Style)owner.FindResource("H"), FontSize = 17 });
            all.Children.Add(new TextBlock { Text = text, Style = (Style)owner.FindResource("M"), Margin = new Thickness(0, 6, 0, 0) });
            all.Children.Add(buttons);
            Content = all;
        }
    }
}
