using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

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
    public string Ssid { get; set; } = "";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string PortalUrl { get; set; } = "http://172.16.16.16:8090/httpclient.html";
    public bool AutoStart { get; set; } = true;
    public bool Enabled { get; set; } = true;
}

sealed class MainForm : Form
{
    readonly TextBox ssid = new(), username = new(), password = new(), portal = new();
    readonly CheckBox autoStart = new() { Text = "Start with Windows", Checked = true, AutoSize = true };
    readonly CheckBox enabled = new() { Text = "Automatically reconnect", Checked = true, AutoSize = true };
    readonly Label status = new() { AutoSize = true, Text = "Set up your Wi-Fi profile." };
    readonly NotifyIcon tray;
    readonly System.Windows.Forms.Timer timer = new() { Interval = 30000 };
    readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = true, UseCookies = true }) { Timeout = TimeSpan.FromSeconds(12) };
    Profile profile = new();
    bool busy;
    string DataPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KietPass", "profile.json");

    public MainForm()
    {
        Text = "KietPass"; Width = 500; Height = 380; MinimumSize = new Size(500, 380); StartPosition = FormStartPosition.CenterScreen;
        var menu = new ContextMenuStrip(); menu.Items.Add("Open KietPass", null, (_, _) => ShowWindow()); menu.Items.Add("Check and log in", null, async (_, _) => await CheckNow()); menu.Items.Add("Exit", null, (_, _) => ExitApp());
        tray = new NotifyIcon { Text = "KietPass", Icon = SystemIcons.Shield, Visible = true, ContextMenuStrip = menu };
        tray.DoubleClick += (_, _) => ShowWindow();
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 2, RowCount = 8 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130)); grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(grid);
        AddRow(grid, "Wi-Fi name (SSID)", ssid); AddRow(grid, "Hostel ID", username); password.UseSystemPasswordChar = true; AddRow(grid, "Password", password); AddRow(grid, "Portal URL", portal);
        grid.Controls.Add(autoStart, 1, 4); grid.Controls.Add(enabled, 1, 5);
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        var save = new Button { Text = "Save profile", AutoSize = true }; save.Click += (_, _) => SaveProfile();
        var check = new Button { Text = "Check and log in", AutoSize = true }; check.Click += async (_, _) => { SaveProfile(); await CheckNow(); };
        buttons.Controls.Add(save); buttons.Controls.Add(check); grid.Controls.Add(buttons, 1, 6); grid.Controls.Add(status, 1, 7);
        LoadProfile(); timer.Tick += async (_, _) => await CheckNow(); timer.Start();
        Shown += async (_, _) => { if (profile.Ssid.Length > 0) await CheckNow(); };
        FormClosing += (_, e) => { if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); tray.ShowBalloonTip(1500, "KietPass is running", "Use the tray icon to open or exit.", ToolTipIcon.Info); } };
    }

    static void AddRow(TableLayoutPanel grid, string label, Control input) { int row = grid.RowCount == 8 ? grid.Controls.Count / 2 : grid.Controls.Count / 2; grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row); input.Dock = DockStyle.Fill; grid.Controls.Add(input, 1, row); }
    void ShowWindow() { Show(); WindowState = FormWindowState.Normal; Activate(); }
    void ExitApp() { timer.Stop(); tray.Visible = false; Application.Exit(); }

    void LoadProfile()
    {
        try
        {
            if (!File.Exists(DataPath)) return;
            var saved = JsonSerializer.Deserialize<Profile>(File.ReadAllText(DataPath)); if (saved is null) return;
            saved.Password = Dpapi.Unprotect(saved.Password); profile = saved;
            ssid.Text = saved.Ssid; username.Text = saved.Username; password.Text = saved.Password; portal.Text = saved.PortalUrl; autoStart.Checked = saved.AutoStart; enabled.Checked = saved.Enabled;
            status.Text = "Profile loaded. Monitoring this Wi-Fi.";
        }
        catch { status.Text = "Could not read profile. Enter details and save again."; }
    }

    void SaveProfile()
    {
        profile = new Profile { Ssid = ssid.Text.Trim(), Username = username.Text.Trim(), Password = password.Text, PortalUrl = portal.Text.Trim(), AutoStart = autoStart.Checked, Enabled = enabled.Checked };
        if (profile.Ssid.Length == 0 || profile.Username.Length == 0 || profile.Password.Length == 0) { status.Text = "Enter the Wi-Fi name, ID, and password."; return; }
        if (!Uri.TryCreate(profile.PortalUrl, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https")) { status.Text = "Enter a valid http or https portal URL."; return; }
        Directory.CreateDirectory(Path.GetDirectoryName(DataPath)!);
        var stored = new Profile { Ssid = profile.Ssid, Username = profile.Username, Password = Dpapi.Protect(profile.Password), PortalUrl = profile.PortalUrl, AutoStart = profile.AutoStart, Enabled = profile.Enabled };
        File.WriteAllText(DataPath, JsonSerializer.Serialize(stored, new JsonSerializerOptions { WriteIndented = true }));
        SetStartup(profile.AutoStart); status.Text = "Profile saved. Monitoring this Wi-Fi.";
    }

    async Task CheckNow()
    {
        if (busy || !profile.Enabled || profile.Ssid.Length == 0 || IsDisposed) return;
        busy = true;
        try
        {
            string current = await GetCurrentSsid();
            if (!string.Equals(current, profile.Ssid, StringComparison.OrdinalIgnoreCase)) { status.Text = current.Length == 0 ? "Wi-Fi is disconnected." : $"Connected to {current}; waiting for {profile.Ssid}."; return; }
            var probe = await ProbePortal();
            if (probe is null) { status.Text = "Internet is available."; tray.Text = "KietPass: online"; return; }
            status.Text = "Captive portal detected; signing in…"; tray.Text = "KietPass: signing in";
            var target = probe ?? profile.PortalUrl;
            var result = await PortalLogin(target);
            status.Text = result ? "Login submitted. Checking internet…" : "Portal login did not complete; will retry.";
            if (result) await Task.Delay(2500);
        }
        catch (Exception ex) { status.Text = "Check failed: " + ex.Message; }
        finally { busy = false; }
    }

    async Task<string?> ProbePortal()
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "http://www.msftconnecttest.com/connecttest.txt");
            using var res = await http.SendAsync(req); string body = await res.Content.ReadAsStringAsync();
            var final = res.RequestMessage?.RequestUri;
            if (final is not null && final.Host != "www.msftconnecttest.com") return final.ToString();
            if (body.Contains("Microsoft Connect Test", StringComparison.OrdinalIgnoreCase) && res.IsSuccessStatusCode) return null;
        }
        catch { }
        try
        {
            using var res = await http.GetAsync(profile.PortalUrl);
            var final = res.RequestMessage?.RequestUri;
            if (final is not null && final.Host != "172.16.16.16") return final.ToString();
            return profile.PortalUrl;
        }
        catch { return profile.PortalUrl; }
    }

    async Task<bool> PortalLogin(string url)
    {
        using var get = await http.GetAsync(url); string html = await get.Content.ReadAsStringAsync();
        if (!get.IsSuccessStatusCode) return false;
        var formMatch = Regex.Match(html, "<form\\b(?<attrs>[^>]*)>(?<body>.*?)</form>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string action = url; HttpMethod method = HttpMethod.Post;
        if (formMatch.Success)
        {
            string attrs = formMatch.Groups["attrs"].Value;
            var actionMatch = Regex.Match(attrs, "\\baction\\s*=\\s*['\\\"](?<v>[^'\\\"]*)", RegexOptions.IgnoreCase);
            if (actionMatch.Success && actionMatch.Groups["v"].Value.Length > 0) action = new Uri(new Uri(url), WebUtility.HtmlDecode(actionMatch.Groups["v"].Value)).ToString();
            var methodMatch = Regex.Match(attrs, "\\bmethod\\s*=\\s*['\\\"](?<v>[^'\\\"]*)", RegexOptions.IgnoreCase);
            if (methodMatch.Success && methodMatch.Groups["v"].Value.Equals("get", StringComparison.OrdinalIgnoreCase)) method = HttpMethod.Get;
            string form = formMatch.Groups["body"].Value;
            foreach (Match input in Regex.Matches(form, "<input\\b(?<attrs>[^>]*)>", RegexOptions.IgnoreCase))
            {
                string a = input.Groups["attrs"].Value; string name = Attr(a, "name"), type = Attr(a, "type").ToLowerInvariant();
                if (name.Length == 0 || type is "submit" or "button" or "image" or "file" or "reset") continue;
                values[name] = WebUtility.HtmlDecode(Attr(a, "value"));
            }
        }
        else return false;
        string userField = FindField(values.Keys, new[] { "username", "user", "userid", "user_id", "login", "id" });
        string passField = FindField(values.Keys, new[] { "password", "passwd", "pass", "pwd" });
        if (userField is null || passField is null) return false;
        values[userField] = profile.Username; values[passField] = profile.Password;
        using HttpResponseMessage response = method == HttpMethod.Get
            ? await http.GetAsync(action + (action.Contains('?') ? "&" : "?") + await new FormUrlEncodedContent(values).ReadAsStringAsync())
            : await http.PostAsync(action, new FormUrlEncodedContent(values));
        return response.IsSuccessStatusCode;
    }
    static string Attr(string attrs, string name) { var m = Regex.Match(attrs, "\\b" + Regex.Escape(name) + "\\s*=\\s*(?:['\\\"](?<q>.*?)['\\\"]|(?<u>[^\\s>]+))", RegexOptions.IgnoreCase | RegexOptions.Singleline); return m.Success ? (m.Groups["q"].Success ? m.Groups["q"].Value : m.Groups["u"].Value) : ""; }
    static string? FindField(IEnumerable<string> names, IEnumerable<string> choices) => names.FirstOrDefault(n => choices.Any(c => n.Equals(c, StringComparison.OrdinalIgnoreCase))) ?? names.FirstOrDefault(n => choices.Any(c => n.Contains(c, StringComparison.OrdinalIgnoreCase)));

    static async Task<string> GetCurrentSsid()
    {
        var psi = new ProcessStartInfo("netsh", "wlan show interfaces") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        using var p = Process.Start(psi); if (p is null) return ""; string output = await p.StandardOutput.ReadToEndAsync(); await p.WaitForExitAsync();
        var m = Regex.Match(output, @"(?im)^\s*SSID\s*:\s*(.+?)\s*$"); return m.Success ? m.Groups[1].Value.Trim() : "";
    }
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
            try { var result = new byte[output.Size]; Marshal.Copy(output.Data, result, 0, result.Length); return result; } finally { LocalFree(output.Data); }
        }
        finally { Marshal.FreeHGlobal(input.Data); }
    }
}
