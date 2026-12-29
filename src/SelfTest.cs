using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Slashtype
{
    /// <summary>The rules, checked on every build: `Slashtype.exe --self-test report.txt` (exit code 0: all right).</summary>
    internal static class SelfTest
    {
        private static readonly StringBuilder report = new StringBuilder();
        private static int passed, failed;
        private static void Is(string what, object got, object want)
        {
            bool ok = Equals(got, want);
            if (ok) passed++; else { failed++; report.AppendLine("FAILED " + what + ": got <" + got + ">, want <" + want + ">"); }
        }

        /// <summary>Types a text at a matcher and says what an app would hold: keywords become [keyword].</summary>
        private static string Typed(string text, params string[] keywords)
        {
            var m = new Matcher(); m.SetKeywords(keywords);
            var field = "";
            foreach (var c in text)
            {
                if (c == '<') { m.Backspace(); if (field.Length > 0) field = field.Substring(0, field.Length - 1); continue; }
                var match = m.Typed(c);
                if (!match.Expands) { field += c; continue; }
                field = field.Substring(0, field.Length - match.Erase) + "[" + (match.Capital ? "^" : "") + match.Keyword + "]";
                m.Expanded(']');
                if (match.Replay) { field += c; m.Expanded(c); }
            }
            return field;
        }

        public static int Run(string file)
        {
            Words.Use("en");
            string[] k = { "/sig", "/mo", "/monitor", "/src", ";;", "addr" };
            Is("expands on the last character", Typed("Hi /sig there", k), "Hi [/sig] there");
            Is("at the start", Typed("/sig", k), "[/sig]");
            Is("after a bracket", Typed("(/sig)", k), "([/sig])");
            Is("after a line break", Typed("a\n/sig", k), "a\n[/sig]");
            Is("not inside a word", Typed("a/sig", k), "a/sig");
            Is("not inside a path", Typed("x/src ~/src http://src.com/sig", k), "x/src ~/src http://src.com/sig");
            Is("the shorter waits for a space", Typed("/mo now", k), "[/mo] now");
            Is("the longer wins", Typed("/monitor", k), "[/monitor]");
            Is("the shorter with punctuation", Typed("/mo, ok", k), "[/mo], ok");
            Is("another word is nothing", Typed("/moon ", k), "/moon ");
            Is("a corrected keyword", Typed("/sif<g", k), "[/sig]");
            Is("a plain word waits for its end", Typed("addr", k), "addr");
            Is("a plain word and a space", Typed("addr now", k), "[addr] now");
            Is("a plain word and Enter", Typed("addr\n", k), "[addr]\n");
            Is("never inside a longer word", Typed("address, addresses ", k), "address, addresses ");
            Is("a plain word that starts a sentence", Typed("Addr, ok", k), "[^addr], ok");
            Is("all in capitals is another word", Typed("ADDR ", k), "ADDR ");
            string[] typist = { "pt", "Pt", "US", "24h", "tyvm.", "\u4F4F\u6240", "addr", "add" };
            Is("a keyword of its own with a capital", Typed("Pt pt ", typist), "[Pt] [pt] ");
            Is("capitals of its own count", Typed("us US ", typist), "us [US] ");
            Is("a number at the start", Typed("24h ", typist), "[24h] ");
            Is("a sign at the end is its end", Typed("tyvm.", typist), "[tyvm.]");
            Is("Japanese has no space to wait for", Typed("\u4F4F\u6240", typist), "[\u4F4F\u6240]");
            Is("the longer of two plain words", Typed("add addr adds ", typist), "[add] [addr] adds ");
            Is("a capital for the text", Matcher.Capitalized("patient") + Matcher.Capitalized("\u00E9tat") + Matcher.Capitalized("5 mg"), "Patient\u00C9tat5 mg");
            Is("twice", Typed("/sig /sig", k), "[/sig] [/sig]");
            Is("signs", Typed("ok ;;", k), "ok [;;]");
            Is("case counts", Typed("/SIG", k), "/SIG");
            Is("a long text before", Typed(new string('a', 300) + " /sig", k), new string('a', 300) + " [/sig]");

            var now = new DateTime(2026, 12, 23, 15, 4, 5); var us = CultureInfo.GetCultureInfo("en-US"); var de = CultureInfo.GetCultureInfo("de-DE");
            Func<string, string> fill = t => Placeholders.Fill(t, now, "copied", us).Text.Replace('\u202F', ' ');
            Is("date", fill("{date}"), "Dec 23, 2026");
            Is("date, German", Placeholders.Fill("{date:long}", now, "", de).Text, "23. Dezember 2026");
            Is("time", fill("{time}"), "3:04 PM");
            Is("datetime", fill("{datetime}"), "Dec 23, 2026, 3:04 PM");
            Is("full date", fill("{date:full}"), "Wednesday, December 23, 2026");
            Is("day", fill("{day}"), "Wednesday");
            Is("day offset", fill("{day offset=-3d}"), "Sunday");
            Is("Raycast's format", fill("{date format=\"yyyy-MM-dd\" offset=\"+1M +2d\"}"), "2027-01-25");
            Is("Alfred's format", fill("{date +1w:dd.MM.yy}"), "30.12.26");
            Is("quoted letters", fill("{date format=\"d 'of' MMMM\"}"), "23 of December");
            Is("clipboard", fill("<{clipboard}>"), "<copied>");
            Is("not a placeholder", fill("{name} {{date}} {selection} {clipboard offset=1}"), "{name} {{date}} {selection} {clipboard offset=1}");
            Is("uuid", fill("{uuid}").Length, 36);
            var cursor = Placeholders.Fill("Dear {cursor},\nBye", now, "", us);
            Is("cursor text", cursor.Text, "Dear ,\nBye"); Is("cursor back", cursor.CursorBack, 5);
            Is("emoji is one step", Placeholders.Fill("{cursor}\U0001F44D\U0001F3FD!", now, "", us).CursorBack <= 3, true);

            // The same cases as the browser extension's (integrations/browser/test.mjs) and the Mac app's (SelfTest.swift).
            Func<string, string> blanks = t => string.Join("|", Blanks.In(t).Select(b => t.Substring(b.At, b.Length)));
            Is("blanks", blanks("Dear [first name], see you on [day]."), "[first name]|[day]");
            Is("a number in words is one", blanks("held for [2 to 3] days"), "[2 to 3]");
            Is("not a list index, a link, code", blanks("a[0] [text](https://x.co) [ref]: https://x.co client[s] [x] [[wiki]] $[name] ['a']"), "");
            Is("not sic, nor a label in capitals", blanks("[URGENT] he [sic] wrote\n[TODO] call [NAME]"), "[NAME]");
            Is("not a mark that is the whole snippet", blanks("[inaudible]") + blanks(" [crosstalk 00:12:04]\n"), "");
            Is("after a Japanese letter", blanks("お客様[名前]へ"), "[名前]");
            Is("not after a Greek or a Vietnamese one", blanks("και[ή] ệ[tên]"), "");
            var twice = Placeholders.Fill("{clipboard} [a b] {date:yyyy} [c d]{cursor} end", now, "[copied]", us);
            Is("only the snippet's own", string.Join("|", twice.Blanks.Select(b => twice.Text.Substring(b.At, b.Length))), "[a b]|[c d]");
            Is("the text around them", twice.Text, "[copied] [a b] 2026 [c d] end"); Is("what stands after the cursor", twice.After, 4);
            var steps = new BlankRun(twice.Text, twice.Blanks, twice.After).Steps;
            Is("to the next one", steps[0].Between + "|" + steps[0].Text + "|" + steps[0].Selects, " 2026 |[c d]|True");
            Is("then to the cursor", steps[1].Between + "|" + steps[1].Text + "|" + steps[1].Selects, "||False");
            Func<string, BlankRun> run = t => new BlankRun(t, Blanks.In(t), 0);
            Is("a snippet that ends with one: Tab is the app's", run("to [city]").Steps.Count, 0);
            Is("the last words are on one line", run("[a b]\n\nBest,\nAlex\n").Steps[0].Between.Replace('\n', '/') + "|" + run("[a b]\n\nBest,\nAlex\n").Steps[0].Text, "//Best,/|Alex");
            var inner = run("x [one] y"); inner.Then(run("[p q] and [r s]."), " y");
            Is("one inside another", string.Join("|", inner.Steps.Select(s => s.Between + s.Text)), " y and [r s]|.");
            Is("lengths: a line break is one or two, an empty line may be gone", string.Join(",", Blanks.Lengths("a\n\nb")), "4,6,3");

            var list = new List<Snippet> { new Snippet { Keyword = "/addr", Name = "Home address", Text = "1 Main St" }, new Snippet { Keyword = "/bank", Name = "Bank", Text = "address of the bank", Uses = 9 }, new Snippet { Keyword = "/cafe", Name = "Café", Text = "x" } };
            Is("search, best first", string.Join(",", SnippetSearch.Find("addr", list).Select(s => s.Keyword)), "/addr,/bank");
            Is("search without accents", SnippetSearch.Find("cafe", list).Count, 1);
            Is("search in Japanese", string.Join(",", SnippetSearch.Find("お礼\u3000返信", new[] { new Snippet { Keyword = "/orei", Name = "お礼と返信", Text = "ありがとうございます" }, list[0] }).Select(s => s.Keyword)), "/orei");
            Is("search nothing: most used first", SnippetSearch.Find("", list)[0].Keyword, "/bank");
            Is("search two words", string.Join(",", SnippetSearch.Find("bank address", list).Select(s => s.Keyword)), "/bank");

            Is("a keyword with a space", Rules.Problem("/a b", "", "x") != null, true);
            Is("a good snippet", Rules.Problem("/ab", "", "x"), null);
            Is("a number is typed", Engine.IsNumber("0612345678"), true);
            Is("a price is pasted", Engine.IsNumber("12.50"), false);
            Is("Notepad: the whole keyword goes", NotepadField.Typed("Bye /si", "/si"), 3);
            Is("Notepad: a letter it lost is not taken from the words before", NotepadField.Typed("Bye /s", "/si"), 2);
            Is("Notepad: a capital it wrote small", NotepadField.Typed("Hey /a", "/A"), 2);
            Is("Notepad: nothing of the keyword arrived", NotepadField.Typed("Call ", "/thank"), 0);
            Is("newer", Updater.Newer("1.0.10", "1.0.9"), true); Is("not newer", Updater.Newer("1.0.9", "1.0.9"), false);
            Is("a signed update", Updater.Signed("9.9.9", "2d711642b726b04401627ca9fbac32f5c8530fb1903cc4db02258717921a4881", "QN+VtfYVe/igi9JVw9DbncP9lCzbehbT4QyJPeEGaYuvNG4XfOCbi2YAAF3gfRn+PEJp55pGTmGL6gTj/Zpd2bikTMdExLSqF4bCELOER+Sqo9IhbXNIiWXV9ULkKP9EybS3g3gbZUAKNxTXSUtoe2SbyRyOVwVVzdASGyNXV7pH+I/kLcVVxTzlhH1akomxdgENiXh5YYVzr0EKEXAyUQYR7NRK8QmOBG3PydgMbw7+ysh+zTHL4wyRQJL4u7gUvtGly7oQo2EBDn0FQ6oUOaW6Lb741ieAN9AwdOABoMBmhQvXsb0fAyvVvJ1ANAtW38d/C0NduXzXpShzGyG4+sGwNw6dOcaxBm6Dp5IK5Bsagynj2meYrOm9DBFBKdS2hfG1G4zbv0wJ68QBPcZ8R4P1lY2eCHWbnCPqAeDP6lyNXfY4f65pCpXuFLsCpmdpNKi62XSZJ+8JtP1QKWx0ZugmreyoLQ2WrLwH9s3cugF0cqSBDwclLl6RUAb2aw+8"), true);
            Is("another version under that signature", Updater.Signed("9.9.8", "2d711642b726b04401627ca9fbac32f5c8530fb1903cc4db02258717921a4881", "QN+VtfYVe/igi9JVw9DbncP9lCzbehbT4QyJPeEGaYuvNG4XfOCbi2YAAF3gfRn+PEJp55pGTmGL6gTj/Zpd2bikTMdExLSqF4bCELOER+Sqo9IhbXNIiWXV9ULkKP9EybS3g3gbZUAKNxTXSUtoe2SbyRyOVwVVzdASGyNXV7pH+I/kLcVVxTzlhH1akomxdgENiXh5YYVzr0EKEXAyUQYR7NRK8QmOBG3PydgMbw7+ysh+zTHL4wyRQJL4u7gUvtGly7oQo2EBDn0FQ6oUOaW6Lb741ieAN9AwdOABoMBmhQvXsb0fAyvVvJ1ANAtW38d/C0NduXzXpShzGyG4+sGwNw6dOcaxBm6Dp5IK5Bsagynj2meYrOm9DBFBKdS2hfG1G4zbv0wJ68QBPcZ8R4P1lY2eCHWbnCPqAeDP6lyNXfY4f65pCpXuFLsCpmdpNKi62XSZJ+8JtP1QKWx0ZugmreyoLQ2WrLwH9s3cugF0cqSBDwclLl6RUAb2aw+8"), false);
            Is("a key answered in time", Engine.TooLate(1000, 900, 1200, 280), false);
            Is("a key answered too late", Engine.TooLate(1000, 900, 1290, 280), true);
            Is("the wait begins after the key before it", Engine.TooLate(1000, 1500, 1600, 280), false);
            Is("across the day the clock turns over", Engine.TooLate(int.MaxValue - 100, int.MaxValue - 200, unchecked(int.MaxValue + 250), 280), true);
            Is("no signature", Updater.Signed("9.9.9", "2d711642b726b04401627ca9fbac32f5c8530fb1903cc4db02258717921a4881", ""), false);

            // What the website's import reads in the same files (tests/import/expected.json, written by its own code).
            var examples = Path.Combine(Environment.CurrentDirectory, "tests", "import");
            if (File.Exists(Path.Combine(examples, "expected.json")))
                foreach (var file_ in Json.Read(File.ReadAllText(Path.Combine(examples, "expected.json"))))
                {
                    var read = Import.Read(Path.Combine(examples, file_.Key)).Snippets; var want = ((object[])file_.Value).Cast<object[]>().ToList();
                    Is("import " + file_.Key + ": how many", read.Count, want.Count);
                    for (int i = 0; i < Math.Min(read.Count, want.Count); i++) Is("import " + file_.Key + " " + want[i][0], read[i].Keyword + "|" + read[i].Name + "|" + read[i].Text, want[i][0] + "|" + want[i][1] + "|" + want[i][2]);
                }
            Is("import: a broken file says so", Import.Parse("x.json", "{").Problem, "This file is not valid JSON.");
            Is("import: broken YAML too", Import.Parse("x.yml", "matches: [").Problem, "This file is not valid YAML.");
            Is("import: a Word file that is none", WordParts.Read(new byte[] { 80, 75, 3, 4, 0, 0 }, "Word"), null);
            Is("import: AutoCorrect keeps abbreviations", AutoCorrect.IsAbbreviation("omw", "On my way!") && AutoCorrect.IsAbbreviation("mfg", "Mit freundlichen Grüßen"), true);
            Is("import: AutoCorrect leaves corrections", AutoCorrect.IsAbbreviation("teh", "the") || AutoCorrect.IsAbbreviation("(c)", "©") || AutoCorrect.IsAbbreviation("recieve", "receive") || AutoCorrect.IsAbbreviation("should of", "should have") || AutoCorrect.IsAbbreviation("coxixar", "cochichar"), false);
            if (File.Exists(Path.Combine(examples, "MSO1033.acl"))) Is("import: an AutoCorrect list cut short", AutoCorrect.Read(File.ReadAllBytes(Path.Combine(examples, "MSO1033.acl")).Take(120).ToArray()).Snippets.Count, 0);

            Environment.SetEnvironmentVariable("SLASHTYPE_SELFTEST", "1");
            Store.WriteSecret("selftest.dat", new Dictionary<string, object> { ["snippets"] = new[] { list[2].ToJson() } });
            var raw = File.ReadAllText(Path.Combine(Store.Folder, "selftest.dat"));
            Is("stored encrypted", raw.Contains("cafe"), false);
            Is("and read back", Snippet.From(Json.List(Store.ReadSecret("selftest.dat"), "snippets").First(), true).Name, "Café");
            Store.Remove("selftest.dat");
            Is("one PC, one hash", Store.MachineHash() == Store.MachineHash() && Store.MachineHash().Length == 64, true);
            Is("Windows' name", Store.OsVersion().StartsWith("Windows"), true);

            Is("language: Austria", Words.For("de-AT"), "de"); Is("language: Brazil", Words.For("pt-BR"), "pt-BR"); Is("language: Portugal", Words.For("pt-PT"), "pt-PT");
            Is("language: Taiwan", Words.For("zh-TW"), "zh-Hant"); Is("language: China", Words.For("zh-CN"), "zh-Hans"); Is("language: Norway", Words.For("nn-NO"), "nb"); Is("language: one we do not speak", Words.For("is-IS"), "en");
            foreach (var language in Words.Languages)
            {
                Words.Use(language);
                Is(language + ": in use", Words.Language, language);
                Is(language + ": says Save", Words.T("Save").Length > 0 && (Words.T("Snippets") != "Snippets" || language == "it" || language == "nb"), true);
                Is(language + ": three first snippets", Words.Starters.Select(s => s.Keyword).Distinct().Count(), 3);
                foreach (var s in Words.Starters)
                {
                    Is(language + ": " + s.Keyword + " is a good snippet", Rules.Problem(s.Keyword, s.Name, s.Text), null);
                    Is(language + ": " + s.Keyword + " expands", Typed("x " + s.Keyword, Words.Starters.Select(o => o.Keyword).ToArray()), "x [" + s.Keyword + "]");
                }
            }
            Words.Use("he"); Is("a keyword inside Hebrew", Words.T("Delete {0}?", "/sig").Contains("\u200E/sig\u200E"), true);
            Words.Use("en");

            report.Insert(0, passed + " of " + (passed + failed) + " passed on " + Store.OsVersion() + Environment.NewLine);
            File.WriteAllText(file, report.ToString());
            return failed == 0 ? 0 : 1;
        }
    }
}
