using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace Slashtype
{
    /// <summary>
    /// Keeps the app from the website current (the Microsoft Store updates its own). Once a day it asks slashtype.co for
    /// the newest version, and installs only a file whose fingerprint was signed with Slashtype's own release key, whose
    /// private half is not on the website: a changed file or a changed page installs nothing.
    /// </summary>
    internal static class Updater
    {
        private const string Modulus = "wx3Cn2704TSesrW3KiA28SqBAia4pqLyeMY8nB/ZEb/jykKWO/sv6sqGhIqbKElCuVZ3fyqH6EBdgaPBkNh+32G9R59kI7W382QIMVxdvJMi9M6CGfghxIRamKlIX8/+EeQCrv/VYvYkGdxsLG/c9S4Au9/0Zskgwm0lbMmG6NKhk6PPaO+mEIAmN5hgLY/I9ns/I6dMXWeGRuEr1L8MEZvMpui4n0Pzf7iZXLJVfHx4OApC3s5kfoDmpTgw9PXN/0OustFL+uF6npqrbJYmTtwogIITs9G/rExThRQtxlo564E/wvC5fdtnPiYAU8y0CogG60UAzdD5ySZB3GVyl+/wF8h0xOyFFoRUWqZ/eddmKbgPFwY0mqLUj7st1DNPQbiXITufQLNT6uztACTJ5Oaa6BuDTdRTfeJbPZLt9Fz2ZFA8JH3gChBLj+diZBFdxhWfE7kseYwMWihhyjKI092He+hLnBe60a+wORHxKcDePfJqfpNtc3EdoEMrAzPL";

        public static async Task Check(Action quit)
        {
            if (Edition.IsStore || Environment.GetEnvironmentVariable("SLASHTYPE_HOME") != null) return;
            try
            {
                using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) })
                {
                    var d = Json.Read(await http.GetStringAsync(Library.Home + "/api/windows/release"));
                    string version = Json.Str(d, "version"), url = Json.Str(d, "url"), sha = Json.Str(d, "sha256"), signature = Json.Str(d, "signature");
                    if (url != null && url.StartsWith("/", StringComparison.Ordinal)) url = Library.Home + url;
                    if (version == null || url == null || sha == null || !Newer(version, Edition.Version) || !url.StartsWith("https://", StringComparison.Ordinal)) return;
                    if (!Signed(version, sha, signature)) { Log.Write("update " + version + ": not signed by Slashtype, left alone"); return; }
                    var bytes = await http.GetByteArrayAsync(url);
                    if (Hash(bytes) != sha.ToLowerInvariant()) { Log.Write("update " + version + ": the file is not the signed one, left alone"); return; }
                    var file = Path.Combine(Path.GetTempPath(), "Slashtype-Setup-" + version + ".exe");
                    File.WriteAllBytes(file, bytes);
                    Log.Write("updating to " + version);
                    Process.Start(new ProcessStartInfo(file, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /BACKGROUND=1") { UseShellExecute = false });
                    quit();
                }
            }
            catch (Exception e) { Log.Write("update check: " + e.GetType().Name); }
        }

        internal static bool Newer(string a, string b) => System.Version.TryParse(a, out var x) && System.Version.TryParse(b, out var y) && x > y;
        private static string Hash(byte[] bytes) { using (var sha = SHA256.Create()) return string.Concat(sha.ComputeHash(bytes).Select(x => x.ToString("x2"))); }

        internal static bool Signed(string version, string sha256, string signature)
        {
            if (string.IsNullOrEmpty(signature)) return false;
            try
            {
                using (var rsa = new RSACng())
                {
                    rsa.ImportParameters(new RSAParameters { Modulus = Convert.FromBase64String(Modulus), Exponent = new byte[] { 1, 0, 1 } });
                    return rsa.VerifyData(Encoding.UTF8.GetBytes(version + "\n" + sha256.ToLowerInvariant()), Convert.FromBase64String(signature), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                }
            }
            catch (Exception) { return false; }
        }
    }
}
