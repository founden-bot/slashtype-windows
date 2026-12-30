using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Automation;

// Release smoke test on a fresh Windows runner only. Nothing here creates a snippet,
// connects a library or sends mail. Check what the installed app puts in a real draft.
internal static partial class LiveTest
{
    static int FirstReply(string exe, string keyword, string expectedFile)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
            throw new InvalidOperationException("Run the first-reply workflow on an isolated runner.");
        var home = Path.Combine(folder, "new-pc");
        if (Directory.Exists(home)) throw new InvalidOperationException("Not a new PC");
        Environment.SetEnvironmentVariable("SLASHTYPE_HOME", home);
        var expected = File.ReadAllText(expectedFile).TrimEnd('\r', '\n');
        var app = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false });
        try
        {
            var log = Path.Combine(home, "Slashtype.log");
            var clock = Stopwatch.StartNew();
            bool watching = false;
            while (clock.Elapsed.TotalSeconds < 90)
            {
                app.Refresh();
                if (app.HasExited) throw new InvalidOperationException("App closed");
                try { watching = File.Exists(log) && File.ReadAllText(log).Contains("watching keys"); } catch (IOException) { }
                if (app.MainWindowHandle != IntPtr.Zero && watching) break;
                Thread.Sleep(250);
            }
            Say("Ready check after " + clock.ElapsedMilliseconds + "ms. Window " + app.MainWindowHandle + ", hook " + watching);
            if (app.MainWindowHandle == IntPtr.Zero || !watching)
            {
                if (File.Exists(log)) foreach (var line in File.ReadAllLines(log).Where(s => s.Contains("error:") || s.Contains("stopped:"))) Say(line);
                throw new InvalidOperationException("First window or keyboard hook missing");
            }
            KeepDesktopFree();
            Thread.Sleep(1500);
            Say("New PC, " + Environment.GetEnvironmentVariable("SLASHTYPE_LANGUAGE") + ", " + keyword + " -> " + expected);
            foreach (var make in new Func<Target>[] { () => Edge(false, trace: true), () => Edge(true), Notepad, MailDraft })
            {
                try
                {
                    noteField = IntPtr.Zero;
                    hold = 0;
                    var t = make();
                    if (t == null) throw new InvalidOperationException("Could not open " + make.Method.Name);
                    Front(t);
                    if (GetForegroundWindow() != t.Window) throw new InvalidOperationException("Could not focus " + t.Name);
                    t.Clear();
                    Thread.Sleep(350);
                    Type(keyword, 65);
                    Thread.Sleep(2400);
                    Check(t.Name + " typed " + keyword, t.Read()?.TrimEnd('\r', '\n'), expected);
                    if (t.Name == "Thunderbird compose")
                    {
                        var own = keyword == "/orei" ? "資料を確認して、金曜日までにご連絡します。" : "I’ll check the details and get back to you by Friday.";
                        EditReply(app, keyword, expected, own);
                        Front(t);
                        if (GetForegroundWindow() != t.Window) throw new InvalidOperationException("Lost the draft");
                        t.Clear();
                        Thread.Sleep(350);
                        Type(keyword, 65);
                        Thread.Sleep(2200);
                        Check(t.Name + " after Save", t.Read()?.TrimEnd('\r', '\n'), own);
                    }
                    if (t.Name == "Edge-textarea")
                    {
                        var title = Title(t.Window);
                        Say("Input types: " + title.Substring(title.IndexOf(']') + 1));
                    }
                    if (!t.Name.StartsWith("Edge-editor")) continue;

                    // A second way in, with no slash. Search by the Japanese name too.
                    t.Clear();
                    Thread.Sleep(350);
                    Chord(new ushort[] { 17, 18 }, 0xBF);
                    Thread.Sleep(900);
                    if (GetForegroundWindow() == t.Window) throw new InvalidOperationException("No Quick Search");
                    if (keyword == "/orei")
                    {
                        Copy("お礼");
                        Chord(new ushort[] { 17 }, 0x56);
                    }
                    else Type(keyword.Substring(1), 65);
                    Thread.Sleep(500);
                    Press(13, 60);
                    Thread.Sleep(2500);
                    Check(t.Name + " Quick Search", t.Read(), expected);
                }
                catch (Exception e) { Say("Failed: " + e.Message); bad++; }
            }
        }
        finally
        {
            Process.Start(new ProcessStartInfo(exe, "--quit") { UseShellExecute = false }).WaitForExit(9000);
            app.WaitForExit(4000);
        }
        return bad == 0 ? 0 : 1;
    }

    // Select the shipped example, edit it and save in the actual desktop UI.
    static void EditReply(Process app, string keyword, string expected, string own)
    {
        app.Refresh();
        var handle = app.MainWindowHandle;
        Front(new Target { Window = handle });
        if (GetForegroundWindow() != handle) throw new InvalidOperationException("Editor not in front");
        var window = AutomationElement.FromHandle(handle);
        AutomationElement Box(string id) => window.FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.AutomationIdProperty, id)) ?? throw new InvalidOperationException("Missing " + id);
        var list = Box("List");
        var line = list.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, keyword));
        if (line == null) throw new InvalidOperationException("Reply missing from the list");
        var walker = TreeWalker.ControlViewWalker;
        while (line != null && line.Current.ControlType != ControlType.ListItem) line = walker.GetParent(line);
        if (line == null) throw new InvalidOperationException("No selectable reply");
        ((SelectionItemPattern)line.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Thread.Sleep(500);
        var text = Box("TextBody");
        var body = (ValuePattern)text.GetCurrentPattern(ValuePattern.Pattern);
        Check("Selected reply in editor", body.Current.Value, expected);
        if (body.Current.Value != expected) throw new InvalidOperationException("Wrong selection");
        text.SetFocus();
        Thread.Sleep(300);
        Copy(own);
        Chord(new ushort[] { 17 }, 0x41);
        Chord(new ushort[] { 17 }, 0x56);
        Thread.Sleep(500);
        if (body.Current.Value != own) throw new InvalidOperationException("Editor did not accept the new text");
        ((InvokePattern)Box("SaveButton").GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        Thread.Sleep(850);
    }

    static Target MailDraft()
    {
        // An offline Thunderbird with one local identity and no recipient.
        var profile = Path.Combine(folder, "mail");
        Directory.CreateDirectory(profile);
        File.WriteAllLines(Path.Combine(profile, "user.js"), new[] {
            "user_pref(\"mail.accountmanager.accounts\", \"account1,account2\");",
            "user_pref(\"mail.accountmanager.defaultaccount\", \"account1\");",
            "user_pref(\"mail.accountmanager.localfoldersserver\", \"server2\");",
            "user_pref(\"mail.account.account1.server\", \"server1\");",
            "user_pref(\"mail.account.account1.identities\", \"id1\");",
            "user_pref(\"mail.account.account2.server\", \"server2\");",
            "user_pref(\"mail.server.server1.type\", \"pop3\");",
            "user_pref(\"mail.server.server1.hostname\", \"localhost\");",
            "user_pref(\"mail.server.server1.userName\", \"draft\");",
            "user_pref(\"mail.server.server1.login_at_startup\", false);",
            "user_pref(\"mail.server.server1.check_new_mail\", false);",
            "user_pref(\"mail.server.server2.type\", \"none\");",
            "user_pref(\"mail.server.server2.hostname\", \"Local Folders\");",
            "user_pref(\"mail.server.server2.userName\", \"nobody\");",
            "user_pref(\"mail.identity.id1.fullName\", \"Draft\");",
            "user_pref(\"mail.identity.id1.useremail\", \"draft@example.invalid\");",
            "user_pref(\"mail.shell.checkDefaultClient\", false);",
            "user_pref(\"mailnews.start_page.enabled\", false);",
            "user_pref(\"mail.provider.suppress_dialog_on_startup\", true);",
            "user_pref(\"mail.winsearch.firstRunDone\", true);",
            "user_pref(\"mail.inappnotifications.enabled\", false);",
            "user_pref(\"mail.biff.play_sound\", false);",
            "user_pref(\"mail.compose.autosave\", false);"
        });
        var tb = Environment.GetEnvironmentVariable("THUNDERBIRD");
        Process.Start(new ProcessStartInfo(tb, "-no-remote -offline -profile \"" + profile + "\" -compose \"subject=FirstReplyTest\"") { UseShellExecute = false });
        for (int i = 0; i < 120; i++)
        {
            Thread.Sleep(250);
            var w = GetForegroundWindow();
            if (!Title(w).Contains("FirstReplyTest")) continue;
            Thread.Sleep(1300);
            ShowWindow(w, 3);
            Thread.Sleep(500);
            return new Target { Name = "Thunderbird compose", Window = w, Clear = SelectAllDelete, Read = () => {
                Copy("NO SELECTION");
                Chord(new ushort[] { 17 }, 0x41);
                Thread.Sleep(220);
                Chord(new ushort[] { 17 }, 0x43);
                Thread.Sleep(400);
                return Pasteboard();
            } };
        }
        throw new InvalidOperationException("No offline draft. Front: " + Title(GetForegroundWindow()));
    }
}
