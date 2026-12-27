using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using static Slashtype.Words;

namespace Slashtype
{
    /// <summary>One snippet another app holds, already in Slashtype's own placeholders.</summary>
    internal sealed class Found { public string Keyword, Name = "", Text, App; }

    /// <summary>What was read from one app or one file: what can come over, and how many cannot (a script, keys, an image).</summary>
    internal sealed class Haul
    {
        public string App;
        public readonly List<Found> Snippets = new List<Found>();
        public int LeftOut;
        public string Problem;

        public void Add(string keyword, string name, string text)
        {
            keyword = (keyword ?? "").Trim(); name = (name ?? "").Trim(); text = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            if (name.Length > 200) name = name.Substring(0, 200);
            if (Rules.Problem(keyword, name, text) != null) { LeftOut++; return; }
            if (Snippets.Any(s => s.Keyword == keyword)) return;
            Snippets.Add(new Found { Keyword = keyword, Name = name, Text = text, App = App });
        }
    }

    /// <summary>
    /// Bringing snippets over from another app on this PC. Outlook, Word, Beeftext, espanso and AutoHotkey keep theirs in files this app
    /// can read where they lie, so nobody has to export anything; a file someone chooses is read the same way. The formats
    /// and their rules are the website's import (its import.ts, import-windows.ts, import-textblaze.ts and placeholders.ts), stated again here
    /// because a PC without an account sends its snippets nowhere: `--read-snippets` lets every build compare the two.
    /// </summary>
    internal static class Import
    {
        private const int LargestFile = 5_000_000;

        // ---- Where the other apps keep them ------------------------------------------------------------------------------

        /// <summary>Everything the known apps hold on this PC. Runs off the UI thread.</summary>
        public static List<Haul> Look()
        {
            var all = new List<Haul>();
            foreach (var (app, read) in new (string, Func<Haul>)[] { ("Outlook", FromOutlookHere), ("Word", FromWordHere), (AutoCorrect.App, FromAutoCorrectHere), ("Beeftext", FromBeeftextHere), ("AutoHotkey", FromAutoHotkeyHere), ("espanso", FromEspansoHere) })
                try { var h = read(); if (h != null && h.Snippets.Count > 0) all.Add(h); }
                catch (Exception e) { Log.Write("could not look at " + app + ": " + e.GetType().Name); }
            return all;
        }

        private static string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);

        /// <summary>Where Office keeps its templates: %appdata%\Microsoft\Templates, unless someone chose another folder in Word.</summary>
        private static IEnumerable<string> Templates()
        {
            var places = new List<string> { Path.Combine(Folder(Environment.SpecialFolder.ApplicationData), "Microsoft", "Templates") };
            foreach (var version in new[] { "16.0", "15.0", "14.0" })
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Office\" + version + @"\Common\General"))
                    if (key?.GetValue("UserTemplates") is string chosen && Path.IsPathRooted(chosen)) places.Add(chosen);
            return places.Distinct(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>The Quick Parts of classic Outlook.</summary>
        private static Haul FromOutlookHere() => Saved("Outlook", Templates().SelectMany(t => Files(t, "NormalEmail.dotm", 0)));

        /// <summary>Word's AutoText is in Normal.dotm, its Quick Parts in Building Blocks.dotx, one folder per language and version.</summary>
        private static Haul FromWordHere() => Saved("Word", Templates().SelectMany(t => Files(t, "Normal.dotm", 0))
            .Concat(Files(Path.Combine(Folder(Environment.SpecialFolder.ApplicationData), "Microsoft", "Document Building Blocks"), "Building Blocks.dotx", 3)));

        /// <summary>The AutoCorrect list all of Office shares, one file per language.</summary>
        private static Haul FromAutoCorrectHere()
        {
            var all = new Haul { App = AutoCorrect.App };
            foreach (var file in Files(Path.Combine(Folder(Environment.SpecialFolder.ApplicationData), "Microsoft", "Office"), "MSO*.acl", 0)) Join(all, Read(file));
            return all;
        }

        private static Haul Saved(string app, IEnumerable<string> files)
        {
            var all = new Haul { App = app };
            foreach (var file in files) Join(all, Read(file));
            // Word keeps the person's own name and initials there by itself, under that same name.
            all.Snippets.RemoveAll(s => string.Equals(s.Text.Trim(), s.Name, StringComparison.CurrentCultureIgnoreCase));
            return all;
        }

        private static Haul FromBeeftextHere()
        {
            var places = new List<string>();
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\beeftext.org\Beeftext"))
                if (key?.GetValue("ComboListFolderPath") is string chosen && chosen.Length > 0) places.Add(chosen.Replace('/', '\\'));
            places.Add(Path.Combine(Folder(Environment.SpecialFolder.LocalApplicationData), "beeftext.org", "Beeftext"));
            // The portable edition keeps its list beside itself.
            foreach (var p in Process.GetProcessesByName("Beeftext"))
                try { var at = Path.GetDirectoryName(p.MainModule.FileName); places.Add(Path.Combine(at, "Data")); places.Add(Path.GetFullPath(Path.Combine(at, @"..\..\Data\settings"))); }
                catch (Exception) { }
            var file = places.Select(p => Path.Combine(p, "comboList.json")).FirstOrDefault(File.Exists);
            return file == null ? null : Read(file);
        }

        private static Haul FromEspansoHere()
        {
            var home = Environment.GetEnvironmentVariable("ESPANSO_CONFIG_DIR");
            if (string.IsNullOrEmpty(home)) home = Path.Combine(Folder(Environment.SpecialFolder.ApplicationData), "espanso");
            var all = new Haul { App = "espanso" };
            foreach (var file in Files(Path.Combine(home, "match"), "*.y*ml", 4).Where(f => f.IndexOf(@"\packages\", StringComparison.OrdinalIgnoreCase) < 0))
                Join(all, Read(file));
            // The example espanso writes for everyone is nobody's snippet.
            all.Snippets.RemoveAll(s => s.Keyword == ":espanso" && s.Text == "Hi there!");
            return all;
        }

        private static Haul FromAutoHotkeyHere()
        {
            var documents = Folder(Environment.SpecialFolder.MyDocuments);
            var files = Files(Path.Combine(documents, "AutoHotkey"), "*.ahk", 3).Concat(Files(documents, "*.ahk", 0)).Concat(Files(Folder(Environment.SpecialFolder.DesktopDirectory), "*.ahk", 0)).Concat(Files(Folder(Environment.SpecialFolder.Startup), "*.ahk", 0)).ToList();
            foreach (var link in Files(Folder(Environment.SpecialFolder.Startup), "*.lnk", 0))
                if (Target(link) is string to && to.EndsWith(".ahk", StringComparison.OrdinalIgnoreCase) && File.Exists(to)) files.Add(to);
            var all = new Haul { App = "AutoHotkey" };
            // The well-known AutoCorrect script is thousands of misspellings, not snippets; it can still be chosen by hand.
            foreach (var file in files.Distinct(StringComparer.OrdinalIgnoreCase).Where(f => Path.GetFileName(f).IndexOf("autocorrect", StringComparison.OrdinalIgnoreCase) < 0).Take(200))
                Join(all, Read(file));
            return all;
        }

        private static void Join(Haul all, Haul one)
        {
            if (one?.Problem != null || one == null) return;
            all.LeftOut += one.LeftOut;
            foreach (var s in one.Snippets) all.Add(s.Keyword, s.Name, s.Text);
        }

        private static IEnumerable<string> Files(string folder, string pattern, int deeper)
        {
            string[] here = new string[0], below = new string[0];
            try { if (Directory.Exists(folder)) { here = Directory.GetFiles(folder, pattern); if (deeper > 0) below = Directory.GetDirectories(folder); } } catch (Exception) { }
            return here.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Concat(below.SelectMany(d => Files(d, pattern, deeper - 1)));
        }

        private static string Target(string link)
        {
            try
            {
                var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                var it = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { link });
                Func<string, string> of = n => it.GetType().InvokeMember(n, BindingFlags.GetProperty, null, it, null) as string ?? "";
                var target = of("TargetPath");
                if (target.EndsWith(".ahk", StringComparison.OrdinalIgnoreCase)) return target;
                return Regex.Match(of("Arguments"), "\"([^\"]+\\.ahk)\"|(\\S+\\.ahk)", RegexOptions.IgnoreCase) is Match m && m.Success ? (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value) : null;
            }
            catch (Exception) { return null; }
        }

        /// <summary>The apps of a haul that are open now: until they close, both type the same keyword.</summary>
        public static List<string> StillOpen(IEnumerable<string> apps)
        {
            var names = new Dictionary<string, string[]> { ["Beeftext"] = new[] { "Beeftext" }, ["espanso"] = new[] { "espansod", "espanso" }, ["AutoHotkey"] = new[] { "AutoHotkey", "AutoHotkeyU64", "AutoHotkeyU32", "AutoHotkey64", "AutoHotkey32", "AutoHotkeyUX" } };
            return apps.Distinct().Where(a => names.TryGetValue(a, out var n) && n.Any(p => { var open = Process.GetProcessesByName(p); foreach (var o in open) o.Dispose(); return open.Length > 0; })).ToList();
        }

        // ---- One file ----------------------------------------------------------------------------------------------------

        public static Haul Read(string path)
        {
            var name = Path.GetFileName(path);
            try
            {
                bool word = WordParts.Is(name);
                if (new FileInfo(path).Length > (word ? WordParts.LargestFile : LargestFile)) return new Haul { App = name, Problem = T("This file is too large to be a list of snippets.") };
                byte[] bytes;
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { bytes = new byte[file.Length]; int at = 0, n; while (at < bytes.Length && (n = file.Read(bytes, at, bytes.Length - at)) > 0) at += n; }
                return word ? FromWord(name, bytes) : AutoCorrect.Is(bytes) ? AutoCorrect.Read(bytes) : Parse(name, Decoded(bytes));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return new Haul { App = name, Problem = T("This file could not be opened.") }; }
        }

        private static Haul FromWord(string name, byte[] bytes)
        {
            var h = WordParts.Read(bytes, name.StartsWith("NormalEmail", StringComparison.OrdinalIgnoreCase) ? "Outlook" : "Word");
            if (h == null) return new Haul { App = name, Problem = T("This file could not be opened.") };
            if (h.Snippets.Count == 0) h.Problem = h.LeftOut > 0 ? T("Nothing in this file is plain text Slashtype can type.") : T("No snippets in this file.");
            return h;
        }

        internal static string Decoded(byte[] b)
        {
            if (b.Length > 1 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
            if (b.Length > 1 && b[0] == 0xFE && b[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2);
            try { return new UTF8Encoding(false, true).GetString(b).TrimStart('\uFEFF'); } catch (DecoderFallbackException) { return Encoding.GetEncoding(1252).GetString(b); }
        }

        internal static Haul Parse(string name, string content)
        {
            Func<string, bool> ends = e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase);
            var start = content.TrimStart();
            if (start.Length == 0) return new Haul { App = name, Problem = T("This file is empty.") };
            bool json = ends(".json") || ends(".btbackup") || start[0] == '[' || start[0] == '{';
            var h = ends(".ahk") || (!json && !ends(".csv") && !ends(".tsv") && !ends(".yml") && !ends(".yaml") && content.Split('\n').Any(l => Hotstring.IsMatch(l.TrimEnd('\r')))) ? AutoHotkey(content)
                : ends(".yml") || ends(".yaml") || (!json && Regex.IsMatch(content, @"^matches\s*:", RegexOptions.Multiline)) ? Espanso(content)
                : json ? FromJson(content) : FromCsv(content);
            if (h.App == null) h.App = name;
            foreach (var s in h.Snippets) s.App = h.App;
            if (h.Problem == null && h.Snippets.Count == 0) h.Problem = h.LeftOut > 0 ? T("Nothing in this file is plain text Slashtype can type.") : T("No snippets in this file.");
            return h;
        }

        // ---- Beeftext ----------------------------------------------------------------------------------------------------

        private static Haul FromJson(string content)
        {
            object data;
            try { data = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(content); }
            catch (Exception) { return new Haul { Problem = T("This file is not valid JSON.") }; }
            var root = data as Dictionary<string, object>;
            if (root != null && root.TryGetValue("combos", out var combos) && combos is object[] list)
            {
                var h = new Haul { App = "Beeftext" };
                foreach (var c in list.OfType<Dictionary<string, object>>())
                {
                    if (!Json.Bool(c, "enabled", true) || Json.Bool(c, "useHtml")) { h.LeftOut++; continue; }
                    var keyword = Json.Str(c, "keyword"); if (string.IsNullOrEmpty(keyword)) keyword = Json.Str(c, "comboText");
                    var text = Json.Str(c, "snippet"); if (string.IsNullOrEmpty(text)) text = Json.Str(c, "substitutionText");
                    h.Add(keyword, Json.Str(c, "name"), Beeftext(text ?? ""));
                }
                return h;
            }
            if (root != null && root.TryGetValue("folders", out var f) && f is object[] folders && (root.TryGetValue("version", out var v) && (v is int || v is long || v is decimal || v is double) || folders.OfType<Dictionary<string, object>>().Any(x => x.TryGetValue("snippets", out var y) && y is object[])))
            {
                var h = new Haul { App = "Text Blaze" };
                foreach (var folder in folders.OfType<Dictionary<string, object>>())
                    foreach (var c in (folder.TryGetValue("snippets", out var inside) && inside is object[] all ? all : new object[0]).OfType<Dictionary<string, object>>())
                    {
                        var text = Json.Str(c, "text"); if (string.IsNullOrEmpty(text)) text = PlainText(Json.Str(c, "html") ?? "");
                        h.Add(Json.Str(c, "shortcut"), Json.Str(c, "name"), TextBlaze(text));
                    }
                return h;
            }
            var entries = data as object[] ?? (root != null && root.TryGetValue("snippets", out var s) ? s as object[] : null);
            if (entries == null) return new Haul { Problem = T("This file is not a list of snippets.") };
            var from = new Haul();
            foreach (var e in entries.OfType<Dictionary<string, object>>()) from.Add(Pick(e, KeywordKeys), Pick(e, NameKeys), Pick(e, TextKeys));
            return from;
        }

        private static readonly string[] KeywordKeys = { "keyword", "trigger", "abbreviation", "abbrev", "shortcut", "autotext" }, NameKeys = { "name", "title", "label", "description" },
            TextKeys = { "text", "body", "content", "snippet", "replacement", "expansion", "plain", "plaintext", "phrase", "value" };
        private static string Pick(Dictionary<string, object> e, string[] keys)
        {
            foreach (var k in keys) foreach (var p in e) if (p.Key.Trim().ToLowerInvariant() == k && p.Value is string v) return v;
            return "";
        }

        /// <summary>Beeftext's variables as Slashtype's; the ones that ask, run a program or press keys stay as written.</summary>
        internal static string Beeftext(string text) => Regex.Replace(text, @"#\{([^{}\n]+)\}", m =>
        {
            var name = m.Groups[1].Value;
            if (name == "clipboard" || name == "cursor" || name == "date" || name == "time") return "{" + name + "}";
            if (name == "dateTime") return "{datetime}";
            var d = Regex.Match(name, @"^dateTime:(?:((?:[+-]\d+[yMwdhmsz])+):)?(.*)$");
            string shift = d.Groups[1].Value, format = d.Groups[2].Value;
            if (!d.Success || shift.IndexOfAny(new[] { 's', 'z' }) >= 0 || format.IndexOfAny(new[] { '"', 'w' }) >= 0) return m.Value;
            var offset = shift.Length > 0 ? " offset=\"" + string.Join(" ", Regex.Matches(shift, @"[+-]\d+[yMwdhm]").Cast<Match>().Select(x => x.Value)) + "\"" : "";
            return format.Length > 0 ? "{date format=\"" + Qt(format) + "\"" + offset + "}" : "{datetime" + offset + "}";
        });

        private static string Qt(string format)
        {
            bool twelve = Regex.Replace(format, "'[^']*'", "").IndexOf("ap", StringComparison.OrdinalIgnoreCase) >= 0;
            return Regex.Replace(format, "'[^']*'|d{1,4}|h{1,2}|H{1,2}|z{1,3}|ap|AP", m =>
                m.Value == "dddd" ? "EEEE" : m.Value == "ddd" ? "EEE" : m.Value[0] == 'h' ? (twelve ? m.Value : m.Value.ToUpperInvariant()) : m.Value[0] == 'z' ? "SSS" : m.Value.ToLowerInvariant() == "ap" ? "a" : m.Value);
        }

        // ---- Text Blaze --------------------------------------------------------------------------------------------------

        /// <summary>The file of its dashboard's "Export all folders": {version, folders: [{name, snippets: [{name, shortcut, text, html}]}]}.
        /// Its dates become Slashtype's and its text fields [blanks]; menus, formulas and conditions stay as written (the website's import-textblaze.ts).</summary>
        internal static string TextBlaze(string text)
        {
            const RegexOptions any = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
            text = Regex.Replace(text, @"\{(clipboard|cursor)\s*\}", m => "{" + m.Groups[1].Value.ToLowerInvariant() + "}", any);
            text = Regex.Replace(text, @"\{time:\s*([^{}]*)\}", m =>
            {
                Settings(m.Groups[1].Value, out var named, out var plain);
                var format = plain.Count == 1 ? Moment(plain[0]) : null;
                if (format == null || named.Keys.Any(k => k != "shift")) return m.Value;
                if (!named.TryGetValue("shift", out var shift)) return "{date format=\"" + format + "\"}";
                if (!Regex.IsMatch(shift, @"^\s*[+-]?[0-9]+[YMWDhm](?:\s*[+-][0-9]+[YMWDhm])*\s*$")) return m.Value;
                var terms = Regex.Matches(shift, "([+-]?)([0-9]+)([YMWDhm])").Cast<Match>().Select(x => (x.Groups[1].Length > 0 ? x.Groups[1].Value : "+") + x.Groups[2].Value + (x.Groups[3].Value == "M" ? "M" : x.Groups[3].Value.ToLowerInvariant()));
                return "{date format=\"" + format + "\" offset=\"" + string.Join(" ", terms) + "\"}";
            }, any);
            return Regex.Replace(text, @"\{form(text|paragraph|date)(?::([^{}]*))?\s*\}", m =>
            {
                Settings(m.Groups[2].Value, out var named, out var plain);
                var kind = m.Groups[1].Value.ToLowerInvariant(); var otherwise = kind == "paragraph" ? "notes" : kind;
                string label = named.TryGetValue("name", out var n) ? n : "", first = plain.Count > 0 ? plain[0] : named.TryGetValue("default", out var d) ? d : "";
                return "[" + Label(label.Length > 0 ? label : kind == "date" ? "" : first, otherwise) + "]";
            }, any);
        }

        private static void Settings(string raw, out Dictionary<string, string> named, out List<string> plain)
        {
            named = new Dictionary<string, string>(); plain = new List<string>();
            foreach (var part in raw.Split(';').Select(p => p.Trim()).Where(p => p.Length > 0))
            {
                var set = Regex.Match(part, @"^([A-Za-z]+)\s*=\s*([\s\S]*)$");
                if (set.Success) named[set.Groups[1].Value.ToLowerInvariant()] = set.Groups[2].Value.Trim(); else plain.Add(part);
            }
        }

        private static readonly Dictionary<string, string> MomentLetters = new Dictionary<string, string>
            { ["YYYY"] = "yyyy", ["YY"] = "yy", ["MMMM"] = "MMMM", ["MMM"] = "MMM", ["MM"] = "MM", ["M"] = "M", ["DD"] = "dd", ["D"] = "d", ["dddd"] = "EEEE", ["ddd"] = "EEE", ["HH"] = "HH", ["H"] = "H", ["hh"] = "hh", ["h"] = "h", ["mm"] = "mm", ["m"] = "m", ["ss"] = "ss", ["s"] = "s", ["A"] = "a", ["a"] = "a" };

        /// <summary>Its date format in the letters Slashtype uses, or null when one of them has none (Do, the week).</summary>
        private static string Moment(string format)
        {
            var o = new StringBuilder();
            foreach (Match part in Regex.Matches(format, @"\[[^\]]*\]|([A-Za-z])\1*|[^A-Za-z\[]+|\["))
            {
                var p = part.Value;
                if (p.Length > 2 && p[0] == '[') o.Append('\'').Append(p.Substring(1, p.Length - 2).Replace("'", "''")).Append('\'');
                else if (!part.Groups[1].Success) o.Append(p);
                else if (MomentLetters.TryGetValue(p, out var letters)) o.Append(letters);
                else return null;
            }
            return o.Length == 0 || o.ToString().IndexOfAny(new[] { '"', '{', '}', '\n' }) >= 0 ? null : o.ToString();
        }

        /// <summary>A field's name as a [blank] may hold it (the website's cleanBlankLabel).</summary>
        private static string Label(string raw, string otherwise)
        {
            var c = Regex.Replace(Regex.Replace(raw, @"[\[\]\n""`{}<>=\\|]", " "), @"\s+", " ").Trim();
            if (c.Length > 60) c = c.Substring(0, 60);
            if (c.Length < 2 || !char.IsLetter(c, 0) || c.ToLowerInvariant() == "sic") return otherwise;
            return c == c.ToUpperInvariant() && c != c.ToLowerInvariant() ? c.ToLowerInvariant() : c;
        }

        /// <summary>Styled text as a person reads it, for a snippet that has nothing else (the website's plainText).</summary>
        private static string PlainText(string html)
        {
            const RegexOptions any = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
            Func<string, string> bare = a => Regex.Replace(a, "^https?://|/$", "");
            html = Regex.Replace(html, @"<!--[\s\S]*?-->|<(style|script|head|title)\b[\s\S]*?</\1>", "", any);
            html = Regex.Replace(html, @"\s+", " ");
            html = Regex.Replace(html, @"<a\b[^>]*\bhref\s*=\s*([""'])(.*?)\1[^>]*>(.*?)</a>", m =>
            {
                string shown = Regex.Replace(m.Groups[3].Value, "<[^>]*>", "").Trim(), address = Regex.Replace(m.Groups[2].Value, "^mailto:", "", any);
                return shown.Length == 0 ? address : shown == address || bare(address) == bare(shown) ? shown : shown + " (" + address + ")";
            }, any);
            html = Regex.Replace(html, @"</(?:div|tr|li)> ?(?=<(?:div|tr|li)\b)", "", any);
            html = Regex.Replace(html, @" ?<br\b[^>]*> ?", "\n", any);
            html = Regex.Replace(html, @" ?<li\b[^>]*> ?", "\n- ", any);
            html = Regex.Replace(html, "</t[dh]>", "\t", any);
            html = Regex.Replace(html, @" ?</?(?:p|h[1-6]|ul|ol|table|blockquote)\b[^>]*> ?", "\n\n", any);
            html = Regex.Replace(html, @" ?</?(?:div|tr|hr|li)\b[^>]*> ?", "\n", any);
            html = System.Net.WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]*>", "")).Replace('\u00A0', ' ');
            return Regex.Replace(Regex.Replace(html, @"[ \t]+\n", "\n"), @"\n{3,}", "\n\n").Trim();
        }

        // ---- AutoHotkey --------------------------------------------------------------------------------------------------

        private static readonly Regex Hotstring = new Regex(@"^\s*:([^:\n]*):((?:`.|(?!::).)+?)::(.*)$", RegexOptions.CultureInvariant);

        internal static Haul AutoHotkey(string content)
        {
            var h = new Haul { App = "AutoHotkey" };
            var lines = content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            string defaults = "";
            for (int i = 0; i < lines.Length; i++)
            {
                if (Regex.IsMatch(lines[i], @"^\s*/\*"))
                {
                    while (i < lines.Length && !Regex.IsMatch(lines[i], @"\*/\s*$") && !Regex.IsMatch(lines[i], @"^\s*\*/")) i++;
                    continue;
                }
                var directive = Regex.Match(lines[i], @"^\s*#Hotstring[\s,]+(?!NoMouse|EndChars)(\S.*)$", RegexOptions.IgnoreCase);
                if (directive.Success) { defaults += directive.Groups[1].Value; continue; }
                var found = Hotstring.Match(lines[i]);
                if (!found.Success) continue;
                var options = (defaults + " " + found.Groups[1].Value).ToUpperInvariant();
                var keyword = Unescaped(found.Groups[2].Value).Trim();
                // The last of T, R and their T0, R0 says whether the text is sent as it is or through Send.
                var how = Regex.Matches(options, "[TR]0?").Cast<Match>().LastOrDefault()?.Value;
                bool raw = how == "T" || how == "R";
                var text = Regex.Replace(found.Groups[3].Value, @"(^|\s+);.*$", "").Trim();
                if (Regex.IsMatch(options, "X(?!0)") || text == "{") { h.LeftOut++; continue; }
                if (text.Length == 0)
                {
                    int next = i + 1;
                    while (next < lines.Length && Regex.IsMatch(lines[next], @"^\s*(;.*)?$")) next++;
                    var opens = next < lines.Length ? Regex.Match(lines[next], @"^\s*\(([^)]*)$") : Match.Empty;
                    if (!opens.Success) { h.LeftOut++; continue; } // code below, or a hotstring that shares the next one's
                    var body = new List<string>(); int end = next + 1;
                    while (end < lines.Length && !Regex.IsMatch(lines[end], @"^\s*\)")) body.Add(lines[end++]);
                    if (end == lines.Length) { h.LeftOut++; continue; }
                    text = Section(opens.Groups[1].Value, body) + Regex.Replace(lines[end], @"^\s*\)", "").TrimEnd();
                    raw = true; i = end;
                }
                var typed = raw ? Unescaped(text) : Sent(Unescaped(text));
                if (typed == null) h.LeftOut++; else h.Add(keyword, "", typed);
            }
            return h;
        }

        private static string Unescaped(string text) => Regex.Replace(text, "`(.)", m =>
        {
            switch (m.Groups[1].Value) { case "n": return "\n"; case "r": return "\r"; case "t": return "\t"; case "s": return " "; case "b": case "a": case "v": case "f": return ""; default: return m.Groups[1].Value; }
        }).Replace("\r\n", "\n").Replace('\r', '\n');

        /// <summary>What AutoHotkey's Send types for a text, or null where it presses keys that are not text.</summary>
        private static string Sent(string text)
        {
            bool keys = Regex.IsMatch(text, @"(^|[^{])\^(?:[a-z]|\{[a-z])", RegexOptions.IgnoreCase);
            var sent = Regex.Replace(text, @"\{(\{|\}|[^{}\n]+)\}", m =>
            {
                var body = Regex.Match(m.Groups[1].Value, @"^(.+?)(?:\s+(\d+))?$");
                string name = body.Success ? body.Groups[1].Value : m.Groups[1].Value, lower = name.ToLowerInvariant();
                int.TryParse(body.Groups[2].Value, out int times); if (!body.Groups[2].Success) times = 1; int repeat = Math.Min(times, 100);
                var code = Regex.Match(name, "^U\\+([0-9a-f]{1,6})$", RegexOptions.IgnoreCase);
                if (code.Success && Convert.ToInt32(code.Groups[1].Value, 16) is int point && point <= 0x10FFFF && (point < 0xD800 || point > 0xDFFF)) return char.ConvertFromUtf32(point);
                var one = lower == "enter" || lower == "return" ? "\n" : lower == "tab" ? "\t" : lower == "space" ? " " : name.Length == 1 || (name.Length == 2 && char.IsSurrogatePair(name, 0)) ? name : null;
                if (one != null) return string.Concat(Enumerable.Repeat(one, repeat));
                if (lower == "left") return "\u0000" + times + "\u0000";
                keys = true; return "";
            });
            if (keys) return null;
            // {Left 5} at the very end puts the cursor back inside the text; anywhere else it edits what was typed.
            var left = Regex.Match(sent, "^([^\u0000]*)\u0000(\\d+)\u0000$");
            if (!left.Success) return sent.IndexOf('\u0000') >= 0 ? null : sent;
            var before = left.Groups[1].Value; var at = before.Length;
            for (int n = int.Parse(left.Groups[2].Value); n > 0 && at > 0; n--) at -= at > 1 && char.IsSurrogatePair(before, at - 2) ? 2 : 1;
            return before.Substring(0, at) + "{cursor}" + before.Substring(at);
        }

        private static string Section(string options, List<string> lines)
        {
            var indent = lines.Count > 0 ? Regex.Match(lines[0], @"^[ \t]*").Value : "";
            bool all = Regex.IsMatch(options, @"\bLTrim\b(?!0)", RegexOptions.IgnoreCase), none = Regex.IsMatch(options, @"\bLTrim0\b", RegexOptions.IgnoreCase), keepEnd = Regex.IsMatch(options, @"\bRTrim0\b", RegexOptions.IgnoreCase);
            var join = Regex.Match(options, @"\bJoin(\S*)", RegexOptions.IgnoreCase);
            return string.Join(join.Success ? Unescaped(join.Groups[1].Value) : "\n", lines.Select(l =>
            {
                l = all ? l.TrimStart(' ', '\t') : !none && indent.Length > 0 && l.StartsWith(indent, StringComparison.Ordinal) ? l.Substring(indent.Length) : l;
                return keepEnd ? l : l.TrimEnd(' ', '\t');
            }));
        }

        /// <summary>A keyword that starts with a letter or a number, so it is also the start of ordinary words.</summary>
        public static bool IsPlain(string keyword) => keyword.Length > 0 && char.IsLetterOrDigit(keyword, 0);

        /// <summary>Apps that replace a word once a space follows it: Slashtype types at its last letter, so theirs get a / in front.</summary>
        public static bool WaitsForSpace(string app) => app == "AutoHotkey" || app == AutoCorrect.App;

        // ---- espanso -----------------------------------------------------------------------------------------------------

        private static Haul Espanso(string content)
        {
            Dictionary<string, object> root;
            try { root = Yaml.Read(content) as Dictionary<string, object>; }
            catch (Exception) { return new Haul { Problem = T("This file is not valid YAML.") }; }
            if (root == null || !root.TryGetValue("matches", out var m) || !(m is List<object> matches)) return new Haul { Problem = T("This YAML file holds no matches. espanso keeps them in {0}.", "match\\base.yml") };
            var global = root.TryGetValue("global_vars", out var g) && g is List<object> gl ? gl : new List<object>();
            var h = new Haul { App = "espanso" };
            foreach (var match in matches.OfType<Dictionary<string, object>>())
            {
                var triggers = new List<string>();
                if (match.TryGetValue("trigger", out var t) && t is string one) triggers.Add(one);
                if (match.TryGetValue("triggers", out var ts) && ts is List<object> many) triggers.AddRange(many.OfType<string>());
                var vars = (match.TryGetValue("vars", out var v) && v is List<object> own ? own : new List<object>()).Concat(global).ToList();
                if (triggers.Count == 0) { h.LeftOut++; continue; }
                var replace = Json.Str(match, "replace");
                foreach (var trigger in triggers)
                    if (replace == null) h.LeftOut++; else h.Add(trigger, Json.Str(match, "label"), FromEspanso(replace, vars));
            }
            return h;
        }

        private static readonly Dictionary<string, string> Strftime = new Dictionary<string, string>
        {
            ["Y"] = "yyyy", ["y"] = "yy", ["m"] = "MM", ["-m"] = "M", ["d"] = "dd", ["-d"] = "d", ["e"] = "d", ["B"] = "MMMM", ["b"] = "MMM", ["h"] = "MMM", ["A"] = "EEEE", ["a"] = "EEE",
            ["H"] = "HH", ["-H"] = "H", ["I"] = "hh", ["-I"] = "h", ["M"] = "mm", ["S"] = "ss", ["p"] = "a", ["j"] = "DDD", ["F"] = "yyyy-MM-dd", ["T"] = "HH:mm:ss", ["R"] = "HH:mm", ["D"] = "MM/dd/yy",
        };
        private static readonly Dictionary<string, string> TextExpanderDates = new Dictionary<string, string>
        {
            ["Y"] = "yyyy", ["y"] = "yy", ["B"] = "MMMM", ["b"] = "MMM", ["m"] = "MM", ["1m"] = "M", ["d"] = "dd", ["e"] = "d", ["A"] = "EEEE", ["a"] = "EEE",
            ["1d"] = "d", ["H"] = "HH", ["1H"] = "H", ["I"] = "hh", ["1I"] = "h", ["M"] = "mm", ["S"] = "ss", ["p"] = "a",
        };
        private static readonly Dictionary<string, string> Percent = new Dictionary<string, string> { ["%"] = "%" }, TextExpanderOthers = new Dictionary<string, string> { ["clipboard"] = "{clipboard}", ["|"] = "{cursor}", ["%"] = "%" };

        internal static string FromEspanso(string text, List<object> vars)
        {
            var values = new Dictionary<string, string>();
            foreach (var d in vars.OfType<Dictionary<string, object>>())
            {
                string name = Json.Str(d, "name"), type = Json.Str(d, "type");
                if (name == null || values.ContainsKey(name)) continue;
                var p = d.TryGetValue("params", out var ps) ? ps as Dictionary<string, object> : null;
                if (type == "clipboard") values[name] = "{clipboard}";
                else if (type == "echo" && Json.Str(p, "echo") is string echo) values[name] = echo;
                else if (type == "date" && Json.Str(p, "format") is string format)
                {
                    long.TryParse(Json.Str(p, "offset") ?? "", out long seconds);
                    values[name] = Codes(format, Strftime, Percent, seconds != 0 && seconds % 60 == 0 ? " offset=\"" + (seconds > 0 ? "+" : "-") + Math.Abs(seconds / 60) + "m\"" : "", false);
                }
            }
            return Regex.Replace(text.Replace("$|$", "{cursor}"), @"\{\{\s*([\w.-]+)\s*\}\}", m => values.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);
        }

        internal static string TextExpander(string text) => Codes(text, TextExpanderDates, TextExpanderOthers, "", true);

        /// <summary>Percent codes: a run of date codes becomes one {date format="..."}; TextExpander's date math moves every date after it.</summary>
        private static string Codes(string text, Dictionary<string, string> dates, Dictionary<string, string> others, string offset, bool math)
        {
            if (text.IndexOf('%') < 0) return text;
            var keys = dates.Keys.Concat(others.Keys).OrderByDescending(k => k.Length).ToList();
            var written = new StringBuilder(); string pattern = "", between = ""; var shift = new List<string>();
            Action flush = () =>
            {
                if (pattern.Length > 0) written.Append("{date format=\"").Append(pattern).Append('"').Append(shift.Count > 0 ? " offset=\"" + string.Join(" ", shift) + "\"" : offset).Append('}');
                written.Append(between); pattern = between = "";
            };
            for (int i = 0; i < text.Length;)
            {
                if (text[i] == '%')
                {
                    if (math)
                    {
                        var term = Regex.Match(text.Substring(i + 1, Math.Min(23, text.Length - i - 1)), @"^@([+-])(\d+)([YMDhms])");
                        if (term.Success && long.TryParse(term.Groups[2].Value, out long n))
                        {
                            string sign = term.Groups[1].Value, unit = term.Groups[3].Value;
                            var moved = unit == "s" ? (n % 60 == 0 ? sign + n / 60 + "m" : null) : sign + n + (unit == "Y" ? "y" : unit == "D" ? "d" : unit);
                            if (moved != null) { flush(); shift.Add(moved); i += 1 + term.Length; continue; }
                        }
                    }
                    var key = keys.FirstOrDefault(k => string.CompareOrdinal(text, i + 1, k, 0, k.Length) == 0);
                    if (key != null && dates.TryGetValue(key, out var letters)) { pattern += between + letters; between = ""; i += 1 + key.Length; continue; }
                    if (key != null) { flush(); written.Append(others[key]); i += 1 + key.Length; continue; }
                }
                if (pattern.Length > 0 && " ,./:-".IndexOf(text[i]) >= 0 && between.Length < 3) { between += text[i++]; continue; }
                flush(); written.Append(text[i++]);
            }
            flush();
            return written.ToString();
        }

        // ---- A table: TextExpander, aText, Beeftext's CSV, or anyone's -----------------------------------------------------

        private static Haul FromCsv(string content)
        {
            var rows = Rows(content);
            if (rows.Count == 0) return new Haul { Problem = T("No snippets in this file.") };
            var head = rows[0].Select(c => c.Trim().ToLowerInvariant()).ToList(); var h = new Haul();
            if (head.Any(c => KeywordKeys.Contains(c) || NameKeys.Contains(c) || TextKeys.Contains(c)))
            {
                if (!head.Any(c => TextKeys.Contains(c))) return new Haul { Problem = T("The first row names the columns, but none of them holds the text. Name one text.") };
                bool beeftext = head.Contains("group") && head.Contains("keyword") && head.Contains("snippet"), expander = head.Contains("abbreviation");
                if (beeftext) h.App = "Beeftext"; else if (expander) h.App = "TextExpander";
                Func<List<string>, string[], string> cell = (row, keys) => { foreach (var k in keys) { int at = head.IndexOf(k); if (at >= 0) return at < row.Count ? row[at] : ""; } return ""; };
                foreach (var row in rows.Skip(1))
                {
                    var text = cell(row, TextKeys);
                    h.Add(cell(row, KeywordKeys), cell(row, NameKeys), expander ? TextExpander(text) : beeftext ? Beeftext(text) : text);
                }
                return h;
            }
            if (rows.Any(r => r.Count < 2)) return new Haul { Problem = "A table needs the keyword and the text of each snippet in its first two columns." };
            Func<string, bool> shaped = c => c.Trim().Length > 0 && c.Trim().Length <= 64 && !c.Trim().Any(char.IsWhiteSpace);
            bool first = rows.Count(r => shaped(r[0])) >= rows.Count(r => shaped(r[1]));
            foreach (var r in rows) h.Add(first ? r[0] : r[1], r.Count > 2 ? r[2] : "", TextExpander(first ? r[1] : r[0]));
            return h;
        }

        private static List<List<string>> Rows(string content)
        {
            var line = content.Split('\n')[0]; char by = new[] { ',', '\t', ';' }.OrderByDescending(d => line.Count(c => c == d)).First();
            var rows = new List<List<string>>(); var row = new List<string>(); var cell = new StringBuilder(); bool quoted = false;
            Action endCell = () => { row.Add(cell.ToString()); cell.Clear(); };
            Action endRow = () => { endCell(); if (row.Any(c => c.Length > 0)) rows.Add(row); row = new List<string>(); };
            for (int i = 0; i < content.Length; i++)
            {
                char c = content[i];
                if (quoted) { if (c != '"') cell.Append(c); else if (i + 1 < content.Length && content[i + 1] == '"') { cell.Append('"'); i++; } else quoted = false; }
                else if (c == '"' && cell.Length == 0) quoted = true;
                else if (c == by) endCell();
                else if (c == '\n' || c == '\r') { if (c == '\r' && i + 1 < content.Length && content[i + 1] == '\n') i++; endRow(); }
                else cell.Append(c);
            }
            endRow();
            return rows;
        }

        // ---- For the build -----------------------------------------------------------------------------------------------

        /// <summary>`--read-snippets in.ext out.json`: what this app reads in a file, to set beside what the website reads.</summary>
        public static int Tell(string file, string to)
        {
            var h = file == "this-pc" ? null : Read(file);
            var hauls = h != null ? new List<Haul> { h } : Look();
            File.WriteAllText(to, Json.Write(hauls.Select(x => new Dictionary<string, object> { ["app"] = x.App, ["problem"] = x.Problem, ["leftOut"] = x.LeftOut, ["rows"] = x.Snippets.Select(s => new Dictionary<string, object> { ["keyword"] = s.Keyword, ["name"] = s.Name, ["text"] = s.Text }).ToArray() }).ToArray()));
            return 0;
        }
    }

    /// <summary>YAML as plain lists, dictionaries and strings, read by YamlDotNet (MIT), which travels inside this one file.</summary>
    internal static class Yaml
    {
        static Yaml() => AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            if (new AssemblyName(e.Name).Name != "YamlDotNet") return null;
            using (var from = typeof(Yaml).Assembly.GetManifestResourceStream("YamlDotNet.dll")) { var bytes = new byte[from.Length]; int at = 0, n; while (at < bytes.Length && (n = from.Read(bytes, at, bytes.Length - at)) > 0) at += n; return Assembly.Load(bytes); }
        };

        public static object Read(string content) => Reader.Read(content);

        /// <summary>Apart, so its types are looked for only once the lines above stand.</summary>
        private static class Reader
        {
            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
            public static object Read(string content)
            {
                var stream = new YamlDotNet.RepresentationModel.YamlStream();
                stream.Load(new StringReader(content));
                return stream.Documents.Count == 0 ? null : Plain(stream.Documents[0].RootNode, 0);
            }

            private static object Plain(YamlDotNet.RepresentationModel.YamlNode node, int depth)
            {
                if (depth > 40) throw new InvalidDataException();
                if (node is YamlDotNet.RepresentationModel.YamlSequenceNode list) return list.Children.Select(c => Plain(c, depth + 1)).ToList();
                if (node is YamlDotNet.RepresentationModel.YamlMappingNode map)
                {
                    var d = new Dictionary<string, object>();
                    foreach (var pair in map.Children) if (pair.Key is YamlDotNet.RepresentationModel.YamlScalarNode key && key.Value != null) d[key.Value] = Plain(pair.Value, depth + 1);
                    return d;
                }
                return (node as YamlDotNet.RepresentationModel.YamlScalarNode)?.Value;
            }
        }
    }
}
