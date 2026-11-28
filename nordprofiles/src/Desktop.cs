using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace NordProfiles
{
    internal sealed class Preferences
    {
        private readonly string path;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();
        private Data data;

        internal Preferences(string directory)
        {
            path = Path.Combine(directory, "preferences.json");
            try { data = json.Deserialize<Data>(File.ReadAllText(path)); }
            catch (IOException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            if (data == null) data = new Data();
            if (data.Favorites == null) data.Favorites = new List<string>();
        }

        internal bool CloseToTray { get { return data.CloseToTray; } }
        internal string LastSuccessful { get { return data.LastSuccessful; } }
        internal bool IsFavorite(Profile profile) { return data.Favorites.Contains(profile.Name); }
        internal IEnumerable<Profile> Favorites
        {
            get { return Order(data.Favorites.Select(Profile.Parse).Where(p => p != null), true); }
        }

        internal IEnumerable<Profile> Order(IEnumerable<Profile> profiles, bool prioritizeLast)
        {
            return profiles.OrderByDescending(IsFavorite)
                .ThenByDescending(p => prioritizeLast && p.Name == data.LastSuccessful)
                .ThenBy(p => p.Host, StringComparer.Ordinal)
                .ThenBy(p => p.Protocol, StringComparer.Ordinal);
        }

        internal void Toggle(Profile profile)
        {
            var updated = Copy();
            if (!updated.Favorites.Remove(profile.Name)) updated.Favorites.Add(profile.Name);
            Save(updated);
        }

        internal void SetCloseToTray(bool value)
        {
            if (value == data.CloseToTray) return;
            var updated = Copy();
            updated.CloseToTray = value;
            Save(updated);
        }

        internal void RememberSuccessful(Profile profile)
        {
            if (profile.Name == data.LastSuccessful) return;
            var updated = Copy();
            updated.LastSuccessful = profile.Name;
            Save(updated);
        }

        private Data Copy()
        {
            return new Data { CloseToTray = data.CloseToTray, LastSuccessful = data.LastSuccessful,
                Favorites = new List<string>(data.Favorites) };
        }

        private void Save(Data updated)
        {
            ProfileStore.WriteAtomic(path, json.Serialize(updated));
            data = updated;
        }

        public sealed class Data
        {
            public bool CloseToTray { get; set; }
            public string LastSuccessful { get; set; }
            public List<string> Favorites { get; set; }
        }
    }

    internal static class AutoStart
    {
        private const string Prefix = "ZortVPN-";
        private static string InstalledExecutable
        {
            get
            {
                string installed = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                if (!Path.IsPathRooted(installed))
                    throw new InvalidOperationException("ZortVPN kurulum konumu doğrulanamadı.");
                return Path.Combine(installed, "NordProfiles", "ZortVPN.exe");
            }
        }

        private static dynamic Scheduler()
        {
            dynamic scheduler = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
            scheduler.Connect();
            return scheduler;
        }

        private static string UserSid()
        {
            using (var identity = WindowsIdentity.GetCurrent()) return identity.User.Value;
        }

        private static dynamic Find(dynamic folder, string name)
        {
            try { return folder.GetTask(name); }
            catch (System.Runtime.InteropServices.COMException ex)
            {
                if (ex.ErrorCode == unchecked((int)0x80070002) || ex.ErrorCode == unchecked((int)0x8004130F)) return null;
                throw;
            }
        }

        internal static bool IsEnabled()
        {
            dynamic task = Find(Scheduler().GetFolder("\\"), Prefix + UserSid());
            return task != null && task.Enabled;
        }

        internal static void SetEnabled(bool enabled)
        {
            string user = UserSid();
            string name = Prefix + user;
            dynamic scheduler = Scheduler();
            dynamic folder = scheduler.GetFolder("\\");
            if (!enabled)
            {
                if (Find(folder, name) != null) folder.DeleteTask(name, 0);
                return;
            }
            string executable = InstalledExecutable;
            if (!String.Equals(Application.ExecutablePath, executable, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Windows ile başlatmak için ZortVPN’i kurulum paketiyle yükle.");
            dynamic definition = scheduler.NewTask(0);
            definition.RegistrationInfo.Description = "ZortVPN’i bu Windows kullanıcısı oturum açtığında başlatır.";
            definition.Principal.UserId = user;
            definition.Principal.LogonType = 3; // Interactive token
            definition.Principal.RunLevel = 1; // Highest available
            definition.Settings.ExecutionTimeLimit = "PT0S";
            definition.Settings.DisallowStartIfOnBatteries = false;
            definition.Settings.StopIfGoingOnBatteries = false;
            definition.Settings.MultipleInstances = 2; // Ignore new
            dynamic trigger = definition.Triggers.Create(9); // Logon
            trigger.UserId = user;
            dynamic action = definition.Actions.Create(0); // Execute
            action.Path = executable;
            action.Arguments = "--startup";
            action.WorkingDirectory = Path.GetDirectoryName(executable);
            folder.RegisterTaskDefinition(name, definition, 6, user, null, 3, null); // Create or update
        }

        internal static void RemoveInstalledTasks()
        {
            dynamic folder = Scheduler().GetFolder("\\");
            var names = new List<string>();
            foreach (dynamic task in folder.GetTasks(1))
            {
                string name = task.Name;
                if (!Regex.IsMatch(name, "^ZortVPN-S-1-[0-9]+(?:-[0-9]+)+$") || task.Definition.Actions.Count != 1) continue;
                dynamic action = task.Definition.Actions.Item(1);
                if (action.Type == 0 && String.Equals((string)action.Path, InstalledExecutable, StringComparison.OrdinalIgnoreCase)
                    && action.Arguments == "--startup") names.Add(name);
            }
            foreach (string name in names) folder.DeleteTask(name, 0);
        }
    }

    internal static class Brand
    {
        internal static readonly Icon Logo = Read("ZortVPN.ico");
        internal static readonly Icon Offline = Read("TrayOffline.ico");
        internal static readonly Icon Online = Read("TrayOnline.ico");

        private static Icon Read(string name)
        {
            using (var stream = typeof(Brand).Assembly.GetManifestResourceStream(name))
            {
                if (stream == null) return SystemIcons.Application;
                using (var icon = new Icon(stream, new Size(name == "ZortVPN.ico" ? 48 : 16, name == "ZortVPN.ico" ? 48 : 16)))
                    return (Icon)icon.Clone();
            }
        }
    }

    internal sealed partial class MainWindow
    {
        private static readonly Color WarningColor = Color.FromArgb(255, 211, 99);
        private static readonly Color ConnectedColor = Color.FromArgb(92, 224, 163);
        private readonly Preferences preferences;
        private NotifyIcon tray;
        private bool forceExit;
        private bool disconnectRequested;

        private void SetupTray(bool visible)
        {
            var menu = new ContextMenuStrip { ShowImageMargin = false, BackColor = Surface,
                Renderer = new ToolStripProfessionalRenderer(new MenuColors()) };
            menu.Opening += (s, e) =>
            {
                while (menu.Items.Count > 0)
                {
                    var item = menu.Items[0];
                    menu.Items.RemoveAt(0);
                    item.Dispose();
                }
                foreach (var favorite in preferences.Favorites)
                {
                    var profile = favorite;
                    bool cached = localProfiles.ContainsKey(profile.Name);
                    string caption = profile.Host + " · " + profile.Protocol.ToUpperInvariant() + (cached ? "" : " · İndirilebilir");
                    AddTrayItem(menu, caption, () =>
                    {
                        if (cached) ConnectProfile(profile);
                        else RevealDownload(profile);
                    }).Enabled = operation == null;
                }
                if (menu.Items.Count == 0) AddTrayItem(menu, "Favori profil yok", () => { }).Enabled = false;
                menu.Items.Add(new ToolStripSeparator());
                AddTrayItem(menu, "Bağlantıyı kes", DisconnectFromTray).Enabled = active != null;
                AddTrayItem(menu, "Uygulamayı kapat", () => { forceExit = true; Close(); });
            };
            tray = new NotifyIcon { Icon = Brand.Offline, Text = "ZortVPN · Bağlı değil", ContextMenuStrip = menu, Visible = visible };
            tray.MouseDoubleClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowFromTray(); };
            Disposed += (s, e) => { tray.Dispose(); menu.Dispose(); };
        }

        private static ToolStripMenuItem AddTrayItem(ContextMenuStrip menu, string label, Action action)
        {
            var item = new ToolStripMenuItem(label) { ForeColor = TextColor };
            item.Click += (s, e) => action();
            menu.Items.Add(item);
            return item;
        }

        private void RevealDownload(Profile profile)
        {
            ShowFromTray();
            query.Text = profile.Host;
            foreach (DataGridViewRow row in remoteGrid.Rows)
                if (((Profile)row.Tag).Name == profile.Name)
                {
                    remoteGrid.CurrentCell = row.Cells["Host"];
                    break;
                }
            status.Text = "Seçilen favoriyi almak için İndir’e bas.";
            download.Focus();
        }

        private void ShowFromTray()
        {
            if (exiting) return;
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        private void UpdateTray()
        {
            if (tray == null) return;
            bool connected = ActiveAddress != null;
            var icon = connected ? Brand.Online : Brand.Offline;
            string text = connected ? "ZortVPN · " + active.Profile.Host + " · " + active.Profile.Protocol.ToUpperInvariant()
                : (active == null ? "ZortVPN · Bağlı değil" : "ZortVPN · Tünel bekleniyor");
            if (tray.Icon != icon) tray.Icon = icon;
            if (tray.Text != text) tray.Text = text;
        }

        private void ToggleFavorite(Profile profile)
        {
            if (profile == null) return;
            try { preferences.Toggle(profile); Render(); }
            catch (IOException ex) { status.Text = ex.Message; }
            catch (UnauthorizedAccessException ex) { status.Text = ex.Message; }
        }

        private void Disconnect()
        {
            if (operation != null) operation.Cancel();
            else Run(async token => { await Stop(); status.Text = "Bağlantı kesildi."; });
        }

        private void DisconnectFromTray()
        {
            if (operation != null) disconnectRequested = true;
            Disconnect();
        }

        private void ShowSettings()
        {
            try
            {
                bool startup = false;
                bool available = true;
                try { startup = AutoStart.IsEnabled(); }
                catch (System.Runtime.InteropServices.COMException) { available = false; }
                catch (UnauthorizedAccessException) { available = false; }
                using (var dialog = new SettingsDialog(startup, preferences.CloseToTray, available))
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    if (available && dialog.Startup != startup) AutoStart.SetEnabled(dialog.Startup);
                    preferences.SetCloseToTray(dialog.CloseToTray);
                    status.Text = "Ayarlar kaydedildi.";
                }
            }
            catch (Exception ex) { status.Text = ex.Message; }
        }
    }

    internal sealed class SettingsDialog : DarkDialog
    {
        private readonly CheckBox startup = new CheckBox { Text = "Windows ile başlat", AutoSize = true };
        private readonly ComboBox onClose = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat, BackColor = MainWindow.Surface, ForeColor = MainWindow.TextColor,
            Width = 360, DrawMode = DrawMode.OwnerDrawFixed };
        internal bool Startup { get { return startup.Checked; } }
        internal bool CloseToTray { get { return onClose.SelectedIndex == 0; } }

        internal SettingsDialog(bool startWithWindows, bool closeToTray, bool schedulerAvailable = true)
            : base("ZortVPN Ayarlar", new Size(425, 210))
        {
            var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown,
                WrapContents = false, Padding = new Padding(20) };
            startup.Checked = startWithWindows;
            startup.Enabled = schedulerAvailable;
            if (!schedulerAvailable) startup.Text += " · Görev Zamanlayıcı erişilemiyor";
            startup.Margin = new Padding(3, 4, 3, 17);
            layout.Controls.Add(startup);
            layout.Controls.Add(new Label { Text = "Çarpıya basıldığında", AutoSize = true });
            onClose.Items.AddRange(new object[] { "Bildirim alanına küçült", "Uygulamayı tamamen kapat" });
            onClose.SelectedIndex = closeToTray ? 0 : 1;
            onClose.DrawItem += (s, e) =>
            {
                if (e.Index < 0) return;
                using (var background = new SolidBrush((e.State & DrawItemState.Selected) != 0
                    ? Color.FromArgb(41, 83, 185) : MainWindow.Surface))
                    e.Graphics.FillRectangle(background, e.Bounds);
                TextRenderer.DrawText(e.Graphics, (string)onClose.Items[e.Index], Font, e.Bounds, MainWindow.TextColor,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            };
            layout.Controls.Add(onClose);
            var row = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 15, 0, 0) };
            var save = MainWindow.Button("Kaydet", true);
            save.DialogResult = DialogResult.OK;
            var cancel = MainWindow.Button("Vazgeç");
            cancel.DialogResult = DialogResult.Cancel;
            row.Controls.AddRange(new Control[] { save, cancel });
            layout.Controls.Add(row);
            Controls.Add(layout);
            AcceptButton = save;
            CancelButton = cancel;
        }
    }
}
