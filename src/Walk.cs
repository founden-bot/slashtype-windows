using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Slashtype
{
    /// <summary>
    /// Walks the path from a new PC to an account's library with the app's own code, for the test on a real PC
    /// (SLASHTYPE_WALK names the folder for the report; only with a SLASHTYPE_HOME of its own). It writes the code a
    /// person would see, waits until someone signed in on the website connects it, then reads, adds, changes and deletes.
    /// </summary>
    internal static class Walk
    {
        public static async Task Run(Library library, string folder)
        {
            void Say(string line) => File.AppendAllText(Path.Combine(folder, "walk.txt"), line + "\r\n");
            void Is(bool right, string what) => Say((right ? "ok      " : "WRONG   ") + what);
            try
            {
                Is(library.Count > 0 && library.Now == Library.State.Alone, "starts on its own with " + library.Count + " sample snippets");
                await Task.Delay(4000);
                Is(library.PriceOnce != null, "knows the price: " + library.PriceOnce + ", " + library.PriceYear);
                var connecting = library.Connect();
                for (int i = 0; i < 100 && library.Code == null; i++) await Task.Delay(200);
                Is(library.Code != null, "shows a code" + (library.Problem == null ? "" : ": " + library.Problem));
                File.WriteAllText(Path.Combine(folder, "code.txt"), library.CodePage ?? "");
                await connecting;
                Is(library.Now == Library.State.Connected, "connected" + (library.Problem == null ? "" : ": " + library.Problem));
                if (library.Now != Library.State.Connected) return;
                await Task.Delay(6000); // the snippets made on this PC move into the account
                Is(library.All.Count(s => !s.Local) > 0, library.All.Count(s => !s.Local) + " snippets in the account, " + library.All.Count(s => s.Local) + " only here; plan " + library.Tier + ", limit " + library.SnippetLimit);
                var (error, _) = await library.Save(null, "/pcwalk", "Walk", "Typed on a PC.\nSecond line.");
                Is(error == null && library.All.Any(s => s.Keyword == "/pcwalk" && !s.Local), "adds a snippet" + (error == null ? "" : ": " + error));
                var made = library.All.FirstOrDefault(s => s.Keyword == "/pcwalk");
                (error, _) = await library.Save(made, "/pcwalk", "Walk", "Changed on a PC.");
                Is(error == null, "changes it" + (error == null ? "" : ": " + error));
                await library.Poll();
                Is(library.All.FirstOrDefault(s => s.Keyword == "/pcwalk")?.Text == "Changed on a PC.", "reads the change back from the website");
                error = await library.Delete(library.All.First(s => s.Keyword == "/pcwalk"));
                Is(error == null && !library.All.Any(s => s.Keyword == "/pcwalk"), "deletes it" + (error == null ? "" : ": " + error));
                Say("DONE");
            }
            catch (Exception e) { Say("WRONG   stopped: " + e.GetType().Name + " " + e.Message); }
        }
    }
}
