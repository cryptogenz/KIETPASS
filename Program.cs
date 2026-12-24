using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace KietPass;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

sealed class Profile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Ssid { get; set; } = "";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public override string ToString() => string.IsNullOrWhiteSpace(Ssid) ? "New profile" : $"{Ssid}  /  {Username}";
}

sealed class AppSettings
{
    public List<Profile> Profiles { get; set; } = new();
    public string? SelectedProfileId { get; set; }
    public bool AutoStart { get; set; } = true;
    public bool AutoLogin { get; set; } = true;
}

sealed class RoundedPanel : Panel
{
    public int Radius { get; set; } = 12;
    public Color BorderColor { get; set; } = Color.Transparent;
    protected override void OnResize(EventArgs eventargs)
    {
        base.OnResize(eventargs);
        if (Width < 2 || Height < 2) return;
        using var path = MakePath(new Rectangle(0, 0, Width - 1, Height - 1), Radius);
        Region = new Region(path);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (BorderColor == Color.Transparent || Width < 2 || Height < 2) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = MakePath(new Rectangle(0, 0, Width - 1, Height - 1), Radius);
        using var pen = new Pen(BorderColor, 1);
        e.Graphics.DrawPath(pen, path);
    }
    static GraphicsPath MakePath(Rectangle bounds, int radius)
    {
        int d = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

sealed class MainForm : Form
{
    const string PortalUrl = "http://172.16.16.16:8090/httpclient.html";
    const string SettingsFolder = "KietPass";
    readonly string dataPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), SettingsFolder, "settings.json");
    readonly ComboBox profilePicker = new() { DropDownStyle = ComboBoxStyle.DropDownList, IntegralHeight = false, DropDownHeight = 220 };
    readonly TextBox ssidBox = new(), usernameBox = new(), passwordBox = new();
    readonly CheckBox autoLoginBox = new() { Text = "Sign in automatically when this Wi-Fi needs it", AutoSize = true };
    readonly CheckBox autoStartBox = new() { Text = "Launch KietPass when I sign in to Windows", AutoSize = true };
    readonly Label statusTitle = new(), statusDetail = new(), profileHint = new();
    readonly Panel statusDot = new();
    readonly NotifyIcon tray;
    readonly System.Windows.Forms.Timer timer = new() { Interval = 30000 };
    readonly HttpClient probeClient = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(8) };
    readonly HttpClient portalClient = new(new HttpClientHandler { AllowAutoRedirect = true, UseCookies = true }) { Timeout = TimeSpan.FromSeconds(12) };
    AppSettings settings = new();
    bool busy, loading, dirty;
    string? displayedProfileId;

    static readonly Color Ink = Color.FromArgb(24, 34, 49);
    static readonly Color Muted = Color.FromArgb(105, 119, 137);
    static readonly Color Blue = Color.FromArgb(32, 105, 203);
    static readonly Color Green = Color.FromArgb(27, 137, 91);
    static readonly Color Page = Color.FromArgb(245, 248, 252);
    static readonly Color Line = Color.FromArgb(220, 228, 238);

    public MainForm()
    {
        Text = "KietPass";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(700, 650);
        MinimumSize = new Size(640, 610);
        BackColor = Page;
        Font = new Font("Segoe UI", 10F, FontStyle.Regular, GraphicsUnit.Point);
        ForeColor = Ink;
        ShowIcon = true;
        Icon = SystemIcons.Shield;

        var menu = new ContextMenuStrip();
        menu.Items.Add("Open KietPass", null, (_, _) => ShowWindow());
        menu.Items.Add("Check Wi-Fi now", null, async (_, _) => await CheckNow(true));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApp());
        tray = new NotifyIcon { Text = "KietPass", Icon = SystemIcons.Shield, Visible = true, ContextMenuStrip = menu };
        tray.DoubleClick += (_, _) => ShowWindow();

        BuildUi();
        LoadSettings();
        timer.Tick += async (_, _) => await CheckNow(false);
        timer.Start();
        Shown += async (_, _) => await CheckNow(false);
        FormClosing += (_, e) =>
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
            }
        };
    }

    void BuildUi()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(30, 24, 30, 22), BackColor = Page };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 80));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 94));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        Controls.Add(root);

        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Page };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 54));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var mark = new RoundedPanel { Radius = 14, BackColor = Blue, Dock = DockStyle.Fill, Margin = new Padding(0, 4, 13, 18) };
        mark.Controls.Add(new Label { Text = "K", TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 20, FontStyle.Bold), ForeColor = Color.White, BackColor = Color.Transparent, Dock = DockStyle.Fill });
        var brand = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Page, Margin = new Padding(0) };
        brand.Controls.Add(new Label { Text = "KietPass", Font = new Font("Segoe UI", 23, FontStyle.Bold), ForeColor = Ink, AutoSize = true, Margin = new Padding(0, 0, 0, 0) });
        brand.Controls.Add(new Label { Text = "Your Wi-Fi, signed in automatically.", Font = new Font("Segoe UI", 10), ForeColor = Muted, AutoSize = true, Margin = new Padding(2, 0, 0, 0) });
        header.Controls.Add(mark, 0, 0); header.Controls.Add(brand, 1, 0); root.Controls.Add(header, 0, 0);

        var status = new RoundedPanel { Radius = 14, Dock = DockStyle.Fill, BackColor = Color.FromArgb(235, 243, 253), Padding = new Padding(16), Margin = new Padding(0, 0, 0, 14), BorderColor = Color.FromArgb(221, 232, 247) };
        statusDot.BackColor = Color.FromArgb(158, 170, 186); statusDot.Size = new Size(10, 10); statusDot.Location = new Point(18, 20);
        statusTitle.Text = "Ready to connect"; statusTitle.Font = new Font("Segoe UI", 10, FontStyle.Bold); statusTitle.ForeColor = Ink; statusTitle.AutoSize = true; statusTitle.Location = new Point(38, 13);
        statusDetail.Text = "Add a Wi-Fi profile to get started."; statusDetail.Font = new Font("Segoe UI", 9); statusDetail.ForeColor = Muted; statusDetail.AutoSize = true; statusDetail.MaximumSize = new Size(585, 42); statusDetail.Location = new Point(38, 39);
        status.Controls.Add(statusDot); status.Controls.Add(statusTitle); status.Controls.Add(statusDetail); root.Controls.Add(status, 0, 1);

        var surface = new RoundedPanel { Radius = 16, Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(20), Margin = new Padding(0), BorderColor = Line };
        var form = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 10, BackColor = Color.White, Padding = new Padding(2, 0, 2, 0) };
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        form.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        form.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        form.RowStyles.Add(new RowStyle(SizeType.Absolute, 18));
        form.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        form.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        form.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        form.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        form.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        form.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        form.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        var title = new Label { Text = "Wi-Fi profile", Font = new Font("Segoe UI", 13, FontStyle.Bold), ForeColor = Ink, AutoSize = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        form.Controls.Add(title, 0, 0); profileHint.Text = "Credentials stay on this PC"; profileHint.Font = new Font("Segoe UI", 9); profileHint.ForeColor = Muted; profileHint.Dock = DockStyle.Fill; profileHint.TextAlign = ContentAlignment.MiddleRight; form.Controls.Add(profileHint, 1, 0);

        var profileRow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0, 2, 0, 2) };
        StyleInput(profilePicker); profilePicker.FlatStyle = FlatStyle.Flat; profilePicker.Width = 340; profilePicker.SelectedIndexChanged += (_, _) =>
        {
            if (loading) return;
            if (dirty && MessageBox.Show(this, "Discard the edits to this profile?", "Unsaved profile changes", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                loading = true;
                profilePicker.SelectedIndex = settings.Profiles.FindIndex(p => p.Id == displayedProfileId);
                loading = false;
                return;
            }
            ShowSelectedProfile();
        };
        var newButton = SmallButton("New", false); newButton.Click += (_, _) => NewProfile();
        var deleteButton = SmallButton("Delete", false); deleteButton.Click += (_, _) => DeleteProfile();
        profileRow.Controls.Add(profilePicker); profileRow.Controls.Add(newButton); profileRow.Controls.Add(deleteButton);
        form.Controls.Add(profileRow, 0, 1); form.SetColumnSpan(profileRow, 2);
        form.Controls.Add(new Label { Text = "Create one profile per Wi-Fi network you want KietPass to handle.", AutoSize = true, Font = new Font("Segoe UI", 8.5F), ForeColor = Muted, Dock = DockStyle.Fill, TextAlign = ContentAlignment.TopLeft }, 0, 2); form.SetColumnSpan(form.GetControlFromPosition(0, 2)!, 2);

        AddInputRow(form, 3, "Wi-Fi name (SSID)", ssidBox, "For example, your hostel network");
        AddInputRow(form, 4, "Username", usernameBox, "Your hostel Wi-Fi login ID");
        AddInputRow(form, 5, "Password", passwordBox, "", true);
        foreach (var box in new[] { ssidBox, usernameBox, passwordBox }) box.TextChanged += (_, _) => { if (!loading) dirty = true; };

        var toggles = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0, 5, 0, 0) };
        autoLoginBox.ForeColor = Ink; autoLoginBox.Margin = new Padding(0, 0, 0, 8); autoStartBox.ForeColor = Ink; autoStartBox.Margin = new Padding(0);
        toggles.Controls.Add(autoLoginBox); toggles.Controls.Add(autoStartBox); form.Controls.Add(toggles, 0, 6); form.SetColumnSpan(toggles, 2);

        var portalNote = new Label { Text = "Portal address is built in: 172.16.16.16:8090", Font = new Font("Segoe UI", 9), ForeColor = Muted, AutoSize = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        form.Controls.Add(portalNote, 0, 7); form.SetColumnSpan(portalNote, 2);
        var spacer = new Panel { Dock = DockStyle.Fill, BackColor = Color.White }; form.Controls.Add(spacer, 0, 8); form.SetColumnSpan(spacer, 2);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Margin = new Padding(0, 4, 0, 0) };
        var saveButton = SmallButton("Save profile", true); saveButton.Click += (_, _) => SaveProfile();
        var checkButton = SmallButton("Check Wi-Fi now", false); checkButton.Click += async (_, _) => { if (SaveProfile()) await CheckNow(true); };
        actions.Controls.Add(saveButton); actions.Controls.Add(checkButton); form.Controls.Add(actions, 0, 9); form.SetColumnSpan(actions, 2);
        surface.Controls.Add(form); root.Controls.Add(surface, 0, 2);

        var footer = new Label { Text = "KietPass checks in the background every 30 seconds. Close this window to keep it in the tray.", Font = new Font("Segoe UI", 8.5F), ForeColor = Muted, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        root.Controls.Add(footer, 0, 3);
    }

    static void AddInputRow(TableLayoutPanel form, int row, string label, TextBox box, string placeholder, bool secret = false)
    {
        var name = new Label { Text = label, Font = new Font("Segoe UI", 9, FontStyle.Bold), ForeColor = Ink, AutoSize = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 0, 8, 0) };
        StyleInput(box); box.UseSystemPasswordChar = secret; box.PlaceholderText = placeholder; box.Dock = DockStyle.Fill; box.Margin = new Padding(0, 4, 0, 4);
        form.Controls.Add(name, 0, row); form.Controls.Add(box, 1, row);
    }
    static void StyleInput(Control control)
    {
        control.Font = new Font("Segoe UI", 10);
        control.BackColor = Color.White;
        control.ForeColor = Ink;
        control.Margin = new Padding(0, 3, 7, 3);
        if (control is TextBox box) box.BorderStyle = BorderStyle.FixedSingle;
    }
    static Button SmallButton(string text, bool primary)
    {
        var b = new Button { Text = text, AutoSize = false, Width = primary ? 128 : 110, Height = 34, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 9, FontStyle.Bold), BackColor = primary ? Blue : Color.White, ForeColor = primary ? Color.White : Ink, Margin = new Padding(6, 4, 0, 0), Cursor = Cursors.Hand };
        b.FlatAppearance.BorderColor = primary ? Blue : Line;
        b.FlatAppearance.BorderSize = 1;
        b.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(22, 88, 180) : Color.FromArgb(242, 246, 251);
        b.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(17, 72, 150) : Color.FromArgb(232, 238, 246);
        return b;
    }

    void LoadSettings()
    {
        loading = true;
        try
        {
            if (File.Exists(dataPath))
            {
                var raw = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(dataPath));
                if (raw is not null)
                {
                    settings = raw;
                    foreach (var profile in settings.Profiles) profile.Password = Dpapi.Unprotect(profile.Password);
                }
            }
            else
            {
                string legacyPath = Path.Combine(Path.GetDirectoryName(dataPath)!, "profile.json");
                if (File.Exists(legacyPath))
                {
                    var legacy = JsonSerializer.Deserialize<Profile>(File.ReadAllText(legacyPath));
                    if (legacy is not null)
                    {
                        legacy.Password = Dpapi.Unprotect(legacy.Password);
                        settings.Profiles.Add(legacy);
                        settings.SelectedProfileId = legacy.Id;
                    }
                }
            }
        }
        catch
        {
            settings = new AppSettings();
            SetStatus("Profile data needs attention", "Open or recreate a profile, then save it again.", Color.FromArgb(190, 88, 55));
        }
        autoLoginBox.Checked = settings.AutoLogin;
        autoStartBox.Checked = settings.AutoStart;
        RefreshProfiles(settings.SelectedProfileId);
        loading = false;
    }

    void RefreshProfiles(string? selectId)
    {
        loading = true;
        profilePicker.Items.Clear();
        foreach (var profile in settings.Profiles) profilePicker.Items.Add(profile);
        int index = settings.Profiles.FindIndex(p => p.Id == selectId);
        if (index < 0 && profilePicker.Items.Count > 0) index = 0;
        if (index >= 0) profilePicker.SelectedIndex = index;
        else { ssidBox.Clear(); usernameBox.Clear(); passwordBox.Clear(); }
        loading = false;
        ShowSelectedProfile();
    }

    Profile? SelectedProfile => profilePicker.SelectedItem as Profile;
    void ShowSelectedProfile()
    {
        loading = true;
        var selected = SelectedProfile;
        displayedProfileId = selected?.Id;
        ssidBox.Text = selected?.Ssid ?? "";
        usernameBox.Text = selected?.Username ?? "";
        passwordBox.Text = selected?.Password ?? "";
        dirty = false;
        if (settings.Profiles.Count == 0) SetStatus("Ready to connect", "Add a Wi-Fi profile to get started.", Color.FromArgb(158, 170, 186));
        loading = false;
    }

    void NewProfile()
    {
        loading = true;
        profilePicker.SelectedIndex = -1;
        displayedProfileId = null;
        ssidBox.Clear(); usernameBox.Clear(); passwordBox.Clear();
        profilePicker.Text = "New profile"; dirty = false;
        loading = false;
        ssidBox.Focus();
        SetStatus("New Wi-Fi profile", "Enter your network name and login details.", Blue);
    }

    bool SaveProfile()
    {
        string network = ssidBox.Text.Trim(), user = usernameBox.Text.Trim(), pass = passwordBox.Text;
        if (network.Length == 0 || user.Length == 0 || pass.Length == 0)
        {
            SetStatus("A detail is missing", "Enter the Wi-Fi name, username, and password.", Color.FromArgb(190, 88, 55));
            if (network.Length == 0) ssidBox.Focus(); else if (user.Length == 0) usernameBox.Focus(); else passwordBox.Focus();
            return false;
        }
        var selected = SelectedProfile;
        if (selected is not null)
        {
            var duplicate = settings.Profiles.FirstOrDefault(p => p.Id != selected.Id && p.Ssid.Equals(network, StringComparison.OrdinalIgnoreCase));
            if (duplicate is not null) { SetStatus("Wi-Fi profile already exists", "Choose the existing profile for this network.", Color.FromArgb(190, 88, 55)); return false; }
            selected.Ssid = network; selected.Username = user; selected.Password = pass;
        }
        else
        {
            var duplicate = settings.Profiles.FirstOrDefault(p => p.Ssid.Equals(network, StringComparison.OrdinalIgnoreCase));
            if (duplicate is not null) { SetStatus("Wi-Fi profile already exists", "Select it from the profile list to update it.", Color.FromArgb(190, 88, 55)); return false; }
            selected = new Profile { Ssid = network, Username = user, Password = pass };
            settings.Profiles.Add(selected);
        }
        settings.SelectedProfileId = selected.Id;
        settings.AutoLogin = autoLoginBox.Checked; settings.AutoStart = autoStartBox.Checked;
        try { SaveSettings(); }
        catch (Exception ex) { SetStatus("Could not save profile", ex.Message, Color.FromArgb(190, 88, 55)); return false; }
        RefreshProfiles(selected.Id);
        dirty = false;
        SetStartup(settings.AutoStart);
        SetStatus("Profile saved", $"KietPass is watching {selected.Ssid}.", Green);
        return true;
    }

    void DeleteProfile()
    {
        var selected = SelectedProfile;
        if (selected is null) return;
        var result = MessageBox.Show(this, $"Delete the profile for {selected.Ssid}?", "Delete Wi-Fi profile", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (result != DialogResult.Yes) return;
        settings.Profiles.Remove(selected);
        settings.SelectedProfileId = settings.Profiles.FirstOrDefault()?.Id;
        SaveSettings(); RefreshProfiles(settings.SelectedProfileId);
        SetStatus("Profile deleted", "Choose another network or add a new profile.", Color.FromArgb(158, 170, 186));
    }

    void SaveSettings()
    {
        settings.AutoLogin = autoLoginBox.Checked;
        settings.AutoStart = autoStartBox.Checked;
        Directory.CreateDirectory(Path.GetDirectoryName(dataPath)!);
        var protectedSettings = new AppSettings { AutoStart = settings.AutoStart, AutoLogin = settings.AutoLogin, SelectedProfileId = settings.SelectedProfileId };
        protectedSettings.Profiles = settings.Profiles.Select(p => new Profile { Id = p.Id, Ssid = p.Ssid, Username = p.Username, Password = Dpapi.Protect(p.Password) }).ToList();
        string temp = dataPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(protectedSettings, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, dataPath, true);
    }

    async Task CheckNow(bool manual)
    {
        if (busy || IsDisposed) return;
        if (settings.Profiles.Count == 0) { if (manual) SetStatus("Add a Wi-Fi profile", "Save your SSID, username, and password first.", Color.FromArgb(158, 170, 186)); return; }
        busy = true;
        try
        {
            string current = await GetCurrentSsid();
            if (current.Length == 0) { SetStatus("Wi-Fi disconnected", "KietPass will check again when Windows reconnects.", Color.FromArgb(158, 170, 186)); return; }
            var profile = settings.Profiles.FirstOrDefault(p => p.Ssid.Equals(current, StringComparison.OrdinalIgnoreCase));
            if (profile is null) { SetStatus("Connected to another network", $"KietPass is waiting for a saved Wi-Fi profile. Current: {current}", Color.FromArgb(158, 170, 186)); return; }
            var portal = await FindCaptivePortal();
            if (portal is null) { SetStatus("Connected", $"Internet is working on {current}.", Green); tray.Text = "KietPass: connected"; return; }
            if (!settings.AutoLogin && !manual) { SetStatus("Sign-in needed", $"{current} needs a portal sign-in. Select Check Wi-Fi now to continue.", Color.FromArgb(204, 136, 28)); return; }
            SetStatus("Signing in", $"Sending your saved credentials for {current}…", Blue); tray.Text = "KietPass: signing in";
            var result = await LoginToKietPortal(profile);
            if (result.Success)
            {
                await Task.Delay(1200);
                var stillCaptive = await FindCaptivePortal();
                if (stillCaptive is null) { SetStatus("You’re online", $"Signed in to {current}.", Green); tray.Text = "KietPass: connected"; }
                else SetStatus("Portal needs attention", result.Message ?? "The portal did not accept the sign-in. Check your username or password.", Color.FromArgb(190, 88, 55));
            }
            else SetStatus("Sign-in didn’t complete", result.Message ?? "KietPass will try again on its next check.", Color.FromArgb(190, 88, 55));
        }
        catch (Exception ex)
        {
            SetStatus("Could not check Wi-Fi", ex.Message, Color.FromArgb(190, 88, 55));
        }
        finally { busy = false; }
    }

    async Task<string?> FindCaptivePortal()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://www.msftconnecttest.com/connecttest.txt");
        try
        {
            using var response = await probeClient.SendAsync(request);
            var location = response.Headers.Location;
            if ((int)response.StatusCode is >= 300 and < 400)
                return location is null ? PortalUrl : new Uri(new Uri("http://www.msftconnecttest.com/connecttest.txt"), location).ToString();
            string body = await response.Content.ReadAsStringAsync();
            if (response.IsSuccessStatusCode && body.Contains("Microsoft Connect Test", StringComparison.OrdinalIgnoreCase)) return null;
            if (response.IsSuccessStatusCode || (int)response.StatusCode is >= 300 and < 400) return PortalUrl;
        }
        catch { }
        // The portal can be reachable even when the public connectivity test is filtered.
        try
        {
            using var response = await probeClient.GetAsync(PortalUrl);
            return response.IsSuccessStatusCode ? PortalUrl : PortalUrl;
        }
        catch { return PortalUrl; }
    }

    async Task<(bool Success, string? Message)> LoginToKietPortal(Profile profile)
    {
        var endpoint = new Uri(new Uri(PortalUrl), "/login.xml");
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["mode"] = "191",
            ["username"] = profile.Username.Replace("'", "''"),
            ["password"] = profile.Password,
            ["a"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(),
            ["producttype"] = "0"
        });
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = content };
        request.Headers.Referrer = new Uri(PortalUrl);
        request.Headers.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");
        using var response = await portalClient.SendAsync(request);
        string body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode) return (false, $"Portal responded with HTTP {(int)response.StatusCode}.");
        try
        {
            using var reader = XmlReader.Create(new StringReader(body), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var xml = XDocument.Load(reader);
            string? state = xml.Descendants().FirstOrDefault(e => e.Name.LocalName == "status")?.Value;
            string? message = xml.Descendants().FirstOrDefault(e => e.Name.LocalName == "message")?.Value;
            if (state == "LIVE") return (true, message);
            if (state == "CHALLENGE") return (false, "The portal asked for an additional verification step. Sign in through the browser once.");
            return (false, string.IsNullOrWhiteSpace(message) ? "The portal rejected the credentials." : message);
        }
        catch (XmlException) { return (false, "The portal returned an unexpected response. Try signing in through the browser once."); }
    }

    static async Task<string> GetCurrentSsid()
    {
        var psi = new ProcessStartInfo("netsh", "wlan show interfaces") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        using var process = Process.Start(psi);
        if (process is null) return "";
        string output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        var match = System.Text.RegularExpressions.Regex.Match(output, @"(?im)^\s*SSID\s*:\s*(.+?)\s*$");
        return match.Success ? match.Groups[1].Value.Trim() : "";
    }

    void SetStatus(string title, string detail, Color color)
    {
        statusTitle.Text = title; statusDetail.Text = detail; statusDot.BackColor = color;
        tray.Text = title.Length > 50 ? "KietPass: " + title[..40] : "KietPass: " + title;
    }
    void ShowWindow() { Show(); WindowState = FormWindowState.Normal; Activate(); }
    void ExitApp() { timer.Stop(); tray.Visible = false; Application.Exit(); }
    static void SetStartup(bool on)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
            if (on) key?.SetValue("KietPass", '"' + Application.ExecutablePath + '"'); else key?.DeleteValue("KietPass", false);
        }
        catch { }
    }
}

static class Dpapi
{
    [StructLayout(LayoutKind.Sequential)] struct Blob { public int Size; public IntPtr Data; }
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CryptProtectData(ref Blob input, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
    public static string Protect(string text) => Convert.ToBase64String(Transform(Encoding.UTF8.GetBytes(text), true));
    public static string Unprotect(string text) => Encoding.UTF8.GetString(Transform(Convert.FromBase64String(text), false));
    static byte[] Transform(byte[] bytes, bool protect)
    {
        var input = new Blob { Size = bytes.Length, Data = Marshal.AllocHGlobal(bytes.Length) }; Marshal.Copy(bytes, 0, input.Data, bytes.Length);
        try
        {
            Blob output;
            bool ok = protect
                ? CryptProtectData(ref input, "KietPass credential", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out output);
            if (!ok) throw new CryptographicException(Marshal.GetLastWin32Error());
            try { var result = new byte[output.Size]; Marshal.Copy(output.Data, result, 0, result.Length); return result; }
            finally { LocalFree(output.Data); }
        }
        finally { Marshal.FreeHGlobal(input.Data); }
    }
}
