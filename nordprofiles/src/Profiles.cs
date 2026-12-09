using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace NordProfiles
{
    internal sealed class Profile
    {
        internal const string HostPattern = @"[a-z]{2}[0-9]+\.nordvpn\.com";
        private static readonly Regex FilePattern = new Regex(
            @"^(" + HostPattern + @")\.(tcp|udp)(?:[0-9]{1,5}|_2\.6)?\.ovpn$", RegexOptions.IgnoreCase);
        internal string Host;
        internal string Protocol;
        internal string Country;
        internal string Path;
        internal string Name { get { return Host + "." + Protocol + ".ovpn"; } }

        internal static Profile Parse(string name)
        {
            var match = FilePattern.Match(name);
            return match.Success ? new Profile {
                Host = match.Groups[1].Value.ToLowerInvariant(),
                Protocol = match.Groups[2].Value.ToLowerInvariant(),
                Country = match.Groups[1].Value.Substring(0, 2).ToUpperInvariant()
            } : null;
        }
    }

    internal sealed class Network
    {
        private const string Cdn = "https://downloads.nordcdn.com/configs/files/";
        private const string CountriesUrl = "https://api.nordvpn.com/v1/servers/countries";
        private const int MaxResponse = 8 * 1024 * 1024;
        private const string ProbeUrl = "https://api.nordvpn.com/v1/servers/recommendations?limit=1";

        internal async Task<List<Country>> Countries(IPAddress binding, CancellationToken token)
        {
            return ParseCountries(await Get(CountriesUrl, binding, token));
        }

        internal async Task<List<Profile>> List(Country country, IPAddress binding, CancellationToken token)
        {
            return ParseServers(await Get(CatalogUrl(country), binding, token), country);
        }

        internal static string CatalogUrl(Country country)
        {
            return "https://api.nordvpn.com/v1/servers/recommendations?limit=500&filters%5Bcountry_id%5D=" +
                country.id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        internal static List<Country> ParseCountries(string json)
        {
            var parser = new JavaScriptSerializer { MaxJsonLength = MaxResponse };
            var countries = parser.Deserialize<Country[]>(json);
            return (countries ?? new Country[0])
                .Where(country => country != null && country.id > 0 && !String.IsNullOrWhiteSpace(country.name) &&
                    country.code != null && Regex.IsMatch(country.code, "^[A-Z]{2}$"))
                .GroupBy(country => country.code).Select(group => group.First())
                .OrderBy(country => country.code == "DE" ? 0 : country.code == "US" ? 1 : 2)
                .ThenBy(country => country.name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        internal static List<Profile> ParseServers(string json, Country country)
        {
            var parser = new JavaScriptSerializer { MaxJsonLength = MaxResponse };
            var servers = parser.Deserialize<Server[]>(json);
            var profiles = new Dictionary<string, Profile>();
            foreach (var server in servers ?? new Server[0])
            {
                if (server == null || server.status != "online" || server.technologies == null ||
                    server.locations == null || !server.locations.Any(location => location != null &&
                        location.country != null && location.country.id == country.id)) continue;
                foreach (var tech in server.technologies)
                {
                    if (tech == null || tech.pivot == null || tech.pivot.status != "online") continue;
                    string protocol = tech.identifier == "openvpn_tcp" ? "tcp" : tech.identifier == "openvpn_udp" ? "udp" : null;
                    if (protocol == null) continue;
                    var profile = Profile.Parse(server.hostname + "." + protocol + ".ovpn");
                    if (profile == null) continue;
                    profile.Country = country.code;
                    profiles[profile.Name] = profile;
                }
            }
            return profiles.Values.OrderBy(p => p.Host).ThenBy(p => p.Protocol).ToList();
        }

        internal Task<string> Download(Profile p, IPAddress binding, CancellationToken token)
        {
            return Get(Cdn + "ovpn_" + p.Protocol + "/servers/" + p.Name, binding, token);
        }

        internal async Task<bool> Probe(IPAddress binding, CancellationToken token)
        {
            try { await Get(ProbeUrl, binding, token); return true; }
            catch (WebException ex)
            {
                if (ex.Response != null) ex.Response.Dispose();
                return false;
            }
            catch (IOException) { token.ThrowIfCancellationRequested(); return false; }
            catch (OperationCanceledException) { token.ThrowIfCancellationRequested(); return false; }
        }

        private async Task<string> Get(string url, IPAddress binding, CancellationToken token)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Proxy = null;
            request.AllowAutoRedirect = false;
            request.ConnectionGroupName = Guid.NewGuid().ToString("N");
            request.KeepAlive = false;
            if (binding != null) request.ServicePoint.BindIPEndPointDelegate = (point, endpoint, attempt) =>
            {
                if (endpoint.AddressFamily != binding.AddressFamily || attempt >= 3)
                    throw new SocketException((int)SocketError.AddressNotAvailable);
                return new IPEndPoint(binding, 0);
            };
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                deadline.CancelAfter(18000);
                try
                {
                    using (deadline.Token.Register(request.Abort))
                    using (var response = (HttpWebResponse)await request.GetResponseAsync().ConfigureAwait(false))
                    using (var input = response.GetResponseStream())
                    using (var content = new MemoryStream())
                    {
                        if (response.StatusCode != HttpStatusCode.OK)
                            throw new WebException("NordVPN HTTP " + (int)response.StatusCode);
                        var buffer = new byte[8192];
                        int read;
                        while ((read = await input.ReadAsync(buffer, 0, buffer.Length, deadline.Token).ConfigureAwait(false)) != 0)
                        {
                            if (content.Length + read > MaxResponse) throw new InvalidDataException("NordVPN yanıtı çok büyük.");
                            content.Write(buffer, 0, read);
                        }
                        return Encoding.UTF8.GetString(content.ToArray());
                    }
                }
                catch (WebException) { token.ThrowIfCancellationRequested(); throw; }
                finally
                {
                    request.ServicePoint.CloseConnectionGroup(request.ConnectionGroupName);
                    if (binding != null) request.ServicePoint.BindIPEndPointDelegate = null;
                }
            }
        }

        public sealed class Server
        {
            public string hostname { get; set; }
            public string status { get; set; }
            public Technology[] technologies { get; set; }
            public Location[] locations { get; set; }
        }
        public sealed class Location { public Country country { get; set; } }
        public sealed class Technology
        {
            public string identifier { get; set; }
            public Status pivot { get; set; }
        }
        public sealed class Status { public string status { get; set; } }
    }

    public sealed class Country
    {
        public int id { get; set; }
        public string code { get; set; }
        public string name { get; set; }
        public override string ToString()
        {
            return (code == "DE" ? "Almanya" : code == "US" ? "Amerika Birleşik Devletleri" : name) + " (" + code + ")";
        }
    }

    internal sealed class ProfileStore
    {
        internal const string PinnedCa = "i1pJXbSYpsLIynr2rkpc32XmidBsvsywJFPJHDGR4v8=";
        private static readonly Regex Inline = new Regex(
            @"(?m)^<(ca|tls-auth|tls-crypt)>[ \t]*\r?\n([\s\S]*?)^</\1>[ \t]*(?:\r?\n|$)");
        private static readonly Regex Certificate = new Regex(
            @"^\s*-----BEGIN CERTIFICATE-----\s+([A-Za-z0-9+/=\s]+)-----END CERTIFICATE-----\s*$");
        private static readonly Regex StaticKey = new Regex(
            @"^\s*(?:#[^\r\n]*\r?\n\s*)*-----BEGIN OpenVPN Static key V1-----\s+([0-9a-fA-F\s]+)-----END OpenVPN Static key V1-----\s*$");
        private static readonly Regex Option = new Regex(
            @"^(?:client|dev tun|auth-user-pass|pull|nobind|persist-key|persist-tun|ping-timer-rem|remote-random|pull-filter ignore ""auth-token""|remote-cert-tls server|mute-replay-warnings|fast-io|auth-nocache|(?:ping|ping-restart|reneg-sec|verb|hand-window|connect-retry-max|key-direction|mssfix|tun-mtu|tun-mtu-extra) [0-9]{1,6}|(?:explicit-exit-notify)(?: [0-9]{1,2})?|resolv-retry (?:infinite|[0-9]{1,6})|tls-version-min 1\.[23]|(?:auth|cipher|data-ciphers|data-ciphers-fallback) [A-Za-z0-9:_-]+|compress(?: stub(?:-v2)?)?|comp-lzo (?:no|yes|adaptive))$");
        internal readonly string Data;
        private readonly string cache;
        private readonly string shipped;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();
        private readonly Dictionary<string, Result> results;
        private readonly object resultLock = new object();

        internal ProfileStore(string data, string shipped)
        {
            Data = data;
            this.shipped = shipped;
            cache = System.IO.Path.Combine(data, "profiles");
            Directory.CreateDirectory(cache);
            try { results = json.Deserialize<Dictionary<string, Result>>(File.ReadAllText(ResultsPath)); }
            catch (IOException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            if (results == null) results = new Dictionary<string, Result>();
        }

        private string ResultsPath { get { return System.IO.Path.Combine(Data, "results.json"); } }
        private string CountriesPath { get { return System.IO.Path.Combine(Data, "countries.json"); } }

        internal List<Country> Countries(string bundled)
        {
            foreach (string path in new[] { CountriesPath, bundled })
            {
                try
                {
                    var countries = Network.ParseCountries(File.ReadAllText(path));
                    if (countries.Count > 0) return countries;
                }
                catch (IOException) { }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
            }
            return new List<Country> {
                new Country { id = 81, code = "DE", name = "Germany" },
                new Country { id = 228, code = "US", name = "United States" }
            };
        }

        internal void SaveCountries(List<Country> countries)
        {
            if (countries.Count > 0) WriteAtomic(CountriesPath, json.Serialize(countries));
        }

        internal Result GetResult(Profile p)
        {
            lock (resultLock)
            {
                Result result;
                return results.TryGetValue(p.Name, out result) ? result : null;
            }
        }

        internal void SetResult(Profile p, string status)
        {
            lock (resultLock)
            {
                Result record = CopyResult(p);
                record.Status = status;
                record.At = DateTime.UtcNow;
                if (Result.IsFailure(status))
                {
                    record.LastFailure = status;
                    record.LastFailureAt = record.At;
                }
                WriteResult(p.Name, record);
            }
        }

        internal void Remove(Profile p)
        {
            lock (resultLock)
            {
                Result record = CopyResult(p);
                record.Removed = true;
                File.Delete(System.IO.Path.Combine(cache, p.Name));
                WriteResult(p.Name, record);
            }
        }

        private Result CopyResult(Profile p)
        {
            Result original = GetResult(p);
            return original == null ? new Result() : new Result {
                Status = original.Status, At = original.At, Removed = original.Removed,
                LastFailure = Result.IsFailure(original.LastFailure) ? original.LastFailure :
                    (Result.IsFailure(original.Status) ? original.Status : null),
                LastFailureAt = Result.IsFailure(original.LastFailure) ? original.LastFailureAt :
                    (Result.IsFailure(original.Status) ? (DateTime?)original.At : null)
            };
        }

        private void WriteResult(string key, Result value)
        {
            var snapshot = new Dictionary<string, Result>(results);
            snapshot[key] = value;
            WriteAtomic(ResultsPath, json.Serialize(snapshot));
            results[key] = value;
        }

        internal bool IsProfileDirectory(string directory)
        {
            string fullPath = System.IO.Path.GetFullPath(directory);
            return new[] { shipped, cache }.Any(path =>
                fullPath.Equals(System.IO.Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));
        }

        internal IEnumerable<Profile> Local()
        {
            var all = new Dictionary<string, Profile>();
            foreach (string directory in new[] { shipped, cache })
            {
                if (!Directory.Exists(directory)) continue;
                foreach (var path in Directory.EnumerateFiles(directory, "*.ovpn"))
                {
                    var p = Profile.Parse(System.IO.Path.GetFileName(path));
                    if (p == null) continue;
                    Result result = GetResult(p);
                    if (result != null && result.Removed) continue;
                    p.Path = path;
                    all[p.Name] = p;
                }
            }
            return all.Values.OrderBy(p => p.Host).ThenBy(p => p.Protocol);
        }

        internal void Save(Profile p, string content)
        {
            content = Validate(p, content);
            string path = System.IO.Path.Combine(cache, p.Name);
            WriteAtomic(path, content);
            lock (resultLock)
            {
                Result record = CopyResult(p);
                if (record.Removed)
                {
                    record.Removed = false;
                    WriteResult(p.Name, record);
                }
            }
            p.Path = path;
        }

        internal static string Read(Stream stream)
        {
            const int limit = 65536;
            var buffer = new byte[limit + 1];
            int used = 0;
            while (used < buffer.Length)
            {
                int count = stream.Read(buffer, used, buffer.Length - used);
                if (count == 0) break;
                used += count;
            }
            if (used > limit) throw new InvalidDataException("Profil dosyası çok büyük.");
            return new UTF8Encoding(false, true).GetString(buffer, 0, used).TrimStart('\uFEFF');
        }

        internal int Import(string path)
        {
            if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                var p = Profile.Parse(System.IO.Path.GetFileName(path));
                if (p == null) throw new InvalidDataException("NordVPN profil dosya adı bekleniyor.");
                using (var input = File.OpenRead(path)) Save(p, Read(input));
                return 1;
            }
            using (var archive = ZipFile.OpenRead(path))
            {
                int count = 0;
                foreach (var entry in archive.Entries)
                {
                    var p = Profile.Parse(entry.Name);
                    if (p == null || entry.Length > 65536) continue;
                    try { using (var input = entry.Open()) Save(p, Read(input)); count++; }
                    catch (InvalidDataException) { }
                    catch (DecoderFallbackException) { }
                }
                return count;
            }
        }

        internal static string Validate(Profile p, string content)
        {
            if (content.Length > 65536 || content.Any(c => c > 126 || (c < 32 && c != '\r' && c != '\n' && c != '\t')))
                throw new InvalidDataException("Profilde desteklenmeyen karakter veya boyut.");
            var output = new StringBuilder();
            int ca = 0, key = 0, remote = 0, proto = 0, auth = 0;
            string options = Inline.Replace(content, m =>
            {
                if (m.Groups[1].Value == "ca")
                {
                    var cert = Certificate.Match(m.Groups[2].Value);
                    if (!cert.Success) throw new InvalidDataException("Geçersiz CA sertifikası.");
                    using (var sha = SHA256.Create())
                        if (Convert.ToBase64String(sha.ComputeHash(Convert.FromBase64String(cert.Groups[1].Value))) != PinnedCa)
                            throw new InvalidDataException("NordVPN CA sertifikası eşleşmedi.");
                    ca++;
                }
                else
                {
                    var match = StaticKey.Match(m.Groups[2].Value);
                    if (!match.Success || Regex.Replace(match.Groups[1].Value, @"\s", "").Length != 512)
                        throw new InvalidDataException("Geçersiz TLS anahtarı.");
                    key++;
                }
                output.AppendLine(m.Value.TrimEnd());
                return "";
            });
            bool client = false, tun = false, legacyCipher = false, dataCiphers = false;
            foreach (string raw in options.Split('\n'))
            {
                string line = Regex.Replace(raw.Trim(), @"[ \t]+", " ");
                if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
                if (line.StartsWith("remote ", StringComparison.Ordinal))
                {
                    var parts = line.Split(' ');
                    IPAddress ip;
                    int port;
                    if (parts.Length != 3 || (parts[1] != p.Host && (!IPAddress.TryParse(parts[1], out ip) || ip.ToString() != parts[1]))
                        || !int.TryParse(parts[2], out port) || port < 1 || port > 65535)
                        throw new InvalidDataException("Profilin sunucu adresi geçersiz.");
                    remote++;
                }
                else if (line.StartsWith("proto ", StringComparison.Ordinal))
                {
                    if (line != "proto " + p.Protocol && !(p.Protocol == "tcp" && line == "proto tcp-client"))
                        throw new InvalidDataException("Profil protokolü uyuşmuyor.");
                    proto++;
                }
                else if (line.StartsWith("verify-x509-name ", StringComparison.Ordinal))
                {
                    if (line != "verify-x509-name CN=" + p.Host &&
                        line != "verify-x509-name " + p.Host + " name")
                        throw new InvalidDataException("Profilin sertifika adı uyuşmuyor.");
                    continue;
                }
                else if (line != "allow-compression no" && !Option.IsMatch(line))
                    throw new InvalidDataException("Profilde desteklenmeyen ayar: " + line.Split(' ')[0]);
                if (line == "client") client = true;
                if (line == "dev tun") tun = true;
                if (line == "auth-user-pass") auth++;
                if (line == "cipher AES-256-CBC") legacyCipher = true;
                if (line.StartsWith("data-ciphers ")) dataCiphers = true;
                if (line == "remote-cert-tls server" || line == "allow-compression no" || line == "compress" ||
                    line.StartsWith("compress ") || line.StartsWith("comp-lzo ")) continue;
                if (p.Protocol == "tcp" && line.StartsWith("explicit-exit-notify")) continue;
                output.AppendLine(line);
            }
            var invalidSettings = new[] {
                client ? null : "client",
                tun ? null : "dev tun",
                ca == 1 ? null : "ca",
                key == 1 ? null : "tls-auth / tls-crypt",
                remote > 0 ? null : "remote",
                proto == 1 ? null : "proto",
                auth == 1 ? null : "auth-user-pass"
            }.Where(setting => setting != null).ToArray();
            if (invalidSettings.Length > 0)
                throw new InvalidDataException("Eksik veya yinelenen NordVPN profil ayarları: " + String.Join(", ", invalidSettings) + ".");
            if (legacyCipher && !dataCiphers)
                output.AppendLine("data-ciphers AES-256-GCM:AES-128-GCM:AES-256-CBC");
            output.AppendLine("remote-cert-tls server");
            output.AppendLine("verify-x509-name " + p.Host + " name");
            output.AppendLine("allow-compression no");
            return output.ToString();
        }

        internal static void WriteAtomic(string path, string text)
        {
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, text, new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    public sealed class Result
    {
        internal const string Success = "Başarılı";
        internal const string HttpsWarning = "HTTPS erişilemedi";
        public string Status { get; set; }
        public DateTime At { get; set; }
        public string LastFailure { get; set; }
        public DateTime? LastFailureAt { get; set; }
        public bool Removed { get; set; }

        internal bool HasTest { get { return !String.IsNullOrEmpty(Status); } }
        internal bool NeedsDownloadConfirmation { get { return IsFailure(Status) && Status != "Kimlik doğrulama hatası"; } }
        internal static bool IsSuccess(string status) { return status == Success || status == HttpsWarning; }
        internal static bool IsFailure(string status) { return !String.IsNullOrEmpty(status) && !IsSuccess(status); }
    }
}
