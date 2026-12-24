using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Slashtype
{
    /// <summary>Draws the store's pictures from the app's own windows, with invented snippets (never anyone's own).</summary>
    internal static class Pictures
    {
        private static ResourceDictionary look;
        private static string folder;

        public static int Make(string to)
        {
            folder = to; Directory.CreateDirectory(to);
            var app = new App(); // resource addresses need an application
            look = new ResourceDictionary { Source = new Uri("pack://application:,,,/Slashtype;component/Look.xaml") };
            var engine = new Engine(); var library = new Library(engine);
            Startup.Pretend = true; library.PretendPrice("$39", "$24");

            Scene("01-type", "Type a keyword. Get the whole text.", "Works in any app: mail, chat, documents, the browser.", Before());
            var main = new MainWindow(library, engine); Pick(main, "/meet");
            Scene("02-library", "Everything you type often, one keyword away", "Write it once. Change it once.", App("Slashtype", main, 1040, 600));
            var quick = new QuickSearch(library, engine); quick.Query.Text = "re"; quick.List.MaxHeight = 300; quick.Fill();
            Scene("03-search", "Forgot the keyword? Quick Search finds it", "Ctrl + Alt + / over any app. Enter puts it in where you were typing.", Over(quick));
            var second = new MainWindow(library, engine); Pick(second, "/followup");
            Scene("04-dates", "Dates, times and what you copied fill themselves in", "{date}, {time}, {clipboard}, and the cursor where you want it.", App("Slashtype", second, 1040, 600));
            var third = new MainWindow(library, engine); third.Show(true);
            Scene("05-library-everywhere", "One library on your PC, Mac and iPhone", "Free for 20 snippets on this PC, no account needed.", App("Slashtype", third, 1040, 600));
            var fourth = new MainWindow(library, engine); fourth.ShowImport(Others());
            Scene("06-bring-over", "Coming from Beeftext or AutoHotkey?", "Slashtype finds the snippets on your PC and brings them over in one click.", App("Slashtype", fourth, 1040, 600));
            return 0;
        }

        /// <summary>The app's own screens in the language of SLASHTYPE_LANGUAGE, as someone opening it for the first time sees
        /// them, on one picture, with every label that does not fit named in &lt;language&gt;.txt. For looking at before a release.</summary>
        public static int Screens(string to)
        {
            Directory.CreateDirectory(to);
            var app = new App(); var engine = new Engine(); var library = new Library(engine);
            Startup.Pretend = true; library.PretendPrice("$39", "$24");
            var cut = new List<string>(); var shots = new List<BitmapSource>();
            foreach (var (width, height) in new[] { (1000.0, 640.0), (720.0, 520.0) })
            {
                MainWindow Window() => new MainWindow(library, engine);
                var editor = Window(); editor.List.SelectedItem = editor.List.Items.Cast<Row>().First(o => o.Snippet.Keyword == Words.Starters[1].Keyword);
                var settings = Window(); settings.Show(true); var bring = Window(); bring.ShowImport(Others()); var none = Window(); none.ShowImport(new List<Haul>());
                var search = new QuickSearch(library, engine); search.Fill();
                foreach (var (name, w) in new (string, Window)[] { ("editor", editor), ("settings", settings), ("bring over", bring), ("nothing found", none), ("search", search) })
                {
                    var view = (FrameworkElement)Detach(w); view.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Slashtype;component/Look.xaml") });
                    double high = w is QuickSearch ? 330 : height, wide = w is QuickSearch ? 600 : width;
                    for (int i = 0; i < 2; i++) { view.Measure(new Size(wide, high)); view.Arrange(new Rect(0, 0, wide, high)); view.UpdateLayout(); Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle); }
                    Cut(view, view, wide, name + " at " + width, cut);
                    if (width < 1000) continue;
                    var bitmap = new RenderTargetBitmap((int)wide, (int)high, 96, 96, PixelFormats.Pbgra32); bitmap.Render(view); shots.Add(bitmap);
                    if (name == "editor" || name == "search") Portrait(name, view, wide, high, to);
                }
            }
            var all = new DrawingVisual();
            using (var d = all.RenderOpen())
            {
                d.DrawRectangle(Brush("#BDBDBD"), null, new Rect(0, 0, 2020, 1650));
                var at = new[] { new Point(5, 5), new Point(1015, 5), new Point(5, 655), new Point(1015, 655), new Point(5, 1305) };
                for (int i = 0; i < shots.Count; i++) d.DrawImage(shots[i], new Rect(at[i], new Size(shots[i].PixelWidth, shots[i].PixelHeight)));
            }
            var sheet = new RenderTargetBitmap(2020, 1650, 96, 96, PixelFormats.Pbgra32); sheet.Render(all);
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(sheet, PixelFormats.Bgr24, null, 0)));
            using (var file = File.Create(Path.Combine(to, Words.Language + ".png"))) png.Save(file);
            File.WriteAllLines(Path.Combine(to, Words.Language + ".txt"), cut.Distinct());
            return cut.Count == 0 ? 0 : 1;
        }

        /// <summary>One screen as a window, for a page in that language.</summary>
        private static void Portrait(string name, FrameworkElement view, double wide, double high, string to)
        {
            double w = name == "search" ? wide : wide + 60, h = name == "search" ? high : high + 98;
            var page = new Grid { Width = w, Height = h, Background = name == "search" ? Brushes.Transparent : Brush("#F4F4F4") };
            var shown = name == "search" ? view : Shell("Slashtype", view, wide, high + 38); page.Children.Add(shown);
            page.Measure(new Size(w, h)); page.Arrange(new Rect(0, 0, w, h)); page.UpdateLayout(); Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            var bitmap = new RenderTargetBitmap((int)(w * 1.6), (int)(h * 1.6), 153.6, 153.6, PixelFormats.Pbgra32); bitmap.Render(page);
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file = File.Create(Path.Combine(to, Words.Language + "-" + name + ".png"))) png.Save(file);
            page.Children.Clear();
        }

        /// <summary>Labels on one line that got less room than they need, or stand outside the window.</summary>
        private static void Cut(DependencyObject part, FrameworkElement window, double width, string where, List<string> cut)
        {
            if (part is UIElement e && e.Visibility != Visibility.Visible) return;
            if (part is TextBlock t && t.Text.Length > 0 && t.TextTrimming == TextTrimming.None)
            {
                var alone = new TextBlock { Text = t.Text, FontFamily = t.FontFamily, FontSize = t.FontSize, FontWeight = t.FontWeight, Language = t.Language, Style = null, TextWrapping = TextWrapping.NoWrap };
                alone.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                if (t.TextWrapping == TextWrapping.NoWrap && alone.DesiredSize.Width > t.ActualWidth + 1.5) cut.Add(where + ": no room for: " + t.Text);
                var box = t.TransformToAncestor(window).TransformBounds(new Rect(0, 0, t.ActualWidth, t.ActualHeight));
                if (box.Left < -1 || box.Right > width + 1) cut.Add(where + ": outside the window: " + t.Text);
                DependencyObject up = t; while (up != null && !(up is System.Windows.Controls.Primitives.ButtonBase)) up = VisualTreeHelper.GetParent(up);
                if (up is Control button)
                {
                    var inside = t.TransformToAncestor(button).TransformBounds(new Rect(0, 0, t.ActualWidth, t.ActualHeight));
                    if (inside.Left < button.Padding.Left - 1 || inside.Right > button.ActualWidth - button.Padding.Right + 1 || inside.Top < -1 || inside.Bottom > button.ActualHeight + 1) cut.Add(where + ": cut by its button: " + t.Text);
                }
            }
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(part); i++) Cut(VisualTreeHelper.GetChild(part, i), window, width, where, cut);
        }

        /// <summary>Invented snippets, as if two other apps on this PC held them.</summary>
        private static List<Haul> Others()
        {
            var beeftext = new Haul { App = "Beeftext" }; var keys = new Haul { App = "AutoHotkey" };
            foreach (var (k, n, t) in new[] { ("xord", "Order received", "Hi {cursor}, your order is in. We ship it tomorrow and send you the tracking number."), ("xinv", "Invoice sent", "Please find our invoice attached. Payment is due within 14 days."), ("xcal", "Book a call", "Here is my calendar, pick any slot that suits you: https://cal.example.com/sam/30min"), ("xsorry", "Late reply", "Sorry for the slow answer, I was away until {day}."), ("xship", "Shipping times", "Orders placed before 3 pm leave the same day."), ("xret", "Return label", "You can print your return label here: https://example.com/returns"), ("xref", "Refund done", "Your refund is on its way and reaches you within 5 working days."), ("xhours", "Opening hours", "We are open Monday to Friday, 9 am to 5 pm."),
                ("xvat", "VAT number", "Our VAT number is XX 000000000."), ("xdate", "Date", "{date format=\"d MMMM yyyy\"}"), ("xmeet", "Meeting notes", "Attending:\nDecided:\nNext steps:"), ("xthx", "Thanks", "Thank you for your message. I'll get back to you today."), ("xsig", "Signature", "Kind regards,\nSam Porter"), ("xfollow", "Follow-up", "Did you have a chance to look at this? I'm happy to answer questions."), ("xprice", "Price list", "Our current price list is attached."), ("xaddr", "Office address", "12 Mill Lane, Springfield") }) beeftext.Add(k, n, t);
            foreach (var (k, t) in new[] { ("btw", "by the way"), ("asap", "as soon as possible"), ("eod", "by the end of the day"), ("fyi", "for your information"), ("lmk", "let me know"), ("tmrw", "tomorrow"), ("omw", "on my way"), ("brb", "be right back") }) keys.Add(k, "", t);
            foreach (var h in new[] { beeftext, keys }) foreach (var s in h.Snippets) s.App = h.App;
            return new List<Haul> { beeftext, keys };
        }

        private static void Pick(MainWindow w, string keyword) { w.List.SelectedItem = w.List.Items.Cast<Row>().First(r => r.Keyword == keyword); w.TryBox.Text = ""; }
        private static TextBlock Text(string s, double size, FontWeight weight, string colour = "#171717", string font = "Segoe UI Variable Display, Segoe UI") =>
            new TextBlock { Text = s, FontSize = size, FontWeight = weight, FontFamily = new FontFamily(font), Foreground = Brush(colour), TextWrapping = TextWrapping.Wrap };
        private static Brush Brush(string c) => (Brush)new BrushConverter().ConvertFromString(c);

        private static UIElement Detach(Window w) { var c = (UIElement)w.Content; w.Content = null; return c; }

        private static FrameworkElement Shell(string title, UIElement content, double width, double height)
        {
            var bar = new DockPanel { Height = 38, Background = Brushes.White };
            var buttons = Text("\uE921     \uE922     \uE8BB", 11, FontWeights.Normal, "#171717", "Segoe Fluent Icons, Segoe MDL2 Assets"); buttons.Margin = new Thickness(0, 0, 18, 0); buttons.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(buttons, Dock.Right); bar.Children.Add(buttons);
            var name = Text(title, 13, FontWeights.Normal); name.Margin = new Thickness(16, 0, 0, 0); name.VerticalAlignment = VerticalAlignment.Center; bar.Children.Add(name);
            var body = new DockPanel(); DockPanel.SetDock(bar, Dock.Top); body.Children.Add(bar); body.Children.Add(content);
            var clip = new Border { Child = body, Background = Brushes.White, Width = width, Height = height, Clip = new RectangleGeometry(new Rect(0, 0, width, height), 12, 12) };
            var shadow = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(12), Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 10, Opacity = 0.18, Direction = 270 } };
            var edge = new Border { BorderBrush = Brush("#D9D9D9"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12) };
            var all = new Grid { Width = width, Height = height }; all.Children.Add(shadow); all.Children.Add(clip); all.Children.Add(edge);
            return all;
        }
        private static FrameworkElement App(string title, Window w, double width, double height)
        {
            var shell = Shell(title, Detach(w), width, height); shell.LayoutTransform = new ScaleTransform(1.3, 1.3); return shell;
        }

        private static FrameworkElement Note(string title, string[] lines, string end, double width, double height)
        {
            var text = new StackPanel { Margin = new Thickness(34, 26, 34, 26) };
            foreach (var l in lines) { var t = Text(l, 21, FontWeights.Normal, "#171717", "Segoe UI Variable Text, Segoe UI"); t.LineHeight = 32; t.MinHeight = 32; text.Children.Add(t); }
            if (end != null) { var row = new StackPanel { Orientation = Orientation.Horizontal }; var key = Text(end, 21, FontWeights.SemiBold, "#171717", "Cascadia Mono, Consolas"); row.Children.Add(key); row.Children.Add(new Border { Width = 2, Height = 27, Background = Brush("#D4361C"), Margin = new Thickness(2, 0, 0, 0) }); text.Children.Add(row); }
            return Shell(title, text, width, height);
        }

        private static FrameworkElement Before()
        {
            var grid = new Grid(); grid.ColumnDefinitions.Add(new ColumnDefinition()); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) }); grid.ColumnDefinitions.Add(new ColumnDefinition());
            var left = Note("New message", new[] { "Hi Dana,", "" }, "/meet", 690, 560);
            var right = Note("New message", new[] { "Hi Dana,", "", "Happy to meet. Here is my calendar, pick any slot that suits you:", "https://cal.example.com/sam/30min", "", "If none of them work, send me two times and I'll make one fit.", "", "Sam" }, null, 690, 560);
            var arrow = Text("\u2192", 58, FontWeights.Normal, "#D4361C"); arrow.HorizontalAlignment = HorizontalAlignment.Center; arrow.VerticalAlignment = VerticalAlignment.Center;
            grid.LayoutTransform = new ScaleTransform(1.18, 1.18);
            Grid.SetColumn(arrow, 1); Grid.SetColumn(right, 2); grid.Children.Add(left); grid.Children.Add(arrow); grid.Children.Add(right);
            return grid;
        }

        private static FrameworkElement Over(QuickSearch quick)
        {
            var grid = new Grid();
            var under = Note("Reply", new[] { "Hello Priya,", "", "Thanks for the photos, that makes it clear." }, "", 1180, 700); under.Opacity = 0.75; grid.Children.Add(under);
            var card = (FrameworkElement)Detach(quick); card.Width = 640; card.HorizontalAlignment = HorizontalAlignment.Center; card.VerticalAlignment = VerticalAlignment.Top; card.Margin = new Thickness(0, 118, 0, 0);
            card.LayoutTransform = new ScaleTransform(1.35, 1.35); grid.Children.Add(card);
            return grid;
        }

        private static void Scene(string name, string head, string line, FrameworkElement picture)
        {
            var page = new Grid { Width = 1920, Height = 1080, Background = Brush("#F4F4F4") };
            page.Resources.MergedDictionaries.Add(look);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(60, 62, 60, 0) };
            var h = Text(head, 58, FontWeights.SemiBold); h.TextAlignment = TextAlignment.Center; words.Children.Add(h);
            var l = Text(line, 27, FontWeights.Normal, "#555555"); l.TextAlignment = TextAlignment.Center; l.Margin = new Thickness(0, 12, 0, 0); words.Children.Add(l);
            page.Children.Add(words);
            picture.HorizontalAlignment = HorizontalAlignment.Center; picture.VerticalAlignment = VerticalAlignment.Top; picture.Margin = new Thickness(0, 244, 0, 0);
            page.Children.Add(picture);
            for (int i = 0; i < 3; i++)
            {
                page.Measure(new Size(1920, 1080)); page.Arrange(new Rect(0, 0, 1920, 1080)); page.UpdateLayout();
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            }
            var bitmap = new RenderTargetBitmap(1920, 1080, 96, 96, PixelFormats.Pbgra32); bitmap.Render(page);
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(bitmap, PixelFormats.Bgr24, null, 0)));
            using (var file = File.Create(Path.Combine(folder, name + ".png"))) png.Save(file);
        }
    }
}
