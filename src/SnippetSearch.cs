using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Slashtype
{
    /// <summary>Finds a snippet by a few letters: the same ranking as the Mac app's Quick Search.</summary>
    internal static class SnippetSearch
    {
        public static List<Snippet> Find(string query, IEnumerable<Snippet> snippets)
        {
            var words = Fold(query ?? "").Split(new[] { ' ', '\t', '\n', '\u3000' }, StringSplitOptions.RemoveEmptyEntries);
            var found = new List<KeyValuePair<int, Snippet>>();
            foreach (var s in snippets)
            {
                string keyword = Fold(s.Keyword), name = Fold(s.Name), text = Fold(s.Text);
                var bare = new string(keyword.SkipWhile(c => !char.IsLetterOrDigit(c)).ToArray());
                var starts = NameWords(name);
                int total = 0; bool all = true;
                foreach (var w in words)
                {
                    if (keyword == w || bare == w) continue;
                    if (keyword.StartsWith(w, StringComparison.Ordinal) || bare.StartsWith(w, StringComparison.Ordinal)) total += 1;
                    else if (starts.Any(n => n.StartsWith(w, StringComparison.Ordinal))) total += 2;
                    else if (keyword.Contains(w)) total += 3;
                    else if (name.Contains(w)) total += 4;
                    else if (text.Contains(w)) total += 5;
                    else { all = false; break; }
                }
                if (all) found.Add(new KeyValuePair<int, Snippet>(total, s));
            }
            return found.OrderBy(f => f.Key).ThenByDescending(f => f.Value.Uses).ThenBy(f => f.Value.Keyword, StringComparer.Ordinal).Select(f => f.Value).ToList();
        }

        private static List<string> NameWords(string name)
        {
            var words = new List<string>(); var word = new StringBuilder();
            foreach (var c in name + " ")
                if (char.IsLetterOrDigit(c)) word.Append(c);
                else if (word.Length > 0) { words.Add(word.ToString()); word.Clear(); }
            return words;
        }

        /// <summary>Lower case without accents, so "cafe" finds "Café".</summary>
        private static string Fold(string text)
        {
            var folded = new StringBuilder();
            foreach (var c in (text ?? "").Normalize(NormalizationForm.FormD))
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) folded.Append(char.ToLowerInvariant(c));
            return folded.ToString();
        }

        public static string Preview(string text) =>
            string.Join(" ", (text.Length > 300 ? text.Substring(0, 300) : text).Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
    }
}
