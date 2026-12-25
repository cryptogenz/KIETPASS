using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace KietPass;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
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
    public override string ToString() => string.IsNullOrWhiteSpace(Ssid) ? "New profile" : $"{Ssid}  ·  {Username}";
}

sealed class AppSettings
{
    public List<Profile> Profiles { get; set; } = new();
    public string? SelectedProfileId { get; set; }
    public bool AutoStart { get; set; } = true;
    public bool AutoLogin { get; set; } = true;
}

sealed record WifiInfo(
    bool Connected,
    string Ssid,
    string Band,
    string Channel,
    string RxMbps,
    string TxMbps,
    int SignalPercent,
    string Rssi,
    string RadioType,
    string Authentication,
    string Cipher,
    string Bssid,
    string Adapter)
{
    public static readonly WifiInfo Disconnected = new(false, "", "", "", "", "", 0, "", "", "", "", "", "");
}

enum StatusKind
{
    Idle,
    Working,
    Online,
    Warning,
    Error
}

readonly record struct StatusStyle(
    Color DotColor,
    Color PillBackColor,
    Color PillBorderColor,
    Color PillTextColor,
    string BadgeLabel);

enum ButtonKind
{
    Primary,
    Secondary,
    IconGhost,
    IconDanger
}

static class UiTheme
{
    public static Color Page = Color.FromArgb(14, 26, 21);
    public static readonly Color Caption = Color.FromArgb(14, 26, 21);
    public static readonly Color Card = Color.FromArgb(22, 38, 31);
    public static readonly Color Tile = Color.FromArgb(28, 48, 39);
    public static readonly Color Ink = Color.FromArgb(237, 245, 240);
    public static readonly Color Muted = Color.FromArgb(139, 168, 155);
    public static readonly Color Subtle = Color.FromArgb(108, 136, 124);
    public static Color Line = Color.FromArgb(35, 60, 49);
    public static readonly Color InputRest = Color.FromArgb(16, 29, 23);
    public static readonly Color InputFocus = Color.FromArgb(20, 38, 30);
    public static Color Accent = Color.FromArgb(16, 185, 129);
    public static Color AccentHover = Color.FromArgb(5, 150, 105);
    public static Color AccentDown = Color.FromArgb(4, 120, 87);

    static readonly Color[] PageStops =
    {
        Color.FromArgb(14, 26, 21),
        Color.FromArgb(17, 32, 25),
        Color.FromArgb(13, 27, 26),
        Color.FromArgb(19, 32, 22)
    };

    static readonly Color[] LineStops =
    {
        Color.FromArgb(35, 60, 49),
        Color.FromArgb(39, 68, 54),
        Color.FromArgb(33, 61, 58),
        Color.FromArgb(41, 67, 47)
    };

    static readonly Color[] AccentStops =
    {
        Color.FromArgb(5, 150, 105),
        Color.FromArgb(16, 185, 129),
        Color.FromArgb(13, 148, 136),
        Color.FromArgb(22, 163, 74)
    };

    public static void ApplyTintPhase(double phase)
    {
        double wrapped = phase % PageStops.Length;
        if (wrapped < 0) wrapped += PageStops.Length;
        int i0 = (int)Math.Floor(wrapped);
        int i1 = (i0 + 1) % PageStops.Length;
        double t = 0.5 - 0.5 * Math.Cos((wrapped - i0) * Math.PI);

        Page = Lerp(PageStops[i0], PageStops[i1], t);
        Line = Lerp(LineStops[i0], LineStops[i1], t);
        Accent = Lerp(AccentStops[i0], AccentStops[i1], t);
        AccentHover = Scale(Accent, 1.12);
        AccentDown = Scale(Accent, 0.80);
    }

    static Color Lerp(Color a, Color b, double t) => Color.FromArgb(
        (int)Math.Round(a.R + (b.R - a.R) * t),
        (int)Math.Round(a.G + (b.G - a.G) * t),
        (int)Math.Round(a.B + (b.B - a.B) * t));

    static Color Scale(Color c, double factor) => Color.FromArgb(
        Math.Clamp((int)Math.Round(c.R * factor), 0, 255),
        Math.Clamp((int)Math.Round(c.G * factor), 0, 255),
        Math.Clamp((int)Math.Round(c.B * factor), 0, 255));

    static readonly string FontName = ResolveFontName();

    static string ResolveFontName()
    {
        try
        {
            using var probe = new FontFamily("Segoe UI Variable Text");
            return probe.Name;
        }
        catch
        {
            return "Segoe UI";
        }
    }

    public static Font MakeFont(float size, FontStyle style = FontStyle.Regular) =>
        new(FontName, size, style, GraphicsUnit.Point);

    public static GraphicsPath RoundedRect(RectangleF bounds, float radius)
    {
        float d = Math.Min(radius * 2f, Math.Min(bounds.Width, bounds.Height));
        var path = new GraphicsPath();
        if (d <= 0.5f)
        {
            path.AddRectangle(bounds);
            return path;
        }
        path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static StatusStyle GetStatusStyle(StatusKind kind) => kind switch
    {
        StatusKind.Working => new(
            Color.FromArgb(96, 165, 250),
            Color.FromArgb(19, 42, 70),
            Color.FromArgb(37, 99, 235),
            Color.FromArgb(147, 197, 253),
            "Checking"),
        StatusKind.Online => new(
            Color.FromArgb(52, 211, 153),
            Color.FromArgb(18, 53, 38),
            Color.FromArgb(31, 93, 66),
            Color.FromArgb(110, 231, 183),
            "Online"),
        StatusKind.Warning => new(
            Color.FromArgb(251, 191, 36),
            Color.FromArgb(56, 42, 16),
            Color.FromArgb(146, 64, 14),
            Color.FromArgb(253, 230, 138),
            "Sign-in"),
        StatusKind.Error => new(
            Color.FromArgb(248, 113, 113),
            Color.FromArgb(58, 24, 26),
            Color.FromArgb(153, 27, 27),
            Color.FromArgb(252, 165, 165),
            "Attention"),
        _ => new(
            Color.FromArgb(100, 130, 118),
            Color.FromArgb(29, 44, 38),
            Color.FromArgb(43, 64, 55),
            Color.FromArgb(156, 179, 168),
            "Idle")
    };
}

sealed class CardPanel : Panel
{
    public int Radius { get; set; } = 12;
    public Color FillColor { get; set; } = UiTheme.Card;
    public Color BorderColor { get; set; } = UiTheme.Line;
    public float BorderWidth { get; set; } = 1f;

    public CardPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        Color parentBack = Parent?.BackColor ?? UiTheme.Page;
        if (parentBack == Color.Transparent) parentBack = UiTheme.Card;
        using var bg = new SolidBrush(parentBack);
        e.Graphics.FillRectangle(bg, ClientRectangle);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 2 || Height < 2) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = UiTheme.RoundedRect(rect, Radius);
        using var fill = new SolidBrush(FillColor);
        e.Graphics.FillPath(fill, path);
        if (BorderColor != Color.Transparent && BorderWidth > 0)
        {
            using var pen = new Pen(BorderColor, BorderWidth);
            e.Graphics.DrawPath(pen, path);
        }
    }
}

sealed class SignalBar : Control
{
    int percent;
    Color fillColor = UiTheme.Accent;

    public SignalBar()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        Height = 6;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    public int Percent
    {
        get => percent;
        set { percent = Math.Clamp(value, 0, 100); Invalidate(); }
    }

    public Color FillColor
    {
        get => fillColor;
        set { fillColor = value; Invalidate(); }
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        using var bg = new SolidBrush(Parent?.BackColor == Color.Transparent ? UiTheme.Card : Parent?.BackColor ?? UiTheme.Card);
        e.Graphics.FillRectangle(bg, ClientRectangle);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 4 || Height < 2) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var track = new RectangleF(0f, 0f, Width - 1f, Height - 1f);
        using var trackPath = UiTheme.RoundedRect(track, Height / 2f);
        using var trackBrush = new SolidBrush(UiTheme.Tile);
        e.Graphics.FillPath(trackBrush, trackPath);

        if (percent <= 0) return;
        float fillW = Math.Max(Height, (Width - 1f) * (percent / 100f));
        var bar = new RectangleF(0f, 0f, Math.Min(fillW, Width - 1f), Height - 1f);
        using var barPath = UiTheme.RoundedRect(bar, Height / 2f);
        using var barBrush = new SolidBrush(fillColor);
        e.Graphics.FillPath(barBrush, barPath);
    }
}

sealed class TabPillButton : Control
{
    bool hovered;
    bool active;

    public TabPillButton()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
        Cursor = Cursors.Hand;
        Font = UiTheme.MakeFont(9f, FontStyle.Bold);
    }

    public bool Active
    {
        get => active;
        set { active = value; Invalidate(); }
    }

    protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = true; }
        base.OnKeyDown(e);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        using var bg = new SolidBrush(UiTheme.Card);
        e.Graphics.FillRectangle(bg, ClientRectangle);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 2 || Height < 2) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        Color fill = active ? UiTheme.Accent : hovered ? UiTheme.Tile : Color.Transparent;
        Color text = active ? Color.White : hovered ? UiTheme.Ink : UiTheme.Muted;
        var rect = new RectangleF(1f, 1f, Width - 2f, Height - 2f);
        using var path = UiTheme.RoundedRect(rect, 8f);
        using var fillBrush = new SolidBrush(fill);
        e.Graphics.FillPath(fillBrush, path);

        TextRenderer.DrawText(
            e.Graphics,
            Text,
            Font,
            ClientRectangle,
            text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }
}

sealed class PillButton : Control
{
    bool hovered;
    bool pressed;

    public ButtonKind Kind { get; set; } = ButtonKind.Secondary;
    public int Radius { get; set; } = 9;

    public PillButton()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
        Cursor = Cursors.Hand;
        Font = UiTheme.MakeFont(9f, FontStyle.Bold);
    }

    protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovered = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && Enabled) { pressed = true; Focus(); Invalidate(); }
        base.OnMouseDown(e);
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        bool trigger = pressed && ClientRectangle.Contains(e.Location) && Enabled;
        pressed = false;
        Invalidate();
        base.OnMouseUp(e);
        if (trigger) OnClick(EventArgs.Empty);
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if ((e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) && Enabled)
        {
            pressed = true;
            Invalidate();
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }
    protected override void OnKeyUp(KeyEventArgs e)
    {
        if ((e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) && pressed)
        {
            pressed = false;
            Invalidate();
            if (Enabled) OnClick(EventArgs.Empty);
            e.Handled = true;
        }
        base.OnKeyUp(e);
    }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { pressed = false; Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        Color parentBack = Parent?.BackColor ?? UiTheme.Page;
        if (parentBack == Color.Transparent) parentBack = UiTheme.Card;
        using var bg = new SolidBrush(parentBack);
        e.Graphics.FillRectangle(bg, ClientRectangle);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 2 || Height < 2) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        (Color fill, Color border, Color text) = ResolveColors();
        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = UiTheme.RoundedRect(rect, Radius);
        using var fillBrush = new SolidBrush(fill);
        e.Graphics.FillPath(fillBrush, path);

        if (border != Color.Transparent)
        {
            using var pen = new Pen(border, 1f);
            e.Graphics.DrawPath(pen, path);
        }

        if (Focused && ShowFocusCues)
        {
            var focusRect = RectangleF.Inflate(rect, -2f, -2f);
            using var focusPath = UiTheme.RoundedRect(focusRect, Math.Max(2, Radius - 2));
            using var focusPen = new Pen(Color.FromArgb(140, UiTheme.Accent), 1f);
            e.Graphics.DrawPath(focusPen, focusPath);
        }

        TextRenderer.DrawText(
            e.Graphics,
            Text,
            Font,
            ClientRectangle,
            text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }

    (Color Fill, Color Border, Color Text) ResolveColors()
    {
        if (!Enabled)
            return (UiTheme.Tile, UiTheme.Line, UiTheme.Subtle);

        return Kind switch
        {
            ButtonKind.Primary => (
                pressed ? UiTheme.AccentDown : hovered ? UiTheme.AccentHover : UiTheme.Accent,
                Color.Transparent,
                Color.White),
            ButtonKind.Secondary => (
                pressed ? Color.FromArgb(20, 35, 29) : hovered ? UiTheme.Tile : UiTheme.Card,
                UiTheme.Line,
                UiTheme.Ink),
            ButtonKind.IconDanger => (
                pressed ? Color.FromArgb(76, 29, 32) : hovered ? Color.FromArgb(58, 24, 26) : UiTheme.InputRest,
                hovered || pressed ? Color.FromArgb(185, 28, 28) : UiTheme.Line,
                hovered || pressed ? Color.FromArgb(252, 165, 165) : UiTheme.Muted),
            _ => (
                pressed ? Color.FromArgb(20, 35, 29) : hovered ? UiTheme.Tile : UiTheme.InputRest,
                UiTheme.Line,
                UiTheme.Ink)
        };
    }
}

sealed class InputField : Control
{
    readonly TextBox inner = new()
    {
        BorderStyle = BorderStyle.None,
        BackColor = UiTheme.InputRest,
        ForeColor = UiTheme.Ink
    };
    readonly Button? toggleBtn;
    bool isSecret;
    bool revealed;
    bool focused;

    public InputField()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Height = 36;
        inner.Font = UiTheme.MakeFont(9.5f);
        inner.GotFocus += (_, _) => { focused = true; SyncInnerBack(); Invalidate(); };
        inner.LostFocus += (_, _) => { focused = false; SyncInnerBack(); Invalidate(); };
        inner.TextChanged += (_, _) => OnTextChanged(EventArgs.Empty);

        toggleBtn = new Button
        {
            FlatStyle = FlatStyle.Flat,
            TabStop = false,
            Cursor = Cursors.Hand,
            Visible = false,
            Width = 54,
            Height = 24,
            Padding = new Padding(0),
            BackColor = UiTheme.InputRest,
            ForeColor = UiTheme.Muted,
            Font = UiTheme.MakeFont(8.5f),
            Text = "Show",
            AutoSize = false
        };
        toggleBtn.FlatAppearance.BorderSize = 0;
        toggleBtn.FlatAppearance.MouseOverBackColor = UiTheme.Tile;
        toggleBtn.FlatAppearance.MouseDownBackColor = Color.FromArgb(20, 35, 29);
        toggleBtn.Click += (_, _) =>
        {
            revealed = !revealed;
            UpdateSecretState();
            inner.Focus();
        };

        Controls.Add(inner);
        Controls.Add(toggleBtn);
        Click += (_, _) => inner.Focus();
        LayoutChildren();
    }

    [AllowNull]
    public override string Text
    {
        get => inner.Text;
        set => inner.Text = value ?? "";
    }

    public string PlaceholderText
    {
        get => inner.PlaceholderText;
        set => inner.PlaceholderText = value;
    }

    public bool IsSecret
    {
        get => isSecret;
        set
        {
            isSecret = value;
            revealed = false;
            UpdateSecretState();
            LayoutChildren();
        }
    }

    public void Clear() => inner.Clear();
    public new bool Focus() => inner.Focus();

    void UpdateSecretState()
    {
        inner.UseSystemPasswordChar = isSecret && !revealed;
        if (toggleBtn is not null)
        {
            toggleBtn.Visible = isSecret;
            toggleBtn.Width = isSecret ? 54 : 0;
            toggleBtn.Text = revealed ? "Hide" : "Show";
        }
    }

    void SyncInnerBack()
    {
        Color bg = focused ? UiTheme.InputFocus : UiTheme.InputRest;
        inner.BackColor = bg;
        if (toggleBtn is not null) toggleBtn.BackColor = bg;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutChildren();
    }

    void LayoutChildren()
    {
        int rightPad = isSecret && toggleBtn is not null ? toggleBtn.Width + 12 : 10;
        int innerWidth = Math.Max(20, Width - 12 - rightPad);
        int innerTop = Math.Max(4, (Height - inner.PreferredHeight) / 2);
        inner.SetBounds(11, innerTop, innerWidth, inner.PreferredHeight);
        if (toggleBtn is not null && isSecret)
            toggleBtn.SetBounds(Width - toggleBtn.Width - 6, (Height - 24) / 2, toggleBtn.Width, 24);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        using var bg = new SolidBrush(UiTheme.Card);
        e.Graphics.FillRectangle(bg, ClientRectangle);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 2 || Height < 2) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Color fill = focused ? UiTheme.InputFocus : UiTheme.InputRest;
        Color border = focused ? UiTheme.Accent : UiTheme.Line;
        float borderWidth = focused ? 1.5f : 1f;
        var rect = new RectangleF(0.75f, 0.75f, Width - 1.5f, Height - 1.5f);
        using var path = UiTheme.RoundedRect(rect, 9f);
        using var fillBrush = new SolidBrush(fill);
        using var pen = new Pen(border, borderWidth);
        e.Graphics.FillPath(fillBrush, path);
        e.Graphics.DrawPath(pen, path);
    }
}

sealed class ToggleSwitch : Control
{
    bool isChecked;

    public event EventHandler? CheckedChanged;

    public ToggleSwitch()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
        TabStop = true;
        Size = new Size(36, 20);
        MinimumSize = new Size(36, 20);
        MaximumSize = new Size(36, 20);
        Cursor = Cursors.Hand;
    }

    public bool Checked
    {
        get => isChecked;
        set
        {
            if (isChecked == value) return;
            isChecked = value;
            Invalidate();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnClick(EventArgs e)
    {
        Checked = !Checked;
        base.OnClick(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
        {
            Checked = !Checked;
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        using var bg = new SolidBrush(UiTheme.Card);
        e.Graphics.FillRectangle(bg, ClientRectangle);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var trackRect = new RectangleF(1f, 1f, Width - 2f, Height - 2f);
        using var trackPath = UiTheme.RoundedRect(trackRect, (Height - 2f) / 2f);
        Color trackColor = isChecked ? UiTheme.Accent : Color.FromArgb(46, 68, 59);
        using var trackBrush = new SolidBrush(trackColor);
        e.Graphics.FillPath(trackBrush, trackPath);

        if (Focused && ShowFocusCues)
        {
            using var focusPen = new Pen(Color.FromArgb(140, UiTheme.Accent), 1f);
            e.Graphics.DrawPath(focusPen, trackPath);
        }

        float thumbSize = Height - 6f;
        float thumbX = isChecked ? Width - thumbSize - 3f : 3f;
        var thumbRect = new RectangleF(thumbX, 3f, thumbSize, thumbSize);
        using var thumbBrush = new SolidBrush(UiTheme.Ink);
        e.Graphics.FillEllipse(thumbBrush, thumbRect);
    }
}

sealed class ProfileCombo : ComboBox
{
    const int WmPaint = 0x000F;

    public ProfileCombo()
    {
        DropDownStyle = ComboBoxStyle.DropDownList;
        DrawMode = DrawMode.OwnerDrawFixed;
        FlatStyle = FlatStyle.Flat;
        IntegralHeight = false;
        DropDownHeight = 220;
        ItemHeight = 28;
        Font = UiTheme.MakeFont(9.5f);
        BackColor = UiTheme.InputRest;
        ForeColor = UiTheme.Ink;
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
        bool isEditBox = (e.State & DrawItemState.ComboBoxEdit) == DrawItemState.ComboBoxEdit;
        Color bg = isEditBox ? UiTheme.InputRest : selected ? Color.FromArgb(24, 56, 43) : UiTheme.Card;
        using var bgBrush = new SolidBrush(bg);
        e.Graphics.FillRectangle(bgBrush, e.Bounds);

        string text = e.Index >= 0 && e.Index < Items.Count
            ? Items[e.Index]?.ToString() ?? ""
            : "New profile";
        Color fg = e.Index >= 0 ? UiTheme.Ink : UiTheme.Muted;
        var textBounds = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 16), e.Bounds.Height);
        TextRenderer.DrawText(
            e.Graphics,
            text,
            Font,
            textBounds,
            fg,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg != WmPaint) return;

        using var g = Graphics.FromHwnd(Handle);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        using var outerBrush = new SolidBrush(UiTheme.Card);
        g.FillRectangle(outerBrush, 0, 0, Width, Height);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        Color fill = Focused ? UiTheme.InputFocus : UiTheme.InputRest;
        Color border = Focused ? UiTheme.Accent : UiTheme.Line;
        using var path = UiTheme.RoundedRect(rect, 9f);
        using var fillBrush = new SolidBrush(fill);
        using var borderPen = new Pen(border, Focused ? 1.5f : 1f);
        g.FillPath(fillBrush, path);
        g.DrawPath(borderPen, path);

        string text = SelectedItem?.ToString() ?? "New profile";
        Color textColor = SelectedItem is not null ? UiTheme.Ink : UiTheme.Muted;
        var textRect = new Rectangle(10, 0, Math.Max(0, Width - 34), Height);
        TextRenderer.DrawText(
            g,
            text,
            Font,
            textRect,
            textColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        float cx = Width - 16f;
        float cy = Height / 2f - 1.5f;
        using var arrowPen = new Pen(UiTheme.Muted, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLines(arrowPen, new[]
        {
            new PointF(cx - 4f, cy),
            new PointF(cx, cy + 4f),
            new PointF(cx + 4f, cy)
        });
    }
}

static class AppIcons
{
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool DestroyIcon(IntPtr hIcon);

    public static Icon CreateAppIcon() => RenderBadgeIcon(null);

    public static Icon CreateTrayIcon(Color statusDot) => RenderBadgeIcon(statusDot);

    static Icon RenderBadgeIcon(Color? statusDot)
    {
        const int size = 32;
        using var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);

        using var badgePath = UiTheme.RoundedRect(new RectangleF(1f, 1f, size - 2f, size - 2f), 8f);
        using var badgeBrush = new SolidBrush(UiTheme.Accent);
        g.FillPath(badgeBrush, badgePath);

        using var font = UiTheme.MakeFont(15f, FontStyle.Bold);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var white = new SolidBrush(Color.White);
        g.DrawString("K", font, white, new RectangleF(0f, 1f, size, size), sf);

        if (statusDot is Color dot)
        {
            var outer = new RectangleF(size - 12f, size - 12f, 11f, 11f);
            var inner = new RectangleF(size - 10f, size - 10f, 7f, 7f);
            using var ringBrush = new SolidBrush(UiTheme.Page);
            using var dotBrush = new SolidBrush(dot);
            g.FillEllipse(ringBrush, outer);
            g.FillEllipse(dotBrush, inner);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var raw = Icon.FromHandle(hIcon);
            return (Icon)raw.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }
}

static class WindowChrome
{
    const int DwmwaUseImmersiveDarkMode = 20;
    const int DwmwaWindowCornerPreference = 33;
    const int DwmwaCaptionColor = 35;
    const int DwmwaTextColor = 36;
    const int DwmwcpRound = 2;

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public static void Apply(Form form)
    {
        try
        {
            int dark = 1;
            _ = DwmSetWindowAttribute(form.Handle, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
            int corner = DwmwcpRound;
            _ = DwmSetWindowAttribute(form.Handle, DwmwaWindowCornerPreference, ref corner, sizeof(int));
            int caption = ToColorRef(UiTheme.Caption);
            _ = DwmSetWindowAttribute(form.Handle, DwmwaCaptionColor, ref caption, sizeof(int));
            int text = ToColorRef(UiTheme.Ink);
            _ = DwmSetWindowAttribute(form.Handle, DwmwaTextColor, ref text, sizeof(int));
        }
        catch { }
    }

    static int ToColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);
}

sealed class MainForm : Form
{
    const string PortalUrl = "http://172.16.16.16:8090/httpclient.html";
    const string SettingsFolder = "KietPass";
    readonly string dataPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), SettingsFolder, "settings.json");

    readonly ProfileCombo profilePicker = new();
    readonly InputField ssidBox = new() { PlaceholderText = "Hostel or campus Wi-Fi name" };
    readonly InputField usernameBox = new() { PlaceholderText = "Student / hostel login ID" };
    readonly InputField passwordBox = new() { PlaceholderText = "Portal password", IsSecret = true };
    readonly ToggleSwitch autoLoginToggle = new();
    readonly ToggleSwitch autoStartToggle = new();

    readonly CardPanel statusPill = new() { Radius = 12, Padding = new Padding(10, 4, 10, 4) };
    readonly Label statusPillLabel = new() { AutoSize = true, TextAlign = ContentAlignment.MiddleCenter };
    readonly Panel statusDot = new() { Size = new Size(10, 10), BackColor = UiTheme.Card };
    readonly Label networkSsidLabel = new() { AutoSize = true };
    readonly Label networkSubtitleLabel = new() { AutoSize = true };
    readonly Label networkBandChip = new() { AutoSize = true };
    readonly SignalBar signalBar = new();
    readonly Label signalTextLabel = new() { AutoSize = true };
    readonly Label savedProfileLabel = new() { AutoSize = true };

    readonly Label valDownload = new() { AutoSize = true };
    readonly Label valUpload = new() { AutoSize = true };
    readonly Label valBandChannel = new() { AutoSize = true };
    readonly Label valRadio = new() { AutoSize = true };
    readonly Label valSecurity = new() { AutoSize = true };
    readonly Label valBssid = new() { AutoSize = true };
    readonly Label valReconnects = new() { AutoSize = true };

    readonly NotifyIcon tray;
    readonly System.Windows.Forms.Timer timer = new() { Interval = 30000 };
    readonly System.Windows.Forms.Timer tintTimer = new() { Interval = 55 };
    readonly List<Panel> dividerLines = new();
    readonly List<CardPanel> themedCards = new();
    readonly List<CardPanel> metricTiles = new();

    TableLayoutPanel? rootPanel, headerPanel, actionsNetworkPanel, actionsProfilePanel;
    Panel? rootHost;
    TableLayoutPanel? metricGrid;
    FlowLayoutPanel? brandPanel;
    CardPanel? badgeCard, tabBarCard, networkTabView, profilesTabView;
    TabPillButton? tabNetworkBtn, tabAddBtn;
    PillButton? checkNetBtn, openAddBtn, checkProfileBtn, saveButton, newButton, deleteButton;

    readonly HttpClient probeClient = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(8) };
    readonly HttpClient portalClient = new(new HttpClientHandler { AllowAutoRedirect = true, UseCookies = true }) { Timeout = TimeSpan.FromSeconds(12) };

    Icon? appIcon;
    Icon? trayIcon;
    Color currentDotColor = UiTheme.GetStatusStyle(StatusKind.Idle).DotColor;
    double tintPhase;
    AppSettings settings = new();
    WifiInfo currentWifi = WifiInfo.Disconnected;
    bool busy, loading, dirty;
    int activeTab;
    int reconnectCount;
    string? displayedProfileId;

    public MainForm()
    {
        Text = "KietPass";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = UiTheme.Page;
        Font = UiTheme.MakeFont(9.5f);
        ForeColor = UiTheme.Ink;
        ClientSize = new Size(460, 620);
        MinimumSize = new Size(430, 580);
        ShowIcon = true;

        appIcon = AppIcons.CreateAppIcon();
        Icon = appIcon;

        var menu = new ContextMenuStrip();
        menu.Items.Add("Open KietPass", null, (_, _) => ShowWindow());
        menu.Items.Add("Check Wi-Fi now", null, async (_, _) => await CheckNow(true));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApp());

        trayIcon = AppIcons.CreateTrayIcon(currentDotColor);
        tray = new NotifyIcon { Text = "KietPass", Icon = trayIcon, Visible = true, ContextMenuStrip = menu };
        tray.DoubleClick += (_, _) => ShowWindow();

        BuildUi();
        LoadSettings();
        SwitchTab(0);

        HandleCreated += (_, _) => WindowChrome.Apply(this);
        timer.Tick += async (_, _) => await CheckNow(false);
        timer.Start();
        tintTimer.Tick += (_, _) => AdvanceTint();
        tintTimer.Start();
        VisibleChanged += (_, _) => SyncTintTimer();
        Resize += (_, _) => SyncTintTimer();
        Shown += async (_, _) =>
        {
            SyncTintTimer();
            await CheckNow(false);
        };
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
        var root = new TableLayoutPanel
        {
            Anchor = AnchorStyles.None,
            ColumnCount = 1,
            RowCount = 5,
            Padding = new Padding(20, 16, 20, 12),
            BackColor = UiTheme.Page
        };
        rootPanel = root;
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        rootHost = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.Page };
        rootHost.Controls.Add(root);
        Controls.Add(rootHost);
        rootHost.SizeChanged += (_, _) => LayoutResponsiveRoot();

        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 3,
            RowCount = 1,
            BackColor = UiTheme.Page,
            Margin = new Padding(0, 0, 0, 10)
        };
        headerPanel = header;
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 44));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        badgeCard = new CardPanel
        {
            Size = new Size(34, 34),
            Radius = 9,
            FillColor = UiTheme.Accent,
            BorderColor = Color.Transparent,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 2, 10, 2)
        };
        badgeCard.Controls.Add(new Label
        {
            Text = "K",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = UiTheme.MakeFont(13.5f, FontStyle.Bold),
            ForeColor = Color.White,
            BackColor = Color.Transparent
        });

        brandPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = UiTheme.Page,
            Margin = new Padding(0)
        };
        brandPanel.Controls.Add(new Label
        {
            Text = "KietPass",
            Font = UiTheme.MakeFont(15f, FontStyle.Bold),
            ForeColor = UiTheme.Ink,
            AutoSize = true,
            Margin = new Padding(0)
        });
        brandPanel.Controls.Add(new Label
        {
            Text = "Campus Wi-Fi auto login",
            Font = UiTheme.MakeFont(8.5f),
            ForeColor = UiTheme.Muted,
            AutoSize = true,
            Margin = new Padding(1, 0, 0, 0)
        });

        statusPill.AutoSize = true;
        statusPill.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        statusPill.Anchor = AnchorStyles.Right;
        statusPill.Margin = new Padding(8, 0, 0, 0);
        statusPillLabel.Font = UiTheme.MakeFont(8.25f, FontStyle.Bold);
        statusPillLabel.BackColor = Color.Transparent;
        statusPillLabel.AutoSize = true;
        statusPillLabel.Dock = DockStyle.Fill;
        statusPill.Controls.Add(statusPillLabel);

        header.Controls.Add(badgeCard, 0, 0);
        header.Controls.Add(brandPanel, 1, 0);
        header.Controls.Add(statusPill, 2, 0);
        root.Controls.Add(header, 0, 0);

        tabBarCard = new CardPanel
        {
            Dock = DockStyle.Fill,
            Radius = 11,
            FillColor = UiTheme.Card,
            BorderColor = UiTheme.Line,
            Padding = new Padding(4),
            Margin = new Padding(0, 0, 0, 10)
        };
        themedCards.Add(tabBarCard);
        var tabGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = UiTheme.Card
        };
        tabGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        tabGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        tabNetworkBtn = new TabPillButton { Text = "Network", Dock = DockStyle.Fill, Margin = new Padding(0, 0, 2, 0) };
        tabNetworkBtn.Click += (_, _) => SwitchTab(0);
        tabAddBtn = new TabPillButton { Text = "+  Add / Profiles", Dock = DockStyle.Fill, Margin = new Padding(2, 0, 0, 0) };
        tabAddBtn.Click += (_, _) => SwitchTab(1);

        tabGrid.Controls.Add(tabNetworkBtn, 0, 0);
        tabGrid.Controls.Add(tabAddBtn, 1, 0);
        tabBarCard.Controls.Add(tabGrid);
        root.Controls.Add(tabBarCard, 0, 1);

        var contentHost = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = new Padding(0) };
        networkTabView = BuildNetworkTab();
        profilesTabView = BuildProfilesTab();
        contentHost.Controls.Add(networkTabView);
        contentHost.Controls.Add(profilesTabView);
        networkTabView.SizeChanged += (_, _) => ConfigureMetricGrid();
        root.Controls.Add(contentHost, 0, 2);

        var footerActionsHost = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = new Padding(0, 8, 0, 0) };
        actionsNetworkPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = UiTheme.Page };
        actionsNetworkPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
        actionsNetworkPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        checkNetBtn = new PillButton { Text = "Check & refresh", Kind = ButtonKind.Primary, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 5, 0) };
        checkNetBtn.Click += async (_, _) => await CheckNow(true);
        openAddBtn = new PillButton { Text = "+  Add login", Kind = ButtonKind.Secondary, Dock = DockStyle.Fill, Margin = new Padding(5, 0, 0, 0) };
        openAddBtn.Click += (_, _) => SwitchTab(1);
        actionsNetworkPanel.Controls.Add(checkNetBtn, 0, 0);
        actionsNetworkPanel.Controls.Add(openAddBtn, 1, 0);

        actionsProfilePanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = UiTheme.Page };
        actionsProfilePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        actionsProfilePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        checkProfileBtn = new PillButton { Text = "Check now", Kind = ButtonKind.Secondary, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 5, 0) };
        checkProfileBtn.Click += async (_, _) => { if (SaveProfile()) await CheckNow(true); };
        saveButton = new PillButton { Text = "Save", Kind = ButtonKind.Primary, Dock = DockStyle.Fill, Margin = new Padding(5, 0, 0, 0) };
        saveButton.Click += (_, _) => SaveProfile();
        actionsProfilePanel.Controls.Add(checkProfileBtn, 0, 0);
        actionsProfilePanel.Controls.Add(saveButton, 1, 0);

        footerActionsHost.Controls.Add(actionsNetworkPanel);
        footerActionsHost.Controls.Add(actionsProfilePanel);
        root.Controls.Add(footerActionsHost, 0, 3);

        var footer = new Label
        {
            Text = "172.16.16.16:8090  ·  DPAPI local",
            Font = UiTheme.MakeFont(8f),
            ForeColor = UiTheme.Subtle,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter
        };
        root.Controls.Add(footer, 0, 4);

        SetStatus(StatusKind.Idle, "Ready to connect", "Checking Wi-Fi interface…");
        LayoutResponsiveRoot();
    }

    void LayoutResponsiveRoot()
    {
        if (rootHost is null || rootPanel is null) return;
        int width = Math.Min(rootHost.ClientSize.Width, 1120);
        int height = Math.Min(rootHost.ClientSize.Height, 800);
        rootPanel.SetBounds((rootHost.ClientSize.Width - width) / 2, (rootHost.ClientSize.Height - height) / 2, width, height);
        ConfigureMetricGrid();
    }

    void ConfigureMetricGrid()
    {
        if (metricGrid is null || networkTabView is null) return;
        int columns = networkTabView.ClientSize.Width >= 760 ? 3 : 2;
        if (metricGrid.ColumnCount == columns && metricGrid.Controls.Count == metricTiles.Count) return;

        metricGrid.SuspendLayout();
        metricGrid.Controls.Clear();
        metricGrid.ColumnStyles.Clear();
        metricGrid.RowStyles.Clear();
        metricGrid.ColumnCount = columns;
        int rows = (metricTiles.Count + columns - 1) / columns;
        metricGrid.RowCount = rows;
        for (int col = 0; col < columns; col++) metricGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / columns));
        for (int row = 0; row < rows; row++) metricGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / rows));
        for (int i = 0; i < metricTiles.Count; i++)
        {
            int col = i % columns;
            int row = i / columns;
            metricTiles[i].Margin = new Padding(col == 0 ? 0 : 4, row == 0 ? 0 : 4, col == columns - 1 ? 0 : 4, row == rows - 1 ? 0 : 4);
            metricGrid.Controls.Add(metricTiles[i], col, row);
        }
        metricGrid.ResumeLayout(true);
    }

    CardPanel BuildNetworkTab()
    {
        var card = new CardPanel
        {
            Dock = DockStyle.Fill,
            Radius = 14,
            FillColor = UiTheme.Card,
            BorderColor = UiTheme.Line,
            Padding = new Padding(16, 15, 16, 14)
        };
        themedCards.Add(card);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 6,
            BackColor = UiTheme.Card
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 14));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 14));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var heroRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 3,
            RowCount = 2,
            BackColor = UiTheme.Card,
            Margin = new Padding(0, 0, 0, 8)
        };
        heroRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 20));
        heroRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        heroRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        statusDot.Margin = new Padding(0, 9, 0, 0);
        statusDot.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var b = new SolidBrush(currentDotColor);
            e.Graphics.FillEllipse(b, 0.5f, 0.5f, 8.5f, 8.5f);
        };

        networkSsidLabel.Text = "Wi-Fi";
        networkSsidLabel.Font = UiTheme.MakeFont(15.5f, FontStyle.Bold);
        networkSsidLabel.ForeColor = UiTheme.Ink;
        networkSsidLabel.BackColor = UiTheme.Card;
        networkSsidLabel.Margin = new Padding(0);

        networkBandChip.Text = "—";
        networkBandChip.Font = UiTheme.MakeFont(8.5f, FontStyle.Bold);
        networkBandChip.ForeColor = UiTheme.Muted;
        networkBandChip.BackColor = UiTheme.Tile;
        networkBandChip.Padding = new Padding(8, 3, 8, 3);
        networkBandChip.Anchor = AnchorStyles.Right;
        networkBandChip.Margin = new Padding(8, 4, 0, 0);

        networkSubtitleLabel.Text = "Reading interface details…";
        networkSubtitleLabel.Font = UiTheme.MakeFont(8.5f);
        networkSubtitleLabel.ForeColor = UiTheme.Muted;
        networkSubtitleLabel.BackColor = UiTheme.Card;
        networkSubtitleLabel.Margin = new Padding(0, 2, 0, 0);
        card.SizeChanged += (_, _) => networkSubtitleLabel.MaximumSize = new Size(Math.Max(180, card.ClientSize.Width - 60), 0);

        heroRow.Controls.Add(statusDot, 0, 0);
        heroRow.Controls.Add(networkSsidLabel, 1, 0);
        heroRow.Controls.Add(networkBandChip, 2, 0);
        heroRow.Controls.Add(networkSubtitleLabel, 1, 1);
        heroRow.SetColumnSpan(networkSubtitleLabel, 2);
        layout.Controls.Add(heroRow, 0, 0);

        var signalRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = UiTheme.Card,
            Margin = new Padding(0, 2, 0, 2)
        };
        signalRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        signalRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        signalBar.Dock = DockStyle.Fill;
        signalBar.Margin = new Padding(0, 6, 10, 6);
        signalTextLabel.Text = "0%";
        signalTextLabel.Font = UiTheme.MakeFont(8.25f, FontStyle.Bold);
        signalTextLabel.ForeColor = UiTheme.Muted;
        signalTextLabel.BackColor = UiTheme.Card;
        signalTextLabel.Anchor = AnchorStyles.Right;

        signalRow.Controls.Add(signalBar, 0, 0);
        signalRow.Controls.Add(signalTextLabel, 1, 0);
        layout.Controls.Add(signalRow, 0, 1);

        layout.Controls.Add(MakeDivider(), 0, 2);

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 4,
            BackColor = UiTheme.Card,
            Margin = new Padding(0)
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        for (int i = 0; i < 4; i++) grid.RowStyles.Add(new RowStyle(SizeType.Percent, 25f));

        grid.Controls.Add(MakeMetricTile("Receive link rate", valDownload, new Padding(0, 0, 5, 6)), 0, 0);
        grid.Controls.Add(MakeMetricTile("Transmit link rate", valUpload, new Padding(5, 0, 0, 6)), 1, 0);
        grid.Controls.Add(MakeMetricTile("Band / Channel", valBandChannel, new Padding(0, 3, 5, 6)), 0, 1);
        grid.Controls.Add(MakeMetricTile("Radio standard", valRadio, new Padding(5, 3, 0, 6)), 1, 1);
        grid.Controls.Add(MakeMetricTile("Security", valSecurity, new Padding(0, 3, 5, 0)), 0, 2);
        grid.Controls.Add(MakeMetricTile("AP BSSID", valBssid, new Padding(5, 3, 0, 0)), 1, 2);
        grid.Controls.Add(MakeMetricTile("Reconnects this session", valReconnects, new Padding(0, 3, 5, 0)), 0, 3);
        valReconnects.Text = "0";
        metricGrid = grid;
        layout.Controls.Add(grid, 0, 3);

        layout.Controls.Add(MakeDivider(), 0, 4);

        var savedRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = UiTheme.Card,
            Margin = new Padding(0)
        };
        savedRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        savedRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        savedRow.Controls.Add(new Label
        {
            Text = "Saved profile",
            Font = UiTheme.MakeFont(8.5f, FontStyle.Bold),
            ForeColor = UiTheme.Muted,
            BackColor = UiTheme.Card,
            AutoSize = true,
            Margin = new Padding(0, 0, 8, 0)
        }, 0, 0);

        savedProfileLabel.Text = "None matched";
        savedProfileLabel.Font = UiTheme.MakeFont(8.5f);
        savedProfileLabel.ForeColor = UiTheme.Ink;
        savedProfileLabel.BackColor = UiTheme.Card;
        savedProfileLabel.Dock = DockStyle.Fill;
        savedProfileLabel.TextAlign = ContentAlignment.MiddleRight;
        savedRow.Controls.Add(savedProfileLabel, 1, 0);
        layout.Controls.Add(savedRow, 0, 5);

        card.Controls.Add(layout);
        return card;
    }

    CardPanel MakeMetricTile(string caption, Label valueLabel, Padding margin)
    {
        var tile = new CardPanel
        {
            Dock = DockStyle.Fill,
            Radius = 10,
            FillColor = UiTheme.Tile,
            BorderColor = UiTheme.Line,
            Padding = new Padding(12, 9, 10, 9),
            Margin = margin
        };
        metricTiles.Add(tile);

        var inner = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = UiTheme.Tile
        };
        inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        inner.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        inner.Controls.Add(new Label
        {
            Text = caption,
            Font = UiTheme.MakeFont(8f),
            ForeColor = UiTheme.Muted,
            BackColor = UiTheme.Tile,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 2)
        }, 0, 0);

        valueLabel.Text = "—";
        valueLabel.Font = UiTheme.MakeFont(10.5f, FontStyle.Bold);
        valueLabel.ForeColor = UiTheme.Ink;
        valueLabel.BackColor = UiTheme.Tile;
        valueLabel.Dock = DockStyle.Fill;
        valueLabel.AutoEllipsis = true;
        valueLabel.TextAlign = ContentAlignment.MiddleLeft;
        inner.Controls.Add(valueLabel, 0, 1);

        tile.Controls.Add(inner);
        return tile;
    }

    CardPanel BuildProfilesTab()
    {
        var card = new CardPanel
        {
            Dock = DockStyle.Fill,
            Radius = 14,
            FillColor = UiTheme.Card,
            BorderColor = UiTheme.Line,
            Padding = new Padding(16, 14, 16, 14)
        };
        themedCards.Add(card);

        var form = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 9,
            BackColor = UiTheme.Card
        };
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        form.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        form.RowStyles.Add(new RowStyle(SizeType.Absolute, 14));
        form.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        form.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        form.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        form.RowStyles.Add(new RowStyle(SizeType.Absolute, 14));
        form.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        form.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        form.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var profileRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            BackColor = UiTheme.Card,
            Margin = new Padding(0)
        };
        profileRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        profileRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 40));
        profileRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 40));

        profilePicker.Dock = DockStyle.Fill;
        profilePicker.Margin = new Padding(0, 2, 0, 0);
        profilePicker.SelectedIndexChanged += (_, _) =>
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

        newButton = new PillButton { Text = "+", Kind = ButtonKind.IconGhost, Dock = DockStyle.Fill, Margin = new Padding(6, 0, 0, 2), Font = UiTheme.MakeFont(12f, FontStyle.Bold) };
        newButton.Click += (_, _) => NewProfile();
        deleteButton = new PillButton { Text = "×", Kind = ButtonKind.IconDanger, Dock = DockStyle.Fill, Margin = new Padding(6, 0, 0, 2), Font = UiTheme.MakeFont(12f, FontStyle.Bold) };
        deleteButton.Click += (_, _) => DeleteProfile();

        profileRow.Controls.Add(profilePicker, 0, 0);
        profileRow.Controls.Add(newButton, 1, 0);
        profileRow.Controls.Add(deleteButton, 2, 0);
        form.Controls.Add(profileRow, 0, 0);

        form.Controls.Add(MakeDivider(), 0, 1);
        form.Controls.Add(MakeInputGroup("Wi-Fi name (SSID)", ssidBox), 0, 2);
        form.Controls.Add(MakeInputGroup("Username", usernameBox), 0, 3);
        form.Controls.Add(MakeInputGroup("Password", passwordBox), 0, 4);
        foreach (var box in new[] { ssidBox, usernameBox, passwordBox })
            box.TextChanged += (_, _) => { if (!loading) dirty = true; };

        form.Controls.Add(MakeDivider(), 0, 5);

        autoLoginToggle.CheckedChanged += (_, _) => { if (!loading) dirty = true; };
        autoStartToggle.CheckedChanged += (_, _) => { if (!loading) dirty = true; };
        form.Controls.Add(MakeToggleRow("Auto sign-in when portal appears", autoLoginToggle), 0, 6);
        form.Controls.Add(MakeToggleRow("Launch on Windows startup", autoStartToggle), 0, 7);

        card.Controls.Add(form);
        return card;
    }

    void SwitchTab(int index)
    {
        activeTab = index;
        if (networkTabView is not null) networkTabView.Visible = index == 0;
        if (profilesTabView is not null) profilesTabView.Visible = index == 1;
        if (actionsNetworkPanel is not null) actionsNetworkPanel.Visible = index == 0;
        if (actionsProfilePanel is not null) actionsProfilePanel.Visible = index == 1;
        if (tabNetworkBtn is not null) tabNetworkBtn.Active = index == 0;
        if (tabAddBtn is not null) tabAddBtn.Active = index == 1;
    }

    Panel MakeDivider()
    {
        var wrap = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.Card, Padding = new Padding(0, 6, 0, 6) };
        var line = new Panel { Dock = DockStyle.Top, Height = 1, BackColor = UiTheme.Line };
        dividerLines.Add(line);
        wrap.Controls.Add(line);
        return wrap;
    }

    static Panel MakeInputGroup(string labelText, InputField input)
    {
        var group = new Panel { Dock = DockStyle.Top, AutoSize = true, BackColor = UiTheme.Card, Margin = new Padding(0, 0, 0, 8) };
        var label = new Label
        {
            Text = labelText,
            Font = UiTheme.MakeFont(8.5f, FontStyle.Bold),
            ForeColor = UiTheme.Ink,
            BackColor = UiTheme.Card,
            AutoSize = true,
            Dock = DockStyle.Top,
            Padding = new Padding(0, 0, 0, 4)
        };
        input.Dock = DockStyle.Top;
        group.Controls.Add(input);
        group.Controls.Add(label);
        return group;
    }

    static Panel MakeToggleRow(string text, ToggleSwitch toggle)
    {
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = UiTheme.Card,
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 2, 0, 4)
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 42));

        var label = new Label
        {
            Text = text,
            Font = UiTheme.MakeFont(9f),
            ForeColor = UiTheme.Ink,
            BackColor = UiTheme.Card,
            AutoSize = true,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Cursor = Cursors.Hand,
            Padding = new Padding(0, 3, 0, 3)
        };
        toggle.Anchor = AnchorStyles.Right;
        toggle.Margin = new Padding(0, 2, 0, 2);

        label.Click += (_, _) => toggle.Checked = !toggle.Checked;
        row.Click += (_, _) => toggle.Checked = !toggle.Checked;

        row.Controls.Add(label, 0, 0);
        row.Controls.Add(toggle, 1, 0);
        return row;
    }

    void SyncTintTimer()
    {
        bool shouldRun = Visible && WindowState != FormWindowState.Minimized && !IsDisposed;
        if (shouldRun && !tintTimer.Enabled) tintTimer.Start();
        else if (!shouldRun && tintTimer.Enabled) tintTimer.Stop();
    }

    void AdvanceTint()
    {
        if (!Visible || WindowState == FormWindowState.Minimized || IsDisposed) return;
        tintPhase += 0.038;
        UiTheme.ApplyTintPhase(tintPhase);

        BackColor = UiTheme.Page;
        if (rootPanel is not null) rootPanel.BackColor = UiTheme.Page;
        if (headerPanel is not null) headerPanel.BackColor = UiTheme.Page;
        if (brandPanel is not null) brandPanel.BackColor = UiTheme.Page;
        if (actionsNetworkPanel is not null) actionsNetworkPanel.BackColor = UiTheme.Page;
        if (actionsProfilePanel is not null) actionsProfilePanel.BackColor = UiTheme.Page;

        if (badgeCard is not null) { badgeCard.FillColor = UiTheme.Accent; badgeCard.Invalidate(false); }
        foreach (var card in themedCards) { card.BorderColor = UiTheme.Line; card.Invalidate(false); }
        foreach (var tile in metricTiles) { tile.BorderColor = UiTheme.Line; tile.Invalidate(false); }
        foreach (var line in dividerLines) line.BackColor = UiTheme.Line;

        tabNetworkBtn?.Invalidate();
        tabAddBtn?.Invalidate();
        statusDot.Invalidate();
        signalBar.FillColor = UiTheme.Accent;
        statusPill.Invalidate(false);
        checkNetBtn?.Invalidate();
        openAddBtn?.Invalidate();
        saveButton?.Invalidate();
        checkProfileBtn?.Invalidate();
        newButton?.Invalidate();
        deleteButton?.Invalidate();
        autoLoginToggle.Invalidate();
        autoStartToggle.Invalidate();
        if (activeTab == 1)
        {
            ssidBox.Invalidate(false);
            usernameBox.Invalidate(false);
            passwordBox.Invalidate(false);
        }
    }

    void UpdateWifiDisplay(WifiInfo info)
    {
        currentWifi = info;
        if (!info.Connected)
        {
            networkSsidLabel.Text = "Disconnected";
            networkBandChip.Text = "No Wi-Fi";
            signalBar.Percent = 0;
            signalTextLabel.Text = "0%";
            valDownload.Text = "—";
            valUpload.Text = "—";
            valBandChannel.Text = "—";
            valRadio.Text = "—";
            valSecurity.Text = "—";
            valBssid.Text = "—";
            savedProfileLabel.Text = "—";
            return;
        }

        networkSsidLabel.Text = info.Ssid;
        networkBandChip.Text = string.IsNullOrWhiteSpace(info.Band) ? "Wi-Fi" : info.Band;
        signalBar.Percent = info.SignalPercent;
        signalTextLabel.Text = string.IsNullOrWhiteSpace(info.Rssi)
            ? $"{info.SignalPercent}%"
            : $"{info.SignalPercent}%  ({info.Rssi} dBm)";
        valDownload.Text = string.IsNullOrWhiteSpace(info.RxMbps) ? "—" : $"{info.RxMbps} Mbps";
        valUpload.Text = string.IsNullOrWhiteSpace(info.TxMbps) ? "—" : $"{info.TxMbps} Mbps";
        valBandChannel.Text = string.IsNullOrWhiteSpace(info.Channel)
            ? (string.IsNullOrWhiteSpace(info.Band) ? "—" : info.Band)
            : $"{info.Band} · Ch {info.Channel}";
        valRadio.Text = string.IsNullOrWhiteSpace(info.RadioType) ? "—" : info.RadioType;
        valSecurity.Text = string.IsNullOrWhiteSpace(info.Authentication)
            ? "—"
            : info.Authentication.Replace("-Personal", "");
        valBssid.Text = string.IsNullOrWhiteSpace(info.Bssid) ? "—" : info.Bssid.ToUpperInvariant();

        var matched = settings.Profiles.FirstOrDefault(p => p.Ssid.Equals(info.Ssid, StringComparison.OrdinalIgnoreCase));
        savedProfileLabel.Text = matched is null ? "Not saved yet" : $"{matched.Username}";
        savedProfileLabel.ForeColor = matched is null ? UiTheme.Muted : UiTheme.Ink;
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
            SetStatus(StatusKind.Error, "Profile data needs attention", "Open the + tab and save your profile again.");
        }
        autoLoginToggle.Checked = settings.AutoLogin;
        autoStartToggle.Checked = settings.AutoStart;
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
        if (currentWifi.Connected) UpdateWifiDisplay(currentWifi);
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
        loading = false;
    }

    void NewProfile()
    {
        loading = true;
        profilePicker.SelectedIndex = -1;
        displayedProfileId = null;
        ssidBox.Clear();
        usernameBox.Clear();
        passwordBox.Clear();
        if (currentWifi.Connected) ssidBox.Text = currentWifi.Ssid;
        dirty = false;
        loading = false;
        profilePicker.Invalidate();
        (string.IsNullOrWhiteSpace(ssidBox.Text) ? (Control)ssidBox : usernameBox).Focus();
        SetStatus(StatusKind.Working, "New Wi-Fi profile", "Enter your network name and login details.");
    }

    bool SaveProfile()
    {
        string network = ssidBox.Text.Trim(), user = usernameBox.Text.Trim(), pass = passwordBox.Text;
        if (network.Length == 0 || user.Length == 0 || pass.Length == 0)
        {
            SetStatus(StatusKind.Error, "A detail is missing", "Enter the Wi-Fi name, username, and password.");
            if (network.Length == 0) ssidBox.Focus(); else if (user.Length == 0) usernameBox.Focus(); else passwordBox.Focus();
            return false;
        }
        var selected = SelectedProfile;
        if (selected is not null)
        {
            var duplicate = settings.Profiles.FirstOrDefault(p => p.Id != selected.Id && p.Ssid.Equals(network, StringComparison.OrdinalIgnoreCase));
            if (duplicate is not null)
            {
                SetStatus(StatusKind.Error, "Wi-Fi profile already exists", "Choose the existing profile for this network.");
                return false;
            }
            selected.Ssid = network;
            selected.Username = user;
            selected.Password = pass;
        }
        else
        {
            var duplicate = settings.Profiles.FirstOrDefault(p => p.Ssid.Equals(network, StringComparison.OrdinalIgnoreCase));
            if (duplicate is not null)
            {
                SetStatus(StatusKind.Error, "Wi-Fi profile already exists", "Select it from the profile list to update it.");
                return false;
            }
            selected = new Profile { Ssid = network, Username = user, Password = pass };
            settings.Profiles.Add(selected);
        }
        settings.SelectedProfileId = selected.Id;
        settings.AutoLogin = autoLoginToggle.Checked;
        settings.AutoStart = autoStartToggle.Checked;
        try { SaveSettings(); }
        catch (Exception ex)
        {
            SetStatus(StatusKind.Error, "Could not save profile", ex.Message);
            return false;
        }
        RefreshProfiles(selected.Id);
        dirty = false;
        SetStartup(settings.AutoStart);
        SetStatus(StatusKind.Online, "Profile saved", $"Watching {selected.Ssid}.");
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
        SaveSettings();
        RefreshProfiles(settings.SelectedProfileId);
        SetStatus(StatusKind.Idle, "Profile deleted", "Choose another network or add a new profile.");
    }

    void SaveSettings()
    {
        settings.AutoLogin = autoLoginToggle.Checked;
        settings.AutoStart = autoStartToggle.Checked;
        Directory.CreateDirectory(Path.GetDirectoryName(dataPath)!);
        var protectedSettings = new AppSettings
        {
            AutoStart = settings.AutoStart,
            AutoLogin = settings.AutoLogin,
            SelectedProfileId = settings.SelectedProfileId,
            Profiles = settings.Profiles.Select(p => new Profile
            {
                Id = p.Id,
                Ssid = p.Ssid,
                Username = p.Username,
                Password = Dpapi.Protect(p.Password)
            }).ToList()
        };
        string temp = dataPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(protectedSettings, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, dataPath, true);
    }

    async Task CheckNow(bool manual)
    {
        if (busy || IsDisposed) return;
        busy = true;
        try
        {
            var info = await GetCurrentWifiInfo();
            UpdateWifiDisplay(info);

            if (!info.Connected)
            {
                SetStatus(StatusKind.Idle, "Wi-Fi disconnected", "KietPass will check again when Windows reconnects.");
                return;
            }
            if (settings.Profiles.Count == 0)
            {
                SetStatus(StatusKind.Idle, "No saved profile", "Open the + tab to add login credentials.");
                return;
            }
            var profile = settings.Profiles.FirstOrDefault(p => p.Ssid.Equals(info.Ssid, StringComparison.OrdinalIgnoreCase));
            if (profile is null)
            {
                SetStatus(StatusKind.Idle, "No profile for this network", $"Open the + tab to save credentials for {info.Ssid}.");
                return;
            }
            var portal = await FindCaptivePortal();
            if (portal is null)
            {
                SetStatus(StatusKind.Online, "Connected", $"Internet is working on {info.Ssid}.");
                return;
            }
            if (!settings.AutoLogin && !manual)
            {
                SetStatus(StatusKind.Warning, "Sign-in needed", $"{info.Ssid} needs a portal sign-in. Click Check & refresh.");
                return;
            }
            SetStatus(StatusKind.Working, "Signing in", $"Sending your saved credentials for {info.Ssid}…");
            var result = await LoginToKietPortal(profile);
            if (result.Success)
            {
                await Task.Delay(1200);
                var stillCaptive = await FindCaptivePortal();
                if (stillCaptive is null)
                {
                    reconnectCount++;
                    valReconnects.Text = reconnectCount.ToString();
                    SetStatus(StatusKind.Online, "You’re online", $"Signed in to {info.Ssid}.");
                }
                else
                    SetStatus(StatusKind.Error, "Portal needs attention", result.Message ?? "The portal did not accept the sign-in. Check your credentials.");
            }
            else
            {
                SetStatus(StatusKind.Error, "Sign-in didn’t complete", result.Message ?? "KietPass will try again on its next check.");
            }
        }
        catch (Exception ex)
        {
            SetStatus(StatusKind.Error, "Could not check Wi-Fi", ex.Message);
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

    static async Task<WifiInfo> GetCurrentWifiInfo()
    {
        var psi = new ProcessStartInfo("netsh", "wlan show interfaces") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        using var process = Process.Start(psi);
        if (process is null) return WifiInfo.Disconnected;
        string output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();

        string Field(string pattern)
        {
            var m = Regex.Match(output, pattern, RegexOptions.IgnoreCase | RegexOptions.Multiline);
            return m.Success ? m.Groups[1].Value.Trim() : "";
        }

        string ssid = Field(@"^\s*SSID\s*:\s*(.+?)\s*$");
        string state = Field(@"^\s*State\s*:\s*(.+?)\s*$");
        if (ssid.Length == 0 || !state.Contains("connected", StringComparison.OrdinalIgnoreCase))
            return WifiInfo.Disconnected;

        string channel = Field(@"^\s*Channel\s*:\s*(\d+)\s*$");
        string band = Field(@"^\s*Band\s*:\s*(.+?)\s*$");
        if (band.Length == 0 && int.TryParse(channel, out int ch))
            band = ch <= 14 ? "2.4 GHz" : ch <= 177 ? "5 GHz" : "6 GHz";

        string sigRaw = Field(@"^\s*Signal\s*:\s*(\d+)\s*%");
        int.TryParse(sigRaw, out int sigPct);

        return new WifiInfo(
            Connected: true,
            Ssid: ssid,
            Band: band,
            Channel: channel,
            RxMbps: Field(@"^\s*Receive rate \(Mbps\)\s*:\s*(.+?)\s*$"),
            TxMbps: Field(@"^\s*Transmit rate \(Mbps\)\s*:\s*(.+?)\s*$"),
            SignalPercent: sigPct,
            Rssi: Field(@"^\s*Rssi\s*:\s*(.+?)\s*$"),
            RadioType: Field(@"^\s*Radio type\s*:\s*(.+?)\s*$"),
            Authentication: Field(@"^\s*Authentication\s*:\s*(.+?)\s*$"),
            Cipher: Field(@"^\s*Cipher\s*:\s*(.+?)\s*$"),
            Bssid: Field(@"^\s*(?:AP\s+)?BSSID\s*:\s*(.+?)\s*$"),
            Adapter: Field(@"^\s*Description\s*:\s*(.+?)\s*$"));
    }

    void SetStatus(StatusKind kind, string title, string detail)
    {
        var style = UiTheme.GetStatusStyle(kind);
        currentDotColor = style.DotColor;
        statusDot.Invalidate();

        networkSubtitleLabel.Text = detail;

        statusPill.FillColor = style.PillBackColor;
        statusPill.BorderColor = style.PillBorderColor;
        statusPillLabel.ForeColor = style.PillTextColor;
        statusPillLabel.Text = style.BadgeLabel;
        statusPill.Invalidate(false);

        var nextTrayIcon = AppIcons.CreateTrayIcon(style.DotColor);
        var prevTrayIcon = trayIcon;
        trayIcon = nextTrayIcon;
        tray.Icon = nextTrayIcon;
        prevTrayIcon?.Dispose();

        tray.Text = title.Length > 50 ? "KietPass: " + title[..40] : "KietPass: " + title;
    }

    void ShowWindow() { Show(); WindowState = FormWindowState.Normal; Activate(); }

    void ExitApp()
    {
        timer.Stop();
        tintTimer.Stop();
        tray.Visible = false;
        Application.Exit();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
            tintTimer.Dispose();
            tray.Dispose();
            probeClient.Dispose();
            portalClient.Dispose();
            trayIcon?.Dispose();
            appIcon?.Dispose();
        }
        base.Dispose(disposing);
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
            try { var result = new byte[output.Size]; Marshal.Copy(output.Data, result, 0, result.Length); return result; }
            finally { LocalFree(output.Data); }
        }
        finally { Marshal.FreeHGlobal(input.Data); }
    }
}
