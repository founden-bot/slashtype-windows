using System;
using System.Collections.Generic;
using System.Linq;

namespace Slashtype
{
    /// <summary>
    /// When a typed keyword expands: the same rules as the Mac app's Matcher.swift and the website's editor, pure and
    /// tested (tests/Rules.cs). A keyword expands on its last character at the start of a word, never inside a word or a
    /// path; one that starts a longer keyword waits for the next space, Enter or punctuation. A keyword that is a plain
    /// word ("pt", "omw") always waits that way, so it never cuts into a longer word ("ptosis"), and it may be typed with
    /// a capital: "Pt" types its text with a capital. "PT" is left alone.
    /// </summary>
    internal sealed class Matcher
    {
        internal struct Match
        {
            public string Keyword;
            /// <summary>The keyword as it was typed ("Pt" for pt).</summary>
            public string Typed;
            /// <summary>Characters the app already has (the last one typed never reached it).</summary>
            public int Erase;
            /// <summary>Type the key that ended the keyword again, after the text.</summary>
            public bool Replay;
            /// <summary>A plain word typed with a capital: its text starts with one.</summary>
            public bool Capital => Typed != null && Typed != Keyword;
            public bool Expands => Keyword != null;
        }

        private const int Capacity = 96;
        private HashSet<string> keywords = new HashSet<string>(StringComparer.Ordinal);
        private HashSet<string> prefixes = new HashSet<string>(StringComparer.Ordinal);
        private Dictionary<string, string> capitals = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly List<char> buffer = new List<char>();
        private bool startIsBoundary = true;
        private int token = -1;

        public void SetKeywords(IEnumerable<string> list)
        {
            keywords = new HashSet<string>(list.Where(k => !string.IsNullOrEmpty(k) && !k.Any(char.IsWhiteSpace)), StringComparer.Ordinal);
            capitals = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var keyword in keywords)
            {
                var capital = WithCapital(keyword);
                if (capital != null && !keywords.Contains(capital)) capitals[capital] = keyword;
            }
            var all = new HashSet<string>(StringComparer.Ordinal);
            foreach (var keyword in keywords.Concat(capitals.Keys))
            {
                for (int i = 1; i < keyword.Length; i++) all.Add(keyword.Substring(0, i));
                if (IsPlainWord(keyword)) all.Add(keyword); // it waits for the end of the word
            }
            prefixes = all;
            Reset();
        }

        /// <summary>A keyword that begins and ends as ordinary words do ("pt", "24h"), in a language with spaces between words.</summary>
        internal static bool IsPlainWord(string keyword) =>
            keyword.Length > 0 && char.IsLetterOrDigit(keyword[0]) && char.IsLetterOrDigit(keyword[keyword.Length - 1])
            && !Spaceless(keyword[0]) && !Spaceless(keyword[keyword.Length - 1]);

        /// <summary>Thai, Japanese and Chinese put no space between words.</summary>
        private static bool Spaceless(char c) => (c >= 0x0E00 && c <= 0x0E7F) || (c >= 0x3040 && c <= 0x30FF)
            || (c >= 0x3400 && c <= 0x4DBF) || (c >= 0x4E00 && c <= 0x9FFF) || (c >= 0xF900 && c <= 0xFAFF);

        /// <summary>"pt" as it starts a sentence ("Pt"); null for a keyword that is no plain word or has capitals of its own.</summary>
        internal static string WithCapital(string keyword)
        {
            if (!IsPlainWord(keyword) || keyword != keyword.ToLowerInvariant()) return null;
            var capital = Capitalized(keyword);
            return capital == keyword ? null : capital;
        }

        /// <summary>The text with its first letter as a capital.</summary>
        internal static string Capitalized(string text) =>
            text.Length > 0 && char.IsLower(text[0]) ? char.ToUpperInvariant(text[0]) + text.Substring(1) : text;

        private bool Known(string spelled) => keywords.Contains(spelled) || capitals.ContainsKey(spelled);
        private Match Found(string spelled, int erase, bool replay) =>
            new Match { Keyword = capitals.TryGetValue(spelled, out var own) ? own : spelled, Typed = spelled, Erase = erase, Replay = replay };

        public void Reset() { buffer.Clear(); startIsBoundary = true; token = -1; }

        public void Backspace()
        {
            if (buffer.Count == 0) return;
            buffer.RemoveAt(buffer.Count - 1);
            token = -1;
            for (int start = Math.Max(0, buffer.Count - 64); start < buffer.Count; start++)
            {
                if (!(start > 0 ? StartsAfter(buffer[start - 1]) : startIsBoundary)) continue;
                var spelled = Text(start, buffer.Count);
                if (prefixes.Contains(spelled) || Known(spelled)) { token = start; break; }
            }
        }

        public void Expanded(char? last)
        {
            buffer.Clear();
            token = -1;
            startIsBoundary = last == null || StartsAfter(last.Value);
        }

        public Match Typed(char c)
        {
            buffer.Add(c);
            if (buffer.Count > Capacity)
            {
                int drop = buffer.Count - Capacity;
                buffer.RemoveRange(0, drop);
                startIsBoundary = false;
                if (token >= 0) token = token - drop >= 0 ? token - drop : -1;
            }
            int end = buffer.Count - 1;
            if (token >= 0)
            {
                var spelled = Text(token, buffer.Count);
                bool isKeyword = Known(spelled), isPrefix = prefixes.Contains(spelled);
                if (isKeyword && !isPrefix) { token = -1; return Found(spelled, spelled.Length - 1, false); }
                if (isPrefix) return default;
                var before = Text(token, end);
                token = -1;
                if (Known(before) && Ends(c)) return Found(before, before.Length, true);
            }
            if (!(end > 0 ? StartsAfter(buffer[end - 1]) : startIsBoundary)) return default;
            var single = c.ToString();
            if (keywords.Contains(single) && !prefixes.Contains(single)) return Found(single, 0, false);
            if (prefixes.Contains(single) || keywords.Contains(single)) token = end;
            return default;
        }

        private string Text(int from, int to) => new string(buffer.GetRange(from, to - from).ToArray());

        private const string Joiners = "/\\.:_-~@$%#&=+";
        internal static bool StartsAfter(char previous) =>
            char.IsWhiteSpace(previous) || (!char.IsLetterOrDigit(previous) && Joiners.IndexOf(previous) < 0);
        internal static bool Ends(char c) => char.IsWhiteSpace(c) || (!char.IsLetterOrDigit(c) && "_-/".IndexOf(c) < 0);
    }
}
