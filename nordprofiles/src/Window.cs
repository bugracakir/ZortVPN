using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace NordProfiles
{
    internal sealed partial class MainWindow
    {
        private readonly Dictionary<string, Profile> localProfiles = new Dictionary<string, Profile>();
        private List<Profile> remoteProfiles = new List<Profile>();
        private readonly DataGridView remoteGrid = new DataGridView();
        private readonly DataGridView localGrid = new DataGridView();
        private readonly TextBox query = new TextBox();
        private readonly Button countryButton = Button("Ülke seç  ▾");
        private readonly Button localFilter = Button("Tüm sonuçlar  ▾");
        private readonly Button download = Button("İndir", true);
        private readonly Button localConnect = Button("Bağlan", true);
        private readonly Button removeLocal = Button("Yerelden kaldır");
        private readonly Button exportIos = Button("iOS için dışa aktar");
        private readonly Button disconnect = Button("Bağlantıyı kes");
        private readonly Button fetch = Button("Sunucuları getir", true);
        private readonly Button refreshCountries = Button("Ülkeleri yenile");
        private readonly Button import = Button("OVPN / ZIP içe aktar");
        private readonly Button credentials = Button("Servis bilgileri");
        private readonly Button settings = Button("Ayarlar");
        private readonly Button test = Button("Yerel profilleri test et");
        private readonly Label remoteHeading = SectionLabel("NordVPN sunucuları");
        private readonly Label localHeading = SectionLabel("Yerel profiller");
        private readonly Label banner = new Label();
        private readonly Label status = new Label();
        private Country country;
        private List<Country> countries;
        private int localFilterIndex;
        private System.Net.IPAddress renderedConnection;

        internal MainWindow(string dataDirectory = null, bool startInTray = false, System.Threading.EventWaitHandle reveal = null)
        {
            string data = dataDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NordProfiles");
            string install = AppDomain.CurrentDomain.BaseDirectory;
            store = new ProfileStore(data, Path.Combine(install, "profiles"));
            preferences = new Preferences(data);
            Text = "ZortVPN";
            BackColor = Background;
            ForeColor = TextColor;
            Font = new Font("Segoe UI", 10);
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.None;
            MinimumSize = new Size(975, 630);
            ClientSize = new Size(1050, 740);
            StartPosition = FormStartPosition.CenterScreen;

            var frame = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
            frame.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
            frame.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Controls.Add(frame);
            frame.Controls.Add(BuildCaption(), 0, 0);

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty,
                Padding = new Padding(24, 13, 24, 15), ColumnCount = 1, RowCount = 9 };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 53));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 46));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 54));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 29));

            var header = Row();
            var logo = new PictureBox { Image = Brand.Logo.ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom,
                Size = new Size(35, 35), Margin = new Padding(0, 5, 10, 0) };
            Disposed += (s, e) => logo.Image.Dispose();
            Icon = Brand.Logo;
            header.Controls.Add(logo);
            header.Controls.Add(new Label { Text = "ZortVPN", AutoSize = true,
                Margin = new Padding(0, 0, 16, 0), Font = new Font("Segoe UI Semibold", 25) });
            banner.ForeColor = Muted;
            banner.AutoSize = true;
            banner.Margin = new Padding(3, 15, 0, 0);
            header.Controls.Add(banner);
            layout.Controls.Add(header, 0, 0);
            layout.Controls.Add(remoteHeading, 0, 1);

            var catalogTools = Row();
            countryButton.Width = 220;
            countryButton.AutoSize = false;
            countryButton.AccessibleName = "NordVPN ülkesi";
            query.Width = 166;
            query.Margin = new Padding(3, 5, 10, 0);
            Style(query);
            query.AccessibleName = "Sunucu adı veya adresi";
            query.TextChanged += (s, e) => Render();
            catalogTools.Controls.AddRange(new Control[] { countryButton, fetch, refreshCountries,
                new Label { Text = "Sunucu ara", AutoSize = true, Margin = new Padding(8, 7, 0, 0) }, query, download });
            layout.Controls.Add(catalogTools, 0, 2);
            SetupGrid(remoteGrid);
            layout.Controls.Add(remoteGrid, 0, 3);

            localHeading.Margin = new Padding(0, 8, 0, 0);
            layout.Controls.Add(localHeading, 0, 4);
            var localTools = Row();
            localTools.Controls.AddRange(new Control[] { localConnect, removeLocal, exportIos, import, test, localFilter });
            layout.Controls.Add(localTools, 0, 5);
            SetupGrid(localGrid);
            layout.Controls.Add(localGrid, 0, 6);

            var sessionTools = Row();
            sessionTools.Padding = new Padding(0, 6, 0, 0);
            sessionTools.Controls.AddRange(new Control[] { disconnect, credentials, settings });
            layout.Controls.Add(sessionTools, 0, 7);
            status.Dock = DockStyle.Fill;
            status.ForeColor = Muted;
            status.Text = "Ülke seçip sunucuları getir veya yerel bir profille bağlan.";
            status.TextChanged += (s, e) => status.ForeColor =
                status.Text.EndsWith(Result.HttpsWarning + ".", StringComparison.Ordinal) ? WarningColor : Muted;
            layout.Controls.Add(status, 0, 8);
            frame.Controls.Add(layout, 0, 1);

            countries = store.Countries(Path.Combine(install, "countries.json"));
            SetCountry(countries[0]);
            SetupCountryDropdown();
            SetupLocalFilter();
            BindActions();
            SetupTray(dataDirectory == null);
            if (startInTray)
            {
                ShowInTaskbar = false;
                Opacity = 0;
                Shown += (s, e) => { Hide(); Opacity = 1; ShowInTaskbar = true; };
            }
            if (reveal != null) check.Tick += (s, e) => { if (reveal.WaitOne(0)) ShowFromTray(); };
            check.Start();
            Disposed += (s, e) => check.Dispose();
            LoadLocal();
            if (!File.Exists(Tunnel.EnginePath)) status.Text = "Bağlantı için OpenVPN Community Edition gerekli.";
        }

        private Control BuildCaption()
        {
            var caption = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Surface };
            var title = new Label { Dock = DockStyle.Fill, Text = "ZortVPN",
                ForeColor = Muted, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(12, 0, 0, 0) };
            title.MouseDown += (s, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                ReleaseCapture();
                SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
            };
            title.DoubleClick += (s, e) => ToggleMaximized();
            caption.Controls.Add(title);
            caption.Controls.Add(CaptionButton("Simge durumuna küçült", "−", () => WindowState = FormWindowState.Minimized));
            caption.Controls.Add(CaptionButton("Büyüt veya geri yükle", "□", ToggleMaximized));
            caption.Controls.Add(CaptionButton("Kapat", "×", Close));
            return caption;
        }

        private static Label SectionLabel(string label)
        {
            return new Label { Text = label, Dock = DockStyle.Fill, Margin = Padding.Empty,
                ForeColor = TextColor, Font = new Font("Segoe UI Semibold", 12) };
        }

        private void BindActions()
        {
            fetch.Click += (s, e) => Run(async token =>
            {
                Country selected = country;
                status.Text = selected + " sunucuları alınıyor…";
                remoteProfiles = await network.List(selected, ActiveAddress, token);
                status.Text = selected + " için " + remoteProfiles.Count + " TCP/UDP profili bulundu.";
            });
            refreshCountries.Click += (s, e) => Run(async token =>
            {
                status.Text = "NordVPN ülke listesi alınıyor…";
                var updated = await network.Countries(ActiveAddress, token);
                if (updated.Count == 0) throw new InvalidDataException("NordVPN boş bir ülke listesi döndürdü.");
                store.SaveCountries(updated);
                countries = updated;
                SetCountry(countries.FirstOrDefault(item => item.code == country.code) ?? countries[0]);
                status.Text = countries.Count + " ülke listelendi.";
            });
            import.Click += (s, e) => Import();
            credentials.Click += (s, e) => PromptCredentials();
            download.Click += (s, e) => DownloadProfile(Selected(remoteGrid));
            localConnect.Click += (s, e) => ConnectProfile(Selected(localGrid));
            settings.Click += (s, e) => ShowSettings();
            removeLocal.Click += (s, e) => RemoveSelected();
            exportIos.Click += (s, e) => ExportSelectedForIos();
            disconnect.Click += (s, e) => Disconnect();
            test.Click += (s, e) => StartTests();
            check.Tick += (s, e) =>
            {
                UpdateTray();
                if (active == null || active.Running || operation != null)
                {
                    if (!Equals(renderedConnection, ActiveAddress)) Render();
                    return;
                }
                active.Dispose();
                active = null;
                status.Text = "OpenVPN bağlantısı kesildi.";
                Render();
            };
        }

        private void SetupCountryDropdown()
        {
            var panel = new Panel { BackColor = Surface, Size = new Size(315, 315), Padding = new Padding(7) };
            var search = new TextBox { Dock = DockStyle.Top, AccessibleName = "Ülkelerde ara" };
            Style(search);
            var list = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None,
                BackColor = Surface, ForeColor = TextColor, Font = Font, IntegralHeight = false };
            var contents = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
            contents.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
            contents.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            contents.Controls.Add(search, 0, 0);
            contents.Controls.Add(list, 0, 1);
            panel.Controls.Add(contents);
            var host = new ToolStripControlHost(panel) { Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false, Size = panel.Size };
            var popup = new ToolStripDropDown { AutoSize = true, BackColor = Surface, Padding = Padding.Empty };
            popup.Items.Add(host);

            Action load = () =>
            {
                string term = search.Text.Trim();
                list.BeginUpdate();
                list.Items.Clear();
                foreach (var item in countries)
                    if (term.Length == 0 || item.ToString().IndexOf(term, StringComparison.CurrentCultureIgnoreCase) >= 0 ||
                        item.name.IndexOf(term, StringComparison.CurrentCultureIgnoreCase) >= 0)
                        list.Items.Add(item);
                if (list.Items.Count > 0)
                    list.SelectedIndex = term.Length == 0 && list.Items.Contains(country) ? list.Items.IndexOf(country) : 0;
                list.EndUpdate();
            };
            Action accept = () =>
            {
                var selection = list.SelectedItem as Country;
                if (selection == null) return;
                SetCountry(selection);
                popup.Close();
                countryButton.Focus();
            };
            search.TextChanged += (s, e) => load();
            search.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Down) { e.SuppressKeyPress = true; list.Focus(); }
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; accept(); }
            };
            list.MouseClick += (s, e) => { if (list.IndexFromPoint(e.Location) >= 0) accept(); };
            list.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; accept(); } };
            countryButton.Click += (s, e) =>
            {
                search.Clear();
                load();
                popup.Show(countryButton, new Point(0, countryButton.Height));
                search.Focus();
            };
            Disposed += (s, e) => popup.Dispose();
        }

        private void SetCountry(Country selection)
        {
            if (country != null && country.id != selection.id)
            {
                remoteProfiles.Clear();
                query.Clear();
                status.Text = selection + " seçildi. Sunucuları getir’e bas.";
            }
            country = selection;
            countryButton.Text = (selection.code == "US" ? "Amerika (US)" : selection.ToString()) + "  ▾";
            Render();
        }

        private void SetupLocalFilter()
        {
            var menu = new ContextMenuStrip { ShowImageMargin = false, BackColor = Surface,
                Renderer = new ToolStripProfessionalRenderer(new MenuColors()) };
            var filters = new[] { "Tüm sonuçlar", "Son test başarılı", "Son test başarısız", "Denenmedi" };
            for (int i = 0; i < filters.Length; i++)
            {
                int index = i;
                var item = new ToolStripMenuItem(filters[i]) { ForeColor = TextColor };
                item.Click += (s, e) => { localFilterIndex = index; localFilter.Text = filters[index] + "  ▾"; Render(); };
                menu.Items.Add(item);
            }
            localFilter.ContextMenuStrip = menu;
            localFilter.Click += (s, e) => menu.Show(localFilter, new Point(0, localFilter.Height));
            Disposed += (s, e) => menu.Dispose();
        }

        private void SetupGrid(DataGridView grid)
        {
            grid.Dock = DockStyle.Fill;
            grid.Margin = Padding.Empty;
            grid.ReadOnly = true;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.BackgroundColor = Surface;
            grid.GridColor = Color.FromArgb(49, 59, 75);
            grid.BorderStyle = BorderStyle.None;
            grid.RowHeadersVisible = false;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.MultiSelect = false;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { BackColor = Background, ForeColor = TextColor };
            grid.DefaultCellStyle = new DataGridViewCellStyle { BackColor = Surface, ForeColor = TextColor,
                SelectionBackColor = Accent, SelectionForeColor = Color.White };
            grid.RowTemplate.Height = 28;
            grid.Columns.Add("Favorite", "☆");
            grid.Columns.Add("Host", "Sunucu");
            grid.Columns.Add("Protocol", "Protokol");
            grid.Columns.Add("Availability", "Profil");
            grid.Columns.Add("Result", "Son sonuç");
            grid.Columns.Add("Date", "Son deneme");
            grid.Columns["Favorite"].AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
            grid.Columns["Favorite"].Width = 42;
            grid.Columns["Favorite"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            grid.Columns["Favorite"].HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            grid.Columns["Host"].FillWeight = 170;
            grid.Columns["Protocol"].FillWeight = 55;
            grid.Columns["Availability"].FillWeight = 89;
            grid.Columns["Result"].FillWeight = 143;
            foreach (DataGridViewColumn column in grid.Columns) column.SortMode = DataGridViewColumnSortMode.NotSortable;
            grid.CellMouseClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left && e.RowIndex >= 0 && e.ColumnIndex == grid.Columns["Favorite"].Index)
                    ToggleFavorite((Profile)grid.Rows[e.RowIndex].Tag);
            };
            grid.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Space && grid.CurrentCell != null &&
                    grid.CurrentCell.ColumnIndex == grid.Columns["Favorite"].Index)
                {
                    e.SuppressKeyPress = true;
                    ToggleFavorite(Selected(grid));
                }
            };
            grid.SelectionChanged += (s, e) => UpdateControls();
        }

        private static Profile Selected(DataGridView grid)
        {
            return grid.CurrentRow == null ? null : grid.CurrentRow.Tag as Profile;
        }

        private void LoadLocal()
        {
            localProfiles.Clear();
            foreach (var profile in store.Local()) localProfiles[profile.Name] = profile;
            Render();
        }

        private void Render()
        {
            if (remoteGrid.Columns.Count == 0 || localGrid.Columns.Count == 0) return;
            renderedConnection = ActiveAddress;
            string term = query.Text.Trim();
            var results = remoteProfiles.Where(profile => term.Length == 0 ||
                profile.Host.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            foreach (string protocol in new[] { "tcp", "udp" })
            {
                var byAddress = Profile.Parse(term + "." + protocol + ".ovpn");
                if (byAddress != null && !results.Any(profile => profile.Name == byAddress.Name)) results.Add(byAddress);
            }
            RenderGrid(remoteGrid, preferences.Order(results, false), false);
            RenderGrid(localGrid, preferences.Order(localProfiles.Values, true), true);
            remoteHeading.Text = country == null ? "NordVPN sunucuları" : "NordVPN sunucuları · " + country;
            localHeading.Text = "Yerel profiller · " + localProfiles.Count;
            UpdateControls();
        }

        private void RenderGrid(DataGridView grid, IEnumerable<Profile> profiles, bool local)
        {
            var selected = Selected(grid);
            grid.SuspendLayout();
            try
            {
                grid.Rows.Clear();
                foreach (var profile in profiles)
                {
                    var result = store.GetResult(profile);
                    bool tested = result != null && result.HasTest;
                    bool failed = tested && Result.IsFailure(result.Status);
                    if (local && ((localFilterIndex == 1 && (!tested || failed)) ||
                                  (localFilterIndex == 2 && !failed) || (localFilterIndex == 3 && tested))) continue;
                    string fileState = localProfiles.ContainsKey(profile.Name) ? "Yerelde" :
                        result != null && result.Removed ? "Kaldırıldı" : "İndirilebilir";
                    if (local && preferences.LastSuccessful == profile.Name) fileState = "Son başarılı";
                    if (ActiveAddress != null && active.Profile.Name == profile.Name)
                        fileState = fileState == "Son başarılı" ? "Aktif · Son başarılı" : "Aktif";
                    bool favorite = preferences.IsFavorite(profile);
                    int index = grid.Rows.Add(favorite ? "★" : "☆", profile.Host, profile.Protocol.ToUpperInvariant(), fileState,
                        tested ? result.Status : "Denenmedi", tested ? result.At.ToLocalTime().ToString("g") : "");
                    var row = grid.Rows[index];
                    row.Tag = profile;
                    var star = row.Cells["Favorite"];
                    star.ToolTipText = favorite ? "Favoriden çıkar" : "Favoriye ekle";
                    if (favorite) star.Style.ForeColor = WarningColor;
                    var outcome = row.Cells["Result"];
                    string history = result == null ? null : Result.IsFailure(result.LastFailure) ? result.LastFailure : failed ? result.Status : null;
                    if (history != null)
                        outcome.ToolTipText = "Son başarısız sonuç: " + history + " · " +
                            (history == result.LastFailure ? (result.LastFailureAt ?? result.At) : result.At).ToLocalTime().ToString("g");
                    if (tested)
                    {
                        outcome.Style.ForeColor = failed ? Color.FromArgb(251, 165, 155) :
                            result.Status == Result.HttpsWarning ? WarningColor : ConnectedColor;
                        outcome.Style.SelectionForeColor = outcome.Style.ForeColor;
                    }
                    if (selected != null && profile.Name == selected.Name) grid.CurrentCell = row.Cells["Host"];
                }
            }
            finally { grid.ResumeLayout(); }
        }

        private void UpdateControls()
        {
            bool busy = operation != null;
            bool running = active != null && active.Running;
            var local = Selected(localGrid);
            var remote = Selected(remoteGrid);
            localConnect.Enabled = removeLocal.Enabled = exportIos.Enabled = !busy && local != null;
            download.Enabled = !busy && remote != null && !localProfiles.ContainsKey(remote.Name);
            localConnect.Text = running ? "Sunucuya geç" : "Bağlan";
            disconnect.Enabled = busy || running;
            disconnect.Text = busy ? "İptal et" : "Bağlantıyı kes";
            countryButton.Enabled = refreshCountries.Enabled = import.Enabled = credentials.Enabled = settings.Enabled = !busy;
            fetch.Enabled = !busy && country != null;
            test.Enabled = !busy && localProfiles.Count > 0;
            banner.Text = ActiveAddress != null ? "Aktif · " + active.Profile.Host + " · " + active.Profile.Protocol.ToUpperInvariant() :
                running ? "Tünel bekleniyor…" : "Bağlı değil";
            UpdateTray();
        }
    }
}
