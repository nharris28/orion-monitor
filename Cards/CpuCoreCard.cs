using System.Drawing;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// CPU Core &amp; Clock card: per-core utilisation as a strip of thin vertical bars
/// above the card's average-utilisation bar (heat-coloured with the same palette as
/// the temperature bars, with a gap at the P/E-core boundary on hybrid Intel parts),
/// an average-utilisation bar identical to the temperature gauge on every other card,
/// and detail lines for the core count and effective clocks. Everything
/// shown comes from live per-core sensors — anything the platform doesn't expose is
/// rendered honestly as "–" / "n/a" rather than faked.
/// </summary>
internal sealed class CpuCoreCard : CardPanel
{
    private Label _title = null!;
    private Glyph _glyph = null!;

    /// <summary>Set by the form (cleaned hardware name). The card appends the static
    /// core count to the title itself; a user rename overrides the whole title.</summary>
    public string? BaseTitle;
    public bool UserRenamed;
    private Label _big = null!;
    private SpacedLabel _sub = null!;
    private CoreStrip _strip = null!;
    private LoadBar _bar = null!;
    private const int StripHeight = 34; // tall enough for each core's load to read as a level, not a dot
    private const float StripShare = 0.45f; // most of the body the strip may take, so short cards keep room for the clocks
    private const int ClockGap = 18;        // space between the headline clock and the P/E clocks
    private const float DetailShare = 0.5f; // most of the row the P/E clocks may take
    private bool _detailed;       // P/E clocks shown beside the headline clock (the glyph toggles it)
    private string _shape = "";   // the clock texts' widths last laid out for; a change re-places them

    public Label TitleLabel => _title;
    public LoadBar GetBar() => _bar;
    public CoreStrip GetStrip() => _strip;

    public CpuCoreCard()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Size = new Size(360, 210); // standard card size so the layout math matches the other cards

        // Plain label title (not a dropdown): right-click rename is wired by the form,
        // exactly like the other cards' titles.
        _title = new Label { Text = "CPU", AutoSize = false, AutoEllipsis = true, Font = new Font("Segoe UI", 8f), ForeColor = Theme.Lo, BackColor = Theme.Card, TextAlign = ContentAlignment.MiddleLeft };
        Controls.Add(_title);

        _glyph = new Glyph { Kind = GlyphKind.Cpu, BackColor = Theme.Card };
        Controls.Add(_glyph);
        _detailed = Settings.GetCpuClocksDetailed();
        _glyph.MakeButton("Show or hide the P and E core clocks", ToggleDetail);

        // Hero number: the CPU's highest live effective clock in GHz (or "–" when the
        // platform exposes no per-core clock sensors — true on many Intel systems,
        // where the clocks live behind a ring-0 API LHM cannot read).
        _big = new Label { Text = "–", AutoSize = true, Font = new Font(Theme.LightFace, Theme.BigTempPt), ForeColor = Theme.Hi, BackColor = Theme.Card };
        Controls.Add(_big);

        _sub = new SpacedLabel { Text = "", AutoSize = true, Font = new Font("Segoe UI", 9f), ForeColor = Theme.Md, BackColor = Theme.Card };
        Controls.Add(_sub);

        _strip = new CoreStrip { BackColor = Theme.Card, BottomSeparator = true };
        Controls.Add(_strip);

        // Average-utilisation bar: the exact same control used by every temperature card,
        // animated on the form's shared tick via CardEntry.Bar.
        _bar = new LoadBar { Height = UiLayout.BarHeight };
        Controls.Add(_bar);

        // Help-mode tooltips (hidden until the header's "?" turns help mode on).
        HelpTips.Register(_glyph, "Click to switch between the peak clock alone and the peak clock with the average P-core and E-core clocks");
        HelpTips.Register(_bar, "Average utilisation across all cores");
        HelpTips.Register(_strip, "Per-core utilisation — one bar per core");

        SizeChanged += (s, e) => Relayout();
        Relayout();
    }

    private void Relayout()
    {
        int w = ClientSize.Width;
        int h = ClientSize.Height;
        float s = CardScale.Factor(w, h);
        int pad = CardScale.L(UiLayout.Padding, s);
        var f = ScaledFonts.Get(s);

        // Title band — identical metrics to every other card so the row of titles lines up.
        _title.Font = f.Title;
        _title.Bounds = new Rectangle(pad, CardScale.L(UiLayout.TitleTop, s), Math.Max(80, w - CardScale.L(UiLayout.GlyphSize, s) - pad * 3), UiLayout.TitleBandH(s, f.Title));

        int g = CardScale.L(UiLayout.GlyphSize, s);
        _glyph.Bounds = new Rectangle(w - g - pad, CardScale.L(UiLayout.GlyphTop, s), g, g);

        // Average-utilisation bar: same element, same geometry as the temperature bar on
        // every other card (same inset from the card bottom, same scaled height).
        int barH = CardScale.L(UiLayout.BarHeight, s);
        int barTop = h - CardScale.L(8, s) - barH;
        _bar.Bounds = new Rectangle(pad + 2, barTop, Math.Max(20, w - (pad + 2) * 2), barH);

        // Per-core strip: directly above the bar, separated by a small breathing gap.
        int stripH = Math.Min(CardScale.L(StripHeight, s), (int)((barTop - _title.Bottom) * StripShare));
        _strip.Bounds = new Rectangle(pad + 2, barTop - CardScale.L(6, s) - stripH, Math.Max(20, w - (pad + 2) * 2), stripH);

        PlaceClocks();
    }

    /// <summary>Switches the P/E clocks on or off. Remembered between launches.</summary>
    private void ToggleDetail()
    {
        _detailed = !_detailed;
        Settings.SetCpuClocksDetailed(_detailed);
        PlaceClocks();
    }

    /// <summary>
    /// Places the clocks between the title and the core strip. Alone, the headline clock is as
    /// large as the card allows. With the P/E clocks on, both share one row: the P/E clocks
    /// take what they need (up to half) and the headline shrinks to fit the rest, so neither
    /// is ever hidden or overlapped.
    /// </summary>
    private void PlaceClocks()
    {
        int w = ClientSize.Width;
        float s = CardScale.Factor(w, ClientSize.Height);
        int pad = CardScale.L(UiLayout.Padding, s);
        int gap = CardScale.L(ClockGap, s);
        int bottom = _strip.Top - CardScale.L(4, s);
        _shape = Shape();

        _sub.Visible = _detailed;
        if (!_detailed)
        {
            UiLayout.PlaceHero(_big, _title.Bottom, _strip.Top, s, pad);
            return;
        }

        // The P/E clocks sit under the glyph, or to its left when there's no height for that.
        string widest = UiLayout.WidestDigits(_sub.Text);
        var sub = UiLayout.FitSubStack(ScaledFonts.Get(s).Sub, bottom - _title.Bottom, lines: 1).font;
        bool underGlyph = _glyph.Bottom + sub.Height <= bottom;
        int right = underGlyph ? w - pad : _glyph.Left - gap / 2;
        int row = right - pad - gap;

        _sub.Font = UiLayout.FitSubWidth(sub, widest, (int)(row * DetailShare));
        int subW = TextRenderer.MeasureText(widest, _sub.Font).Width;
        UiLayout.PlaceHero(_big, _title.Bottom, _strip.Top, s, pad, maxWidth: row - subW);

        // Centred on the headline so the two read as one line.
        int middle = _big.Top + _big.Font.Height / 2 - _sub.Font.Height / 2;
        int top = Math.Min(bottom - _sub.Font.Height, Math.Max(underGlyph ? _glyph.Bottom : _title.Bottom, middle));
        _sub.Location = new Point(right - _sub.PreferredWidth, top);
    }

    private string Shape() => UiLayout.WidestDigits(_big.Text + "|" + _sub.Text);

    /// <summary>Renders one live snapshot: big clock number, detail lines, per-core
    /// strip and the average-utilisation bar. All inputs come from the form's Gather pass.</summary>
    public void UpdateCores(MainForm.Snapshot s)
    {
        // Title: hardware name + the static core count lives in the title band (per the
        // user's request) — e.g. "Intel Core i7-14700K · 8P + 12E cores". A user rename
        // replaces the whole title and is never touched again.
        if (!UserRenamed && BaseTitle != null && s.CoreCount > 0)
        {
            string want = s.CoresHybrid
                ? $"{BaseTitle} · {s.CoreHybridP}P + {s.CoreHybridE}E cores"
                : $"{BaseTitle} · {s.CoreCount} cores";
            if (_title.Text != want) _title.Text = want;
        }

        // Hero number: peak effective clock, GHz (LHM reports MHz at the source).
        _big.Text = s.ClockCount > 0 ? $"{s.ClockMaxMHz / 1000.0:0.00} GHz" : "–";

        // Detail line: average effective clocks in GHz — "–" when the platform hides
        // them. No "clocks" label: the title band ("… · 8P + 12E cores") and the hero
        // GHz number above already make the meaning self-evident.
        string line1;
        if (s.ClockCount == 0) line1 = "–";
        else if (s.ClocksHybrid) line1 = $"P {s.ClockPavgMHz / 1000.0:0.00} / E {s.ClockEavgMHz / 1000.0:0.00} GHz";
        else line1 = $"avg {s.ClockAvgMHz / 1000.0:0.00} GHz";

        _sub.Text = line1;
        if (Shape() != _shape) PlaceClocks(); // e.g. "–" became a reading

        // Per-core strip.
        if (s.CoreCount > 0)
            _strip.SetLoads(new ReadOnlySpan<float>(s.CoreLoads!, 0, s.CoreCount), s.CoresHybrid ? s.CoreHybridP : 0);
        else
            _strip.Clear();

        // Average-utilisation bar: mean of the per-core samples the platform exposed,
        // on the same 0→1 heat ramp as the temperature bars on every other card.
        if (s.CoreCount > 0)
        {
            double sum = 0;
            for (int i = 0; i < s.CoreCount; i++) sum += s.CoreLoads![i];
            _bar.Value = Percent.ToFraction(sum / s.CoreCount);
        }
        else
        {
            _bar.Value = 0;
        }
    }
}