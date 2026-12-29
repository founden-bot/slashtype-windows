using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using static Slashtype.Words;

namespace Slashtype
{
    /// <summary>
    /// The abbreviations someone added to the AutoCorrect list of Word, classic Outlook, Excel and PowerPoint (omw, On my way!).
    /// Office keeps one file per language, %appdata%\Microsoft\Office\MSO1033.acl for English, and can export none of them.
    /// Such a file: 04 0x 96 00, four bytes, the file's size, the number of entries, two bytes, then per entry a zero, the
    /// length and the characters (UTF-16) of what is typed and the same of what replaces it. These are the rules of the
    /// website's import-autocorrect.ts, stated again here as Import.cs does: change the two together, then let the website's
    /// code write tests/import/expected.json again.
    /// </summary>
    internal static class AutoCorrect
    {
        public const string App = "AutoCorrect";

        public static bool Is(byte[] b) => b.Length >= 30 && b[0] == 4 && b[2] == 0x96 && b[3] == 0 && BitConverter.ToUInt32(b, 8) == b.Length;

        /// <summary>The person's own abbreviations. Office fills the list with some 900 spelling corrections and symbols and
        /// does not say which entries are its own, so those are told apart by how close the two sides are, and stay behind.</summary>
        public static Haul Read(byte[] b)
        {
            var h = new Haul { App = App }; int at = 18;
            Func<string> next = () =>
            {
                int from = at + 4, long_ = 2 * BitConverter.ToUInt16(b, at + 2);
                var s = Encoding.Unicode.GetString(b, from, long_); at = from + long_; return s;
            };
            try
            {
                for (long left = Math.Min(BitConverter.ToUInt32(b, 12), b.Length); left > 0; left--)
                {
                    string typed = next(), text = next();
                    if (IsAbbreviation(typed, text)) h.Add(typed, "", text);
                }
            }
            // A list that ends too early was read while Office wrote it: nothing of it is taken, never half.
            catch (ArgumentException) { return new Haul { App = App, Problem = T("This file could not be opened.") }; }
            if (h.Snippets.Count == 0) h.Problem = T("No snippets in this file.");
            return h;
        }

        /// <summary>Whether this is a short form of a text, rather than a misspelling put right or a symbol.</summary>
        internal static bool IsAbbreviation(string typed, string text)
        {
            string shorter = Letters(typed), longer = Letters(text);
            if (typed.Any(char.IsWhiteSpace) || typed.StartsWith("\\", StringComparison.Ordinal) || longer.Length < 2) return false;
            if (string.Concat(shorter.OrderBy(c => c)) == string.Concat(longer.OrderBy(c => c))) return false;
            if (text.Length > 60 || text.IndexOfAny(new[] { '\r', '\n' }) >= 0) return true;
            // One word in place of another about as long is a spelling put right, however wrong it was: coxixar, cochichar.
            if (Regex.IsMatch(text.Trim(), "^[\\p{L}\\p{M}'\\u2019-]+$") && shorter.Length >= 5 && shorter.Length * 10 >= longer.Length * 7) return false;
            return Distance(shorter, longer) > (shorter.Length <= 3 ? 1 : shorter.Length <= 7 ? 2 : 3);
        }

        private static string Letters(string s)
        {
            try { s = s.Normalize(NormalizationForm.FormD); } catch (ArgumentException) { }
            return string.Concat(s.ToLowerInvariant().Where(c => char.IsLetter(c) || char.IsNumber(c)));
        }

        /// <summary>How many letters to change, add, drop or swap to get from one to the other.</summary>
        private static int Distance(string a, string b)
        {
            int[] before = null, last = Enumerable.Range(0, b.Length + 1).ToArray();
            for (int i = 1; i <= a.Length; i++)
            {
                var row = new int[b.Length + 1]; row[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    row[j] = Math.Min(Math.Min(row[j - 1] + 1, last[j] + 1), last[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                    if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) row[j] = Math.Min(row[j], before[j - 2] + 1);
                }
                before = last; last = row;
            }
            return last[b.Length];
        }
    }
}
