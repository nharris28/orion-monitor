using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Drawing;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// Network card: the adapter name in the title position, a WiFi + Ethernet glyph pair
/// at the glyph position (the in-use adapter's glyph glows — blue when the internet is
/// reachable, amber when the link is up but there is no internet, both dim when there is
/// no network at all — mirroring the padlock's on/off pattern). The card body IS the
/// activity chart: a time-on-X / throughput-on-Y graph plotting download (green) vs
/// upload (violet) over the shared "activity graph window" setting — hues deliberately
/// distinct from the cyan/amber storage graph so the two charts can never be confused.
/// All legend text renders at the standard sub font (never shrunk): the download/upload
/// rates sit in a strip along the card's bottom edge, BELOW the chart (never over the
/// plot), each marked with its colour chevron. Narrow cards stack the two rates on two
/// lines (house style, identical to the storage card); WIDE cards place them side by
/// side on ONE line — download anchored at the card's left edge, upload anchored at
/// the card's right edge — which frees a line of height for the chart. Link speed
/// occupies the spare title-row space beside the glyph pair. The click-toggleable IPv4 line is
/// fully implemented but currently held off via ShowIpLine (set to true to restore).
/// The chart window is floored at 5 minutes — network traffic is slow-moving, so
/// shorter windows read as noise.
/// </summary>
internal sealed class NetworkCard : CardPanel, IFetchable
{
    // Chart hues for this card — cool green (download) and violet (upload). Chosen to be
    // clearly distinct from the storage graph's cyan/amber pair so a user can tell the
    // two charts apart at a glance.
    internal static readonly Color DownloadColor = Color.FromArgb(0x58, 0xC6, 0x7E);
    internal static readonly Color UploadColor   = Color.FromArgb(0xA5, 0x80, 0xE6);

    private Label _title = null!;
    private NetGlyphs _glyphs = null!;
    // Stacked (narrow-card) mode: both charted rates share ONE two-line label
    // ("down –\nup –"), mirroring the storage card's read/write house style. A single
    // label cannot have its halves overlap — two independent AutoSize labels used to
    // drift into each other as their rate strings changed width on every sample tick.
    // Wide-card mode: _rates2 appears and the two rates render side by side on one
    // line each, grouped as ONE left-aligned pair — _rates LEFT-anchored at the card's
    // left edge, _rates2 at a FIXED offset past the worst-case download string. Both
    // anchors are fixed, so per-tick width changes can never move or overlap them, and
    // the upload string can never clip off the right edge (it is anchored by its left,
    // sized against the worst-case download width, never the card edge). The mode is
    // width-driven and decided in Relayout (_wideRates); the current text lives in
    // _dlText/_ulText so a mode flip re-renders instantly.
    private Label _rates = null!;
    private Label _rates2 = null!;
    private bool _wideRates;
    private string _dlText = "–", _ulText = "–";
    private Label _link = null!;
    private Label _ip = null!;

    // On user request the IP line is held off for now, not removed: all of its code
    // (click-to-hide toggle, hide setting, ellipsis fitting) is intact — flip this to
    // true to bring the feature back exactly as it was.
    private static readonly bool ShowIpLine = false;
    private IoGraph _graph = null!;
    // Legend glyphs for the bottom strip: shared LegendDot control — paints a true
    // antialiased glyph at its actual size, so it stays crisp at any DPI/scale
    // (the old fixed-Region Panel deformed into blobs when scaled). Both charted
    // cards use the same control: dots on storage, chevrons on network.
    private LegendDot _dlGlyph = null!;
    private LegendDot _ulGlyph = null!;
    // Horizontal gap between a rate label and its glyph; refreshed on every Relayout.
    private int _legendGap = 6;
    private readonly ToolTip _tip = new() { AutomaticDelay = 300 };

    private readonly Dictionary<string, (long rx, long tx, long tick)> _seen = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _speedCache = new(StringComparer.OrdinalIgnoreCase);
    private NetworkInterface? _selected;
    private long _lastScan;
    private double _dl, _ul;
    private bool _havePrev;
    private string _ipText = "–";
    private bool _demo;

    public NetworkCard()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Size = new Size(360, 210);

        _title = new Label { Text = "Network", AutoSize = false, Font = new Font(Theme.LightFace, 15f), ForeColor = Theme.Lo, BackColor = Theme.Card };
        Controls.Add(_title);

        _glyphs = new NetGlyphs { Size = new Size(UiLayout.NetGlyphW, UiLayout.GlyphSize), BackColor = Theme.Card };
        Controls.Add(_glyphs);

        _graph = new IoGraph
        {
            BackColor = Theme.Card,
            PrimarySeriesColor = DownloadColor,
            SecondarySeriesColor = UploadColor,
            WindowSeconds = Settings.GetNetWindow(),
            ShowYAxis = true,
            AxisLabel = RateFmt.Axis
        };
        Controls.Add(_graph);
        _tip.SetToolTip(_graph, "green = download · violet = upload");

        _rates = MakeSub();
        _rates2 = MakeSub();
        _rates2.Visible = false;
        SetRatesText("–", "–");
        _link = MakeSub();
        _ip = MakeSub();
        _ip.Visible = ShowIpLine;
        if (ShowIpLine)
        {
            _ip.Cursor = Cursors.Hand;
            _ip.Click += (s, e) => { Settings.SetNetIpHidden(!Settings.GetNetIpHidden()); UpdateIpLine(); };
            _tip.SetToolTip(_ip, "Click to show or hide your IP address.");
        }
        _tip.SetToolTip(_rates, "green chevron pointing down = download · violet chevron pointing up = upload");
        _tip.SetToolTip(_rates2, "green chevron pointing down = download · violet chevron pointing up = upload");
        _tip.SetToolTip(_link, "negotiated link speed");
        // WinForms paints Controls[0] on top: a control added later sits BEHIND earlier
        // ones. The graph is opaque and added first, so keep the legend labels raised to
        // guarantee they stay visible if a squeeze ever lets boxes touch.
        _rates.BringToFront();
        _rates2.BringToFront();
        _link.BringToFront();
        _ip.BringToFront();
        // Legend glyphs: a DOWN chevron in the download colour and an UP chevron in
        // the upload colour replace the old "down"/"up" words — direction carries the
        // meaning and the colour ties each line to its chart trace.
        _dlGlyph = new LegendDot(DownloadColor, LegendShape.ChevronDown);
        _ulGlyph = new LegendDot(UploadColor, LegendShape.ChevronUp);
        Controls.Add(_dlGlyph);
        Controls.Add(_ulGlyph);
        // Stacked mode: both glyphs sit left of the single label. Wide mode: the
        // download glyph sits left of the left-anchored label and the upload glyph
        // left of the right-anchored one. Every anchor is a fixed card edge between
        // relayouts, so per-tick rate changes can never move anything — overlap is
        // structurally impossible in both modes.

        // Help-mode tooltip for the glyph PAIR only. The graph, rate lines, and link
        // line already carry always-on tooltips (the local _tip above) — registering
        // those here too would double them up, so they are deliberately left alone.
        HelpTips.Register(_glyphs, "Network adapter in use — glows when active (WiFi or Ethernet)");

        SizeChanged += (s, e) => Relayout();
        Relayout();
    }

    private Label MakeSub()
    {
        // AutoSize + right alignment: each label is exactly text-sized and the legend
        // strip hugs the card's right edge, so nothing ever paints an opaque band over
        // the chart.
        var l = new Label { Text = "", AutoSize = true, Font = new Font("Segoe UI", 9f), ForeColor = Theme.Md, BackColor = Theme.Card };
        Controls.Add(l);
        return l;
    }

    /// <summary>Sets the traffic-graph window length (seconds), applied live. The
    /// network window is independent of the storage graph window and is validated
    /// (5-300 s) by Settings.SetNetWindow / the Settings window's custom input.</summary>
    public void SetGraphWindow(int seconds) => _graph.WindowSeconds = seconds;

    private void Relayout()
    {
        int w = ClientSize.Width;
        int h = ClientSize.Height;
        float s = CardScale.Factor(w, h);
        int pad = CardScale.L(UiLayout.Padding, s);
        var f = ScaledFonts.Get(s);

        _title.Font = f.Title;
        _title.Bounds = new Rectangle(pad, CardScale.L(UiLayout.TitleTop, s), Math.Max(80, w - CardScale.L(UiLayout.NetGlyphW, s) - CardScale.L(40, s)), UiLayout.TitleBandH(s, f.Title));

        int ggw = CardScale.L(UiLayout.NetGlyphW, s);
        int ggh = CardScale.L(UiLayout.GlyphSize, s);
        int chartTop = _title.Bottom + CardScale.L(6, s);
        _glyphs.Place(new Rectangle(w - ggw - pad, CardScale.L(UiLayout.GlyphTop, s), ggw, ggh), maxBottom: chartTop);

        // ---- legend text ----
        // Every legend item renders at the standard sub font — the SAME size every other
        // card uses for its sub-lines. The layout is DETERMINISTIC by design: the two
        // charted rates always live in the bottom strip and link speed + IP always live
        // in the title row beside the glyph pair. Earlier builds conditionally wrapped
        // link + IP to the bottom when the IP string didn't fit the title row, so the
        // click-to-hide IP toggle made the rows swap places — never again. If the title
        // row is too tight (long adapter name, very narrow card), the IP is ellipsised
        // to fit instead of relocating.
        int gap = Math.Max(6, CardScale.L(12, s));
        _legendGap = gap;
        _rates.Font = f.Sub;
        _rates2.Font = f.Sub;
        _link.Font = f.Sub;
        _ip.Font = f.Sub;

        // Side-by-side rates when the card is wide enough to hold both worst-case
        // rate strings plus their chevrons with comfortable separation; the stacked
        // two-line strip otherwise. The threshold is font-metric based, so it tracks
        // DPI and never flips on a data tick — only on resize.
        bool wide = w >= WideRatesNeeded(f.Sub, gap, pad);
        if (wide != _wideRates) { _wideRates = wide; ApplyRatesText(); }

        // Bottom strip. Stacked mode: one two-line rate label LEFT-aligned under the
        // graph, flush with the chart's left edge (the card padding), each line
        // prefixed by its colour chevron — overlap-proof because the left edge never
        // moves. Wide mode: _rates holds ONLY the download rate and _rates2 the upload
        // rate, grouped as ONE pair on the left (user request: the two numbers should
        // read together, not sit at opposite card edges). The upload anchor is a FIXED
        // offset past the worst-case download string, so it never jitters on data ticks
        // and 3-digit upload strings can never clip off the edge. The strip is one line
        // tall, so the chart gains that height.
        int stripTop;
        if (_wideRates)
        {
            stripTop = h - pad - Math.Max(1, _rates.Height);
            _rates2.Visible = true;
            _rates.Location = new Point(pad + _dlGlyph.Width + gap, stripTop);
            // Anchor the upload group past the WORST-CASE download string, offset by
            // exactly the space a chevron + gaps occupy, so the visual gap between the
            // two groups matches the gap between each group's own chevron and number
            // — even when the download string is at its widest. Fixed offsets only:
            // no per-tick movement, no overlap, no edge clipping.
            int worstDl = TextRenderer.MeasureText("999.9 GB/s", f.Sub, Size.Empty, TextFormatFlags.NoPadding).Width;
            int lineH = Math.Max(1, TextRenderer.MeasureText("0", f.Sub, Size.Empty, TextFormatFlags.NoPadding).Height);
            _rates2.Location = new Point(_rates.Left + worstDl + gap + _legendGap + Math.Max(1, lineH / 2), stripTop);
        }
        else
        {
            stripTop = h - pad - _rates.PreferredHeight;
            _rates2.Visible = false;
            _rates.Location = new Point(pad + _dlGlyph.Width + gap, stripTop);
        }
        AlignRatesGlyphs();
        PlaceTitleRow();
        int chartBottom = stripTop - Math.Max(2, CardScale.L(4, s));

        // The activity graph IS the card body: it fills everything between the title
        // band and the legend strip, edge to edge.
        int gw = w - pad * 2;
        bool graphOn = gw >= 44 && chartBottom - chartTop >= 22;

        _graph.Bounds = graphOn ? new Rectangle(pad, chartTop, gw, chartBottom - chartTop) : Rectangle.Empty;
        _graph.Visible = graphOn;
        _graph.AxisFont = f.Sub;
    }

    /// <summary>Anchors the title row (link speed, optional IP) against the glyph
    /// pair's right edge. Extracted from Relayout because AutoSize labels grow
    /// RIGHTWARD from their fixed Location: when a data tick writes a longer link
    /// string after the row was placed, the label would creep over the glyph pair
    /// until the next resize. ApplyFetch re-runs this whenever the title row's text
    /// changes, so the row is pinned correctly at load — no resize required. Uses the
    /// exact same expressions as Relayout so both call sites agree.</summary>
    private void PlaceTitleRow()
    {
        int w = ClientSize.Width;
        int h = ClientSize.Height;
        float s = CardScale.Factor(w, h);
        var f = ScaledFonts.Get(s);
        int gap = Math.Max(6, CardScale.L(12, s));
        int pad = CardScale.L(UiLayout.Padding, s);
        _link.Font = f.Sub;
        _ip.Font = f.Sub;

        // If the row is too tight for the full IP string, ellipsise the IP (never relocate it).
        int slotRight = w - pad - CardScale.L(UiLayout.NetGlyphW, s) - gap; // the glyph box, not its glow
        int titleTextRight = pad + TextRenderer.MeasureText(_title.Text, _title.Font, Size.Empty, TextFormatFlags.NoPadding).Width;
        int avail = slotRight - gap - titleTextRight;
        int needTop = _link.PreferredWidth + gap + _ip.PreferredWidth;
        if (needTop > avail && avail > 0)
        {
            int ipMax = avail - _link.PreferredWidth - gap;
            if (ipMax > 0) _ip.Text = EllipsizeToWidth(_ip.Text, _ip.Font, ipMax);
        }

        // Vertically centred on the title band — same text size as every other card's sub-lines.
        var (subBoxH, _) = UiLayout.SubMetrics(null!, f.Sub);
        int slotTop = _title.Top + (_title.Height - subBoxH) / 2;
        PlaceRight(_ip, slotRight, slotTop);
        PlaceRight(_link, _ip.Left - gap, slotTop);
    }

    /// <summary>Shortens <paramref name="text"/> with a trailing ellipsis until it fits
    /// <paramref name="maxWidth"/> pixels in <paramref name="font"/>. Internal so the
    /// Power card's legend strip can reuse the exact same ellipsis behaviour.</summary>
    internal static string EllipsizeToWidth(string text, Font font, int maxWidth)
    {
        if (maxWidth <= 0) return "";
        if (TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPadding).Width <= maxWidth) return text;
        string ell = "…";
        int keep = Math.Max(1, text.Length - 1);
        while (keep > 0 && TextRenderer.MeasureText(text.Substring(0, keep) + ell, font, Size.Empty, TextFormatFlags.NoPadding).Width > maxWidth)
            keep--;
        return keep > 0 ? text.Substring(0, keep) + ell : ell;
    }

    /// <summary>Anchors an AutoSize label so its right edge sits at rightX.</summary>
    private static void PlaceRight(Label line, int rightX, int top)
    {
        line.Location = new Point(rightX - line.PreferredWidth, top);
    }

    /// <summary>Stores the current download/upload rate strings and re-renders them in
    /// whichever strip layout is active (stacked two-line or side-by-side one-line).
    /// Callers never touch the labels directly, so the layout mode can never desync
    /// from the displayed text.</summary>
    private void SetRatesText(string dl, string ul)
    {
        _dlText = dl;
        _ulText = ul;
        ApplyRatesText();
    }

    /// <summary>Writes the stored rate strings into the active strip layout. Stacked
    /// mode uses the single two-line label; wide mode splits across two one-line labels
    /// grouped together on the left of the card.</summary>
    private void ApplyRatesText()
    {
        if (_wideRates)
        {
            _rates.Text = _dlText;
            _rates2.Text = _ulText;
        }
        else
        {
            _rates.Text = _dlText + "\n" + _ulText;
            _rates2.Text = "";
        }
    }

    /// <summary>Minimum card width at which the download and upload rates can sit side
    /// by side on one line: both worst-case rate strings ("999.9 GB/s" / "999 B/s"),
    /// each preceded by its chevron + gap, plus the card padding on both sides and a
    /// comfortable minimum separation between the two groups. Font-metric based, so it
    /// tracks DPI and never flips on a data tick. The separation floor is deliberately
    /// generous (64 px): the narrowest card the grid can produce must stay in stacked
    /// mode — side-by-side is for genuinely WIDE configs, per the user's request.
    /// </summary>
    private static int WideRatesNeeded(Font sub, int gap, int pad)
    {
        var flags = TextFormatFlags.NoPadding;
        int worst = Math.Max(
            TextRenderer.MeasureText("999.9 GB/s", sub, Size.Empty, flags).Width,
            TextRenderer.MeasureText("999 B/s", sub, Size.Empty, flags).Width);
        int lineH = Math.Max(1, TextRenderer.MeasureText("0", sub, Size.Empty, flags).Height);
        int g = Math.Max(1, lineH / 2);
        return 2 * worst + 2 * (g + gap) + 2 * pad + 64;
    }

    /// <summary>Places the download/upload chevrons beside their rate values. Each glyph
    /// is sized to HALF a text line (user-tuned: the previous one-line glyphs read too
    /// heavy against the numbers) and each is centred on the midline of ITS OWN text
    /// line — not on the label block — so the chevron midline reads level with the
    /// numbers beside it. Stacked mode keeps both glyphs at one x (vertically aligned
    /// with each other); wide mode puts the download glyph left of the download label
    /// and the upload glyph left of the upload label, both groups on the single strip
    /// line reading left to right (download, then upload). Runs on every resize and
    /// every sample for belt-and-braces.</summary>
    private void AlignRatesGlyphs()
    {
        if (_dlGlyph == null || _ulGlyph == null) return;
        // Height of ONE text line: stacked mode's label is two lines tall, wide mode's
        // is one. The glyph size must be identical in both modes, so it derives from
        // the line height, never the raw label height.
        int lineH = Math.Max(1, _wideRates ? _rates.Height : _rates.Height / 2);
        int g = Math.Max(1, lineH / 2); // 50% of one text line, per user tuning
        // Size follows the glyph size; only touch Size when it actually changes
        // so the per-sample call stays cheap.
        if (_dlGlyph.Height != g) _dlGlyph.Size = new Size(g, g);
        if (_ulGlyph.Height != g) _ulGlyph.Size = new Size(g, g);
        int x = Math.Max(0, _rates.Left - _legendGap - g);
        int y = _rates.Top + lineH / 2 - g / 2; // midline of the first (or only) line
        if (_wideRates)
        {
            _dlGlyph.Location = new Point(x, y);
            _ulGlyph.Location = new Point(Math.Max(0, _rates2.Left - _legendGap - g), y);
        }
        else
        {
            // Stacked: centre each glyph on its own text line (line 1 centre =
            // top + lineH/2, line 2 = top + 3*lineH/2).
            _dlGlyph.Location = new Point(x, y);
            _ulGlyph.Location = new Point(x, _rates.Top + lineH * 3 / 2 - g / 2);
        }
    }

    /// <summary>Fake-but-plausible content for the demo/diagnostics render pass.</summary>
    internal void DemoPopulate()
    {
        _demo = true;
        _title.Text = "Ethernet 2";
        // Show both glow styles in the demo so the glyph art can be QA'd in one shot:
        // blue = internet reachable (wifi), amber = link up, no internet (ethernet).
        _glyphs.WifiGlow = NetGlyphs.BlueGlow;
        _glyphs.EthernetGlow = NetGlyphs.AmberGlow;
        SetRatesText("12.4 MB/s", "1.1 MB/s");
        _link.Text = "link 1 Gbps";
        _ipText = "192.168.1.42";
        UpdateIpLine();
        for (int i = 0; i < 24; i++)
        {
            float t = i / 23f;
            _graph.Push(12e6f * (0.30f + 0.70f * (float)Math.Abs(Math.Sin(t * Math.PI * 2.0))),
                        1.2e6f * (0.25f + 0.75f * (float)Math.Abs(Math.Cos(t * Math.PI * 3.0))));
        }
        Relayout();
    }

    // ---- live data ----

    /// <summary>UI-thread entry point (kept for one-shot callers): composes the two-phase
    /// pipeline. Adapter enumeration is throttled to ~2 s (GetAllNetworkInterfaces is
    /// comparatively expensive); byte counters are read every tick and turned into rates
    /// from the previous sample.</summary>
    public void RefreshNet() { Fetch(); ApplyFetch(); }

    // ---- Two-phase split (audit #2: UI-thread I/O) ----------------------------------
    // Fetch() runs on the MainForm poll thread and acquires data only; ApplyFetch() runs on
    // the UI thread and paints ONLY pre-fetched values. The handshake fields below are
    // single-assignment writes (atomic for references/longs on x64; a torn double read can
    // cost one frame of slightly-off rate text at worst).
    private bool _selChanged;
    private string _pendingTitle = "No network";
    private Color? _pendWifiGlow;
    private Color? _pendEthGlow;
    private long _pendLinkSp;

    /// <summary>Fetch phase — background thread. Pure data acquisition: adapter
    /// enumeration, byte-counter sampling, link speed. Never touches a control.</summary>
    public void Fetch()
    {
        if (_demo) return;
        long now = Environment.TickCount64;
        if (now - _lastScan >= 2000)
        {
            _lastScan = now;
            ScanFetch();
        }
        SampleFetch(now);
    }

    /// <summary>Apply phase — UI thread. Paints only pre-fetched values.</summary>
    public void ApplyFetch()
    {
        if (_demo) return;
        if (_selChanged)
        {
            _selChanged = false;
            _graph.Clear();
            _title.Text = _pendingTitle;
            UpdateIpLine();
            PlaceTitleRow(); // title width feeds the IP ellipsis math — re-pin the row
        }
        _glyphs.WifiGlow = _pendWifiGlow;
        _glyphs.EthernetGlow = _pendEthGlow;
        if (_havePrev)
        {
            SetRatesText(RateFmt.Rate(_dl), RateFmt.Rate(_ul));
            _graph.Push((float)_dl, (float)_ul);
        }
        else
        {
            SetRatesText("–", "–");
        }
        // Re-anchor the title row when its text CHANGES: AutoSize labels grow rightward
        // from a fixed Location, so a longer link string written after the row was placed
        // would creep over the glyph pair until the next resize. Link speed is stable,
        // so this only fires on rare text changes — not per-tick churn.
        string linkText = "link " + (_pendLinkSp > 0 ? RateFmt.Rate(_pendLinkSp) : "–");
        if (linkText != _link.Text) { _link.Text = linkText; PlaceTitleRow(); }
        AlignRatesGlyphs();
    }

    private void ScanFetch()
    {
        NetworkInterface? best = null;
        bool bestHasGateway = false;
        long bestBytes = -1;
        bool enumFailed = false;
        var liveIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                liveIds.Add(ni.Id);
                bool hasGw = false;
                long bytes = 0;
                try
                {
                    hasGw = ni.GetIPProperties().GatewayAddresses.Count > 0;
                    var st = ni.GetIPv4Statistics();
                    bytes = st.BytesReceived + st.BytesSent;
                }
                catch { /* an adapter that throws on query simply loses the selection vote */ }
                if (best == null || (hasGw && !bestHasGateway) || (hasGw == bestHasGateway && bytes > bestBytes))
                {
                    best = ni; bestHasGateway = hasGw; bestBytes = bytes;
                }
            }
        }
        catch { enumFailed = true; }

        if (enumFailed)
        {
            // Enumeration itself threw: leave the previous selection, byte-counter
            // history and graph untouched (the old comment claimed this but execution
            // fell through and cleared everything). Only the glow probe still runs.
            // A successful scan that finds NO adapters is a different state and is
            // handled by the normal compare/cleanup path below.
            GlowFetch();
            return;
        }

        // Compare adapters by Id, NOT by object reference: .NET builds brand-new
        // NetworkInterface objects on every GetAllNetworkInterfaces() call, so a
        // reference check always reports "changed" and was clearing the graph every
        // 2 s (the visible flash-on/off). Id is stable for the same physical adapter.
        if (!string.Equals(best?.Id ?? "", _selected?.Id ?? "", StringComparison.OrdinalIgnoreCase))
        {
            _selected = best;
            _havePrev = false;
            _dl = _ul = 0;
            _ipText = ResolveIpText(best);
            _selChanged = true;
            _pendingTitle = best != null && !string.IsNullOrWhiteSpace(best.Name) ? best.Name : "No network";
        }
        // Drop byte-counter history for adapters that disappeared (VPN connect/disconnect churn).
        foreach (var key in _seen.Keys.ToList())
            if (!liveIds.Contains(key)) _seen.Remove(key);

        // Glow refresh runs on EVERY scan (independent of adapter changes): the
        // reachability probe throttles itself internally, and the blue/amber state
        // can flip while the selected adapter stays the same.
        GlowFetch();
    }

    private void SampleFetch(long now)
    {
        var sel = _selected;
        if (sel == null)
        {
            _pendLinkSp = 0;
            return;
        }

        long rx = -1, tx = -1;
        try
        {
            var st = sel.GetIPv4Statistics();
            rx = st.BytesReceived;
            tx = st.BytesSent;
        }
        catch { /* counter unavailable this tick — keep the previous reading */ }

        if (rx >= 0 && tx >= 0)
        {
            if (_seen.TryGetValue(sel.Id, out var prev))
            {
                double dt = Math.Max(0.25, (now - prev.tick) / 1000.0);
                _dl = Math.Max(0, rx - prev.rx) / dt;
                _ul = Math.Max(0, tx - prev.tx) / dt;
                _havePrev = true;
            }
            else
            {
                _dl = _ul = 0;
                _havePrev = false;
            }
            _seen[sel.Id] = (rx, tx, now);
        }

        _pendLinkSp = LinkSpeed(sel);
    }

    private void GlowFetch()
    {
        Color? glow = null;
        bool isWifi = false;
        if (_selected != null)
        {
            isWifi = _selected.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
            glow = InternetReachable() ? NetGlyphs.BlueGlow : NetGlyphs.AmberGlow;
        }
        _pendWifiGlow = (isWifi && _selected != null) ? glow : null;
        _pendEthGlow = (!isWifi && _selected != null) ? glow : null;
    }

    private void UpdateIpLine()
    {
        if (!ShowIpLine) { _ip.Text = ""; return; }
        _ip.Text = "ip " + (Settings.GetNetIpHidden() ? "••••" : _ipText);
        // The IP toggle changes this label's width dramatically (a dotted address vs a
        // full IPv4 string), so re-run the layout to keep the right-aligned placement honest.
        if (Width > 0) Relayout();
    }

    private static string ResolveIpText(NetworkInterface? ni)
    {
        if (ni == null) return "–";
        try
        {
            foreach (var ua in ni.GetIPProperties().UnicastAddresses)
            {
                if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                {
                    string ip = ua.Address.ToString();
                    if (!ip.StartsWith("169.254.")) return ip; // skip APIPA
                }
            }
        }
        catch { /* property query failed — report unknown */ }
        return "–";
    }

    // Internet-reachability check. The preferred .NET API for this
    // (System.Net.NetworkInformation.NetworkInformation.GetInternetConnectionProfile) is
    // absent from this machine's .NET 8 runtime install, so we use a lightweight cached
    // probe instead: at most once per 10 s a background thread attempts a 1.5 s TCP connect
    // to a public DNS resolver. This compiles on any .NET 8 (including the friend's machine)
    // and adds no user-visible traffic beyond one SYN packet per 10 s while the app runs.
    private static readonly object _probeGate = new();
    private static bool _probeOk;
    private static long _probeAtMs = long.MinValue / 4;

    private static bool InternetReachable()
    {
        lock (_probeGate)
        {
            long now = Environment.TickCount64;
            if (now - _probeAtMs >= 10_000)
            {
                _probeAtMs = now;
                System.Threading.Tasks.Task.Run(ProbeOnce);
            }
            return _probeOk;
        }
    }

    private static void ProbeOnce()
    {
        bool ok = false;
        try
        {
            using var c = new TcpClient();
            var ar = c.BeginConnect("1.1.1.1", 53, null, null);
            ok = ar.AsyncWaitHandle.WaitOne(1500) && c.Connected;
            if (ok) { try { c.EndConnect(ar); } catch { /* connected; close disposes it */ } }
        }
        catch { ok = false; }
        lock (_probeGate) { _probeOk = ok; }
    }

    private long LinkSpeed(NetworkInterface ni)
    {
        if (_speedCache.TryGetValue(ni.Id, out long cached)) return cached;
        // NetworkInterface.Speed is the managed source of truth for negotiated link speed.
        // A hand-rolled iphlpapi GetIfEntry lookup was removed 2026-12-21: its marshalled
        // MIB_IF_ROW did not match the native Unicode layout (and dwIndex was never
        // initialized), so it could never succeed -- the managed value below already
        // masked it, making the interop dead weight with a latent memory-safety risk.
        long sp = ni.Speed > 0 ? ni.Speed : 0;
        // Adapter churn (VPN add/remove, USB NIC replug) can add entries without bound;
        // a runaway dictionary is a slow memory leak. Cap it -- the cache is purely an
        // optimization, so clearing it just costs one re-probe on next use.
        if (_speedCache.Count >= 32) _speedCache.Clear();
        _speedCache[ni.Id] = sp;
        return sp;
    }

    // Byte-rate formatting now lives in Layout/RateFmt.cs (single source of truth,
    // DRY rule #2) — shared with DriveSelector's throughput readout.

    /// <summary>Multi-line network summary for the diagnostics export.</summary>
    internal static string DescribeNetwork()
    {
        var sb = new StringBuilder();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                sb.AppendLine($"  {ni.Name}: {ni.NetworkInterfaceType}, {ni.OperationalStatus}, speed {(ni.Speed > 0 ? ni.Speed.ToString() : "unknown")} bps");
            }
        }
        catch (Exception ex) { sb.AppendLine("  (network enumeration failed: " + ex.Message + ")"); }
        return sb.ToString().TrimEnd();
    }

    /// <summary>_tip is a non-control component, so Panel.Dispose (called by the card X
    /// button's RemoveCard path) does not release it. Dispose it explicitly so repeated
    /// add/remove cycles don't leave orphaned native tooltip windows for the finalizer.</summary>
    protected override void Dispose(bool disposing)
    {
        if (disposing) _tip.Dispose();
        base.Dispose(disposing);
    }
}