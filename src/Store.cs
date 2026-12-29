using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using static Slashtype.Words;

namespace Slashtype
{
    internal sealed class Snippet
    {
        public string Id, Keyword, Name = "", Text;
        public int Uses;
        /// <summary>On this PC only: made without an account, or not taken by the library yet.</summary>
        public bool Local;

        public Snippet WithText(string text) => new Snippet { Id = Id, Keyword = Keyword, Name = Name, Text = text, Uses = Uses, Local = Local };

        public Dictionary<string, object> ToJson() => new Dictionary<string, object> { ["id"] = Id, ["keyword"] = Keyword, ["name"] = Name, ["text"] = Text, ["uses"] = Uses };
        public static Snippet From(object value, bool local)
        {
            var d = value as Dictionary<string, object>;
            return d == null ? null : new Snippet { Id = Json.Str(d, "id"), Keyword = Json.Str(d, "keyword") ?? "", Name = Json.Str(d, "name") ?? "", Text = Json.Str(d, "text") ?? "", Uses = Json.Int(d, "uses"), Local = local };
        }
    }

    internal sealed class Connection { public string Server, Token, Email; }

    internal static class Json
    {
        private static JavaScriptSerializer New() => new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        public static Dictionary<string, object> Read(string text)
        {
            try { return New().DeserializeObject(text) as Dictionary<string, object>; } catch (Exception) { return null; }
        }
        public static string Write(object value) => New().Serialize(value);
        public static string Str(Dictionary<string, object> d, string key) => d != null && d.TryGetValue(key, out var v) ? v as string : null;
        public static bool Bool(Dictionary<string, object> d, string key, bool otherwise = false) => d != null && d.TryGetValue(key, out var v) && v is bool b ? b : otherwise;
        public static int Int(Dictionary<string, object> d, string key) => (int)Long(d, key);
        public static long Long(Dictionary<string, object> d, string key)
        {
            if (d == null || !d.TryGetValue(key, out var v) || v == null) return 0;
            try { return Convert.ToInt64(v); } catch (Exception) { return 0; }
        }
        public static IEnumerable<object> List(Dictionary<string, object> d, string key) =>
            d != null && d.TryGetValue(key, out var v) && v is IEnumerable list && !(v is string) ? list.Cast<object>() : Enumerable.Empty<object>();
    }

    /// <summary>
    /// What Slashtype keeps on this PC, under %LOCALAPPDATA%\Slashtype. The snippets and the PC's own token are encrypted
    /// for the Windows user (DPAPI), so another account on the PC, or someone with the disk, cannot read them.
    /// </summary>
    internal static class Store
    {
        public static readonly string Folder = Environment.GetEnvironmentVariable("SLASHTYPE_HOME") is string home && home.Length > 0
            ? home : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Slashtype");
        private static readonly byte[] Purpose = Encoding.UTF8.GetBytes("Slashtype");
        private static readonly object Gate = new object();

        public static Dictionary<string, object> ReadSecret(string name)
        {
            lock (Gate)
                try { return Json.Read(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(Path.Combine(Folder, name)), Purpose, DataProtectionScope.CurrentUser))); }
                catch (Exception) { return null; }
        }
        public static void WriteSecret(string name, object value) =>
            WriteBytes(name, ProtectedData.Protect(Encoding.UTF8.GetBytes(Json.Write(value)), Purpose, DataProtectionScope.CurrentUser));
        public static Dictionary<string, object> Read(string name)
        {
            lock (Gate) try { return Json.Read(File.ReadAllText(Path.Combine(Folder, name))); } catch (Exception) { return null; }
        }
        public static void Write(string name, object value) => WriteBytes(name, Encoding.UTF8.GetBytes(Json.Write(value)));
        public static void Remove(string name) { lock (Gate) try { File.Delete(Path.Combine(Folder, name)); } catch (Exception) { } }

        /// <summary>Written beside, then swapped in, so a power cut never leaves half a library.</summary>
        private static void WriteBytes(string name, byte[] bytes)
        {
            lock (Gate)
                try
                {
                    Directory.CreateDirectory(Folder);
                    string path = Path.Combine(Folder, name), next = path + ".new";
                    File.WriteAllBytes(next, bytes);
                    if (File.Exists(path)) File.Replace(next, path, null); else File.Move(next, path);
                }
                catch (Exception e) { Log.Write("could not save " + name + ": " + e.GetType().Name); }
        }

        /// <summary>One PC and Windows user, as a hash: the website never sees the PC's own identifier.</summary>
        public static string MachineHash()
        {
            string id = null;
            try
            {
                using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography")) id = key?.GetValue("MachineGuid") as string;
            }
            catch (Exception) { }
            id = "slashtype-windows:" + (id ?? Environment.MachineName) + ":" + Environment.UserName;
            using (var sha = SHA256.Create()) return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(id)).Select(b => b.ToString("x2")));
        }

        public static string OsVersion()
        {
            try
            {
                using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    var build = key?.GetValue("CurrentBuildNumber") as string ?? "";
                    int.TryParse(build, out int n);
                    var server = (key?.GetValue("InstallationType") as string ?? "").StartsWith("Server") ? "Windows Server" : n >= 22000 ? "Windows 11" : "Windows 10";
                    return server + " (" + build + ")";
                }
            }
            catch (Exception) { return "Windows"; }
        }
    }

    /// <summary>What happened, never what was typed: no keyword, snippet or clipboard text ever goes in it.</summary>
    internal static class Log
    {
        private static readonly object Gate = new object();
        public static void Write(string line)
        {
            lock (Gate)
                try
                {
                    Directory.CreateDirectory(Store.Folder);
                    var path = Path.Combine(Store.Folder, "Slashtype.log");
                    if (File.Exists(path) && new FileInfo(path).Length > 500_000) File.Delete(path);
                    File.AppendAllText(path, DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss'Z' ") + line + Environment.NewLine);
                }
                catch (Exception) { }
        }
    }

    internal sealed class Settings
    {
        public string Shortcut = "ctrl-alt-slash";
        public bool Paused, Welcomed, StartersMade, Counted, Offered;
        public static readonly Settings Now = Load();
        private static Settings Load()
        {
            var d = Store.Read("settings.json"); var s = new Settings();
            if (d == null) return s;
            s.Shortcut = Json.Str(d, "shortcut") ?? s.Shortcut;
            s.Paused = Json.Bool(d, "paused"); s.Welcomed = Json.Bool(d, "welcomed"); s.StartersMade = Json.Bool(d, "starters"); s.Counted = Json.Bool(d, "counted"); s.Offered = Json.Bool(d, "offered");
            return s;
        }
        public void Save() => Store.Write("settings.json", new Dictionary<string, object> { ["shortcut"] = Shortcut, ["paused"] = Paused, ["welcomed"] = Welcomed, ["starters"] = StartersMade, ["counted"] = Counted, ["offered"] = Offered });
    }

    /// <summary>What differs between the app from the Microsoft Store and the one from the website.</summary>
    internal static class Edition
    {
        public static readonly bool IsStore = Packaged();
        public static string Venue => IsStore ? "microsoft-store" : "windows";
        public static readonly string Version = typeof(Edition).Assembly.GetName().Version.ToString(3);
        private static bool Packaged()
        {
            int length = 0;
            try { return Native.GetCurrentPackageFullName(ref length, null) != 15700; } // APPMODEL_ERROR_NO_PACKAGE
            catch (Exception) { return false; }
        }
    }

    internal static class Rules
    {
        public const int FreeSnippets = 20;
        /// <summary>The website's rules for a snippet (keywords.ts), said the same way.</summary>
        public static string Problem(string keyword, string name, string text)
        {
            keyword = keyword.Trim();
            if (keyword.Length == 0) return T("Give the snippet a keyword, such as /sig.");
            if (keyword.Any(char.IsWhiteSpace)) return T("A keyword has no spaces.");
            if (keyword.Length > 64) return T("A keyword is at most {0} characters.", 64);
            if (keyword.Length < 2) return T("Use at least two characters, such as /x, so it does not expand by accident.");
            if (name.Trim().Length > 200) return T("A name is at most {0} characters.", 200);
            if (text.Length == 0) return T("The snippet needs text to type.");
            if (text.Length > 100_000) return T("A snippet is at most {0} characters.", 100_000.ToString("N0", System.Globalization.CultureInfo.CurrentCulture));
            return null;
        }
    }
}
