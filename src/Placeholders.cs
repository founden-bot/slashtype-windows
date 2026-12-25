using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Slashtype
{
    /// <summary>
    /// {clipboard} {cursor} {date} {time} {datetime} {day} {uuid}, with Raycast's attributes or Alfred's suffixes: the
    /// same list and rules as the Mac app (Placeholders.swift). Anything else between braces types as written.
    /// Parts in square brackets stay in the text, for the person to fill in (Blanks.cs).
    /// </summary>
    internal static class Placeholders
    {
        internal struct Filled
        {
            public string Text;
            /// <summary>How many times the left arrow goes back to {cursor}, and how many characters stand after it.</summary>
            public int CursorBack, After;
            /// <summary>The blanks the snippet itself was written with, never brackets that came out of the clipboard.</summary>
            public List<Span> Blanks;
        }

        private const string Mark = "\u0001cursor\u0001";
        private static readonly Regex Token = new Regex(
            @"(?<!\{)\{(clipboard|cursor|datetime|date|time|day|uuid)((?:\s+[+-]\d+[mhdwMy])*)(?::([^{}\n]+))?((?:\s+[a-z]+=(?:""[^""\n]*""|[^\s""{}]+))*)\s*\}(?!\})",
            RegexOptions.CultureInvariant);
        private static readonly Regex Attribute = new Regex(@"([a-z]+)=(?:""([^""\n]*)""|([^\s""{}]+))", RegexOptions.CultureInvariant);
        private static readonly Regex Offset = new Regex(@"([+-])(\d+)([mhdwMy])", RegexOptions.CultureInvariant);

        public static bool NeedsClipboard(string text) => text.IndexOf("{clipboard}", StringComparison.Ordinal) >= 0;

        public static Filled Fill(string text, DateTime now, string clipboard, CultureInfo culture)
        {
            var written = Slashtype.Blanks.In(text);
            if (text.IndexOf('{') < 0) return new Filled { Text = text, Blanks = written };
            var filled = new StringBuilder(); var blanks = new List<Span>(); int from = 0, cursor = -1;
            void Take(int to)
            {
                foreach (var b in written) if (b.At >= from && b.End <= to) blanks.Add(new Span { At = filled.Length + b.At - from, Length = b.Length });
                filled.Append(text, from, to - from);
            }
            foreach (Match m in Token.Matches(text))
            {
                var value = Value(m, now, clipboard ?? "", culture);
                if (value == null) continue;
                Take(m.Index);
                if (value == Mark) { if (cursor < 0) cursor = filled.Length; } else filled.Append(value);
                from = m.Index + m.Length;
            }
            Take(text.Length);
            var whole = filled.ToString();
            var after = cursor < 0 ? "" : whole.Substring(cursor);
            return new Filled { Text = whole, CursorBack = Elements(after), After = after.Length, Blanks = blanks };
        }

        /// <summary>How many times the left arrow is pressed to go back over a text (a line break is one).</summary>
        public static int Elements(string text) => new StringInfo(text.Replace("\r\n", "\n")).LengthInTextElements;

        private static string Value(Match m, DateTime now, string clipboard, CultureInfo culture)
        {
            string name = m.Groups[1].Value, offsets = m.Groups[2].Value;
            string style = m.Groups[3].Success ? m.Groups[3].Value.Trim() : null;
            var attributes = new Dictionary<string, string>();
            foreach (Match a in Attribute.Matches(m.Groups[4].Value)) attributes[a.Groups[1].Value] = a.Groups[2].Success ? a.Groups[2].Value : a.Groups[3].Value;
            bool isDate = name == "date" || name == "time" || name == "datetime" || name == "day";
            if (!isDate && (offsets.Length > 0 || style != null || attributes.Count > 0)) return null;
            foreach (var key in attributes.Keys) if (key != "format" && key != "offset") return null;
            if (style != null && attributes.ContainsKey("format")) return null;
            if (name == "clipboard") return clipboard;
            if (name == "cursor") return Mark;
            if (name == "uuid") return Guid.NewGuid().ToString().ToUpperInvariant();

            DateTime when;
            try { when = Shift(now, offsets + " " + (attributes.TryGetValue("offset", out var o) ? o : "")); }
            catch (ArgumentOutOfRangeException) { return null; }
            bool named = style == "short" || style == "medium" || style == "long" || style == "full";
            var pattern = attributes.TryGetValue("format", out var f) ? f : style != null && !named ? style : null;
            if (!string.IsNullOrEmpty(pattern)) return Pattern(when, pattern, culture);
            if (name == "day") return when.ToString("dddd", culture);
            var date = when.ToString(DatePattern(named ? style : "medium", culture), culture);
            var time = when.ToString(named && style != "short" ? culture.DateTimeFormat.LongTimePattern : culture.DateTimeFormat.ShortTimePattern, culture);
            return name == "date" ? date : name == "time" ? time : date + ", " + time;
        }

        /// <summary>The culture's own long date, without the weekday, and with a short month for "medium".</summary>
        private static string DatePattern(string style, CultureInfo culture)
        {
            var format = culture.DateTimeFormat;
            if (style == "short") return format.ShortDatePattern;
            if (style == "full") return format.LongDatePattern;
            var pattern = Regex.Replace(format.LongDatePattern, @"\s*,?\s*dddd\s*,?\s*", m => m.Index == 0 || m.Index + m.Length == format.LongDatePattern.Length ? "" : " ").Trim();
            if (style == "medium" && pattern.Contains("MMMM")) pattern = pattern.Replace("MMMM", "MMM");
            return pattern.Length > 1 ? pattern : format.ShortDatePattern;
        }

        private static readonly Regex Letters = new Regex(@"'([^']*)'|yyyy|yy|y|MMMM|MMM|MM|M|LLLL|LLL|dd|d|EEEE|EEE|EE|E|HH|H|hh|h|mm|m|ss|s|a", RegexOptions.CultureInvariant);

        /// <summary>A Unicode date pattern, the kind macOS and Raycast use, so an imported snippet types the same here.</summary>
        internal static string Pattern(DateTime when, string pattern, CultureInfo culture)
        {
            return Letters.Replace(pattern, m =>
            {
                if (m.Groups[1].Success) return m.Groups[1].Value.Length == 0 ? "'" : m.Groups[1].Value;
                switch (m.Value)
                {
                    case "yyyy": case "y": return when.ToString("yyyy", culture);
                    case "yy": return when.ToString("yy", culture);
                    case "MMMM": case "LLLL": return when.ToString("MMMM", culture);
                    case "MMM": case "LLL": return when.ToString("MMM", culture);
                    case "MM": return when.ToString("MM", culture);
                    case "M": return when.Month.ToString(CultureInfo.InvariantCulture);
                    case "dd": return when.ToString("dd", culture);
                    case "d": return when.Day.ToString(CultureInfo.InvariantCulture);
                    case "EEEE": return when.ToString("dddd", culture);
                    case "EEE": case "EE": case "E": return when.ToString("ddd", culture);
                    case "HH": return when.ToString("HH", culture);
                    case "H": return when.Hour.ToString(CultureInfo.InvariantCulture);
                    case "hh": return when.ToString("hh", culture);
                    case "h": return (when.Hour % 12 == 0 ? 12 : when.Hour % 12).ToString(CultureInfo.InvariantCulture);
                    case "mm": return when.ToString("mm", culture);
                    case "m": return when.Minute.ToString(CultureInfo.InvariantCulture);
                    case "ss": return when.ToString("ss", culture);
                    case "s": return when.Second.ToString(CultureInfo.InvariantCulture);
                    default:
                        var half = when.ToString("tt", culture);
                        return half.Length > 0 ? half : when.Hour < 12 ? "AM" : "PM";
                }
            });
        }

        private static DateTime Shift(DateTime date, string terms)
        {
            foreach (Match t in Offset.Matches(terms))
            {
                if (!int.TryParse(t.Groups[2].Value, out int amount)) throw new ArgumentOutOfRangeException();
                if (t.Groups[1].Value == "-") amount = -amount;
                switch (t.Groups[3].Value)
                {
                    case "m": date = date.AddMinutes(amount); break;
                    case "h": date = date.AddHours(amount); break;
                    case "d": date = date.AddDays(amount); break;
                    case "w": date = date.AddDays(7.0 * amount); break;
                    case "M": date = date.AddMonths(amount); break;
                    default: date = date.AddYears(amount); break;
                }
            }
            return date;
        }
    }
}
