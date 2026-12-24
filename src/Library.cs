using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Threading;
using static Slashtype.Words;

namespace Slashtype
{
    /// <summary>
    /// The person's snippets. Without an account they live on this PC (up to 20). Connected, they are the library of the
    /// account on slashtype.co, the same one their Macs and iPhone use: this PC asks whether it changed every 15 seconds
    /// while someone types and every 5 minutes when nobody does, and types from its last copy when offline. What the PC
    /// held before it was connected is added to the library; what the library has no room for stays here and still types.
    /// Everything here runs on the UI thread.
    /// </summary>
    internal sealed class Library
    {
        public enum State { Alone, Pairing, Connected }

        public const string Home = "https://slashtype.co";
        public State Now { get; private set; } = State.Alone;
        public string Email => connection?.Email;
        public string Code { get; private set; }
        public string CodePage { get; private set; }
        public string Problem { get; private set; }
        public bool Offline { get; private set; }
        public DateTime? Synced { get; private set; }
        /// <summary>free, personal, team or founder; and what the account may hold (null: no limit).</summary>
        public string Tier { get; private set; } = "free";
        public int? SnippetLimit { get; private set; } = Rules.FreeSnippets;
        public string PriceOnce { get; private set; }
        public string PriceYear { get; private set; }
        public int WaitingHere => local.Count(s => connection != null);

        public event Action Changed;
        public event Action SnippetsChanged;

        private readonly HttpClient http;
        private Connection connection;
        private List<Snippet> cloud = new List<Snippet>(), local = new List<Snippet>();
        private long version = -1;
        private readonly Dictionary<string, long> uses = new Dictionary<string, long>();
        private readonly HashSet<long> days = new HashSet<long>();
        private long lastDay;
        private DateTime lastPoll = DateTime.MinValue, lastUses = DateTime.UtcNow;
        private bool polling, sending, adding;
        private int attempt;
        private string openWhenConnected;
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        private readonly Engine engine;

        public Library(Engine engine)
        {
            this.engine = engine;
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Slashtype-Windows/" + Edition.Version);
            http.DefaultRequestHeaders.TryAddWithoutValidation("X-Slashtype-Platform", "windows");
            http.DefaultRequestHeaders.TryAddWithoutValidation("X-Slashtype-Version", Edition.Version);

            var c = Store.ReadSecret("connection.dat");
            if (Json.Str(c, "token") is string token) { connection = new Connection { Server = Json.Str(c, "server") ?? Home, Token = token, Email = Json.Str(c, "email") }; Now = State.Connected; }
            var l = Store.ReadSecret("library.dat");
            if (connection != null && l != null) { version = Json.Long(l, "version"); cloud = Read(l, false); Tier = Json.Str(l, "tier") ?? "free"; SnippetLimit = l.TryGetValue("limit", out var n) && n != null ? Json.Int(l, "limit") : Tier == "free" ? Rules.FreeSnippets : (int?)null; }
            local = Read(Store.ReadSecret("local.dat"), true);
            var u = Store.ReadSecret("uses.dat");
            if (u != null) { foreach (var d in Json.List(u, "days")) days.Add(Convert.ToInt64(d)); lastDay = Json.Long(u, "last"); }
            if (!Settings.Now.StartersMade && connection == null && local.Count == 0) MakeStarters();
            timer.Tick += (s, e) => Tick();
        }

        public IEnumerable<Snippet> All => cloud.Concat(local.Where(s => cloud.All(c => c.Keyword != s.Keyword))).OrderBy(s => s.Keyword, StringComparer.OrdinalIgnoreCase);
        public int Count => All.Count();

        public void Start() { Tell(true); timer.Start(); if (connection != null) { _ = Poll(); _ = Status(); } else _ = Offer(); _ = FirstOpen(); }

        /// <summary>Three snippets to try before writing any of one's own.</summary>
        private void MakeStarters()
        {
            foreach (var (keyword, name, text) in Starters) local.Add(new Snippet { Id = NewId(), Keyword = keyword, Name = name, Text = text, Local = true });
            Settings.Now.StartersMade = true; Settings.Now.Save();
            SaveLocal();
        }

        /// <summary>One of the three made for a new PC, never used or changed: it makes way for the person's own.</summary>
        private static bool IsStarter(Snippet s) => s.Local && s.Uses == 0 && Starters.Concat(English).Any(m => m.Keyword == s.Keyword && m.Name == s.Name && m.Text == s.Text);
        public bool OnlyStarters => All.All(IsStarter);

        /// <summary>How many more snippets fit.</summary>
        public int Room => (connection == null ? Rules.FreeSnippets : SnippetLimit) is int max ? Math.Max(0, max - All.Count(s => !IsStarter(s))) : int.MaxValue;
        public bool Has(string keyword) => All.Any(s => s.Keyword == keyword && !IsStarter(s));

        /// <summary>Takes snippets from another app, as many as fit, in the order given. A connected PC then adds them to
        /// the account's library, one by one, and types them meanwhile.</summary>
        public int BringOver(IEnumerable<(string keyword, string name, string text)> snippets)
        {
            var coming = snippets.Where(s => Rules.Problem(s.keyword, s.name, s.text) == null && !Has(s.keyword)).GroupBy(s => s.keyword).Select(g => g.First()).Take(Room).ToList();
            if (coming.Count == 0) return 0;
            local.RemoveAll(IsStarter);
            foreach (var (keyword, name, text) in coming) local.Add(new Snippet { Id = NewId(), Keyword = keyword, Name = name, Text = text, Local = true });
            SaveLocal(); Tell(true);
            Log.Write("brought over " + coming.Count + " snippets");
            if (connection != null) _ = AddLocal();
            return coming.Count;
        }

        private static string NewId() => Guid.NewGuid().ToString();
        private static List<Snippet> Read(Dictionary<string, object> d, bool isLocal) => Json.List(d, "snippets").Select(o => Snippet.From(o, isLocal)).Where(s => s != null && s.Keyword.Length > 0).ToList();
        private void SaveLocal() => Store.WriteSecret("local.dat", new Dictionary<string, object> { ["snippets"] = local.Select(s => s.ToJson()).ToArray() });
        private void SaveCloud() => Store.WriteSecret("library.dat", new Dictionary<string, object> { ["version"] = version, ["tier"] = Tier, ["limit"] = SnippetLimit, ["snippets"] = cloud.Select(s => s.ToJson()).ToArray() });
        private void SaveUses() => Store.WriteSecret("uses.dat", new Dictionary<string, object> { ["days"] = days.ToArray(), ["last"] = lastDay });
        private void Tell(bool snippets) { if (snippets) { engine.SetLibrary(All); SnippetsChanged?.Invoke(); } Changed?.Invoke(); }

        private void Tick()
        {
            if (connection == null) return;
            var quiet = unchecked(Environment.TickCount - engine.LastKey) > 180_000;
            if (DateTime.UtcNow - lastPoll > TimeSpan.FromSeconds(quiet ? 300 : 15)) _ = Poll();
            if ((uses.Count > 0 || days.Count > 0) && DateTime.UtcNow - lastUses > TimeSpan.FromMinutes(days.Count > 0 ? 1 : 10)) _ = SendUses();
        }

        // ---- Writing snippets ------------------------------------------------------------------------------------------

        /// <summary>Saves a snippet; answers what went wrong, or null. `limited` when only the free limit stands in the way.</summary>
        public async Task<(string error, bool limited)> Save(Snippet old, string keyword, string name, string text)
        {
            keyword = keyword.Trim(); name = name.Trim(); text = text.Replace("\r\n", "\n");
            var wrong = Rules.Problem(keyword, name, text);
            if (wrong != null) return (wrong, false);
            if (All.Any(s => s.Keyword == keyword && s != old && (old == null || s.Id != old.Id))) return (T("Another snippet already uses {0}.", keyword), false);
            if (connection == null || (old != null && old.Local))
            {
                if (old == null && Count >= Rules.FreeSnippets) return (T("Your free library holds {0} snippets.", Rules.FreeSnippets), true);
                if (old != null) local.RemoveAll(s => s.Id == old.Id);
                local.Add(new Snippet { Id = old?.Id ?? NewId(), Keyword = keyword, Name = name, Text = text, Uses = old?.Uses ?? 0, Local = true });
                SaveLocal(); Tell(true);
                if (connection != null) _ = AddLocal();
                return (null, false);
            }
            var body = new Dictionary<string, object> { ["keyword"] = keyword, ["name"] = name, ["text"] = text };
            if (old?.Id != null) body["id"] = old.Id;
            var (status, answer) = await Call(HttpMethod.Post, "/api/mac/snippets", body);
            if (status == 0) return (T("You're offline. Connect to the internet to change your library."), false);
            if (status == 401) { Forget(); return (T("This PC was disconnected from your library."), false); }
            if (status >= 300) { bool full = Json.Str(answer, "reason") == "limit"; return (Site(Json.Str(answer, "error")) ?? (full && SnippetLimit is int most ? T("Your free library holds {0} snippets.", most) : T("The snippet could not be saved.")), full); }
            var saved = Snippet.From(answer != null && answer.TryGetValue("snippet", out var v) ? v : null, false) ?? new Snippet { Id = old?.Id, Keyword = keyword, Name = name, Text = text };
            cloud.RemoveAll(s => s.Id == saved.Id || (old != null && s.Id == old.Id));
            cloud.Add(saved);
            version = Json.Long(answer, "version");
            SaveCloud(); Tell(true);
            return (null, false);
        }

        public async Task<string> Delete(Snippet snippet)
        {
            if (snippet.Local) { local.RemoveAll(s => s.Id == snippet.Id); SaveLocal(); Tell(true); return null; }
            var (status, answer) = await Call(HttpMethod.Delete, "/api/mac/snippets", new Dictionary<string, object> { ["id"] = snippet.Id });
            if (status == 0) return T("You're offline. Connect to the internet to change your library.");
            if (status == 401) { Forget(); return T("This PC was disconnected from your library."); }
            if (status >= 300) return Site(Json.Str(answer, "error")) ?? T("The snippet could not be deleted.");
            cloud.RemoveAll(s => s.Id == snippet.Id);
            version = Json.Long(answer, "version");
            SaveCloud(); Tell(true);
            return null;
        }

        /// <summary>Adds what this PC held on its own to the account's library, as far as it has room.</summary>
        private async Task AddLocal()
        {
            if (adding || connection == null || local.Count == 0 || version < 0) return;
            adding = true;
            try
            {
                foreach (var s in local.ToList())
                {
                    if (cloud.FirstOrDefault(c => c.Keyword == s.Keyword) is Snippet same)
                    {
                        if (same.Text == s.Text) local.Remove(s); // another text under the same keyword stays here, and the library's is typed
                        continue;
                    }
                    var (status, answer) = await Call(HttpMethod.Post, "/api/mac/snippets", new Dictionary<string, object> { ["keyword"] = s.Keyword, ["name"] = s.Name, ["text"] = s.Text });
                    if (status == 0 || status == 401 || (status == 403 && Json.Str(answer, "reason") == "limit")) break;
                    if (status >= 300) continue;
                    if (Snippet.From(answer != null && answer.TryGetValue("snippet", out var v) ? v : null, false) is Snippet saved) { cloud.RemoveAll(c => c.Id == saved.Id); cloud.Add(saved); }
                    version = Json.Long(answer, "version");
                    local.Remove(s);
                }
                SaveLocal(); SaveCloud(); Tell(true);
            }
            finally { adding = false; }
        }

        // ---- Use counts ------------------------------------------------------------------------------------------------

        /// <summary>One use. A connected library learns how often each snippet is used and, once, that something was typed
        /// today: a bare day number, never a time, an app or a text.</summary>
        public void Count1(Snippet snippet, bool typed)
        {
            snippet.Uses++;
            if (connection == null) { SaveLocal(); return; }
            if (snippet.Keyword.Length <= 64) { uses.TryGetValue(snippet.Keyword, out var n); uses[snippet.Keyword] = n + 1; }
            long day = (long)Math.Floor((DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalDays);
            if (typed && day != lastDay) { lastDay = day; days.Add(day); SaveUses(); }
        }

        private async Task SendUses()
        {
            if (sending) return;
            sending = true; lastUses = DateTime.UtcNow;
            try
            {
                var counts = uses.Take(500).ToDictionary(u => u.Key, u => (object)Math.Min(10_000, u.Value));
                var sent = days.OrderBy(d => d).ToArray();
                var body = new Dictionary<string, object> { ["counts"] = counts };
                if (sent.Length > 0) body["expansionDays"] = sent;
                var (status, _) = await Call(HttpMethod.Post, "/api/mac/uses", body);
                if (status < 200 || status >= 300) return;
                foreach (var c in counts) { uses[c.Key] -= Convert.ToInt64(c.Value); if (uses[c.Key] <= 0) uses.Remove(c.Key); }
                foreach (var d in sent) days.Remove(d);
                SaveUses();
            }
            finally { sending = false; }
        }

        // ---- The website -----------------------------------------------------------------------------------------------

        private async Task<(int status, Dictionary<string, object> body)> Call(HttpMethod method, string path, object json, long? known = null)
        {
            var c = connection;
            using (var request = new HttpRequestMessage(method, (c?.Server ?? Home) + path))
            {
                if (c != null) request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + c.Token);
                if (known >= 0) request.Headers.TryAddWithoutValidation("If-None-Match", "\"v" + known + "\"");
                if (json != null) request.Content = new StringContent(Json.Write(json), Encoding.UTF8, "application/json");
                try
                {
                    using (var response = await Task.Run(() => http.SendAsync(request)))
                    {
                        Offline = false;
                        return ((int)response.StatusCode, Json.Read(await response.Content.ReadAsStringAsync()));
                    }
                }
                catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException) { Offline = true; return (0, null); }
            }
        }

        private async Task<Dictionary<string, string>> Form(string path, params (string key, string value)[] fields)
        {
            try
            {
                var content = new FormUrlEncodedContent(fields.Select(f => new KeyValuePair<string, string>(f.key, f.value)));
                using (var response = await Task.Run(() => http.PostAsync(Home + path, content)))
                {
                    var lines = new Dictionary<string, string>();
                    foreach (var line in (await response.Content.ReadAsStringAsync()).Split('\n'))
                    {
                        int at = line.IndexOf('=');
                        if (at > 0) lines[line.Substring(0, at)] = line.Substring(at + 1).Trim();
                    }
                    return lines;
                }
            }
            catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException) { return null; }
        }

        public async Task Poll()
        {
            if (polling || connection == null) return;
            polling = true; lastPoll = DateTime.UtcNow;
            try
            {
                var (status, body) = await Call(HttpMethod.Get, "/api/mac/library", null, version);
                if (status == 401) { Forget(); return; }
                if (status == 200 && body != null && !Json.Bool(body, "unchanged"))
                {
                    version = Json.Long(body, "version"); cloud = Read(body, false);
                    SaveCloud(); Synced = DateTime.Now; Tell(true);
                    if (local.Count > 0) _ = AddLocal();
                }
                else { if (status == 200 || status == 304) Synced = DateTime.Now; Tell(false); }
            }
            finally { polling = false; }
        }

        /// <summary>The account's plan: asked at start and whenever the window comes to the front (back from paying).</summary>
        public async Task Status()
        {
            if (connection == null) return;
            var (status, d) = await Call(HttpMethod.Get, "/api/mac/status", null);
            if (status == 401) { Forget(); return; }
            if (status != 200 || d == null) return;
            var before = Tier;
            Tier = Json.Str(d, "tier") ?? "free";
            SnippetLimit = d.TryGetValue("snippetLimit", out var n) && n != null ? Json.Int(d, "snippetLimit") : (int?)null;
            PriceOnce = Amount(Json.Str(d, "lifetimeLabel")); PriceYear = Amount(Json.Str(d, "personalYearLabel"));
            if (Json.Str(d, "email") is string email && email != connection.Email) { connection.Email = email; SaveConnection(); }
            SaveCloud(); Tell(false);
            if (Tier != before && local.Count > 0) _ = AddLocal();
        }

        /// <summary>Once, for a new app with no account: that it was opened, with its version, its Windows and nothing that
        /// says who or which PC, so downloads nobody opened can be told from people who tried it and stopped.</summary>
        private async Task FirstOpen()
        {
            if (Settings.Now.Counted || Environment.GetEnvironmentVariable("SLASHTYPE_HOME") != null) return;
            if (connection == null && await Form("/api/mac/opened", ("version", Edition.Version), ("os", Store.OsVersion()), ("edition", Edition.Venue)) == null) return;
            Settings.Now.Counted = true; Settings.Now.Save();
        }

        /// <summary>The public price, for a PC that is not connected.</summary>
        private async Task Offer()
        {
            var (status, d) = await Call(HttpMethod.Get, "/api/offer", null);
            if (status != 200 || d == null) return;
            if (d.TryGetValue("lifetime", out var v) && v is Dictionary<string, object> once) PriceOnce = Money(once);
            foreach (var price in Json.List(d.TryGetValue("offer", out var o) ? o as Dictionary<string, object> : null, "prices").OfType<Dictionary<string, object>>())
                if (Json.Str(price, "interval") == "year") PriceYear = Money(price);
            Changed?.Invoke();
        }

        /// <summary>"$39 once" and "$24 a year", as the website says them: the amount alone.</summary>
        private static string Amount(string label) => label == null ? null : System.Text.RegularExpressions.Regex.Replace(label, @"\s*(once|a year|per year|/\s*year|/\s*yr)$", "");

        internal void PretendPrice(string once, string year) { PriceOnce = once; PriceYear = year; }

        private static string Money(Dictionary<string, object> price)
        {
            decimal amount = Json.Long(price, "amount") / 100m; string currency = (Json.Str(price, "currency") ?? "usd").ToUpperInvariant();
            var number = amount == Math.Floor(amount) ? amount.ToString("0", System.Globalization.CultureInfo.InvariantCulture) : amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            return currency == "USD" ? "$" + number : number + " " + currency;
        }

        private void SaveConnection() => Store.WriteSecret("connection.dat", new Dictionary<string, object> { ["server"] = connection.Server, ["token"] = connection.Token, ["email"] = connection.Email });

        /// <summary>Connects this PC: a code here, the browser on the page where the person signs in, then this PC's own
        /// token. `then` is the page to open once it is connected (the plan page, for someone who came to buy).</summary>
        public async Task Connect(string then = null)
        {
            if (Now != State.Alone) return;
            int mine = ++attempt;
            Now = State.Pairing; Problem = null; Code = null; openWhenConnected = then; Changed?.Invoke();
            var lines = await Form("/api/mac/pair", ("machine", Store.MachineHash()), ("name", Environment.MachineName), ("from", Edition.Venue));
            if (mine != attempt) return;
            if (lines == null || !lines.TryGetValue("CODE", out var code) || !lines.TryGetValue("SECRET", out var secret) || !lines.TryGetValue("URL", out var page) || !page.StartsWith("https://", StringComparison.Ordinal))
            {
                End(lines != null && lines.TryGetValue("ERROR", out var why) && why == "busy" ? T("Too many requests just now. Try again in a minute.") : T("No answer from slashtype.co. Check your internet connection and try again."));
                return;
            }
            Code = code; CodePage = page; Changed?.Invoke();
            Browser.Open(page);
            var until = DateTime.UtcNow.AddMinutes(20);
            while (DateTime.UtcNow < until)
            {
                await Task.Delay(3000);
                if (mine != attempt) return;
                var answer = await Form("/api/mac/pair/poll", ("secret", secret));
                if (mine != attempt) return;
                if (answer == null || !answer.TryGetValue("STATE", out var state) || state == "waiting") continue;
                if (state == "ready" && answer.TryGetValue("KEY", out var key)) { await Join(key); return; }
                break;
            }
            End(T("That code is no longer active. Start again for a new one."));
        }

        public void CancelConnect() { if (Now == State.Pairing) { attempt++; End(null); } }
        private void End(string problem) { Now = State.Alone; Code = null; Problem = problem; Changed?.Invoke(); }

        private async Task Join(string key)
        {
            var body = new Dictionary<string, object> { ["key"] = key, ["machine"] = Store.MachineHash(), ["name"] = Environment.MachineName, ["appVersion"] = Edition.Version, ["os"] = Store.OsVersion() };
            var (status, d) = await Call(HttpMethod.Post, "/api/mac/connect", body);
            if (status != 200 || !(Json.Str(d, "token") is string token)) { End(Site(Json.Str(d, "error")) ?? T("This PC could not be connected. Try again.")); return; }
            connection = new Connection { Server = Home, Token = token, Email = Json.Str(d, "email") };
            SaveConnection();
            Now = State.Connected; Code = null; version = -1; cloud.Clear();
            Log.Write("connected");
            Changed?.Invoke();
            await Status();
            await Poll();
            if (openWhenConnected != null) { var page = openWhenConnected; openWhenConnected = null; await Open(page); }
        }

        /// <summary>A page of the account on the website, already signed in.</summary>
        public async Task Open(string page)
        {
            if (connection == null) { Browser.Open(Home + page); return; }
            var (status, d) = await Call(HttpMethod.Post, "/api/mac/open", new Dictionary<string, object> { ["page"] = page });
            Browser.Open(status == 200 && Json.Str(d, "url") is string url && url.StartsWith("https://", StringComparison.Ordinal) ? url : Home + page);
        }

        /// <summary>The unlimited library: the plan page, after connecting this PC when it is not yet.</summary>
        public Task Upgrade() => connection != null ? Open("/app/plan") : Connect("/app/plan");

        /// <summary>This PC forgets the account and its snippets; what it held on its own stays.</summary>
        public void Forget()
        {
            connection = null; version = -1; cloud.Clear(); uses.Clear(); days.Clear(); Tier = "free"; SnippetLimit = Rules.FreeSnippets; Now = State.Alone; Synced = null;
            foreach (var f in new[] { "connection.dat", "library.dat", "uses.dat" }) Store.Remove(f);
            Log.Write("disconnected");
            Tell(true);
        }
    }

    internal static class Browser
    {
        public static void Open(string url)
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception e) { Log.Write("could not open a page: " + e.GetType().Name); }
        }
    }
}
