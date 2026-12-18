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
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    /// <summary>Applies the same immersive dark title bar the main window uses.</summary>
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try
        {
            int useDark = 1;
            DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));
        }
        catch { }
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
    private readonly int[] _ioPresetValues = { 10, 30, 60 };
    private WindowInput _ioCustom = null!;
    private SegButton[] _netPresets = null!;
    private readonly int[] _netPresetValues = { 60, 120, 300 };
    private WindowInput _netCustom = null!;

    // Diagnostics controls
    private SegButton _recordBtn = null!, _dragLogBtn = null!;

    // Application controls
    private SegButton _startupBtn = null!, _trayBtn = null!, _alwaysOnTopBtn = null!;
    private Label _updateHint = null!;
    private SegButton _updateBtn = null!;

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
            new NavItem("Card Preferences", () => SelectCategory(0)),
            new NavItem("Diagnostics",      () => SelectCategory(1)),
            new NavItem("Application",      () => SelectCategory(2)),
        };
        foreach (var item in _nav) navPanel.Controls.Add(item);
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
        // ---- Card Preferences: one bubble per setting group ----
        var unit = new OptionCard { Title = "Temperature Unit" };
        unit.AddRow(MakeHint("Display unit for all temperature readings."));
        _unitC = new SegButton("Celsius",    () => _owner.SetTempUnit(MainForm.TempUnit.C)) { Surface = Theme.Card };
        _unitF = new SegButton("Fahrenheit", () => _owner.SetTempUnit(MainForm.TempUnit.F)) { Surface = Theme.Card };
        _unitK = new SegButton("Kelvin",     () => _owner.SetTempUnit(MainForm.TempUnit.K)) { Surface = Theme.Card };
        unit.AddRow(_unitC, _unitF, _unitK);

        var ioWin = new OptionCard { Title = "Storage Graph Window" };
        ioWin.AddRow(MakeHint("Time window shown on the storage read/write graph."));
        _ioPresets = new[]
        {
            new SegButton("10s", () => _owner.SetIoWindow(10))  { Surface = Theme.Card },
            new SegButton("30s", () => _owner.SetIoWindow(30))  { Surface = Theme.Card },
            new SegButton("60s", () => _owner.SetIoWindow(60))  { Surface = Theme.Card },
        };
        _ioCustom = new WindowInput { Min = 5, Max = 300, Surface = Theme.Card };
        _ioCustom.Committed += v => _owner.SetIoWindow(v);
        ioWin.AddRow(_ioPresets[0], _ioPresets[1], _ioPresets[2], _ioCustom);
        ioWin.AddRow(MakeHint("Custom: 5\u2013300 s."));

        var netWin = new OptionCard { Title = "Network Graph Window" };
        netWin.AddRow(MakeHint("Time window shown on the network traffic graph."));
        _netPresets = new[]
        {
            new SegButton("60s",  () => _owner.SetNetWindow(60))  { Surface = Theme.Card },
            new SegButton("120s", () => _owner.SetNetWindow(120)) { Surface = Theme.Card },
            new SegButton("300s", () => _owner.SetNetWindow(300)) { Surface = Theme.Card },
        };
        _netCustom = new WindowInput { Min = 5, Max = 300, Surface = Theme.Card };
        _netCustom.Committed += v => _owner.SetNetWindow(v);
        netWin.AddRow(_netPresets[0], _netPresets[1], _netPresets[2], _netCustom);
        netWin.AddRow(MakeHint("Custom: 5\u2013300 s."));

        // ---- Diagnostics: one bubble per tool ----
        var record = new OptionCard { Title = "Record Log" };
        record.AddRow(MakeHint("Off by default; writes a small rotating log when on."));
        _recordBtn = new SegButton("Record Log", _owner.ToggleRecordLog) { Surface = Theme.Card };
        record.AddRow(_recordBtn);

        var drag = new OptionCard { Title = "Drag Log" };
        drag.AddRow(MakeHint("Off by default; records card drag events only when on."));
        _dragLogBtn = new SegButton("Drag Log", _owner.ToggleDragLog) { Surface = Theme.Card };
        drag.AddRow(_dragLogBtn);

        var report = new OptionCard { Title = "Sensor Report" };
        report.AddRow(MakeHint("Saves every sensor reading to a shareable text file."));
        report.AddRow(new SegButton("Export Sensor Report", _owner.ExportSensorReport) { Surface = Theme.Card });

        // ---- Application: one bubble per setting ----
        var startup = new OptionCard { Title = "Run at Startup" };
        startup.AddRow(MakeHint("Launches with Windows (may ask permission at sign-in)."));
        _startupBtn = new SegButton("Run at Startup", _owner.ToggleRunAtStartup) { Surface = Theme.Card };
        startup.AddRow(_startupBtn);

        var tray = new OptionCard { Title = "Start Minimized to Tray" };
        tray.AddRow(MakeHint("Begin hidden in the system tray instead of on the taskbar."));
        _trayBtn = new SegButton("Start Minimized to Tray", _owner.ToggleStartMinimized) { Surface = Theme.Card };
        tray.AddRow(_trayBtn);

        var onTop = new OptionCard { Title = "Always on Top" };
        onTop.AddRow(MakeHint("Keep the main window above all other windows."));
        _alwaysOnTopBtn = new SegButton("Always on Top", _owner.ToggleAlwaysOnTop) { Surface = Theme.Card };
        onTop.AddRow(_alwaysOnTopBtn);

        var restore = new OptionCard { Title = "Restore Defaults" };
        restore.AddRow(MakeHint("Resets custom names, units, and both graph windows."));
        restore.AddRow(new SegButton("Restore Defaults", _owner.RestoreDefaults) { Surface = Theme.Card });

        var updates = new OptionCard { Title = "Check for Updates" };
        _updateHint = MakeHint("Checks GitHub for the latest released version.");
        updates.AddRow(_updateHint);
        _updateBtn = new SegButton("Check for Updates", _owner.CheckForUpdates) { Surface = Theme.Card };
        updates.AddRow(_updateBtn);

        _content = new[]
        {
            new[] { unit, ioWin, netWin },
            new[] { record, drag, report },
            new[] { startup, tray, onTop, restore, updates },
        };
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

    internal void SyncIoWindow(int seconds)
    {
        if (IsDisposed) return;
        for (int i = 0; i < _ioPresets.Length; i++)
            _ioPresets[i].SetSelected(seconds == _ioPresetValues[i]);
        _ioCustom.Value = seconds;
    }

    internal void SyncNetWindow(int seconds)
    {
        if (IsDisposed) return;
        for (int i = 0; i < _netPresets.Length; i++)
            _netPresets[i].SetSelected(seconds == _netPresetValues[i]);
        _netCustom.Value = seconds;
    }

    internal void SyncRecordLog(bool on)      { if (!IsDisposed) _recordBtn.SetSelected(on); }
    internal void SyncDragLog(bool on)        { if (!IsDisposed) _dragLogBtn.SetSelected(on); }
    internal void SyncStartup(bool enabled)   { if (!IsDisposed) _startupBtn.SetSelected(enabled); }
    internal void SyncTray(bool on)           { if (!IsDisposed) _trayBtn.SetSelected(on); }
    internal void SyncAlwaysOnTop(bool on)    { if (!IsDisposed) _alwaysOnTopBtn.SetSelected(on); }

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

    // ---------------- nav item ----------------

    private sealed class NavItem : Panel
    {
        private readonly string _text;
        private bool _selected, _hover;

        internal NavItem(string text, Action onClick)
        {
            _text = text;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
                   | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
            Cursor = Cursors.Hand;
            TabStop = false;
            Height = NavItemH;
            Click += (s, e) => onClick();
            MouseEnter += (s, e) => { _hover = true; Invalidate(); };
            MouseLeave += (s, e) => { _hover = false; Invalidate(); };
        }

        internal void SetSelected(bool sel) { _selected = sel; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            // Brushes come from the shared Gfx cache — no per-paint allocation.
            g.FillRectangle(Gfx.Brush(Theme.Bg), ClientRectangle);
            if (_selected || _hover)
            {
                using var path = CardPanel.RoundedRect(new Rectangle(1, 1, Math.Max(0, Width - 2), Math.Max(0, Height - 2)), 6f);
                g.FillPath(Gfx.Brush(Theme.Hover), path);
            }
            var color = _selected || _hover ? Theme.Hi : Theme.Md;
            var font = _selected ? NavFontBold : NavFontReg;
            TextRenderer.DrawText(g, _text, font, new Rectangle(14, 0, Math.Max(0, Width - 14), Height),
                color, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}