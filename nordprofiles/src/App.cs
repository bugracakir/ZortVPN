using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Net;
using System.Runtime.ExceptionServices;

[assembly: AssemblyVersion("0.4.2.0")]
[assembly: AssemblyFileVersion("0.4.2.0")]
[assembly: AssemblyTitle("ZortVPN")]
[assembly: AssemblyProduct("ZortVPN")]

namespace NordProfiles
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            if (args.Length > 0 && args[0] == "--self-test") { SelfTest.Run(args); return; }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool first;
            bool startup = args.Contains("--startup");
            using (var reveal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ZortVPN.Reveal"))
            using (var instance = new Mutex(true, @"Local\NordProfiles.Windows", out first))
            {
                if (first)
                {
                    using (var window = new MainWindow(startInTray: startup, reveal: reveal))
                        Application.Run(window);
                }
                else if (!startup) reveal.Set();
            }
        }
    }

    internal sealed partial class MainWindow : Form
    {
        internal static readonly Color Background = Color.FromArgb(17, 21, 29);
        internal static readonly Color Surface = Color.FromArgb(28, 34, 45);
        internal static readonly Color TextColor = Color.FromArgb(235, 240, 249);
        internal static readonly Color Muted = Color.FromArgb(170, 184, 204);
        private static readonly Color Accent = Color.FromArgb(41, 83, 185);
        private readonly ProfileStore store;
        private readonly Network network = new Network();
        private readonly System.Windows.Forms.Timer check = new System.Windows.Forms.Timer { Interval = 1000 };
        private CancellationTokenSource operation;
        private Tunnel active;
        private bool exiting;
        private bool readyToClose;
        private IPAddress ActiveAddress { get { return active != null && active.Running ? active.Address : null; } }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyDarkCaption(this);
        }

        internal static void ApplyDarkCaption(Form window)
        {
            int on = 1;
            if (DwmSetWindowAttribute(window.Handle, 20, ref on, 4) != 0)
                DwmSetWindowAttribute(window.Handle, 19, ref on, 4);
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr param, IntPtr data);

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != 0x84 || m.Result.ToInt64() != 1 || WindowState != FormWindowState.Normal) return;
            long position = m.LParam.ToInt64();
            var point = PointToClient(new Point((short)position, (short)(position >> 16)));
            const int edge = 6;
            bool left = point.X < edge, right = point.X >= Width - edge;
            bool top = point.Y < edge, bottom = point.Y >= Height - edge;
            if (top) m.Result = (IntPtr)(left ? 13 : right ? 14 : 12);
            else if (bottom) m.Result = (IntPtr)(left ? 16 : right ? 17 : 15);
            else if (left || right) m.Result = (IntPtr)(left ? 10 : 11);
        }

        private Button CaptionButton(string name, string glyph, Action action)
        {
            var button = new Button { Text = glyph, AccessibleName = name, Width = 44, Dock = DockStyle.Right,
                BackColor = Surface, ForeColor = TextColor, FlatStyle = FlatStyle.Flat, TabStop = false };
            button.FlatAppearance.BorderSize = 0;
            button.Click += (s, e) => action();
            return button;
        }

        private sealed class MenuColors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Surface; } }
            public override Color MenuItemSelected { get { return Accent; } }
            public override Color MenuItemBorder { get { return Accent; } }
            public override Color MenuBorder { get { return Surface; } }
        }

        private void ToggleMaximized()
        {
            MaximizedBounds = Screen.FromControl(this).WorkingArea;
            WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
        }

        private static FlowLayoutPanel Row()
        {
            return new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        }

        internal static Button Button(string text, bool primary = false)
        {
            var button = new Button { Text = text, AutoSize = true, Height = 34, Padding = new Padding(11, 0, 11, 0),
                Margin = new Padding(0, 0, 10, 0), FlatStyle = FlatStyle.Flat,
                BackColor = primary ? Accent : Surface, ForeColor = TextColor };
            button.FlatAppearance.BorderColor = Color.FromArgb(68, 87, 113);
            return button;
        }

        internal static void Style(TextBox box)
        {
            box.BackColor = Surface;
            box.ForeColor = TextColor;
            box.BorderStyle = BorderStyle.FixedSingle;
        }

        private async void Run(Func<CancellationToken, Task> work)
        {
            if (operation != null || exiting) return;
            using (operation = new CancellationTokenSource())
            {
                UpdateControls();
                try { await work(operation.Token); }
                catch (OperationCanceledException) { status.Text = "İşlem iptal edildi veya ağ isteği zaman aşımına uğradı."; }
                catch (Exception ex) { status.Text = ex.Message; }
                if (disconnectRequested && !exiting)
                {
                    try { await Stop(); status.Text = "Bağlantı kesildi."; }
                    catch (Exception ex) { ShowFromTray(); status.Text = ex.Message; }
                }
                disconnectRequested = false;
            }
            operation = null;
            Render();
            if (exiting) await CloseAfterStop();
        }

        private void DownloadProfile(Profile profile)
        {
            if (profile == null || operation != null || localProfiles.ContainsKey(profile.Name)) return;
            var previous = store.GetResult(profile);
            if (previous != null && previous.NeedsDownloadConfirmation)
            {
                using (var confirmation = new ConfirmDialog("Önceki deneme başarısız",
                    profile.Host + " · " + profile.Protocol.ToUpperInvariant() + "\n" +
                    previous.Status + " · " + previous.At.ToLocalTime().ToString("g") +
                    "\nBu profili yeniden indirmek istiyor musun?", "Yine de indir", 190))
                    if (confirmation.ShowDialog(this) != DialogResult.OK) return;
            }
            Run(async token =>
            {
                status.Text = "Profil indiriliyor…";
                try { store.Save(profile, await network.Download(profile, ActiveAddress, token)); }
                catch (WebException ex)
                {
                    using (var response = ex.Response as HttpWebResponse)
                        if (response != null && response.StatusCode == HttpStatusCode.NotFound)
                            store.SetResult(profile, "Profil bulunamadı");
                    throw;
                }
                localProfiles[profile.Name] = profile;
                status.Text = profile.Host + " profili indirildi. Yerel listeden bağlanabilirsin.";
            });
        }

        private void ConnectProfile(Profile selected)
        {
            Profile profile;
            if (selected == null || operation != null || !localProfiles.TryGetValue(selected.Name, out profile) ||
                (ActiveAddress != null && active.Profile.Name == profile.Name)) return;
            Run(async token =>
            {
                var auth = Credentials.Load();
                if (auth == null)
                {
                    ShowFromTray();
                    if (PromptCredentials()) auth = Credentials.Load();
                }
                if (auth == null) return;
                if (await Connect(profile, auth, token)) preferences.RememberSuccessful(profile);
            });
        }

        private void RemoveSelected()
        {
            var profile = Selected(localGrid);
            if (profile == null) return;
            Run(async token =>
            {
                if (active != null && active.Profile.Name == profile.Name) await Stop();
                token.ThrowIfCancellationRequested();
                store.Remove(profile);
                LoadLocal();
                status.Text = profile.Host + " · " + profile.Protocol.ToUpperInvariant() + " yerelden kaldırıldı.";
            });
        }

        private async Task<bool> Connect(Profile profile, Credentials auth, CancellationToken token)
        {
            if (active != null)
            {
                status.Text = "Önceki bağlantı kapatılıyor…";
                await Stop();
            }
            token.ThrowIfCancellationRequested();
            status.Text = "Bağlanıyor · " + profile.Host + " · " + profile.Protocol.ToUpperInvariant();
            Exception failure;
            try
            {
                active = Tunnel.Launch(profile);
                IPAddress tunnelIp = await active.WaitConnected(auth, token);
                status.Text = "Tünel açıldı. HTTPS kontrol ediliyor…";
                UpdateControls();
                bool https = await network.Probe(tunnelIp, token);
                if (ActiveAddress == null) throw new IOException("OpenVPN tüneli kontrol sırasında kapandı.");
                store.SetResult(profile, https ? Result.Success : Result.HttpsWarning);
                status.Text = https ? "Bağlı · HTTPS doğrulandı." : "Tünel açık · HTTPS erişilemedi.";
                return true;
            }
            catch (Exception ex) { failure = ex; }
            await Stop();
            if (failure is OperationCanceledException) ExceptionDispatchInfo.Capture(failure).Throw();
            store.SetResult(profile, failure is AuthenticationFailed ? "Kimlik doğrulama hatası" :
                failure is TimeoutException ? "Zaman aşımı" : "Bağlantı hatası");
            status.Text = failure.Message;
            if (failure is AuthenticationFailed) ExceptionDispatchInfo.Capture(failure).Throw();
            return false;
        }

        private async Task Stop()
        {
            if (active == null) return;
            await active.Stop();
            active = null;
            UpdateControls();
        }

        private void Import()
        {
            using (var dialog = new OpenFileDialog { Filter = "NordVPN profilleri (*.ovpn;*.zip)|*.ovpn;*.zip", Multiselect = true })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                var paths = dialog.FileNames;
                Run(async token =>
                {
                    int count = await Task.Run(() => paths.Sum(path => { token.ThrowIfCancellationRequested(); return store.Import(path); }));
                    LoadLocal();
                    status.Text = count + " profil içe aktarıldı.";
                });
            }
        }

        private bool PromptCredentials()
        {
            try
            {
                var saved = Credentials.Load();
                using (var dialog = new CredentialsDialog(saved))
                {
                    var result = dialog.ShowDialog(this);
                    if (result == DialogResult.Abort)
                    {
                        Credentials.Forget();
                        status.Text = "Kayıtlı servis bilgileri silindi.";
                        return false;
                    }
                    if (result != DialogResult.OK) return false;
                    Credentials.Save(dialog.User, dialog.Secret);
                    status.Text = "Servis bilgileri Windows kasasına kaydedildi.";
                    return true;
                }
            }
            catch (Exception ex) { status.Text = ex.Message; return false; }
        }

        private void StartTests()
        {
            bool export;
            using (var confirmation = new ConfirmDialog("Yerel profilleri test et",
                "Profiller sırayla denenir. Mevcut bağlantı kesilir ve test sonunda uygulama çevrimdışı kalır.",
                "Testi başlat", 190, "Başarılı profilleri test sonunda ZIP’e kaydet"))
            {
                if (confirmation.ShowDialog(this) != DialogResult.OK) return;
                export = confirmation.OptionChecked;
            }
            Run(async token =>
            {
                var auth = Credentials.Load();
                if (auth == null && PromptCredentials()) auth = Credentials.Load();
                if (auth == null) return;
                var local = localProfiles.Values.OrderBy(p => p.Host).ToArray();
                var successful = new System.Collections.Generic.List<Profile>();
                int attempted = 0;
                Exception failure = null;
                try
                {
                    foreach (var profile in local)
                    {
                        token.ThrowIfCancellationRequested();
                        if (await Connect(profile, auth, token)) successful.Add(profile);
                        attempted++;
                        Render();
                    }
                }
                catch (Exception ex) { failure = ex; }
                await Stop();
                if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
                status.Text = attempted + " profil test edildi. " + successful.Count + " başarılı.";
                if (export && successful.Count > 0 && !exiting) ExportVerifiedProfiles(successful);
            });
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (!forceExit && !exiting && e.CloseReason == CloseReason.UserClosing && preferences.CloseToTray)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            if (readyToClose || (active == null && operation == null)) return;
            e.Cancel = true;
            if (exiting) return;
            exiting = true;
            if (operation != null) operation.Cancel();
            else FinishClosing();
        }

        private async void FinishClosing() { await CloseAfterStop(); }

        private async Task CloseAfterStop()
        {
            try { await Stop(); }
            catch (Exception ex) { ShowFromTray(); status.Text = ex.Message; exiting = forceExit = false; return; }
            readyToClose = true;
            Close();
        }
    }

    internal class DarkDialog : Form
    {
        protected DarkDialog(string name, Size size)
        {
            Text = name;
            BackColor = MainWindow.Background;
            ForeColor = MainWindow.TextColor;
            Font = new Font("Segoe UI", 10);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = size;
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); MainWindow.ApplyDarkCaption(this); }
    }

    internal sealed class CredentialsDialog : DarkDialog
    {
        private readonly TextBox user = new TextBox();
        private readonly TextBox password = new TextBox();
        internal string User { get { return user.Text; } }
        internal string Secret { get { return password.Text; } }

        internal CredentialsDialog(Credentials saved) : base("NordVPN servis bilgileri", new Size(476, 265))
        {
            var box = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(20), RowCount = 7 };
            Controls.Add(box);
            box.Controls.Add(new Label { Text = "Nord Account → Manual setup → Service credentials", AutoSize = true, Margin = new Padding(0, 0, 0, 16) });
            box.Controls.Add(new Label { Text = "Servis kullanıcı adı", AutoSize = true });
            MainWindow.Style(user);
            user.Dock = DockStyle.Top;
            if (saved != null) user.Text = saved.User;
            user.MaxLength = 192;
            box.Controls.Add(user);
            box.Controls.Add(new Label { Text = "Servis parolası", AutoSize = true, Margin = new Padding(0, 9, 0, 0) });
            MainWindow.Style(password);
            password.UseSystemPasswordChar = true;
            password.Dock = DockStyle.Top;
            password.MaxLength = 192;
            box.Controls.Add(password);
            var row = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 47, Padding = new Padding(0, 9, 0, 0), WrapContents = false };
            var save = MainWindow.Button("Kaydet", true);
            save.DialogResult = DialogResult.OK;
            save.Enabled = user.TextLength > 0 && password.TextLength > 0;
            EventHandler validate = (s, e) => save.Enabled = user.TextLength > 0 && password.TextLength > 0;
            user.TextChanged += validate;
            password.TextChanged += validate;
            var cancel = MainWindow.Button("Vazgeç");
            cancel.DialogResult = DialogResult.Cancel;
            row.Controls.AddRange(new Control[] { save, cancel });
            if (saved != null) row.Controls.Add(new Button { Text = "Kaydı sil", AutoSize = true, Height = 34,
                DialogResult = DialogResult.Abort, FlatStyle = FlatStyle.Flat, BackColor = MainWindow.Surface, ForeColor = MainWindow.TextColor });
            box.Controls.Add(row);
            AcceptButton = save;
            CancelButton = cancel;
        }
    }

    internal sealed class ConfirmDialog : DarkDialog
    {
        private readonly CheckBox option;
        internal bool OptionChecked { get { return option != null && option.Checked; } }

        internal ConfirmDialog(string title, string text, string confirm, int height, string optionLabel = null) : base(title, new Size(470, height))
        {
            var label = new Label { Text = text, Location = new Point(20, 15), Size = new Size(425, optionLabel == null ? height - 80 : 60) };
            var yes = MainWindow.Button(confirm, true);
            yes.Location = new Point(20, height - 61);
            yes.DialogResult = DialogResult.OK;
            var no = MainWindow.Button("Vazgeç");
            no.Location = new Point(185, height - 61);
            no.DialogResult = DialogResult.Cancel;
            Controls.AddRange(new Control[] { label, yes, no });
            if (optionLabel != null)
            {
                option = new CheckBox { Text = optionLabel, AutoSize = true, Location = new Point(20, height - 101) };
                Controls.Add(option);
            }
            AcceptButton = no;
            CancelButton = no;
        }
    }
}
