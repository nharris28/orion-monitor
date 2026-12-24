using System;
using System.IO;
using System.Reflection;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Drawing;
using System.Drawing.Drawing2D;
using LibreHardwareMonitor.Hardware;

namespace HwMonitor;

public sealed partial class MainForm : Form, IMessageFilter
{
    // ---- palette (aliases to the shared Theme so moved-out controls share one source) ----
    private static readonly Color Bg = Theme.Bg;
    private static readonly Color Card = Theme.Card;
    private static readonly Color Line = Theme.Line;
    private static readonly Color Hi = Theme.Hi;
    private static readonly Color Md = Theme.Md;
    private static readonly Color Lo = Theme.Lo;
    private static readonly FontFamily LightFace = Theme.LightFace;

    // header
    private Panel _headerLine = null!;
    private ChevronCircleButton _chevronBtn = null!;
    private bool _headerCollapsed; // true = header bar (tabs/status) hidden, just the chevron strip

    // The monitor panel holds the sensor cards. All options now live in the separate
    // Settings window (opened by the header gear button), so the in-form tab/panel
    // fields are gone; these two remain to bridge that window.
    private Panel _monitorPanel = null!;
    private NotifyIcon? _trayIcon;
    private TempTrayIcon? _cpuTray, _gpuTray;
    private Rectangle _lastNormalBounds; // last non-maximized window placement; saved on exit so the next session reopens here

    public MainForm()
    {
        Settings.Load();
        // Adopt the persisted temperature unit BEFORE any card is painted, so the app
        // reopens in the unit the user last chose (this used to reset to C every launch).
        _tempUnit = Settings.GetTempUnit() switch { "F" => TempUnit.F, "K" => TempUnit.K, _ => TempUnit.C };
        Application.AddMessageFilter(this); // drag-to-swap filter must see all messages
        _cardOrder = Settings.GetCardOrder(); // validated list of the active card ids
#if ORION_TEST
        // QA hook: append extra card types for visual QA of cards not in the default layout
        // (comma-separated ids, e.g. "net,health"). Test builds only; never affects releases.
        var extraTestCards = Environment.GetEnvironmentVariable("ORION_TEST_EXTRA_CARDS");
        if (!string.IsNullOrEmpty(extraTestCards))
            _cardOrder = _cardOrder.Concat(extraTestCards.Split(',').Select(t => t.Trim()).Where(t => t.Length > 0 && CardTypes.Any(ct => ct.Id == t))).ToArray();
#endif
        Text = "Orion Monitor";
        BackColor = Bg;
        ForeColor = Hi;
        Font = new Font("Segoe UI", 9.5f);
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(820, 600);
        MinimumSize = new Size(680, 600);
        // One grid row is worth this many client pixels at the default window size; the
        // window grows/shrinks by whole row pitches when cards are added or removed so
        // cards keep their standard proportions.
        _rowPitch = Math.Max(120, (600 - UiLayout.HeaderH - UiLayout.FooterH - 14 + UiLayout.Gap) / 2);
        DoubleBuffered = true;
        try { var appIcon = LoadIcon(); if (appIcon != null) Icon = appIcon; } catch { }
        BuildUi();
        ResizeForCardCount(); // shrink/grow the window to match the restored card count
        // Always perform the initial layout explicitly. It used to ride along as a side
        // effect of ResizeForCardCount changing ClientSize (which fires OnSizeChanged),
        // but when the restored card count already matches the initial _displayRows the
        // guard there returns early, no size event fires, and the cards were left at
        // their default unpositioned state until the user resized the window (100%-scale
        // machines never got the DPI-scaling size event that masked this on others).
        LayoutUi();
        RestoreSavedWindowPosition(); // reopen where the user last closed the window (item #4, 2026-12-23); invalid/absent -> stays CenterScreen
        // Track the last NORMAL (non-maximized) placement: if the app is closed while
        // maximized, we still remember where the window sits when it is restored.
        Resize += (s, e) =>
        {
            if (WindowState == FormWindowState.Normal) _lastNormalBounds = Bounds;
            UpdateCardsShown();
        };
        VisibleChanged += (s, e) => UpdateCardsShown();
        SetupTrayIcon();      // system-tray icon: the anchor for "start minimized to tray"
        SetupTempTrayIcons(); // per-component tray icons showing live, heat-coloured temps
        _startHidden = Settings.GetStartMinimized();
        // "Always on top": the persisted preference is applied once here at startup;
        // the Settings-window toggle flips TopMost live while the app runs.
        TopMost = Settings.GetAlwaysOnTop();
#if ORION_TEST
        // QA harness hook: boot directly into move mode so the unlocked-state visuals
        // (X buttons, "+" button) can be captured without any user interaction.
        if (Environment.GetEnvironmentVariable("ORION_TEST_UNLOCK") == "1") ToggleMoveMode();
        if (Environment.GetEnvironmentVariable("ORION_TEST_MENU") == "1") Shown += (s, e) => ShowAddCardMenu();
#endif

        // Wire the refresh timer to the update handler. Without this the engine does a
        // single read at startup and then never refreshes again (data looks "static").
        _timer.Tick += OnTick;
        _animTimer.Tick += AnimTick;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Sensor-engine lifecycle (Audit Protocol rule 4, implemented 2026-12-21): set the
        // shutdown flag FIRST so every background path (Start guards, the self-heal retry,
        // gather callbacks) stops touching hardware, then stop the timers and detach the
        // engine. The native handle set is closed only AFTER any in-flight gather completes
        // (drain), never concurrently with it -- closing hardware while a background
        // h.Update() runs was a shutdown race flagged by external review of 1.7.3.
        _shuttingDown = true;
        try { _timer.Stop(); } catch { }
        try { _animTimer.Stop(); } catch { }
        // Abort any in-flight update download so it can't outlive the form (fix 4, 2026-12-21).
        try { _updateCts?.Cancel(); } catch { }
        try { _updateCts?.Dispose(); } catch { }
        _updateCts = null;
        var computer = System.Threading.Interlocked.Exchange(ref _computer, null);
        var poll = _pollTask;
        if (poll is { IsCompleted: false })
            _ = poll.ContinueWith(_ => { try { computer?.Close(); } catch { } }, TaskScheduler.Default); // drain, then release WMI / NVML / native sensor handles
        else
            try { computer?.Close(); } catch { }   // releases WMI / NVML / native sensor handles
        // A session still being recorded ends here, so its report is kept.
        try { EndSession(show: false); } catch (Exception ex) { ErrLog("session-end", ex); }
        // Remove the tray icons so a stale ghost icon never lingers after exit.
        try { _trayIcon?.Dispose(); } catch { }
        _trayIcon = null;
        try { _cpuTray?.Dispose(); } catch { }
        try { _gpuTray?.Dispose(); } catch { }
        _cpuTray = null;
        _gpuTray = null;
        // Close the Settings window (if open) so it can't outlive its owner form.
        try { _settingsWindow?.Close(); } catch { }
        _settingsWindow = null;
        // Persist the window placement for the next session (item #4). Only the last
        // NORMAL bounds are stored, so closing while maximized never freezes a
        // full-screen window into the restored state.
        try
        {
            var b = WindowState == FormWindowState.Normal ? Bounds : _lastNormalBounds;
            if (b.Width > 0 && b.Height > 0)
                Settings.SetWindowBounds($"{b.X},{b.Y},{b.Width},{b.Height}");
        }
        catch { }
        base.OnFormClosing(e);
    }

    // ---------------- window placement persistence (item #4) ----------------

    /// <summary>Restores the window position/size persisted by Settings. Saved bounds are
    /// physical pixels; anything malformed, smaller than MinimumSize, or entirely off every
    /// attached monitor (setup changed between sessions) is ignored and the window opens
    /// centered instead. Mixed-DPI shifts are tolerated by the same validation.</summary>
    private void RestoreSavedWindowPosition()
    {
        var saved = Settings.GetWindowBounds();
        if (string.IsNullOrWhiteSpace(saved)) return;
        var parts = saved.Split(',');
        if (parts.Length != 4) return;
        if (!int.TryParse(parts[0], out int x) || !int.TryParse(parts[1], out int y) ||
            !int.TryParse(parts[2], out int w) || !int.TryParse(parts[3], out int h)) return;
        if (w < MinimumSize.Width || h < MinimumSize.Height) return;
        var virtualScreen = Screen.GetBounds(new System.Drawing.Point(0, 0)); // union of all monitors
        if (!virtualScreen.IntersectsWith(new Rectangle(x, y, w, h))) return; // no monitor there anymore
        StartPosition = FormStartPosition.Manual;
        try { Bounds = new Rectangle(x, y, w, h); }
        catch { StartPosition = FormStartPosition.CenterScreen; }
    }

    // ---------------- system tray ----------------

    /// <summary>Creates the tray icon that gives "start minimized to tray" somewhere to
    /// hide and provides an always-available way back into the app (Open / Exit).
    /// Disposed in OnFormClosing so no ghost icon survives the app.</summary>
    private void SetupTrayIcon()
    {
        Icon? icon = null;
        try { icon = LoadIcon(); } catch { }
        _trayIcon = new NotifyIcon
        {
            Icon = icon ?? new Icon(SystemIcons.Application, SystemIcons.Application.Size),
            Text = "Orion Monitor",
            Visible = true
        };
        var menu = new ContextMenuStrip { BackColor = Theme.Card, ForeColor = Theme.Hi };
        menu.Items.Add("Open Orion Monitor", null, (s, e) => ShowFromTray());
        _recordItem = new ToolStripMenuItem("Record Session", null, (s, e) => ToggleSession());
        menu.Items.Add(_recordItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (s, e) => { if (_trayIcon != null) _trayIcon.Visible = false; Close(); });
        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (s, e) => ShowFromTray();
        _trayIcon.BalloonTipClicked += (s, e) => (_onNotifyClick ?? ShowFromTray)();
    }

    /// <summary>Creates the CPU + GPU tray icons that show the live temperature beside
    /// the component glyph, tinted with the same heat palette as the in-app temperature
    /// bars. Both are disposed in OnFormClosing so no ghost icons survive the app.</summary>
    private void SetupTempTrayIcons()
    {
        _cpuTray = new TempTrayIcon(GlyphKind.Cpu, "CPU", ShowFromTray);
        _gpuTray = new TempTrayIcon(GlyphKind.Gpu, "GPU", ShowFromTray);
    }

    /// <summary>Brings the window back from the tray (Open menu or tray double-click).</summary>
    private void ShowFromTray()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
    }

    private bool _startHidden;

    /// <summary>"Start minimized to tray": swallows the first show, so the window never appears.
    /// (Hiding it during Load doesn't work: Windows shows it again straight after.) The sensors
    /// start all the same, for the tray icons and alerts; the tray's Open brings the window up.</summary>
    protected override void SetVisibleCore(bool value)
    {
        if (value && _startHidden)
        {
            _startHidden = false;
            CreateHandle(); // the sensor engine reports back through the window
            Task.Run(Start);
            value = false;
        }
        base.SetVisibleCore(value);
    }

    protected override void OnShown(EventArgs e) { if (!_pollSuspended) Task.Run(Start); }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        LayoutUi();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var b = Gfx.Brush(Bg);
        e.Graphics.FillRectangle(b, ClientRectangle);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DarkTitleBar.Apply(this);
    }

    // ---------------- ui ----------------

    private void BuildUi()
    {
        // header (separator line + gear button; branding lives in the title bar)
        _headerLine = new Panel { BackColor = Line, Height = 1 };
        Controls.Add(_headerLine);

        // Gear button (header, top-right): opens the Settings window (replaces the old
        // Monitor/Options tabs).
        _gearBtn = new GearButton(OpenSettings);
        Controls.Add(_gearBtn);

        // Record button, between the "?" and the gear: records a session for a report.
        _recordBtn = new RecordButton(ToggleSession);
        Controls.Add(_recordBtn);
        HelpTips.SetTip(_recordBtn, RecordTipOff);

        // "?" help button (header, left of the record button): toggles global help mode —
        // hover tooltips describing what each card element measures. Off by default.
        _helpBtn = new HelpButton(ToggleHelpMode);
        Controls.Add(_helpBtn);
        HelpTips.SetTip(_helpBtn, HelpTipOff); // the "?" explains itself before help mode exists

        // Chevron button (header, centred): collapses/expands the header bar. The
        // collapsed state is persisted, so the app reopens however the user left it.
        _headerCollapsed = Settings.GetHeaderCollapsed();
        if (Environment.GetEnvironmentVariable("ORION_TEST_COLLAPSE") == "1") _headerCollapsed = true; // QA hook: boot collapsed for screenshot verification
        _chevronBtn = new ChevronCircleButton(ToggleHeaderCollapse);
        _chevronBtn.SetCollapsed(_headerCollapsed);
        Controls.Add(_chevronBtn);

        // monitor panel holds the sensor cards (a dynamic set) + footer
        _monitorPanel = new Panel { BackColor = Bg };
        Controls.Add(_monitorPanel);

        // Cards are built from the persisted card order, so the set the user left behind
        // last time is restored exactly. Drag/swap handling is driven by the
        // application-wide message filter (see MainForm.Cards.cs), which sees every
        // raw mouse message in the app's queue — no per-control wiring, no dead spots.
        CreateSavedCards();

        _monitorPanel.Controls.Add(_footerLine = new Panel { BackColor = Line, Height = 1 });
        _monitorPanel.Controls.Add(_footerLeft = new Label { Text = _footerSummary, AutoSize = true, Font = new Font("Segoe UI", 8.5f), ForeColor = Lo, BackColor = Bg });
        // Lock icon button (footer, bottom-right): closed padlock = cards locked, open
        // padlock = move mode on. Toggling lets the user drag any card onto another slot;
        // the two cards swap places and the order is remembered.
        _lockBtn = new LockButton(ToggleMoveMode);
        _monitorPanel.Controls.Add(_lockBtn);
        // "+" icon button (footer, next to the padlock): always visible, greyed out
        // while locked; opens the add-card menu.
        _plusBtn = new PlusButton(ShowAddCardMenu); // always visible; greyed out while locked
        _monitorPanel.Controls.Add(_plusBtn);
        ApplyMoveModeVisuals(); // boot in locked state: "+" greyed, no X buttons on cards

    }

    private CardPanel MakeCard(string titleText, GlyphKind kind, out Label titleL, out Label big, out Label sub1, out Label sub2, out Label sub3, out LoadBar bar, out UsageRing ring, out Label hdrL, out Action relayout)
    {
        // Build at a representative size so right/bottom anchors compute correct offsets.
        var card = new CardPanel { Size = new Size(360, 210) };

        // Fixed-height title band (not AutoSize): ScaleCard centres the text on the band's
        // midline so every card title sits at the same vertical position at any DPI, and the
        // band is never shorter than the font (descenders can never clip at high DPI).
        titleL = new Label { Text = titleText, AutoSize = false, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI", 8f), ForeColor = Lo, Location = new Point(UiLayout.Padding, UiLayout.TitleTop), BackColor = Card };
        // Header companion line (RAM's used/total GB): sits right-aligned before the glyph in
        // the title band. Empty text on cards that don't use it, so ScaleCard leaves it invisible.
        hdrL = new Label { Text = "", AutoSize = false, TextAlign = ContentAlignment.MiddleRight, Font = new Font("Segoe UI", 8f), ForeColor = Lo, BackColor = Card };
        var glyph = new Glyph { Kind = kind, Size = new Size(UiLayout.GlyphSize, UiLayout.GlyphSize), Location = new Point(card.Width - UiLayout.GlyphSize - UiLayout.Padding, UiLayout.GlyphTop), BackColor = Card };
        big = new Label { Text = "–", AutoSize = true, Font = new Font(LightFace, Theme.BigTempPt), ForeColor = Hi, Location = new Point(UiLayout.Padding, UiLayout.BigTempTop), BackColor = Card };
        sub1 = MakeSubLabel(); sub1.Bounds = new Rectangle(UiLayout.Padding, UiLayout.Sub1Top, card.Width - 28, UiLayout.SubHeight);
        sub2 = MakeSubLabel(); sub2.Bounds = new Rectangle(UiLayout.Padding, UiLayout.Sub2Top, card.Width - 28, UiLayout.SubHeight);
        sub3 = MakeSubLabel(); sub3.Bounds = new Rectangle(UiLayout.Padding, UiLayout.Sub3Top, card.Width - 28, UiLayout.SubHeight);
        bar = new LoadBar { Height = UiLayout.BarHeight, Width = card.Width - 32, Location = new Point(UiLayout.Padding + 2, card.Height - UiLayout.BarBottom) };
        // Initial position only: ScaleCard places the ring through UiLayout.PlaceGauge.
        ring = new UsageRing { Size = new Size(UiLayout.RingSize, UiLayout.RingSize), Location = new Point(UiLayout.Padding, UiLayout.RingTop) };
        var ringRef = ring;

        // RAM slot population map (RAM card only): one cell per socket the
        // firmware's SMBIOS Type 17 table reports — vacant sockets as hollow
        // outlines, filled sockets as eased-in blocks with their capacity above
        // and the channel name beneath. ScaleCard places it in the dead zone
        // right of the temperature readout on every resize.
        RamSlots? slots = kind == GlyphKind.Ram ? new RamSlots() : null;

        card.Controls.AddRange(new Control[] { titleL, glyph, big, sub1, sub2, sub3, bar, ring, hdrL });
        if (slots != null) card.Controls.Add(slots);
        // WinForms paints earlier-added controls IN FRONT of later ones, so a
        // last-added slot map would sit BEHIND the full-width sub-labels and be
        // invisible. Bring it to the front like the ring (its band starts below
        // the glyph/title row, so it can never occlude them).
        glyph.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        sub1.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        sub2.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        sub3.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        bar.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        ringRef.Anchor = AnchorStyles.Top;
        ringRef.BringToFront();
        if (slots != null) slots.BringToFront();
        // Scale the whole card interior (text, glyph, ring, bar) with its size on every resize.
        Panel cCard = card; Label cTitle = titleL, cBig = big, cS1 = sub1, cS2 = sub2, cS3 = sub3, cHdr = hdrL; Glyph cGlyph = glyph; LoadBar cBar = bar;
        Action layout = () => UiLayout.ScaleCard(cCard, cTitle, cGlyph, cBig, cS1, cS2, cS3, cBar, ringRef, cHdr, slots);
        relayout = layout;
        card.SizeChanged += (s, e) => layout();
        layout();

        // Help-mode tooltips: each element describes itself, and the text lives with the
        // card that owns it (compartmentalization). Registered only — hidden until the
        // header's "?" turns help mode on.
        if (kind == GlyphKind.Cpu)
        {
            HelpTips.Register(glyph, "CPU processor identification");
            HelpTips.Register(ring, "Average CPU load across all cores");
            HelpTips.Register(bar, "CPU package temperature (0–100 °C scale)");
        }
        else if (kind == GlyphKind.Ram)
        {
            HelpTips.Register(glyph, "Installed memory modules");
            HelpTips.Register(ring, "RAM used as a percentage of total");
            HelpTips.Register(bar, "Hottest DRAM module temperature (0–100 °C scale)");
            if (slots != null) HelpTips.Register(slots, "RAM slot map — every socket the board reports; filled slots show their capacity above and the channel name beneath");
        }

        return card;
    }

    private static Label MakeSubLabel() => new() { Text = "", AutoSize = false, TextAlign = ContentAlignment.MiddleRight, Font = new Font("Segoe UI", 9f), ForeColor = Md, BackColor = Card };

    // Flips the header bar between expanded (tabs/status visible) and collapsed
    // (just the thin strip with the chevron). The choice is persisted so the app
    // reopens however the user left it. Cards reflow automatically because their
    // bounds derive from the monitor panel, which is positioned below the header.
    private void ToggleHeaderCollapse() => SetHeaderCollapsed(!_headerCollapsed);

    private void SetHeaderCollapsed(bool collapsed)
    {
        _headerCollapsed = collapsed;
        _chevronBtn.SetCollapsed(_headerCollapsed);
        Settings.SetHeaderCollapsed(_headerCollapsed);
        LayoutUi();
    }

    private void LayoutUi()
    {
        if (_monitorPanel is null) return;

        int w = ClientSize.Width;
        int h = ClientSize.Height;
        // Chrome (header/footer strips + icon buttons) scales with DPI so it matches
        // the card content beside it at any display scaling — single source of truth
        // lives in UiLayout.ChromeScale / IconBtnPx / HeaderHFor / FooterHFor.
        float chrome = UiLayout.ChromeScale(DeviceDpi);
        int headerH = _headerCollapsed ? UiLayout.CollapsedHeaderH : UiLayout.HeaderHFor(chrome);

        // header (hidden while collapsed; the chevron button stays visible)
        bool hdr = !_headerCollapsed;
        _headerLine.Visible = hdr;
        var buttons = new Control[] { _gearBtn, _recordBtn, _helpBtn }; // from the right edge inwards
        foreach (var b in buttons) b.Visible = hdr;
        if (hdr)
        {
            _headerLine.Bounds = new Rectangle(0, headerH - 2, w, 1);
            int size = UiLayout.IconBtnPx(chrome), x = w - UiLayout.Margin;
            foreach (var b in buttons)
            {
                x -= size;
                b.Bounds = new Rectangle(x, (headerH - size) / 2, size, size);
                x -= 6;
            }
        }

        // chevron button: centred horizontally on the header strip in both states
        _chevronBtn.Bounds = new Rectangle((w - _chevronBtn.Width) / 2, (headerH - _chevronBtn.Height) / 2, _chevronBtn.Width, _chevronBtn.Height);

        // the card panel fills everything below the header strip
        _monitorPanel.Bounds = new Rectangle(0, headerH, w, h - headerH);
        LayoutMonitorPanel();
    }

    private void LayoutMonitorPanel()
    {
        int w = _monitorPanel.ClientSize.Width;
        int h = _monitorPanel.ClientSize.Height;
        float chrome = UiLayout.ChromeScale(DeviceDpi);
        int margin = UiLayout.Margin, footerH = UiLayout.FooterHFor(chrome), gap = UiLayout.Gap;

        int contentTop = 8;
        int contentBottom = h - footerH - 6;
        int contentHeight = Math.Max(160, contentBottom - contentTop);

        // The grid adapts to however many cards are in use: 1 card -> full width;
        // 2+ cards -> two columns, with rows distributed evenly down each column.
        int n = _cardOrder.Length;
        int cols = n <= 1 ? 1 : 2;
        int rows = (n + cols - 1) / cols;
        int colW = (w - margin * 2 - (cols - 1) * gap) / cols;
        int rowH = (contentHeight - (rows - 1) * gap) / rows;

        // Slot rects, filled column-first: 0 = top-left, 1 = below it, ... then the next column.
        _slotRects.Clear();
        for (int i = 0; i < n; i++)
        {
            int col = i / rows, row = i % rows;
            // The last row in each column absorbs the leftover pixels so columns stay flush.
            int hgt = row == rows - 1 ? contentHeight - row * (rowH + gap) : rowH;
            _slotRects.Add(new Rectangle(margin + col * (colW + gap), contentTop + row * (rowH + gap), colW, hgt));
        }

        // Each card occupies the slot named by the user's arrangement (_cardOrder).
        for (int i = 0; i < n; i++)
            _cards[i].Panel.Bounds = _slotRects[i];

        _footerLine.Bounds = new Rectangle(0, h - footerH, w, 1);
        _footerLeft.Location = new Point(UiLayout.Margin, h - footerH + 10);

        // Lock and "+" icons sit at the footer's bottom-right, vertically centred in the footer strip.
        int lockS = UiLayout.IconBtnPx(chrome);
        _lockBtn.Bounds = new Rectangle(w - UiLayout.Margin - lockS, h - footerH + (footerH - lockS) / 2, lockS, lockS);
        if (_plusBtn != null)
            _plusBtn.Bounds = new Rectangle(w - UiLayout.Margin - lockS * 2 - 6, h - footerH + (footerH - lockS) / 2, lockS, lockS);
    }

}
