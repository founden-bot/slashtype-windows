using System;
using System.Collections.Generic;
using System.Linq;

namespace Slashtype
{
    /// <summary>
    /// When a typed keyword expands: the same rules as the Mac app's Matcher.swift and the website's editor, pure and
    /// tested (tests/Rules.cs). A keyword expands on its last character at the start of a word, never inside a word or a
    /// path; one that starts a longer keyword waits for the next space, Enter or punctuation.
    /// </summary>
    internal sealed class Matcher
    {
        internal struct Match
        {
            public string Keyword;
            /// <summary>Characters the app already has (the last one typed never reached it).</summary>
            public int Erase;
            /// <summary>Type the key that ended the keyword again, after the text.</summary>
            public bool Replay;
            public bool Expands => Keyword != null;
        }

        private const int Capacity = 96;
        private HashSet<string> keywords = new HashSet<string>(StringComparer.Ordinal);
        private HashSet<string> prefixes = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<char> buffer = new List<char>();
        private bool startIsBoundary = true;
        private int token = -1;

        public void SetKeywords(IEnumerable<string> list)
        {
            keywords = new HashSet<string>(list.Where(k => !string.IsNullOrEmpty(k) && !k.Any(char.IsWhiteSpace)), StringComparer.Ordinal);
            var all = new HashSet<string>(StringComparer.Ordinal);
            foreach (var keyword in keywords)
                for (int i = 1; i < keyword.Length; i++) all.Add(keyword.Substring(0, i));
            prefixes = all;
            Reset();
        }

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
                if (prefixes.Contains(spelled) || keywords.Contains(spelled)) { token = start; break; }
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
                bool isKeyword = keywords.Contains(spelled), isPrefix = prefixes.Contains(spelled);
                if (isKeyword && !isPrefix) { token = -1; return new Match { Keyword = spelled, Erase = spelled.Length - 1 }; }
                if (isPrefix) return default;
                var before = Text(token, end);
                token = -1;
                if (keywords.Contains(before) && Ends(c)) return new Match { Keyword = before, Erase = before.Length, Replay = true };
            }
            if (!(end > 0 ? StartsAfter(buffer[end - 1]) : startIsBoundary)) return default;
            var single = c.ToString();
            if (keywords.Contains(single) && !prefixes.Contains(single)) return new Match { Keyword = single, Erase = 0 };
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
