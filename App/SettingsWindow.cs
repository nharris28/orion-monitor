using System;
using System.Drawing;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// The Settings window opened by the header gear button. Bionic/LM Studio-style
/// layout: a narrow navigation rail on the left (category headings), with the
/// selected category's controls shown in the content area to its right. Every
/// control reuses the app's existing building blocks (SegButton, WindowInput,
/// OptionCard) so the look stays identical to the main window.
///
/// This window never owns state — every change is pushed straight through to the
/// MainForm/Settings layer, and the Sync* methods pull state back in whenever the
/// window is opened or a value changes elsewhere.
/// </summary>
internal sealed class SettingsWindow : Form
{
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DarkTitleBar.Apply(this);
    }

    private const int NavWidth = 168;   // left navigation rail width
    private const int NavItemH = 38;    // nav row height
    private const int NavGap = 4;        // vertical gap between nav rows
    private const int NavTop = 12;       // top inset of the first nav row

    private static readonly Font NavFontReg  = new("Segoe UI", 9.5f);
    private static readonly Font NavFontBold = new("Segoe UI", 9.5f, FontStyle.Bold);

    private readonly MainForm _owner;
    private readonly NavItem[] _nav = null!;
    private OptionCard[][] _content = null!;
    private Panel _contentHost = null!;
    private Panel _navDivider = null!;
    private int _selected;

    // Card Preferences controls
    private SegButton _unitC = null!, _unitF = null!, _unitK = null!;
    private SegButton[] _ioPresets = null!;
    private WindowInput _ioCustom = null!;
    private SegButton[] _netPresets = null!;
    private WindowInput _netCustom = null!;

    // Diagnostics controls
    private ToggleSwitch _recordBtn = null!, _dragLogBtn = null!;

    // Application controls
    private ToggleSwitch _startupBtn = null!, _trayBtn = null!, _alwaysOnTopBtn = null!;
    private Label _updateHint = null!;
    private SegButton _updateBtn = null!;
    private Label _supportHint = null!;
    private ToggleSwitch _egpuBtn = null!;
    private Label _versionLabel = null!;

    internal SettingsWindow(MainForm owner)
    {
        _owner = owner;
        Text = "Settings";
        BackColor = Theme.Bg;
        ForeColor = Theme.Hi;
        Font = new Font("Segoe UI", 9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimumSize = new Size(560, 420);
        ClientSize = new Size(720, 500);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = false;
        try { Icon = owner.Icon; } catch { }

        BuildContent();

        // Left navigation rail
        var navPanel = new Panel { BackColor = Theme.Bg };
        _nav = new[]
        {
            new NavItem("Card Preferences", 0, () => SelectCategory(0)),
            new NavItem("Diagnostics",      1, () => SelectCategory(1)),
            new NavItem("Application",      2, () => SelectCategory(2)),
        };
        foreach (var item in _nav) navPanel.Controls.Add(item);
        // Dim version stamp pinned to the rail's bottom edge (Win11/LM Studio convention).
        _versionLabel = new Label
        {
            Text = "Orion Monitor v" + UpdateChecker.CurrentVersion(),
            AutoSize = false,
            Font = new Font("Segoe UI", 8f),
            ForeColor = Theme.Lo,
            BackColor = Theme.Bg,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        navPanel.Controls.Add(_versionLabel);
        Controls.Add(navPanel);

        _navDivider = new Panel { BackColor = Theme.Line, Width = 1 };
        Controls.Add(_navDivider);

        _contentHost = new Panel { BackColor = Theme.Bg, AutoScroll = true };
        // When the vertical scrollbar appears/disappears the client width changes; re-lay
        // out so the bubbles always match the new width exactly (converges in one pass).
        _contentHost.ClientSizeChanged += (s, e) =>
        {
            if (_content is not null) UiLayout.LayoutSettingsStack(_contentHost, _content[_selected]);
        };
        foreach (var category in _content)
            foreach (var card in category)
                _contentHost.Controls.Add(card);
        Controls.Add(_contentHost);

        SelectCategory(0);
        LayoutAll();
    }

    // ---------------- content construction ----------------

    private void BuildContent()
    {
        // ---- Card Preferences: two grouped bubbles, Windows 11 preference rows ----
        // Each row pairs a hint label (left) with its control cluster (pinned right);
        // the two graph-window rows share one bubble, split by a hairline divider.
        var temp = new OptionCard { Title = "Temperature" };
        _unitC = new SegButton("Celsius",    () => _owner.SetTempUnit(MainForm.TempUnit.C)) { Surface = Theme.Card };
        _unitF = new SegButton("Fahrenheit", () => _owner.SetTempUnit(MainForm.TempUnit.F)) { Surface = Theme.Card };
        _unitK = new SegButton("Kelvin",     () => _owner.SetTempUnit(MainForm.TempUnit.K)) { Surface = Theme.Card };
        temp.AddRow(MakeHint("Unit for all temperatures"), _unitC, _unitF, _unitK);

        var graphs = new OptionCard { Title = "Graphs" };
        (_ioPresets, _ioCustom) = AddGraphRow(graphs, "Storage read/write", _owner.SetIoWindow);
        graphs.AddDividerRow();
        (_netPresets, _netCustom) = AddGraphRow(graphs, "Network traffic", _owner.SetNetWindow);

        // ---- Diagnostics: one bubble per tool ----
        // Boolean settings use a ToggleSwitch: hint left, switch pinned right (the
        // Windows 11 preference-row convention) — state is visible at a glance.
        var record = new OptionCard { Title = "Record Log" };
        _recordBtn = new ToggleSwitch("Record log", _owner.ToggleRecordLog) { Surface = Theme.Card };
        record.AddRow(MakeHint("Off by default; writes a small rotating log when on."), _recordBtn);

        var drag = new OptionCard { Title = "Drag Log" };
        _dragLogBtn = new ToggleSwitch("Drag log", _owner.ToggleDragLog) { Surface = Theme.Card };
        drag.AddRow(MakeHint("Off by default; records card drag events only when on."), _dragLogBtn);

        var report = new OptionCard { Title = "Sensor Report" };
        report.AddRow(MakeHint("Saves every sensor reading to a shareable text file."));
        report.AddRow(new SegButton("Export Sensor Report", _owner.ExportSensorReport) { Surface = Theme.Card });

        var support = new OptionCard { Title = "Support" };
        _supportHint = MakeHint("Copies a system summary (OS, hardware, RAM slots, recent errors) for bug reports.");
        support.AddRow(_supportHint);
        support.AddRow(new SegButton("Copy System Info", _owner.CopySystemInfo) { Surface = Theme.Card });

        // ---- Application: one bubble per setting ----
        var startup = new OptionCard { Title = "Run at Startup" };
        _startupBtn = new ToggleSwitch("Run at startup", _owner.ToggleRunAtStartup) { Surface = Theme.Card };
        startup.AddRow(MakeHint("Launches with Windows (may ask permission at sign-in)."), _startupBtn);

        var tray = new OptionCard { Title = "Start Minimized to Tray" };
        _trayBtn = new ToggleSwitch("Start minimized to tray", _owner.ToggleStartMinimized) { Surface = Theme.Card };
        tray.AddRow(MakeHint("Begin hidden in the system tray instead of on the taskbar."), _trayBtn);

        var onTop = new OptionCard { Title = "Always on Top" };
        _alwaysOnTopBtn = new ToggleSwitch("Always on top", _owner.ToggleAlwaysOnTop) { Surface = Theme.Card };
        onTop.AddRow(MakeHint("Keep the main window above all other windows."), _alwaysOnTopBtn);

        var restore = new OptionCard { Title = "Restore Defaults" };
        restore.AddRow(MakeHint("Resets card names and layout, units, graph lengths, and window and launch options."));
        restore.AddRow(new SegButton("Restore Defaults", _owner.RestoreDefaults) { Surface = Theme.Card, Danger = true });

        var updates = new OptionCard { Title = "Check for Updates" };
        // Static installed-version line (mirrors the nav rail's stamp, from the same
        // csproj-derived source). Separate from _updateHint, which is replaced by
        // check results — the version must survive every check outcome.
        updates.AddRow(MakeHint("Installed version v" + UpdateChecker.CurrentVersion()));
        _updateHint = MakeHint("Checks GitHub for the latest released version.");
        updates.AddRow(_updateHint);
        _updateBtn = new SegButton("Check for Updates", _owner.CheckForUpdates) { Surface = Theme.Card };
        updates.AddRow(_updateBtn);

        var egpu = new OptionCard { Title = "eGPU Button" };
        _egpuBtn = new ToggleSwitch("eGPU button", _owner.ToggleEgpuButton) { Surface = Theme.Card };
        egpu.AddRow(MakeHint("Adds an eGPU switch to the GPU card. A GPU marked as external is left out of the Power card's total."), _egpuBtn);

        _content = new[]
        {
            new[] { temp, graphs, egpu },
            new[] { record, drag, report, support },
            new[] { startup, tray, onTop, updates, restore },
        };
    }

    /// <summary>One graph-length row: the shared shortcuts plus a custom box.</summary>
    private static (SegButton[] presets, WindowInput custom) AddGraphRow(OptionCard card, string what, Action<int> apply)
    {
        var presets = Array.ConvertAll(Settings.GraphPresetsSec,
            sec => new SegButton($"{sec}s", () => apply(sec)) { Surface = Theme.Card });
        var custom = new WindowInput { Min = Settings.GraphMinSec, Max = Settings.GraphMaxSec, Surface = Theme.Card };
        custom.Committed += apply;
        var hint = MakeHint($"{what} history ({Settings.GraphMinSec}–{Settings.GraphMaxSec} s)");
        card.AddRow(new Control[] { hint }.Concat(presets).Append(custom).ToArray());
        return (presets, custom);
    }

    private static Label MakeHint(string text) => new()
    {
        Text = text,
        AutoSize = false,
        Font = new Font("Segoe UI", 8.5f),
        ForeColor = Theme.Lo,
        BackColor = Theme.Card
    };

    // ---------------- navigation ----------------

    private void SelectCategory(int index)
    {
        if (_content is null || index < 0 || index >= _content.Length) return;
        _selected = index;
        for (int i = 0; i < _nav.Length; i++) _nav[i].SetSelected(i == index);
        for (int c = 0; c < _content.Length; c++)
            foreach (var card in _content[c])
                card.Visible = c == index;
        UiLayout.LayoutSettingsStack(_contentHost, _content[_selected]);
        _contentHost.AutoScrollPosition = new Point(0, 0); // always start a category at the top
    }

    /// <summary>Standard UI scale for the nav rail: 1.0 at 96 DPI, growing with the window's
    /// DPI. Nav fonts are point-sized and already scale on their own; only the pixel
    /// metrics need this.</summary>
    private float DpiScale => Math.Clamp((DeviceDpi > 0 ? DeviceDpi : 96) / 96f, 0.9f, 2.0f);

    private void LayoutAll()
    {
        if (_nav is null || _content is null) return;
        int w = ClientSize.Width, h = ClientSize.Height;
        if (w <= 0 || h <= 0) return;

        float s = DpiScale;
        int navW = Math.Max(80, (int)Math.Round(NavWidth * s));
        int navH = Math.Max(20, (int)Math.Round(NavItemH * s));
        int navGap = (int)Math.Round(NavGap * s);
        int navTop = (int)Math.Round(NavTop * s);

        _navDivider.Bounds = new Rectangle(navW, 0, 1, h);
        var navPanel = (Panel)_nav[0].Parent!;
        navPanel.Bounds = new Rectangle(0, 0, navW, h);
        int y = navTop;
        foreach (var item in _nav) { item.Bounds = new Rectangle(0, y, navW, navH); y += navH + navGap; }
        int vh = (int)Math.Round(30 * s);
        int vx = (int)Math.Round(14 * s);
        _versionLabel.Bounds = new Rectangle(vx, h - vh - (int)Math.Round(8 * s), Math.Max(1, navW - vx), vh);

        _contentHost.Bounds = new Rectangle(navW + 1, 0, Math.Max(1, w - navW - 1), h);
        UiLayout.LayoutSettingsStack(_contentHost, _content[_selected]);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitToContent();
    }

    /// <summary>
    /// Opens the window at a size that shows the tallest category in full — no scrolling
    /// needed — clamped to the current monitor's work area. The content host keeps
    /// AutoScroll only as a fallback for unusually small screens.
    /// </summary>
    private void FitToContent()
    {
        if (_content is null) return;
        int tallest = 0;
        foreach (var category in _content)
            tallest = Math.Max(tallest, UiLayout.DesiredStackHeight(this, category));
        if (tallest <= 0) return;
        try
        {
            var wa = Screen.FromHandle(Handle).WorkingArea;
            float s = DpiScale;
            int w = Math.Clamp((int)Math.Round(720 * s), MinimumSize.Width, wa.Width - 48);
            int h = Math.Clamp(tallest, MinimumSize.Height, wa.Height - 48);
            if (ClientSize != new Size(w, h)) ClientSize = new Size(w, h);
        }
        catch { }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutAll();
    }

    // ---------------- state sync (called by MainForm) ----------------

    internal void SyncUnitSelection(MainForm.TempUnit unit)
    {
        if (IsDisposed) return;
        _unitC.SetSelected(unit == MainForm.TempUnit.C);
        _unitF.SetSelected(unit == MainForm.TempUnit.F);
        _unitK.SetSelected(unit == MainForm.TempUnit.K);
    }

    internal void SyncIoWindow(int seconds) => SyncGraphRow(_ioPresets, _ioCustom, seconds);
    internal void SyncNetWindow(int seconds) => SyncGraphRow(_netPresets, _netCustom, seconds);

    private void SyncGraphRow(SegButton[] presets, WindowInput custom, int seconds)
    {
        if (IsDisposed) return;
        for (int i = 0; i < presets.Length; i++)
            presets[i].SetSelected(seconds == Settings.GraphPresetsSec[i]);
        custom.Value = seconds;
    }

    internal void SyncRecordLog(bool on)      { if (!IsDisposed) _recordBtn.SetOn(on); }
    internal void SyncDragLog(bool on)        { if (!IsDisposed) _dragLogBtn.SetOn(on); }
    internal void SyncStartup(bool enabled)   { if (!IsDisposed) _startupBtn.SetOn(enabled); }
    internal void SyncTray(bool on)           { if (!IsDisposed) _trayBtn.SetOn(on); }
    internal void SyncAlwaysOnTop(bool on)    { if (!IsDisposed) _alwaysOnTopBtn.SetOn(on); }
    internal void SyncEgpuButton(bool on)     { if (!IsDisposed) _egpuBtn.SetOn(on); }

    /// <summary>Updates the update-check hint line and re-fits the content font.</summary>
    internal void SetUpdateHint(string text)
    {
        if (IsDisposed) return;
        _updateHint.Text = text;
        UiLayout.LayoutSettingsStack(_contentHost, _content[_selected]);
    }

    internal void SetUpdateBusy(bool busy)
    {
        if (!IsDisposed) _updateBtn.Enabled = !busy;
    }

    /// <summary>Updates the support hint line and re-fits the content stack.</summary>
    internal void SetSupportHint(string text)
    {
        if (IsDisposed) return;
        _supportHint.Text = text;
        UiLayout.LayoutSettingsStack(_contentHost, _content[_selected]);
    }

    // ---------------- nav item ----------------

    private sealed class NavItem : PressableControl
    {
        private readonly string _text;
        private readonly int _icon; // 0 = sliders, 1 = pulse, 2 = window grid
        private bool _selected;

        internal NavItem(string text, int icon, Action onClick) : base(text, new Size(NavWidth, NavItemH), onClick)
        {
            _text = text;
            _icon = icon;
            ArrowKeysMoveFocus = true;
        }

        internal void SetSelected(bool sel) { _selected = sel; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            PaintChip(g, Theme.Bg);
            bool active = _selected || Hovered;
            if (_selected && !Hovered)
            {
                using var path = ChipPath(ChipRadius);
                g.FillPath(Gfx.Brush(Theme.Hover), path);
            }
            // Win11-style selected affordance: a small accent pill at the rail's left edge.
            if (_selected)
            {
                float s0 = Math.Clamp((DeviceDpi > 0 ? DeviceDpi : 96) / 96f, 0.9f, 2.0f);
                int barW = Math.Max(2, (int)Math.Round(3 * s0));
                int barH = Math.Max(8, Height - (int)Math.Round(12 * s0));
                using var bar = CardPanel.RoundedRect(new Rectangle(0, (Height - barH) / 2, barW, barH), barW / 2f);
                g.FillPath(Gfx.Brush(Theme.Accent), bar);
            }
            var color = active ? Theme.Hi : Theme.Md;
            float scale = Math.Clamp((DeviceDpi > 0 ? DeviceDpi : 96) / 96f, 0.9f, 2.0f);
            int iconX = (int)Math.Round(14 * scale);
            int iconW = (int)Math.Round(16 * scale);
            DrawNavIcon(g, color, scale, iconX, (Height - iconW) / 2, active);
            var font = _selected ? NavFontBold : NavFontReg;
            int textX = iconX + iconW + (int)Math.Round(8 * scale);
            TextRenderer.DrawText(g, _text, font, new Rectangle(textX, 0, Math.Max(0, Width - textX), Height),
                color, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        /// <summary>Draws one of three small vector line icons inside a 16x16 design box
        /// scaled by <paramref name="scale"/>: 0 = sliders (Card Preferences), 1 = pulse
        /// (Diagnostics), 2 = window grid (Application). Vector-drawn (no image assets);
        /// stroke width scales with DPI so the icons match the label weight.</summary>
        private void DrawNavIcon(Graphics g, Color color, float scale, int boxX, int boxY, bool knobFillOnHover)
        {
            PointF P(float x, float y) => new(boxX + x * scale, boxY + y * scale);
            var pen = Gfx.Pen(color, Math.Max(1f, 1.4f * scale)); // cached pen — must NOT be disposed
            switch (_icon)
            {
                case 0: // sliders: two rails with one knob each
                    g.DrawLine(pen, P(1, 5), P(15, 5));
                    g.DrawLine(pen, P(1, 11), P(15, 11));
                    DrawKnob(g, pen, P(10, 5), 2.2f, scale, knobFillOnHover);
                    DrawKnob(g, pen, P(5, 11), 2.2f, scale, knobFillOnHover);
                    break;
                case 1: // pulse / heartbeat line
                    g.DrawLines(pen, new[] { P(1, 8), P(5, 8), P(7.5f, 3), P(10, 13), P(12.5f, 8), P(15, 8) });
                    break;
                case 2: // 2x2 window grid
                    foreach (var (gx, gy) in new[] { (1f, 1f), (9f, 1f), (1f, 9f), (9f, 9f) })
                    {
                        var r = new Rectangle((int)Math.Round(boxX + gx * scale), (int)Math.Round(boxY + gy * scale),
                                              (int)Math.Round(6 * scale), (int)Math.Round(6 * scale));
                        using var sq = CardPanel.RoundedRect(r, Math.Max(1f, 1.5f * scale));
                        g.DrawPath(pen, sq);
                    }
                    break;
            }
        }

        /// <summary>The slider knob: a small circle filled with the row's background so the
        /// rail line appears to pass behind it.</summary>
        private void DrawKnob(Graphics g, Pen pen, PointF center, float radius, float scale, bool fillOnHover)
        {
            float r = radius * scale;
            var rect = new RectangleF(center.X - r, center.Y - r, r * 2, r * 2);
            var bg = Gfx.Brush(fillOnHover ? Theme.Hover : Theme.Bg); // cached brush — must NOT be disposed
            g.FillEllipse(bg, rect);
            g.DrawEllipse(pen, rect);
        }
    }
}