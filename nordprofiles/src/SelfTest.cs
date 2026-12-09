using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;

namespace NordProfiles
{
    internal static class SelfTest
    {
        internal static void Run(string[] args)
        {
            string shipped = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "profiles");
            string temp = Path.Combine(Path.GetTempPath(), "nordprofiles-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                Application.EnableVisualStyles();
                using (var form = new MainWindow(temp))
                {
                    Require(form.BackColor == MainWindow.Background && form.ForeColor == MainWindow.TextColor,
                        "Dark window");
                    string preview = args.FirstOrDefault(a => a.StartsWith("--preview="));
                    if (preview != null)
                    {
                        form.ShowInTaskbar = false;
                        form.Opacity = 0;
                        form.Show();
                        Application.DoEvents();
                        using (var bitmap = new Bitmap(form.Width, form.Height))
                        {
                            form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
                            bitmap.Save(preview.Substring("--preview=".Length), ImageFormat.Png);
                        }
                    }
                }
                var store = new ProfileStore(temp, shipped);
                TestCatalog(store);
                var local = store.Local().ToArray();
                Require(local.Length > 0, "Seed profiles");
                foreach (var p in local)
                {
                    string normalized = ProfileStore.Validate(p, File.ReadAllText(p.Path));
                    Require(normalized == ProfileStore.Validate(p, normalized), "Repeat validation");
                }
                TestIosExport(temp, local);
                var seed = local.First(p => p.Protocol == "tcp");
                string config = File.ReadAllText(seed.Path);
                Reject(seed, config + "\nup malware.exe");
                Reject(seed, config.Replace("auth-user-pass", "auth-user-pass auth.txt"));
                Reject(seed, config.Replace("remote-cert-tls server", "plugin malware.dll"));
                Reject(seed, config.Replace("MIIF", "AAAA"));
                Reject(seed, config.Replace("proto tcp", "proto udp"));
                TestRemoteFallbacks(seed, config);
                Require(Profile.Parse("DE1565.nordvpn.com.tcp_2.6.ovpn").Name == "de1565.nordvpn.com.tcp.ovpn",
                    "Filename normalization");
                Require(Profile.Parse("../de1565.nordvpn.com.tcp.ovpn") == null, "Filename traversal");
                var udp = Profile.Parse("de1565.nordvpn.com.udp.ovpn");
                if (seed.Protocol == "tcp" && seed.Host == udp.Host)
                    ProfileStore.Validate(udp, config.Replace("proto tcp", "proto udp"));
                Require(store.Import(seed.Path) == 1, "Profile import");
                store.SetResult(seed, "Başarılı");
                Require(new ProfileStore(temp, shipped).GetResult(seed).Status == "Başarılı", "Persistent result");
                TestRemoval(store, seed, shipped);
                TestDesktopFeatures(temp, store, local);
                if (args.Contains("--engine") && File.Exists(Tunnel.EnginePath))
                {
                    foreach (var p in new[] { seed, local.First(item => item.Protocol == "udp") })
                    {
                        var tunnel = Tunnel.Launch(p, temp);
                        try { tunnel.VerifyManagementHold().GetAwaiter().GetResult(); }
                        finally { tunnel.Stop().GetAwaiter().GetResult(); }
                    }
                    Console.WriteLine("PASS: real OpenVPN management handshake and sequential TCP/UDP process shutdown.");
                }
                Console.WriteLine("PASS: dark window, " + local.Length + " seed profiles, country filtering, profile removal and failure history.");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                Environment.ExitCode = 1;
            }
            finally
            {
                foreach (string file in Directory.EnumerateFiles(temp, "*", SearchOption.AllDirectories)) File.Delete(file);
                foreach (string dir in Directory.EnumerateDirectories(temp)) Directory.Delete(dir);
                Directory.Delete(temp);
            }
        }

        private static void TestIosExport(string temp, Profile[] local)
        {
            const string authBlock = "<auth-user-pass>\ntest-user\ntest-password\n</auth-user-pass>\n";
            string destination = Path.Combine(temp, "test-ios.ovpn");
            foreach (var profile in local)
            {
                string original = File.ReadAllText(profile.Path);
                ProfileExport.WriteForIos(destination, profile, "test-user", "test-password");
                string exported = File.ReadAllText(destination);
                Require(exported.Contains(authBlock), "iOS export embeds the service credentials");
                var expected = ProfileStore.Validate(profile, original).Replace("\r\n", "\n")
                    .Split('\n').Where(line => line != "ping-timer-rem");
                Require(exported.Replace(authBlock, "auth-user-pass\n") == String.Join("\n", expected),
                    "iOS export removes only ping-timer-rem and replaces auth-user-pass");
                Require(File.ReadAllText(profile.Path) == original, "iOS export preserves the local profile");
            }
            Console.WriteLine("PASS: iOS export for all local profiles with test credentials.");
        }

        private static void TestDesktopFeatures(string temp, ProfileStore store, Profile[] local)
        {
            var folder = new MissingStartupTask();
            Require((object)AutoStart.Find(folder, "ZortVPN-Test") == null, "Missing Windows startup task is unchecked");
            using (var dialog = new SettingsDialog(false, true))
                Require(!dialog.Startup && dialog.CloseToTray, "Settings open when startup is off");
            var favorite = local[0];
            var recent = local[1];
            var preferences = new Preferences(temp);
            Require(!preferences.CloseToTray, "Default close exits");
            preferences.Toggle(favorite);
            preferences.SetCloseToTray(true);
            preferences.RememberSuccessful(recent);
            preferences = new Preferences(temp);
            Require(preferences.CloseToTray && preferences.IsFavorite(favorite) && preferences.LastSuccessful == recent.Name,
                "Settings, favorites and last connection survive restart");
            var ordered = preferences.Order(local, true).ToArray();
            Require(ordered[0].Name == favorite.Name && ordered[1].Name == recent.Name, "Favorites precede last successful connection");
            preferences.Toggle(recent);
            Require(preferences.Order(local, true).First().Name == recent.Name, "Last successful favorite moves to first");
            preferences.Toggle(recent);
            Require(!preferences.IsFavorite(recent), "Favorite can be removed");

            store.SetResult(favorite, Result.HttpsWarning);
            store.SetResult(recent, "Zaman aşımı");
            var result = store.GetResult(favorite);
            Require(Result.IsSuccess(result.Status) && !result.NeedsDownloadConfirmation, "HTTPS warning remains a successful tunnel");
            string zip = Path.Combine(temp, "tested.zip");
            ProfileExport.Write(zip, new[] { favorite, recent }, store);
            using (var archive = System.IO.Compression.ZipFile.OpenRead(zip))
            {
                Require(archive.GetEntry(favorite.Name) != null && archive.GetEntry(recent.Name) == null,
                    "Export contains only successful tunnels");
                using (var reader = new StreamReader(archive.GetEntry("verified-profiles.json").Open()))
                    Require(reader.ReadToEnd().Contains(Result.HttpsWarning), "Export includes tunnel verification evidence");
            }
            using (var offline = Brand.Offline.ToBitmap())
            using (var online = Brand.Online.ToBitmap())
            {
                Color white = offline.GetPixel(5, 5), green = online.GetPixel(5, 5);
                Require(white.R > 220 && green.G > 150 && green.R < 120, "Tray icon colors follow connection state");
            }
        }

        public sealed class MissingStartupTask
        {
            public object GetTask(string name)
            {
                System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(unchecked((int)0x80070002), new IntPtr(-1));
                return null;
            }
        }

        private static void TestRemoteFallbacks(Profile profile, string config)
        {
            string original = config.Split('\n').First(line => line.StartsWith("remote ", StringComparison.Ordinal)).TrimEnd();
            string host = original.Split(' ')[1];
            string first = "remote " + host + " 1231";
            string second = "remote " + host + " 1232";
            string multiple = config.Replace(original, first + "\n" + second + "\nremote-random");
            var endpoints = ProfileStore.Validate(profile, multiple).Split('\n').Select(line => line.TrimEnd())
                .Where(line => line.StartsWith("remote ", StringComparison.Ordinal)).ToArray();
            Require(endpoints.SequenceEqual(new[] { first, second }), "Multiple remote endpoints preserve order");
            Reject(profile, multiple.Replace(second, "remote example.com 1232"));
            Reject(profile, multiple.Replace(second, "remote " + host + " 65536"));
            Reject(profile, config.Replace(original, ""));
        }

        private static void TestCatalog(ProfileStore store)
        {
            string snapshot = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "countries.json");
            var countries = store.Countries(snapshot);
            Require(countries.Count >= 100 && countries[0].code == "DE" && countries[1].code == "US", "Country list and pinned order");
            var country = countries[0];
            Require(Network.CatalogUrl(country).Contains("filters%5Bcountry_id%5D=81"), "Country is in the API request");
            const string german = "{\"hostname\":\"de99.nordvpn.com\",\"status\":\"online\"," +
                "\"locations\":[{\"country\":{\"id\":81}}],\"technologies\":[{\"identifier\":\"openvpn_tcp\"," +
                "\"pivot\":{\"status\":\"online\"}},{\"identifier\":\"openvpn_udp\",\"pivot\":{\"status\":\"offline\"}}]}";
            string american = german.Replace("de99", "us99").Replace("\"id\":81", "\"id\":228");
            var results = Network.ParseServers("[" + american + "," + german + "," + german + "]", country);
            Require(results.Count == 1 && results[0].Host == "de99.nordvpn.com" && results[0].Protocol == "tcp",
                "Country response filtering and deduplication");
            store.SaveCountries(countries);
            Require(store.Countries(snapshot).Count == countries.Count, "Country cache round trip");
        }

        private static void TestRemoval(ProfileStore store, Profile seed, string shipped)
        {
            string resultPath = Path.Combine(store.Data, "results.json");
            File.WriteAllText(resultPath, "{\"" + seed.Name + "\":{\"Status\":\"Zaman aşımı\",\"At\":\"\\/Date(1795810000000)\\/\"}}");
            var restarted = new ProfileStore(store.Data, shipped);
            var cached = restarted.Local().Single(p => p.Name == seed.Name);
            Require(cached.Path != seed.Path && File.Exists(cached.Path), "Cached profile precedes bundled profile");
            restarted.Remove(cached);
            Require(!File.Exists(cached.Path), "Downloaded profile removed from disk");
            restarted = new ProfileStore(store.Data, shipped);
            Require(!restarted.Local().Any(p => p.Name == seed.Name), "Removed seed does not reappear after restart");
            var history = restarted.GetResult(seed);
            Require(history.Status == "Zaman aşımı" && history.NeedsDownloadConfirmation && history.LastFailureAt.HasValue,
                "Previous failed result survives profile removal");
            Require(restarted.Import(seed.Path) == 1 && restarted.Local().Any(p => p.Name == seed.Name),
                "Explicit import restores profile");
            restarted.SetResult(seed, "Başarılı");
            history = new ProfileStore(store.Data, shipped).GetResult(seed);
            Require(history.Status == "Başarılı" && history.LastFailure == "Zaman aşımı" && !history.NeedsDownloadConfirmation,
                "A successful retest keeps previous failure history");
        }

        private static void Reject(Profile profile, string config)
        {
            try { ProfileStore.Validate(profile, config); }
            catch (InvalidDataException) { return; }
            throw new Exception("Invalid profile was accepted");
        }

        private static void Require(bool result, string name)
        {
            if (!result) throw new Exception(name);
        }
    }
}
