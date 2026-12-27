using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using static Slashtype.Words;

namespace Slashtype
{
    internal sealed class Row
    {
        public Snippet Snippet { get; set; }
        public string Keyword => Apart(Snippet.Keyword);
        public string Line => (Snippet.Name.Length > 0 ? Snippet.Name + " · " : "") + SnippetSearch.Preview(Snippet.Text);
    }

    /// <summary>A snippet found in another app, as the list to choose from shows it.</summary>
    internal sealed class Coming : INotifyPropertyChanged
    {
        public Found Found; public bool Slash;
        private bool chosen = true;
        public bool Chosen { get => chosen; set { chosen = value; Say(nameof(Chosen)); Toggled?.Invoke(); } }
        /// <summary>AutoHotkey waits for the space after a word and Slashtype does not, so a plain word gets a / in front.</summary>
        public string Shown => Slash && Import.IsPlain(Found.Keyword) && Found.Keyword.Length < 64 ? "/" + Found.Keyword : Found.Keyword;
        public string Line => (Found.Name.Length > 0 ? Found.Name + " · " : "") + SnippetSearch.Preview(Found.Text);
        public string App => Found.App;
        public Action Toggled;
        public event PropertyChangedEventHandler PropertyChanged;
        public void Say(string what) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(what));
    }

    public partial class MainWindow : Window
    {
        private readonly Library library;
        private readonly Engine engine;
        private Snippet editing;
        private bool loading, dirty, waitsForRoom;
        private List<Haul> hauls = new List<Haul>();
        private List<Coming> coming = new List<Coming>();
        internal bool ReallyClose;

        internal MainWindow(Library library, Engine engine)
        {
            this.library = library; this.engine = engine;
            InitializeComponent();
            Into(this);
            foreach (var (label, token) in new[] { (T("Date"), "{date}"), (T("Time"), "{time}"), (T("Clipboard"), "{clipboard}"), (T("Cursor"), "{cursor}"), (T("[name]"), T("[name]")) })
            {
                var chip = new Button { Content = label, Style = (Style)FindResource("Quiet"), Padding = new Thickness(9, 3, 9, 3), FontSize = 12.5, Margin = new Thickness(6, 2, 0, 2), ToolTip = token[0] == '[' ? T("Put what changes in square brackets, like [name]: it is selected for you to type over, and Tab goes to the next.") : null };
                chip.Click += (s, e) => { int at = TextBody.SelectionStart; TextBody.SelectedText = token; TextBody.Select(at + token.Length, 0); TextBody.Focus(); };
                System.Windows.Automation.AutomationProperties.SetName(chip, T("Insert: {0}", label));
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
            if (List.Items.Count > 0) List.SelectedIndex = Math.Max(0, List.Items.Cast<Row>().ToList().FindIndex(r => r.Snippet.Keyword == Starters[0].Keyword)); else Edit(null);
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
            Nothing.Text = Search.Text.Trim().Length > 0 ? T("No snippet matches.") : T("No snippets yet.");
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
                ? (library.SnippetLimit is int max ? T("{0} of {1} snippets", count, max) : count == 1 ? T("1 snippet") : T("{0} snippets", count)) + " \u00B7 " + (library.Offline ? T("offline, typing from this PC's copy") : T("in sync with your library"))
                : T("{0} of {1} snippets", count, Rules.FreeSnippets) + " \u00B7 " + T("on this PC only");
            UpgradeButton.Content = library.PriceOnce != null ? T("Unlimited snippets: {0}", T("{0} once", library.PriceOnce)) : T("Unlimited snippets");
            UpgradeButton.Visibility = free ? Visibility.Visible : Visibility.Collapsed;
            LimitButton.Content = UpgradeButton.Content;

            AccountButtons.Children.Clear(); ShortcutButtons.Children.Clear(); PcButtons.Children.Clear();
            PairingBox.Visibility = library.Now == Library.State.Pairing && library.Code != null ? Visibility.Visible : Visibility.Collapsed;
            CodeText.Text = library.Code ?? "";
            if (library.Now == Library.State.Connected)
            {
                string plan = library.Tier == "personal" ? T("Personal library: unlimited snippets on up to 5 computers.") : library.Tier == "team" ? T("Team library: unlimited snippets.") : library.Tier == "founder" ? T("Unlimited library.")
                    : T("Free library: {0} snippets on one computer.", Rules.FreeSnippets) + (Prices is string p ? Next + T("The Personal library has unlimited snippets on up to 5 computers, Windows or Mac: {0}.", p) : "");
                AccountLine.Text = (library.Email != null ? T("Connected as {0}.", library.Email) : T("Connected to your account.")) + Next + plan + (library.WaitingHere > 0 ? Next + T("Snippets on this PC only, because the library has no room or already uses the keyword: {0}.", library.WaitingHere) : "");
                if (free) Add(AccountButtons, UpgradeButton.Content.ToString(), true, () => _ = library.Upgrade());
                Add(AccountButtons, T("Open my library online"), false, () => _ = library.Open("/app"));
                Add(AccountButtons, T("Bring snippets from another app"), false, () => OnImport(null, null));
                Add(AccountButtons, T("Disconnect this PC"), false, () => { if (Ask(T("Disconnect this PC?"), T("Your library stays online. This PC forgets it and types only what was made here."), T("Disconnect"))) library.Forget(); });
            }
            else if (library.Now == Library.State.Pairing)
            {
                AccountLine.Text = library.Code == null ? T("Asking slashtype.co for a code…") : "";
                if (library.Code != null) Add(AccountButtons, T("Open the page again"), false, () => Browser.Open(library.CodePage));
                Add(AccountButtons, T("Cancel"), false, library.CancelConnect);
            }
            else
            {
                AccountLine.Text = (library.Problem != null ? library.Problem + "\n\n" : "") + T("Your snippets are on this PC only. Connect a free account to keep them online and edit them in your browser too.") + (Prices is string p ? Next + T("Unlimited snippets on up to 5 computers, Windows or Mac: {0}.", p) : "");
                Add(AccountButtons, T("Connect an account"), true, () => _ = library.Connect());
                Add(AccountButtons, UpgradeButton.Content.ToString(), false, () => _ = library.Upgrade());
                Add(AccountButtons, T("Bring snippets from another app"), false, () => OnImport(null, null));
            }
            SayImport();

            foreach (var s in Shortcut.All)
            {
                var b = Add(ShortcutButtons, s.Label, false, () => (Application.Current as App)?.UseShortcut(s));
                if (s.Id == Settings.Now.Shortcut) { b.BorderBrush = (System.Windows.Media.Brush)FindResource("Ink"); System.Windows.Automation.AutomationProperties.SetName(b, T("{0}, chosen", s.Label)); }
            }

            bool starts = Startup.On;
            StartLine.Text = Edition.IsStore ? T("Slashtype starts with Windows, so your keywords always work. You can change that in Windows Settings, under Apps, Startup.")
                : starts ? T("Slashtype starts with Windows, so your keywords always work.") : T("Slashtype does not start with Windows: your keywords work only while it is open.");
            if (Edition.IsStore) Add(PcButtons, T("Windows startup settings"), false, () => Browser.Open("ms-settings:startupapps"));
            else Add(PcButtons, starts ? T("Do not start with Windows") : T("Start with Windows"), false, () => { Startup.On = !starts; Say(); });
            Add(PcButtons, engine.Paused ? T("Type my snippets again") : T("Pause typing"), false, () => (Application.Current as App)?.Pause(!engine.Paused));
            AboutLine.Text = T("Slashtype {0} for Windows, by O-mega Enterprise, Inc. Help: {1}. Privacy: {2}", Edition.Version, "hello@slashtype.co", "slashtype.co/legal/privacy");
        }

        // ---- Bringing snippets over from another app -------------------------------------------------------------------------

        /// <summary>Once, for a new library: what the other apps on this PC hold, offered before anyone has to ask.</summary>
        internal async void LookAround()
        {
            if (Settings.Now.Offered || !library.OnlyStarters) return;
            var found = await Task.Run(() => Import.Look());
            Settings.Now.Offered = true; Settings.Now.Save();
            if (found.Count == 0 || !library.OnlyStarters || library.Now != Library.State.Alone) return;
            Log.Write("found snippets in " + string.Join(", ", found.Select(h => h.App)));
            ShowImport(found);
        }

        private async void OnImport(object sender, RoutedEventArgs e)
        {
            var found = await Task.Run(() => Import.Look());
            ShowImport(found);
        }

        internal void ShowImport(List<Haul> found)
        {
            hauls = found;
            coming = hauls.SelectMany(h => h.Snippets).Where(s => !library.Has(s.Keyword)).GroupBy(s => s.Keyword).Select(g => new Coming { Found = g.First(), Slash = Import.WaitsForSpace(g.First().App), Toggled = SayImport }).ToList();
            coming.RemoveAll(c => library.Has(c.Shown));
            ImportSlash.IsChecked = true;
            ImportList.ItemsSource = coming;
            Show(false); EditorView.Visibility = Visibility.Collapsed; ImportView.Visibility = Visibility.Visible;
            var from = hauls.Where(h => h.Snippets.Count > 0).Select(h => h.App + " (" + h.Snippets.Count + ")").ToList();
            int out_ = hauls.Sum(h => h.LeftOut), here = hauls.Sum(h => h.Snippets.Count) - coming.Count;
            var problem = hauls.FirstOrDefault(h => h.Problem != null);
            ImportTitle.Text = coming.Count > 0 ? T("Bring your snippets over") : problem != null ? T("That file did not work") : here > 0 ? T("Your snippets are already here") : T("Bring snippets from another app");
            ImportLine.Text = coming.Count > 0
                ? T("Found on this PC: {0}. They stay there too, and nothing is sent anywhere.", string.Join(", ", from)) + (here > 0 ? Next + T("Already here: {0}.", here) : "") + (out_ > 0 ? Next + T("Not in the list: {0}. Slashtype types text, so a script, a key press or an image cannot come over.", out_) : "")
                : problem != null ? problem.Problem
                : here > 0 ? T("Everything found is in your library.")
                : T("Slashtype looks by itself for texts saved in Outlook, Word, Beeftext, espanso and AutoHotkey, and found none on this PC. From TextExpander, aText, Raycast or another app, export your snippets there (CSV or JSON) and choose that file here.");
            SayImport();
        }

        private void SayImport()
        {
            bool found = coming.Count > 0;
            ImportButton.Visibility = found || library.OnlyStarters ? Visibility.Visible : Visibility.Collapsed;
            ImportButton.Content = !found ? T("Bring snippets from another app") : hauls.Count(h => h.Snippets.Count > 0) == 1 ? T("Bring over {0} from {1}", coming.Count, hauls.First(h => h.Snippets.Count > 0).App) : T("Bring over {0} snippets", coming.Count);
            if (waitsForRoom && library.Tier != "free") { waitsForRoom = false; if (found) { ShowImport(hauls); return; } }
            if (ImportView.Visibility != Visibility.Visible) return;
            int chosen = coming.Count(c => c.Chosen), room = library.Room, fit = Math.Min(chosen, room);
            ImportAll.Visibility = ImportList.Visibility = ImportGo.Visibility = found ? Visibility.Visible : Visibility.Collapsed;
            ImportSlash.Visibility = coming.Any(c => Import.WaitsForSpace(c.App) && Import.IsPlain(c.Found.Keyword)) ? Visibility.Visible : Visibility.Collapsed;
            ImportAll.IsChecked = chosen == coming.Count; ImportAll.Content = T("{0} of {1} chosen", chosen, coming.Count);
            ImportSlashWords.Text = T("Put a / before AutoHotkey's plain words, so they never go off inside a longer word").Replace("AutoHotkey", string.Join(", ", coming.Select(c => c.App).Where(Import.WaitsForSpace).Distinct())); System.Windows.Automation.AutomationProperties.SetName(ImportSlash, ImportSlashWords.Text);
            ImportGo.Content = T("Bring over {0}", fit); ImportGo.IsEnabled = fit > 0;
            bool tooMany = found && chosen > room;
            ImportRoom.Visibility = tooMany ? Visibility.Visible : Visibility.Collapsed;
            ImportRoom.Text = room == 0 ? T("Your free library is full: it holds {0} snippets.", Rules.FreeSnippets) : T("The free library holds {0} snippets, so the first {1} you chose come over. With unlimited snippets, all {2} do.", Rules.FreeSnippets, room, chosen);
            ImportUpgrade.Content = UpgradeButton.Content; ImportUpgrade.Visibility = tooMany && library.Tier == "free" ? Visibility.Visible : Visibility.Collapsed;
            ImportUpgrade.Style = (Style)FindResource(room == 0 ? "Main" : "Quiet");
        }

        private void OnImportAll(object sender, RoutedEventArgs e)
        {
            bool all = ImportAll.IsChecked == true;
            foreach (var c in coming) { c.Toggled = null; c.Chosen = all; c.Toggled = SayImport; }
            SayImport();
        }

        private void OnImportSlash(object sender, RoutedEventArgs e)
        {
            foreach (var c in coming.Where(c => Import.WaitsForSpace(c.App))) { c.Slash = ImportSlash.IsChecked == true; c.Say(nameof(Coming.Shown)); }
        }

        private void OnImportGo(object sender, RoutedEventArgs e)
        {
            var chosen = coming.Where(c => c.Chosen).ToList();
            int came = library.BringOver(chosen.Select(c => (c.Shown, c.Found.Name, c.Found.Text)));
            var apps = chosen.Select(c => c.App).ToList();
            coming.RemoveAll(c => library.Has(c.Shown));
            ImportList.ItemsSource = null; ImportList.ItemsSource = coming;
            ImportTitle.Text = T("Snippets that came over: {0}", came);
            var open = Import.StillOpen(apps);
            var first = library.All.FirstOrDefault(s => chosen.Any(c => c.Shown == s.Keyword));
            ImportLine.Text = string.Join(Next, new[] { open.Count > 0 ? T("Close {0} now. While it is open, both apps type the same keyword.", string.Join(", ", open)) : null, first != null ? T("Type {0} in any app to try one.", first.Keyword) : null, coming.Count > 0 ? T("Still to come: {0}.", coming.Count) : null }.Where(s => s != null));
            SayImport();
        }

        private void OnImportFile(object sender, RoutedEventArgs e)
        {
            var pick = new Microsoft.Win32.OpenFileDialog { Title = T("Choose the file another app exported"), Multiselect = true, Filter = T("Snippet files") + "|*.json;*.btbackup;*.csv;*.tsv;*.yml;*.yaml;*.ahk;*.txt;*.dotm;*.dotx;*.acl|" + T("All files") + "|*.*" };
            if (pick.ShowDialog(this) != true) return;
            ShowImport(pick.FileNames.Select(Import.Read).ToList());
        }

        private void OnImportBack(object sender, RoutedEventArgs e) => Show(false);

        private string Prices => library.PriceOnce == null ? null : library.PriceYear != null ? T("{0} once, or {1} a year", library.PriceOnce, library.PriceYear) : T("{0} once", library.PriceOnce);
        /// <summary>Between two sentences: Japanese and Chinese write none.</summary>
        private static string Next => Words.Language == "ja" || Words.Language.StartsWith("zh") ? "" : " ";

        private Button Add(Panel to, string label, bool main, Action act)
        {
            var b = new Button { Content = label, Style = (Style)FindResource(main ? "Main" : "Quiet"), Margin = new Thickness(0, 0, 8, 8) };
            b.Click += (s, e) => act();
            to.Children.Add(b);
            return b;
        }

        private bool Ask(string title, string text, string yes) => new AskWindow(this, title, text, yes).ShowDialog() == true;

        internal void Show(bool settings)
        {
            SettingsView.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
            EditorView.Visibility = settings ? Visibility.Collapsed : Visibility.Visible;
            ImportView.Visibility = Visibility.Collapsed;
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
            TryBox.Tag = T("Type {0} here", snippet?.Keyword ?? library.All.FirstOrDefault()?.Keyword ?? Starters[0].Keyword);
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
            if (RightToLeft) KeywordBox.FlowDirection = HasRightToLeft(KeywordBox.Text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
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
            loading = true; List.SelectedItem = List.Items.Cast<Row>().FirstOrDefault(r => r.Snippet.Keyword == keyword); if (List.SelectedItem != null) List.ScrollIntoView(List.SelectedItem); loading = false;
            Said.Text = T("Saved. Type {0} in any app.", keyword);
        }

        private async void OnDelete(object sender, RoutedEventArgs e)
        {
            if (editing == null || !Ask(T("Delete {0}?", editing.Keyword), editing.Local ? T("It is removed from this PC.") : T("It is removed from your library, on every computer."), T("Delete"))) return;
            var error = await library.Delete(editing);
            if (error != null) { Trouble.Text = error; Trouble.Visibility = Visibility.Visible; return; }
            editing = null; Fill();
            if (List.Items.Count > 0) List.SelectedIndex = 0; else Edit(null);
        }

        private void OnUpgrade(object sender, RoutedEventArgs e) { waitsForRoom = coming.Count > 0; Show(true); _ = library.Upgrade(); }
    }

    /// <summary>A yes-or-no question in the app's own look.</summary>
    internal sealed class AskWindow : Window
    {
        public AskWindow(Window owner, string title, string text, string answer)
        {
            Owner = owner; Title = title; Width = 420; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = System.Windows.Media.Brushes.White;
            var yes = new Button { Content = answer, Style = (Style)owner.FindResource("Main"), MinWidth = 96, IsDefault = true };
            var no = new Button { Content = T("Cancel"), Style = (Style)owner.FindResource("Quiet"), MinWidth = 96, Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
            yes.Click += (s, e) => DialogResult = true;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
            buttons.Children.Add(yes); buttons.Children.Add(no);
            var all = new StackPanel { Margin = new Thickness(22) };
            all.Children.Add(new TextBlock { Text = title, Style = (Style)owner.FindResource("H"), FontSize = 17 });
            all.Children.Add(new TextBlock { Text = text, Style = (Style)owner.FindResource("M"), Margin = new Thickness(0, 6, 0, 0) });
            all.Children.Add(buttons);
            Content = all;
            Into(this);
        }
    }
}
