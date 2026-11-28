using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NordProfiles
{
    internal sealed class Credentials
    {
        internal readonly string User;
        internal readonly string Password;
        private Credentials(string user, string password) { User = user; Password = password; }
        private const string Target = "NordProfiles.Windows.ServiceCredentials";

        internal static void Save(string user, string password)
        {
            if (!Valid(user) || !Valid(password)) throw new ArgumentException("Kullanıcı adı ve parola alanlarını kontrol edin.");
            byte[] bytes = Encoding.Unicode.GetBytes(password);
            IntPtr buffer = Marshal.AllocHGlobal(bytes.Length);
            try
            {
                Marshal.Copy(bytes, 0, buffer, bytes.Length);
                var entry = new Entry { Type = 1, TargetName = Target, UserName = user, Blob = buffer,
                    Size = (uint)bytes.Length, Persist = 2 };
                if (!CredWrite(ref entry, 0)) throw new Win32Exception();
            }
            finally
            {
                Array.Clear(bytes, 0, bytes.Length);
                Marshal.Copy(bytes, 0, buffer, bytes.Length);
                Marshal.FreeHGlobal(buffer);
            }
        }

        internal static Credentials Load()
        {
            IntPtr address;
            if (!CredRead(Target, 1, 0, out address))
            {
                if (Marshal.GetLastWin32Error() == 1168) return null;
                throw new Win32Exception();
            }
            try
            {
                var entry = (Entry)Marshal.PtrToStructure(address, typeof(Entry));
                return new Credentials(entry.UserName, Marshal.PtrToStringUni(entry.Blob, (int)entry.Size / 2));
            }
            finally { CredFree(address); }
        }

        internal static void Forget()
        {
            if (!CredDelete(Target, 1, 0) && Marshal.GetLastWin32Error() != 1168) throw new Win32Exception();
        }

        private static bool Valid(string value)
        {
            return !String.IsNullOrWhiteSpace(value) && value.Length <= 192 &&
                value.IndexOfAny(new[] { '\0', '\r', '\n' }) < 0;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct Entry
        {
            internal uint Flags, Type;
            internal string TargetName, Comment;
            internal System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            internal uint Size;
            internal IntPtr Blob;
            internal uint Persist, AttributeCount;
            internal IntPtr Attributes;
            internal string TargetAlias, UserName;
        }
        [DllImport("advapi32", EntryPoint = "CredWriteW", SetLastError = true)]
        private static extern bool CredWrite(ref Entry entry, uint flags);
        [DllImport("advapi32", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredRead(string target, uint type, uint flags, out IntPtr address);
        [DllImport("advapi32", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredDelete(string target, uint type, uint flags);
        [DllImport("advapi32")]
        private static extern void CredFree(IntPtr address);
    }

    internal sealed class Tunnel : IDisposable
    {
        private readonly Process process;
        private readonly object writeLock = new object();
        private readonly TaskCompletionSource<IPAddress> connected = new TaskCompletionSource<IPAddress>();
        private readonly TaskCompletionSource<bool> held = new TaskCompletionSource<bool>();
        private readonly string directory;
        private TcpClient client;
        private StreamWriter writer;
        private Task management;
        internal readonly Profile Profile;
        private volatile bool disposed;
        internal bool Running
        {
            get
            {
                try { return !disposed && !process.HasExited; }
                catch (InvalidOperationException) { return false; }
            }
        }
        private volatile IPAddress address;
        internal IPAddress Address { get { return address; } }

        private Tunnel(Process process, string directory, Profile profile)
        {
            this.process = process;
            this.directory = directory;
            Profile = profile;
        }

        internal static string EnginePath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "OpenVPN", "bin", "openvpn.exe"); }
        }

        internal static Tunnel Launch(Profile profile, string testDirectory = null)
        {
            if (!File.Exists(EnginePath))
                throw new FileNotFoundException("OpenVPN Community Edition kurulu olmalı. OpenVPN ve Windows ağ sürücüsünü resmi kurucuyla yükleyin.");
            string config;
            using (var input = File.OpenRead(profile.Path)) config = ProfileStore.Validate(profile, ProfileStore.Read(input));
            string sessionDir = Path.Combine(testDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "NordProfiles-session-" + Guid.NewGuid().ToString("N"));
            CreateSessionDirectory(sessionDir, testDirectory != null);
            try
            {
                string identity = "nordprofiles-" + Secret();
                File.WriteAllText(Path.Combine(sessionDir, "profile.ovpn"), config + "echo " + identity + "\n");
                var portProbe = new TcpListener(IPAddress.Loopback, 0);
                portProbe.Start();
                int port = ((IPEndPoint)portProbe.LocalEndpoint).Port;
                portProbe.Stop();
                string secret = Secret();
                File.WriteAllText(Path.Combine(sessionDir, "management.key"), secret + "\n", new UTF8Encoding(false));
                var start = new ProcessStartInfo(EnginePath,
                    "--config profile.ovpn --management 127.0.0.1 " + port + " management.key" +
                    " --management-hold --management-query-passwords --auth-retry none" +
                    " --script-security 1 --redirect-gateway def1 --log connection.log") {
                    WorkingDirectory = sessionDir, CreateNoWindow = true, UseShellExecute = false
                };
                var tunnel = new Tunnel(Process.Start(start), sessionDir, profile);
                tunnel.Port = port;
                tunnel.ManagementSecret = secret;
                tunnel.ManagementIdentity = identity;
                return tunnel;
            }
            catch { RemoveDirectory(sessionDir); throw; }
        }

        private int Port;
        private string ManagementSecret;
        private string ManagementIdentity;
        private volatile string managementStage = "socket";

        private static string Secret()
        {
            var bytes = new byte[32];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            return Convert.ToBase64String(bytes);
        }

        private static void CreateSessionDirectory(string path, bool test)
        {
            if (test) { Directory.CreateDirectory(path); return; }
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(true, false);
            var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            security.SetOwner(administrators);
            foreach (var account in new[] { administrators, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null) })
                security.AddAccessRule(new FileSystemAccessRule(account, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            Directory.CreateDirectory(path, security);
        }

        internal async Task<IPAddress> WaitConnected(Credentials credentials, CancellationToken cancellation)
        {
            management = Task.Run(() => Manage(credentials, cancellation));
            ObserveManagement(management);
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                var wait = Task.Delay(TimeSpan.FromSeconds(25), deadline.Token);
                if (await Task.WhenAny(connected.Task, wait).ConfigureAwait(false) == connected.Task)
                {
                    deadline.Cancel();
                    return await connected.Task.ConfigureAwait(false);
                }
                cancellation.ThrowIfCancellationRequested();
                throw new TimeoutException("OpenVPN bağlantısı zaman aşımına uğradı.");
            }
        }

        internal async Task VerifyManagementHold()
        {
            management = Task.Run(() => Manage(null, CancellationToken.None));
            if (await Task.WhenAny(held.Task, management, Task.Delay(5000)).ConfigureAwait(false) == held.Task)
                return;
            if (management.IsFaulted) await management.ConfigureAwait(false);
            throw new IOException("OpenVPN management hold could not be verified (" + managementStage + ").");
        }

        private void ObserveManagement(Task task)
        {
            task.ContinueWith(finished =>
            {
                address = null;
                if (finished.IsFaulted) connected.TrySetException(finished.Exception.GetBaseException());
                else connected.TrySetException(new IOException("OpenVPN oturumu kapandı."));
            }, TaskScheduler.Default);
        }

        private void Manage(Credentials credentials, CancellationToken token)
        {
            TcpClient candidate;
            Thread.Sleep(350);
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (!Running)
                {
                    string details = ReadFailure();
                    if (details.IndexOf("AUTH_FAILED", StringComparison.OrdinalIgnoreCase) >= 0) throw new AuthenticationFailed();
                    throw new IOException("OpenVPN işlemi kapandı. " + details);
                }
                candidate = new TcpClient(AddressFamily.InterNetwork);
                lock (writeLock) client = candidate;
                try
                {
                    var connection = candidate.BeginConnect(IPAddress.Loopback, Port, null, null);
                    using (var complete = connection.AsyncWaitHandle)
                    {
                        if (complete.WaitOne(450))
                        {
                            candidate.EndConnect(connection);
                            break;
                        }
                    }
                    candidate.Close();
                }
                catch (SocketException ex)
                {
                    candidate.Close();
                    if (ex.SocketErrorCode != SocketError.ConnectionRefused) throw;
                }
                Thread.Sleep(100);
            }
            using (var stream = candidate.GetStream())
            using (var reader = new StreamReader(stream, new UTF8Encoding(false)))
            using (var output = new StreamWriter(stream, new UTF8Encoding(false)) { NewLine = "\n", AutoFlush = true })
            {
                lock (writeLock) writer = output;
                managementStage = "password prompt";
                const string prompt = "ENTER PASSWORD:";
                for (int i = 0; i < prompt.Length; i++)
                    if (reader.Read() != prompt[i])
                        throw new IOException("OpenVPN yönetim parola istemi geçersiz.");
                Send(ManagementSecret);
                managementStage = "password confirmation";
                string line;
                bool authenticated = false;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.EndsWith("SUCCESS: password is correct", StringComparison.Ordinal))
                    {
                        authenticated = true;
                        break;
                    }
                    if (line.Contains("ERROR: bad password")) break;
                }
                if (!authenticated) throw new IOException("OpenVPN yönetim parolasını kabul etmedi.");
                Send("echo all");
                managementStage = "child identification";
                bool verified = false;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.EndsWith("," + ManagementIdentity, StringComparison.Ordinal)) verified = true;
                    if (line == "END") break;
                }
                if (!verified) throw new IOException("OpenVPN yönetim bağlantısı doğrulanamadı.");
                managementStage = "state subscription";
                Send("state on");
                if (credentials != null) Send("hold release");
                else Send("hold");
                while ((line = reader.ReadLine()) != null)
                {
                    if (line == "SUCCESS: hold=1" || line.StartsWith(">HOLD:", StringComparison.Ordinal)) held.TrySetResult(true);
                    if (line.StartsWith(">PASSWORD:Verification Failed", StringComparison.Ordinal) ||
                        line.IndexOf("AUTH_FAILED", StringComparison.Ordinal) >= 0)
                        throw new AuthenticationFailed();
                    if (credentials != null && line.StartsWith(">PASSWORD:Need 'Auth'", StringComparison.Ordinal))
                    {
                        Send("username \"Auth\" " + Quote(credentials.User));
                        Send("password \"Auth\" " + Quote(credentials.Password));
                    }
                    if (!line.StartsWith(">STATE:", StringComparison.Ordinal)) continue;
                    var fields = line.Split(',');
                    IPAddress ip;
                    if (fields.Length > 3 && fields[1] == "CONNECTED" && IPAddress.TryParse(fields[3], out ip))
                    {
                        address = ip;
                        connected.TrySetResult(ip);
                    }
                    else if (fields.Length > 1) address = null;
                }
            }
        }

        private string ReadFailure()
        {
            try
            {
                var log = Path.Combine(directory, "connection.log");
                if (!File.Exists(log) || new FileInfo(log).Length > 200000) return "";
                foreach (string line in File.ReadAllLines(log))
                {
                    if (line.Contains("AUTH_FAILED")) return "AUTH_FAILED";
                    if (line.Contains("Options error")) return "Profil ayarları OpenVPN motoruyla uyumlu değil.";
                    if (line.Contains("TAP") || line.Contains("DCO")) return "OpenVPN ağ sürücüsünü kontrol edin.";
                }
            }
            catch (IOException) { }
            return "";
        }

        private static string Quote(string value)
        {
            return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        private void Send(string line)
        {
            lock (writeLock) if (writer != null) writer.WriteLine(line);
        }

        internal async Task Stop()
        {
            try { Send("signal SIGTERM"); }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            bool exited = await Task.Run(() => process.WaitForExit(4000)).ConfigureAwait(false);
            if (!exited)
            {
                try { process.Kill(); }
                catch (InvalidOperationException) { }
                if (!await Task.Run(() => process.WaitForExit(4000)).ConfigureAwait(false))
                    throw new IOException("Önceki OpenVPN işlemi kapanmadı.");
            }
            Dispose();
        }

        public void Dispose()
        {
            lock (writeLock)
            {
                if (disposed) return;
                disposed = true;
                address = null;
                writer = null;
                if (client != null) client.Close();
            }
            if (management == null || management.IsCompleted) process.Dispose();
            else management.ContinueWith(task => process.Dispose(), TaskScheduler.Default);
            RemoveDirectory(directory);
        }

        private static void RemoveDirectory(string directory)
        {
            foreach (string name in new[] { "management.key", "profile.ovpn", "connection.log" })
            {
                try { File.Delete(Path.Combine(directory, name)); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            try { Directory.Delete(directory); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

    }

    internal sealed class AuthenticationFailed : Exception
    {
        internal AuthenticationFailed() : base("NordVPN servis kullanıcı adı veya parolası reddedildi.") { }
    }
}
