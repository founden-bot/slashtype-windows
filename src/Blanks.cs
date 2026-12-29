using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;

namespace Slashtype
{
    internal struct Span { public int At, Length; public int End => At + Length; }

    /// <summary>
    /// The parts of a snippet that change every time, written in square brackets: "Dear [name], see you on [day]." (from
    /// 1.3.0). Once the text is in, the first one is selected and the person types over it; Tab goes to the next, and after
    /// the last one to the end of the snippet or its {cursor}. The same rules as the Mac app (Placeholders.swift,
    /// BlankFields.swift) and the browser extension (rules.js): change them together.
    /// </summary>
    internal static class Blanks
    {
        private static readonly Regex Bracket = new Regex(
            @"\[(?=\p{L}|\d[^\[\]\n]* [^\[\]\n]*\p{L}|\d[^\[\]\n]*\p{L}[^\[\]\n]* )([^\[\]\n""`{}<>=\\|]{2,60})\](?![(\[]|: ?https?:)", RegexOptions.CultureInvariant);

        public static List<Span> In(string text)
        {
            var found = new List<Span>();
            if (text.IndexOf('[') < 0) return found;
            foreach (Match m in Bracket.Matches(text))
            {
                if (m.Index > 0 && Joins(text[m.Index - 1])) continue;
                string words = m.Groups[1].Value;
                // Brackets that are the whole snippet are a mark the person writes ("[inaudible]" in a transcript).
                if (m.Value == text.Trim()) break;
                bool opensLine = m.Index == 0 || text[m.Index - 1] == '\n';
                // "[sic]" and a label in capitals that opens a line ("[URGENT] ...") are part of the text.
                if (words == "sic" || (opensLine && words == words.ToUpperInvariant() && words != words.ToLowerInvariant())) continue;
                found.Add(new Span { At = m.Index, Length = m.Length });
            }
            return found;
        }

        /// <summary>A bracket right after this character is not a blank: part of a word ("client[s]"), a list index, a link,
        /// code. Scripts that put words together without a space may have one right after a letter.</summary>
        private static bool Joins(char c) =>
            char.IsNumber(c) || "_])!\\[$".IndexOf(c) >= 0 || (char.IsLetter(c) && (c < 0x0530 || (c >= 0x1E00 && c < 0x2000)));

        /// <summary>How many characters a text is to an app, which may count a line break as one or two, an emoji as one or
        /// several, and may have dropped the empty lines.</summary>
        internal static IEnumerable<int> Lengths(string text)
        {
            int breaks = 0, empty = 0, run = 0;
            foreach (var c in text) if (c == '\n') { breaks++; if (++run > 1) empty++; } else run = 0;
            int units = text.Length, signs = Placeholders.Elements(text);
            return new[] { units, signs, units + breaks, signs + breaks, units - empty, signs - empty }.Distinct();
        }
    }

    /// <summary>The blanks still to be filled in, each from the end of the one before it.</summary>
    internal sealed class BlankRun
    {
        internal struct Step
        {
            /// <summary>What stands between the text cursor and this place.</summary>
            public string Between;
            /// <summary>The blank itself, or for the last step the snippet's last words before the place the cursor goes to.</summary>
            public string Text;
            /// <summary>Whether <see cref="Text"/> is selected; the last step puts the cursor behind it instead.</summary>
            public bool Selects;
        }
        public readonly List<Step> Steps = new List<Step>();

        /// <summary>The steps after the first blank of <paramref name="text"/> is selected. The snippet's {cursor}, when it
        /// has one, stands <paramref name="after"/> characters before the end, and counts behind the last blank.</summary>
        public BlankRun(string text, List<Span> blanks, int after)
        {
            for (int i = 1; i < blanks.Count; i++)
                Steps.Add(new Step { Between = text.Substring(blanks[i - 1].End, blanks[i].At - blanks[i - 1].End), Text = text.Substring(blanks[i].At, blanks[i].Length), Selects = true });
            int from = blanks[blanks.Count - 1].End;
            if (text.Substring(from).Trim().Length == 0) return; // Tab after the last blank is the app's own
            int to = after > 0 && text.Length - after >= from ? text.Length - after : text.Length;
            var passed = text.Substring(from, to - from).TrimEnd('\n');
            // Its last words, on one line: where they stand tells whether the empty lines before them are there.
            int line = Math.Max(passed.LastIndexOf('\n') + 1, passed.Length - 40);
            if (line > 0 && line < passed.Length && char.IsLowSurrogate(passed[line])) line++;
            Steps.Add(new Step { Between = passed.Substring(0, line), Text = passed.Substring(line) });
        }

        /// <summary>Another snippet went into a blank, and the cursor stands before <paramref name="text"/>.</summary>
        public void Shift(string text)
        {
            if (Steps.Count == 0 || text.Length == 0) return;
            var first = Steps[0]; first.Between = text + first.Between; Steps[0] = first;
        }

        /// <summary>A snippet with blanks of its own went into a blank of this one: its blanks first, then these.</summary>
        public void Then(BlankRun around, string rest)
        {
            if (Steps.Count > 0 && !Steps[Steps.Count - 1].Selects) Steps.RemoveAt(Steps.Count - 1);
            around.Shift(rest);
            Steps.AddRange(around.Steps);
        }
    }

    /// <summary>
    /// The text field with the keyboard, asked through UI Automation, the way Windows lets one program move the cursor in
    /// another's text. Nothing is moved before the field says that the snippet's own blank stands exactly there: the
    /// characters at that one place are compared and forgotten, and what the person types is never asked for. An app that
    /// does not answer keeps the snippet as it went in, with the cursor at its end.
    /// </summary>
    internal static class TextField
    {
        /// <summary>Refused: the place was found, but the app did not go there.</summary>
        internal enum Answer { Done, NotThere, Silent, Refused }

        /// <summary>Asks a browser where its cursor stands and forgets the answer: it gets ready to answer when it is first
        /// asked. No text is read, and nobody waits for it.</summary>
        public static void Wake()
        {
            if (!open) Put(() => { Selection(Pattern()); return Answer.Done; }, Native.GetForegroundWindow());
        }

        /// <summary>Selects the snippet's first blank: <paramref name="blank"/> and then <paramref name="after"/> stand right
        /// before the cursor.</summary>
        public static Answer First(string blank, string after) => Ask(() =>
        {
            var field = Native.EditField(Native.GetForegroundWindow());
            if (field != IntPtr.Zero)
            {
                if (!NotepadField.Selection(field, out int from, out int to)) return Answer.Silent;
                if (from != to) return Answer.NotThere;
                foreach (int back in Blanks.Lengths(blank + after))
                    if (NotepadField.Read(field, to - back, blank.Length) == blank)
                        return NotepadField.Select(field, to - back, to - back + blank.Length) ? Answer.Done : Answer.NotThere;
                return Answer.NotThere;
            }
            var pattern = Pattern(); var at = Selection(pattern);
            if (at == null) return Answer.Silent;
            if (!IsCursor(at))
            {
                // Asked before, and there by now: a browser that was just started can take a second.
                at.GetText(blank.Length + 2, out string holds);
                return (holds ?? "").Trim('\r', '\n') == blank ? Answer.Done : Answer.NotThere;
            }
            foreach (int back in Blanks.Lengths(blank + after))
            {
                at.Clone(out var place);
                place.MoveEndpointByUnit(Start, 0, -back, out int moved);
                if (moved != -back) continue;
                place.MoveEndpointByRange(End, place, Start);
                if (Holds(place, blank)) return Select(pattern, place, at) ? Answer.Done : Answer.Refused;
            }
            return Answer.NotThere;
        });

        /// <summary>Goes on to the next blank, or past the last one, from where the cursor stands.</summary>
        public static Answer Next(BlankRun.Step step) => Ask(() =>
        {
            var field = Native.EditField(Native.GetForegroundWindow());
            if (field != IntPtr.Zero)
            {
                if (!NotepadField.Selection(field, out _, out int from)) return Answer.Silent;
                foreach (int gap in Blanks.Lengths(step.Between))
                {
                    int start = from + gap, end = start + step.Text.Length;
                    if (step.Text.Length > 0 && NotepadField.Read(field, start, step.Text.Length) != step.Text) continue;
                    return NotepadField.Select(field, step.Selects ? start : end, end) ? Answer.Done : Answer.NotThere;
                }
                return Answer.NotThere;
            }
            var pattern = Pattern(); var at = Selection(pattern);
            if (at == null) return Answer.Silent;
            foreach (int gap in Blanks.Lengths(step.Between))
            {
                at.Clone(out var place);
                place.MoveEndpointByRange(Start, place, End);
                if (gap > 0)
                {
                    place.MoveEndpointByUnit(End, 0, gap, out int moved);
                    if (moved != gap) continue;
                    place.MoveEndpointByRange(Start, place, End);
                }
                if (!Holds(place, step.Text))
                {
                    // A browser may stop at the end of the line before, whose break it does not count: over the next
                    // character and back is where that character begins.
                    place.MoveEndpointByUnit(End, 0, 1, out int over); place.MoveEndpointByUnit(End, 0, -1, out int back);
                    if (over != 1 || back != -1) continue;
                    place.MoveEndpointByRange(Start, place, End);
                    if (!Holds(place, step.Text)) continue;
                }
                if (!step.Selects) place.MoveEndpointByRange(Start, place, End);
                return Select(pattern, place, at) ? Answer.Done : Answer.Refused;
            }
            return Answer.NotThere;
        });

        /// <summary>Whether <paramref name="text"/> begins where the empty range stands; the range then covers it.</summary>
        private static bool Holds(IUIAutomationTextRange place, string text)
        {
            if (text.Length == 0) return true;
            foreach (int length in Blanks.Lengths(text))
            {
                place.Clone(out var part);
                part.MoveEndpointByUnit(End, 0, length, out _);
                part.GetText(text.Length + 2, out string holds);
                if (holds != text) continue;
                place.MoveEndpointByRange(End, part, End);
                return true;
            }
            return false;
        }

        /// <summary>Selects, and waits until the app shows it: a web page answers before it has moved. It may name the place
        /// otherwise (the end of one line for the beginning of the next), so what counts then is that the selection is no
        /// longer the one of <paramref name="before"/> and holds what was asked for.</summary>
        private static bool Select(IUIAutomationTextPattern pattern, IUIAutomationTextRange place, IUIAutomationTextRange before)
        {
            place.GetText(200, out string wanted);
            if (place.Select() < 0) return false;
            for (int began = Environment.TickCount; unchecked(Environment.TickCount - began) < 900;)
            {
                var now = Selection(pattern);
                if (now != null)
                {
                    if (Same(now, place)) return true;
                    now.GetText(200, out string holds);
                    if (!Same(now, before) && (holds ?? "").Trim('\r', '\n') == (wanted ?? "").Trim('\r', '\n')) return true;
                }
                Thread.Sleep(5);
            }
            return false;
        }

        private static bool Same(IUIAutomationTextRange one, IUIAutomationTextRange other)
        {
            one.CompareEndpoints(Start, other, Start, out int a); one.CompareEndpoints(End, other, End, out int b);
            return a == 0 && b == 0;
        }

        private static bool IsCursor(IUIAutomationTextRange range) { range.CompareEndpoints(Start, range, End, out int apart); return apart == 0; }

        private static IUIAutomationTextPattern Pattern()
        {
            if (automation == null) automation = (IUIAutomation)new CUIAutomation();
            if (automation.GetFocusedElement(out var element) < 0 || element == null) return null;
            if (element.GetCurrentPattern(10014, out object pattern) < 0) return null; // the text pattern
            return pattern as IUIAutomationTextPattern;
        }

        private static IUIAutomationTextRange Selection(IUIAutomationTextPattern pattern)
        {
            if (pattern == null || pattern.GetSelection(out var ranges) < 0 || ranges == null) return null;
            if (ranges.Length(out int n) < 0 || n < 1) return null;
            return ranges.GetElement(0, out var range) < 0 ? null : range;
        }

        // Questions are asked on a thread of their own, one at a time: an app that hangs keeps its question open for many
        // seconds. An answer that is on its way is waited for, since a slow PC takes a second or two for the first one; a
        // question still open in another window is not.
        private const int Patience = 4000;
        private static readonly BlockingCollection<Action> questions = new BlockingCollection<Action>();
        private static Thread asker; private static volatile bool open;
        private static IntPtr about; private static ManualResetEventSlim last;
        private static IUIAutomation automation;

        private static Answer Ask(Func<Answer> question)
        {
            int began = Environment.TickCount; var front = Native.GetForegroundWindow();
            ManualResetEventSlim before; bool here;
            lock (questions) { before = open ? last : null; here = about == front; }
            if (before != null && (!here || !before.Wait(Patience))) return Answer.Silent;
            var (done, answer) = Put(question, front);
            return done.Wait(Math.Max(200, Patience - unchecked(Environment.TickCount - began))) ? answer() : Answer.Silent;
        }

        private static (ManualResetEventSlim, Func<Answer>) Put(Func<Answer> question, IntPtr front)
        {
            lock (questions)
            {
                if (asker == null)
                {
                    asker = new Thread(() => { foreach (var q in questions.GetConsumingEnumerable()) q(); }) { IsBackground = true, Name = "field" };
                    asker.SetApartmentState(ApartmentState.MTA); asker.Start();
                }
                var answer = Answer.Silent; var done = new ManualResetEventSlim();
                open = true; about = front; last = done;
                questions.Add(() => { try { answer = question(); } catch (Exception e) { Log.Write("the field did not answer: " + e.GetType().Name); } finally { open = false; done.Set(); } });
                return (done, () => answer);
            }
        }

        private const int Start = 0, End = 1;

        [ComImport, Guid("FF48DBA4-60EF-4201-AA87-54103EEF594E")] private class CUIAutomation { }

        // Windows' own interfaces, down to the last method used here; the order is what counts.
        [ComImport, Guid("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IUIAutomation
        {
            void CompareElements(); void CompareRuntimeIds(); void GetRootElement(); void ElementFromHandle(); void ElementFromPoint();
            [PreserveSig] int GetFocusedElement(out IUIAutomationElement element);
        }
        [ComImport, Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IUIAutomationElement
        {
            void SetFocus(); void GetRuntimeId(); void FindFirst(); void FindAll(); void FindFirstBuildCache(); void FindAllBuildCache(); void BuildUpdatedCache();
            void GetCurrentPropertyValue(); void GetCurrentPropertyValueEx(); void GetCachedPropertyValue(); void GetCachedPropertyValueEx(); void GetCurrentPatternAs(); void GetCachedPatternAs();
            [PreserveSig] int GetCurrentPattern(int id, [MarshalAs(UnmanagedType.IUnknown)] out object pattern);
        }
        [ComImport, Guid("32EBA289-3583-42C9-9C59-3B6D9A1E9B6A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IUIAutomationTextPattern
        {
            void RangeFromPoint(); void RangeFromChild();
            [PreserveSig] int GetSelection(out IUIAutomationTextRangeArray ranges);
        }
        [ComImport, Guid("CE4AE76A-E717-4C98-81EA-47371D028EB6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IUIAutomationTextRangeArray
        {
            [PreserveSig] int Length(out int length);
            [PreserveSig] int GetElement(int index, out IUIAutomationTextRange range);
        }
        [ComImport, Guid("A543CC6A-F4AE-494B-8239-C814481187A8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IUIAutomationTextRange
        {
            void Clone(out IUIAutomationTextRange range);
            void Compare();
            void CompareEndpoints(int from, IUIAutomationTextRange range, int to, out int apart);
            void ExpandToEnclosingUnit(); void FindAttribute(); void FindText(); void GetAttributeValue(); void GetBoundingRectangles(); void GetEnclosingElement();
            void GetText(int most, [MarshalAs(UnmanagedType.BStr)] out string text);
            void Move();
            void MoveEndpointByUnit(int end, int unit, int count, out int moved);
            void MoveEndpointByRange(int end, IUIAutomationTextRange range, int to);
            [PreserveSig] int Select();
        }
    }
}
