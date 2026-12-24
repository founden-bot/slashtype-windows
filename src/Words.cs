using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace Slashtype
{
    /// <summary>
    /// Everything the app says, in the language Windows itself speaks. The English sentence is the key: T("Save") here, and
    /// in a window's XAML the sentence as it stands (Into finds it). One file per language in words/; scripts/words.py, which
    /// every build runs, refuses a language that misses a sentence. SLASHTYPE_LANGUAGE=de shows another one, to look at it.
    /// </summary>
    public static class Words
    {
        /// <summary>The languages beside English, by the names of their files.</summary>
        internal static readonly string[] Languages = { "ar", "cs", "da", "de", "el", "es", "fi", "fr", "he", "hu", "id", "it", "ja", "ko", "nb", "nl", "pl", "pt-BR", "pt-PT", "ro", "ru", "sv", "th", "tr", "uk", "vi", "zh-Hans", "zh-Hant" };

        internal static string Language { get; private set; } = "en";
        internal static bool RightToLeft => Language == "ar" || Language == "he";
        /// <summary>The app's typeface. A script it does not hold comes from the one Windows uses for it, never a chance one.</summary>
        public static FontFamily Sans { get; private set; }
        private static Dictionary<string, object> table;

        static Words()
        {
            var asked = Environment.GetEnvironmentVariable("SLASHTYPE_LANGUAGE");
            Use(Match(string.IsNullOrEmpty(asked) ? CultureInfo.CurrentUICulture.Name : asked));
        }

        /// <summary>The file for a language as Windows names it: de-AT is de, zh-HK is zh-Hant, nn-NO is nb; en when there is none.</summary>
        internal static string Match(string windows)
        {
            var parts = windows.Split('-', '_'); var language = parts[0].ToLowerInvariant();
            if (language == "zh") return parts.Skip(1).Any(p => new[] { "hant", "tw", "hk", "mo" }.Contains(p.ToLowerInvariant())) ? "zh-Hant" : "zh-Hans";
            if (language == "pt") return parts.Skip(1).Any(p => p.ToLowerInvariant() == "br") ? "pt-BR" : "pt-PT";
            if (language == "no" || language == "nn") return "nb";
            if (language == "iw") return "he";
            if (language == "in") return "id";
            return Languages.Contains(language) ? language : "en";
        }

        internal static void Use(string language)
        {
            Language = Languages.Contains(language) ? language : "en";
            table = Language == "en" ? null : Read(Language);
            var script = Language == "ja" ? ", Yu Gothic UI" : Language == "ko" ? ", Malgun Gothic" : Language == "zh-Hans" ? ", Microsoft YaHei UI" : Language == "zh-Hant" ? ", Microsoft JhengHei UI" : Language == "th" ? ", Leelawadee UI" : "";
            Sans = new FontFamily("Segoe UI Variable Text, Segoe UI" + script);
        }

        internal static Dictionary<string, object> Read(string language)
        {
            using (var file = Assembly.GetExecutingAssembly().GetManifestResourceStream("words." + language + ".json"))
            using (var text = new StreamReader(file)) return Json.Read(text.ReadToEnd());
        }

        /// <summary>A sentence in the reader's language; {0}, {1} are what goes into it.</summary>
        internal static string T(string english, params object[] values)
        {
            var said = table != null && table.TryGetValue(english, out var v) && v is string s ? s : english;
            return values.Length == 0 ? said : string.Format(CultureInfo.InvariantCulture, said, values.Select(x => (object)Apart(Convert.ToString(x, CultureInfo.InvariantCulture))).ToArray());
        }

        /// <summary>A sentence the website wrote, which is English: only for those who read that.</summary>
        internal static string Site(string english) => Language == "en" ? english : null;

        /// <summary>A keyword or an address inside a sentence written from right to left keeps its own direction (/sig, not sig/).</summary>
        internal static string Apart(string text) => RightToLeft && !HasRightToLeft(text) ? "\u200E" + text + "\u200E" : text;
        internal static bool HasRightToLeft(string text) => text.Any(c => c >= '\u0590' && c <= '\u08FF');

        /// <summary>The three snippets a new PC starts with, in its language and typed with its keyboard.</summary>
        internal static (string Keyword, string Name, string Text)[] Starters
        {
            get
            {
                if (table == null) return English;
                return new[] { 1, 2, 3 }.Select(n => ((string)table["starter" + n + ".keyword"], (string)table["starter" + n + ".name"], (string)table["starter" + n + ".text"])).ToArray();
            }
        }
        internal static readonly (string Keyword, string Name, string Text)[] English =
        {
            ("/today", "Today's date", "{date}"),
            ("/thanks", "Quick thank-you", "Thank you for your message. I'll get back to you today."),
            ("/sig", "Signature (make it yours)", "Kind regards,\n" + Environment.UserName),
        };

        /// <summary>Gives a window its language: every sentence of its XAML, the direction it reads in, and its script's own letters.</summary>
        internal static void Into(Window window)
        {
            var language = XmlLanguage.GetLanguage(Language == "en" ? "en-US" : Language == "zh-Hans" ? "zh-CN" : Language == "zh-Hant" ? "zh-TW" : Language);
            foreach (var part in new[] { window, window.Content as FrameworkElement }.Where(p => p != null))
            {
                part.Language = language;
                if (RightToLeft) part.FlowDirection = FlowDirection.RightToLeft;
            }
            if (table != null) Walk(window);
        }

        private static bool Known(string english, out string said)
        {
            said = null;
            if (string.IsNullOrEmpty(english) || !table.TryGetValue(english, out var v)) return false;
            said = (string)v; return true;
        }

        private static void Walk(DependencyObject part)
        {
            if (part is TextBlock block && Known(block.Text, out var said)) block.Text = said;
            if (part is ContentControl control && control.Content is string label && Known(label, out said)) control.Content = said;
            if (part is TextBox field && field.Tag is string hint && Known(hint, out said)) field.Tag = said;
            if (Known(AutomationProperties.GetName(part), out said)) AutomationProperties.SetName(part, said);
            foreach (var child in LogicalTreeHelper.GetChildren(part).OfType<DependencyObject>()) Walk(child);
        }
    }
}
