using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Slashtype
{
    /// <summary>
    /// Quick Parts and AutoText, out of the file Outlook or Word keeps them in: NormalEmail.dotm for classic Outlook,
    /// Normal.dotm or Building Blocks.dotx for Word. Neither can export them. Such a file is a zip, and its saved parts are
    /// in word/glossary/document.xml, one w:docPart each with its name, its gallery and its body (ECMA-376 Part 1, 17.12).
    /// These are the rules of the website's import-word.ts, stated again here as Import.cs does: change the two together,
    /// then let the website's code write tests/import/expected.json again.
    /// </summary>
    internal static class WordParts
    {
        /// <summary>Such a file also holds pictures, a logo for one, so it may be larger than a list of snippets.</summary>
        public const int LargestFile = 25_000_000;
        private const int LargestPart = 30_000_000;

        private static readonly Regex Name = new Regex(@"\.(dotm|dotx|docx|docm)$", RegexOptions.IgnoreCase);
        private static readonly Regex SavedByPeople = new Regex(@"^(?:docParts|autoTxt|any|default|custQuickParts|custAutoTxt|custom[1-5])$");
        private static readonly Regex Token = new Regex("<(?:[^>\"']|\"[^\"]*\"|'[^']*')*>|[^<]+");

        /// <summary>What Outlook and Word turn typed signs into, as characters of the Wingdings font: :) and --> above all.</summary>
        private static readonly Dictionary<string, string> Wingdings = new Dictionary<string, string>
        {
            ["F04A"] = "🙂", ["F04B"] = "😐", ["F04C"] = "🙁", ["F0E0"] = "→", ["F0DF"] = "←", ["F0F3"] = "↔", ["F0E8"] = "➔", ["F0F0"] = "⇨", ["F0D8"] = "➢",
            ["F0FC"] = "✓", ["F0FB"] = "✗", ["F0FE"] = "☑", ["F06F"] = "☐", ["F0A8"] = "☐", ["F0A7"] = "▪", ["F06C"] = "●", ["F0B7"] = "•",
        };

        public static bool Is(string fileName) => Name.IsMatch(fileName);

        /// <summary>The parts someone saved, or null where the file is not one of Word's.</summary>
        public static Haul Read(byte[] file, string app)
        {
            string parts, links, lists;
            try
            {
                using (var zip = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read))
                {
                    parts = Inside(zip, "word/glossary/document.xml"); links = Inside(zip, "word/glossary/_rels/document.xml.rels"); lists = Inside(zip, "word/glossary/numbering.xml");
                }
            }
            catch (InvalidDataException) { return null; }
            var targets = new Dictionary<string, string>();
            foreach (Match m in Regex.Matches(links, @"<Relationship\b[^>]*>")) targets[Attribute(m.Value, "Id")] = Attribute(m.Value, "Target");
            var kinds = Lists(lists);
            var h = new Haul { App = app }; var taken = new HashSet<string>();
            foreach (var part in parts.Split(new[] { "<w:docPart>" }, StringSplitOptions.None).Skip(1))
            {
                int end = part.IndexOf("</w:docPartPr>", StringComparison.Ordinal), from = part.IndexOf("<w:docPartBody>", StringComparison.Ordinal);
                var about = end < 0 ? part : part.Substring(0, end);
                var gallery = Regex.Match(about, "<w:gallery\\b[^>]*w:val=\"([^\"]*)\"");
                if (gallery.Success && !SavedByPeople.IsMatch(gallery.Groups[1].Value)) continue;
                var name = Attribute(Regex.Match(about, "<w:name\\b(?:[^>\"']|\"[^\"]*\"|'[^']*')*>").Value, "w:val").Trim();
                var text = Text(from < 0 ? part : part.Substring(from + 1), targets, kinds, out var picture);
                if (text.Length == 0 && !picture) continue;
                var keyword = Keyword(name, taken);
                // A part with a sign for a name is the :) of Word's own AutoCorrect.
                if (keyword.Length == 0 && Regex.IsMatch(about, "\\sw:decorated=\"(?:1|true)\"")) continue;
                if (keyword.Length == 0) keyword = Keyword(text.Length > 32 ? text.Substring(0, 32) : text, taken);
                if (keyword.Length == 0) keyword = Keyword("text", taken);
                if (text.Length == 0) h.LeftOut++; else h.Add(keyword, name, text);
            }
            return h;
        }

        private static string Inside(ZipArchive zip, string name)
        {
            var entry = zip.GetEntry(name);
            if (entry == null || entry.Length > LargestPart) return "";
            using (var reader = new StreamReader(entry.Open(), Encoding.UTF8)) return reader.ReadToEnd();
        }

        /// <summary>Word finds a part by its name and F3, so its name becomes its keyword: "Payment reminder" is /payment-reminder.</summary>
        private static string Keyword(string name, HashSet<string> taken)
        {
            var slug = Regex.Replace(name.Normalize(NormalizationForm.FormC).ToLowerInvariant(), @"[^\p{L}\p{M}\p{N}]+", "-").Trim('-');
            if (slug.Length > 40) slug = slug.Substring(0, 40).TrimEnd('-');
            if (slug.Length == 0) return "";
            var keyword = "/" + slug;
            for (int i = 2; !taken.Add(keyword); i++) keyword = "/" + slug + "-" + i;
            return keyword;
        }

        private static string Plain(string raw) => Regex.Replace(raw, "&(?:#x([0-9a-f]{1,6})|#([0-9]{1,7})|(amp|lt|gt|quot|apos));", m =>
        {
            if (m.Groups[3].Success) switch (m.Groups[3].Value.ToLowerInvariant()) { case "amp": return "&"; case "lt": return "<"; case "gt": return ">"; case "quot": return "\""; default: return "'"; }
            int code = m.Groups[1].Success ? Convert.ToInt32(m.Groups[1].Value, 16) : int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            return code > 0 && code <= 0x10FFFF && (code < 0xD800 || code > 0xDFFF) ? char.ConvertFromUtf32(code) : m.Value;
        }, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static string Attribute(string tag, string name)
        {
            var m = Regex.Match(tag, "\\s" + name + "\\s*=\\s*(?:\"([^\"]*)\"|'([^']*)')");
            return !m.Success ? "" : Plain(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
        }

        /// <summary>The kind of list each numbering is, per level: a dash for a bullet, a count for the rest.</summary>
        private static Dictionary<string, string> Lists(string xml)
        {
            var kinds = new Dictionary<string, string>(); var all = new Dictionary<string, string>();
            foreach (Match m in Regex.Matches(xml, @"<w:abstractNum\b([^>]*)>([\s\S]*?)</w:abstractNum>")) all[Attribute(m.Groups[1].Value, "w:abstractNumId")] = m.Groups[2].Value;
            foreach (Match m in Regex.Matches(xml, @"<w:num\b([^>]*)>([\s\S]*?)</w:num>"))
            {
                if (!all.TryGetValue(Regex.Match(m.Groups[2].Value, "<w:abstractNumId\\b[^>]*w:val=\"([^\"]*)\"").Groups[1].Value, out var levels)) continue;
                foreach (Match l in Regex.Matches(levels, @"<w:lvl\b([^>]*)>([\s\S]*?)</w:lvl>"))
                {
                    var kind = Regex.Match(l.Groups[2].Value, "<w:numFmt\\b[^>]*w:val=\"([^\"]*)\"");
                    kinds[Attribute(m.Groups[1].Value, "w:numId") + "/" + Attribute(l.Groups[1].Value, "w:ilvl")] = kind.Success ? kind.Groups[1].Value : "bullet";
                }
            }
            return kinds;
        }

        private static string Numbered(string kind, int count) =>
            kind == "bullet" || kind == "none" ? "- " : kind == "lowerLetter" ? (char)('a' + (count - 1) % 26) + ". " : kind == "upperLetter" ? (char)('A' + (count - 1) % 26) + ". " : count + ". ";

        /// <summary>Word's date picture (dd.MM.yyyy, dddd, h:mm am/pm) in the pattern a {date format} takes.</summary>
        private static string DatePattern(string picture) => string.Concat(Regex.Split(picture, "('[^']*')").Select(p => p.StartsWith("'") ? p
            : Regex.Replace(Regex.Replace(Regex.Replace(p, "d{4,}", "EEEE", RegexOptions.IgnoreCase), "ddd", "EEE", RegexOptions.IgnoreCase).Replace('D', 'd').Replace('Y', 'y'), "am/pm", "a", RegexOptions.IgnoreCase)));

        /// <summary>What a field puts in: the date or time of the moment, a question as a blank, a link's address, or the result it last showed.</summary>
        private static string FieldText(string code, string shown)
        {
            var m = Regex.Match(code.Trim(), @"^(\w+)\s*([\s\S]*)\z"); string kind = m.Groups[1].Value.ToUpperInvariant(), rest = m.Groups[2].Value;
            var first = Regex.Match(rest, "^\"([^\"]*)\"|^([^\\s\\\\]+)");
            var asked = Regex.Replace(first.Groups[1].Success ? first.Groups[1].Value : first.Groups[2].Value, @"[\[\]\n]", "").Trim();
            switch (kind)
            {
                case "DATE":
                case "TIME":
                    var picture = Regex.Match(rest, "\\\\@\\s*(?:\"([^\"]*)\"|(\\S+))");
                    var pattern = picture.Success ? DatePattern(picture.Groups[1].Success ? picture.Groups[1].Value : picture.Groups[2].Value).Replace("\"", "") : "";
                    return pattern.Length > 0 ? "{date format=\"" + pattern + "\"}" : kind == "DATE" ? "{date}" : "{time}";
                case "MERGEFIELD": return asked.Length > 0 ? "[" + asked + "]" : shown;
                case "FILLIN": return "[" + (asked.Length > 0 ? asked : shown.Trim().Length > 0 ? shown.Trim() : "text") + "]";
                case "HYPERLINK": return Linked(shown, asked);
                default: return shown;
            }
        }

        private static string Linked(string label, string target)
        {
            var address = Regex.Replace(target, "^mailto:", "", RegexOptions.IgnoreCase);
            Func<string, string> bare = v => Regex.Replace(v.Trim(), @"^https?://|/\z", "");
            if (address.Length == 0 || !Regex.IsMatch(target, "^(?:https?:|mailto:|tel:|file:)", RegexOptions.IgnoreCase)) return label;
            return label.Trim().Length == 0 ? address : bare(label) == bare(address) ? label.Trim() : label + " (" + address + ")";
        }

        private sealed class Field { public string Code = ""; public bool Shown; }
        private sealed class Form { public bool Asks; public string Label = ""; }

        /// <summary>One saved part's body as text, read tag by tag.</summary>
        private static string Text(string body, Dictionary<string, string> links, Dictionary<string, string> lists, out bool picture)
        {
            var o = new StringBuilder(); bool drawn = false, inText = false, inCode = false, lineStart = true;
            string skip = null, list = "", level = "0"; // skip: the closing tag of a part of the file that says something twice
            var kept = new Stack<StringBuilder>(); // the text before a cell, link or field that is still open
            var rows = new Stack<List<string>>(); var targets = new Stack<string>(); var fields = new Stack<Field>(); var forms = new Stack<Form>(); var counts = new Dictionary<string, int>();
            void Open() { kept.Push(o); o = new StringBuilder(); }
            string Close() { var inner = o.ToString(); o = kept.Count > 0 ? kept.Pop() : new StringBuilder(); return inner; }
            // A list's line starts with its dash or number, once something stands on it.
            void Begin()
            {
                if (lineStart && list.Length > 0)
                {
                    var key = list + "/" + level; int.TryParse(level, out var deep);
                    counts[key] = counts.TryGetValue(key, out var so) ? so + 1 : 1;
                    foreach (var other in counts.Keys.Where(k => k.StartsWith(list + "/", StringComparison.Ordinal) && int.TryParse(k.Substring(list.Length + 1), out var l) && l > deep).ToList()) counts.Remove(other);
                    o.Append(' ', 2 * Math.Max(0, Math.Min(deep, 8))).Append(Numbered(lists.TryGetValue(key, out var kind) ? kind : "bullet", counts[key]));
                    list = "";
                }
                lineStart = false;
            }
            void Say(string value) { if (value.Length == 0) return; Begin(); o.Append(value); }

            foreach (Match match in Token.Matches(body))
            {
                var token = match.Value;
                if (skip != null) { if (token == skip) skip = null; continue; }
                if (token[0] != '<')
                {
                    if (inText) Say(Plain(token)); else if (inCode && fields.Count > 0) fields.Peek().Code += Plain(token);
                    continue;
                }
                bool empty = token.EndsWith("/>", StringComparison.Ordinal), closing = token.Length > 1 && token[1] == '/';
                switch (Regex.Match(token, @"^</?([\w:]+)").Groups[1].Value)
                {
                    case "mc:Fallback": if (!closing && !empty) skip = "</mc:Fallback>"; break;
                    case "w:t": inText = !closing && !empty; break;
                    case "w:instrText": inCode = !closing && !empty; break;
                    case "w:tab": if (token.IndexOf("w:pos=", StringComparison.Ordinal) < 0) Say("\t"); break; // w:pos: where a ruler's tab stands, not a tab
                    case "w:cr": Say("\n"); break;
                    case "w:br": if (!Regex.IsMatch(token, "w:type=\"(?:page|column)\"")) Say("\n"); break;
                    case "w:noBreakHyphen": Say("\u2011"); break;
                    case "w:sym": Say(Wingdings.TryGetValue(Attribute(token, "w:char").ToUpperInvariant(), out var sign) ? sign : ""); break;
                    case "w:drawing": case "w:pict": case "w:object": drawn = true; break;
                    case "w:numId": if (Attribute(token, "w:val") != "0") list = Attribute(token, "w:val"); break;
                    case "w:ilvl": level = Attribute(token, "w:val"); if (level.Length == 0) level = "0"; break;
                    case "w:p":
                        if (!closing) { lineStart = true; list = ""; level = "0"; }
                        if (closing || empty) { o.Append('\n'); lineStart = true; list = ""; }
                        break;
                    case "w:tr": if (!empty) { if (closing) o.Append(string.Join("\t", rows.Count > 0 ? rows.Pop() : new List<string>())).Append('\n'); else rows.Push(new List<string>()); } break;
                    case "w:tc": if (!empty) { if (closing) { var cell = Close().Trim(); if (rows.Count > 0) rows.Peek().Add(cell); } else Open(); } break;
                    case "w:hyperlink":
                        if (empty) break;
                        if (closing) { var label = Close(); o.Append(Linked(label, targets.Count > 0 ? targets.Pop() : "")); }
                        else { Begin(); targets.Push(links.TryGetValue(Attribute(token, "r:id"), out var to) ? to : ""); Open(); }
                        break;
                    case "w:fldSimple":
                        if (empty) break;
                        if (closing) { var shown = Close(); o.Append(FieldText(fields.Count > 0 ? fields.Pop().Code : "", shown)); }
                        else { Begin(); fields.Push(new Field { Code = Attribute(token, "w:instr"), Shown = true }); Open(); }
                        break;
                    case "w:fldChar":
                        var step = Attribute(token, "w:fldCharType");
                        if (step == "begin") { Begin(); fields.Push(new Field()); Open(); }
                        else if (step == "separate" && fields.Count > 0) { fields.Peek().Shown = true; o.Clear(); }
                        else if (step == "end" && fields.Count > 0) { var shown = Close(); var field = fields.Pop(); o.Append(FieldText(field.Code, field.Shown ? shown : "")); }
                        break;
                    case "w:sdt": if (closing) { if (forms.Count > 0) forms.Pop(); } else if (!empty) forms.Push(new Form()); break;
                    case "w:alias": if (forms.Count > 0) forms.Peek().Label = Attribute(token, "w:val"); break;
                    case "w:showingPlcHdr": if (forms.Count > 0 && !Regex.IsMatch(token, "w:val=\"(?:0|false)\"")) forms.Peek().Asks = true; break;
                    case "w:sdtContent":
                        if (empty || forms.Count == 0 || !forms.Peek().Asks) break;
                        if (!closing) { Open(); break; }
                        var inner = Close(); var form = forms.Peek();
                        var asked = Regex.Replace(form.Label.Length > 0 ? form.Label : inner, @"[\[\]\n]", " ").Trim();
                        o.Append('[').Append(asked.Length > 0 ? asked : "text").Append(']').Append(inner.EndsWith("\n", StringComparison.Ordinal) ? "\n" : "");
                        break;
                }
            }
            while (kept.Count > 0) { var inner = o.ToString(); o = kept.Pop(); o.Append(inner); }
            picture = drawn;
            return Regex.Replace(o.ToString().Replace('\u00a0', ' '), "[ \t]+\n", "\n").TrimStart('\n').TrimEnd();
        }
    }
}
