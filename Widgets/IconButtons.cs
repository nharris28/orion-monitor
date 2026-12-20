using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// Everything MainForm needs to know about one on-screen card. Cards are created
/// dynamically from the persisted card order, so the form keeps a dictionary of
/// these entries instead of one field per card. The data-path fields (Title, Big,
/// Sub1..3, Bar, Ring) are null for selector cards, which own their internals.
/// </summary>
internal sealed class CardEntry
{
    public string Id = ""; // card type id ("cpu", "gpu", "ram", "storage"); duplicates allowed
    public CardPanel Panel = null!;
    public CloseCircleButton? CloseBtn;
    public Label? Title;
    public Label? Hdr; // header companion line (RAM's used/total GB); null/empty elsewhere
    // Re-runs the card's ScaleCard layout pass. Needed because the Hdr label's bounds are
    // derived from its text width, and Apply sets that text after the card is built.
    public Action? Relayout;
    public Label? Big;
    public Label? Sub1;
    public Label? Sub2;
    public Label? Sub3;
    public LoadBar? Bar;
    public UsageRing? Ring;
    public CoreStrip? Strip;
    public RamSlots? Slots; // RAM slot population map (RAM cards only); null elsewhere
}

/// <summary>
/// A small "+" icon button (footer, next to the padlock) that opens the add-card menu.
/// Modeled on <see cref="LockButton"/>: fully self-painted in a 16x16 design
/// space, so every point of the icon raises <see cref="Control.Click"/>.
/// Always visible; drawn dimmer with no hover feedback while move mode is locked.
/// </summary>
internal sealed class PlusButton : Panel
{
    private readonly Action _onClick;
    private bool _hover;
    private bool _active; // false = greyed out (move mode locked). Starts inactive: the app boots locked.

    public PlusButton(Action onClick)
    {
        _onClick = onClick;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
               | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.Bg;
        Cursor = Cursors.Default;
        Size = new Size(28, 28);

        Click += (s, e) => _onClick(); // ShowAddCardMenu itself refuses clicks while locked
        MouseEnter += (s, e) => { if (_active) { _hover = true; Invalidate(); } };
        MouseLeave += (s, e) => { _hover = false; Invalidate(); };
    }

    /// <summary>Sets the enabled look: active shows a hand cursor and hover highlight;
    /// inactive is drawn dimmer with no hover feedback. The button is always visible.</summary>
    public void SetActive(bool active)
    {
        if (_active == active) return;
        _active = active;
        _hover = false;
        Cursor = active ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.FillRectangle(Gfx.Brush(Theme.Bg), ClientRectangle);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        float s = Math.Min(Width, Height) / 16f;
        Color ink = !_active ? Theme.Lo : (_hover ? Theme.Hi : Theme.Md);

        if (_hover && _active)
        {
            using var hoverPath = CardPanel.RoundedRect(new Rectangle(1, 1, Width - 2, Height - 2), 6f);
            g.FillPath(Gfx.Brush(Theme.Hover), hoverPath);
        }

        var pen = Gfx.RoundPen(ink, 1.4f * s);

        // Plus sign: two crossing strokes centred in the design space.
        g.DrawLine(pen, 8f * s, 4f * s, 8f * s, 12f * s);
        g.DrawLine(pen, 4f * s, 8f * s, 12f * s, 8f * s);
    }
}

/// <summary>
/// A small circled-X button in the upper-right corner of each card, shown only
/// while move mode is on. Its background matches the card surface so it blends
/// in, and the parent card's rounded Region clips it cleanly at the corner.
/// </summary>
internal sealed class CloseCircleButton : Panel
{
    private readonly Action _onClick;
    private bool _hover;

    public CloseCircleButton(Action onClick)
    {
        _onClick = onClick;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
               | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.Card;
        Cursor = Cursors.Hand;
        Size = new Size(26, 26);

        Click += (s, e) => _onClick();
        MouseEnter += (s, e) => { _hover = true; Invalidate(); };
        MouseLeave += (s, e) => { _hover = false; Invalidate(); };
    }

    /// <summary>Pin the control at its design size (26x26 physical px). WinForms
    /// DPI auto-scaling would otherwise apply different factors depending on when
    /// the control is created (boot vs. runtime "+" menu), producing X buttons of
    /// mixed sizes on screen. The glyph is drawn from Width/Height in OnPaint, so
    /// a fixed size also keeps the hit target identical on every card.</summary>
    protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
    {
        // Intentionally no-op: keep the deterministic design size.
        Size = new Size(26, 26);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.FillRectangle(Gfx.Brush(Theme.Card), ClientRectangle);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        float s = Math.Min(Width, Height) / 16f;
        Color ink = _hover ? Theme.Hi : Theme.Md;

        if (_hover)
        {
            using var hoverPath = CardPanel.RoundedRect(new Rectangle(1, 1, Width - 2, Height - 2), 6f);
            g.FillPath(Gfx.Brush(Theme.Hover), hoverPath);
        }

        var pen = Gfx.RoundPen(ink, 1.4f * s);

        // Circle centred in the design space, with an X inscribed inside it.
        float r = 5.2f * s;
        g.DrawEllipse(pen, 8f * s - r, 8f * s - r, 2 * r, 2 * r);
        float a = 2.1f * s;
        g.DrawLine(pen, 8f * s - a, 8f * s - a, 8f * s + a, 8f * s + a);
        g.DrawLine(pen, 8f * s + a, 8f * s - a, 8f * s - a, 8f * s + a);
    }
}

/// <summary>
/// A small circular chevron button centred on the header strip that collapses or
/// expands the header bar (the monitor/options tabs). The chevron faces UP while
/// the header is expanded and DOWN while it is collapsed, so it always points
/// toward what a click will do next. Styled to match PlusButton/CloseCircleButton.
/// </summary>
internal sealed class ChevronCircleButton : Panel
{
    private readonly Action _onClick;
    private bool _hover;
    private bool _collapsed;

    public ChevronCircleButton(Action onClick)
    {
        _onClick = onClick;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
               | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.Bg;
        Cursor = Cursors.Hand;
        Size = new Size(22, 22);

        Click += (s, e) => _onClick();
        MouseEnter += (s, e) => { _hover = true; Invalidate(); };
        MouseLeave += (s, e) => { _hover = false; Invalidate(); };
    }

    /// <summary>Flips the chevron: true = header collapsed (chevron faces down),
    /// false = header expanded (chevron faces up). Repaints on change.</summary>
    public void SetCollapsed(bool collapsed)
    {
        if (_collapsed == collapsed) return;
        _collapsed = collapsed;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.FillRectangle(Gfx.Brush(Theme.Bg), ClientRectangle);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        float s = Math.Min(Width, Height) / 16f;
        // Inactive ink matches the locked padlock / greyed "+" button (Theme.Lo);
        // hover brightens it, same as the other footer buttons.
        Color ink = _hover ? Theme.Hi : Theme.Lo;

        if (_hover)
        {
            using var hoverPath = CardPanel.RoundedRect(new Rectangle(1, 1, Width - 2, Height - 2), Math.Min(Width, Height) / 2f);
            g.FillPath(Gfx.Brush(Theme.Hover), hoverPath);
        }

        var pen = Gfx.RoundPen(ink, 1.4f * s);

        // Chevron: points up when expanded, down when collapsed. Spans the same
        // width the circled version occupied, so it reads as the "same size" glyph.
        float wing = 5.2f * s;   // half-width of the chevron
        float tip = 3.0f * s;    // vertical distance from centre to the chevron tip
        if (_collapsed)
        {
            // down: wings above, tip below centre
            g.DrawLine(pen, 8f * s - wing, 8f * s - tip, 8f * s, 8f * s + tip);
            g.DrawLine(pen, 8f * s, 8f * s + tip, 8f * s + wing, 8f * s - tip);
        }
        else
        {
            // up: wings below, tip above centre
            g.DrawLine(pen, 8f * s - wing, 8f * s + tip, 8f * s, 8f * s - tip);
            g.DrawLine(pen, 8f * s, 8f * s - tip, 8f * s + wing, 8f * s + tip);
        }
    }
}

/// <summary>
/// A gear/cog icon button for the header bar (top-right corner). Opens the
/// Settings window when clicked. Styled to match the other header icon buttons:
/// self-painted, hover highlight, hand cursor.
/// </summary>
internal sealed class GearButton : Panel
{
    private readonly Action _onClick;
    private bool _hover;

    public GearButton(Action onClick)
    {
        _onClick = onClick;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
               | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.Bg;
        Cursor = Cursors.Hand;
        Size = new Size(28, 28);

        Click += (s, e) => _onClick();
        MouseEnter += (s, e) => { _hover = true; Invalidate(); };
        MouseLeave += (s, e) => { _hover = false; Invalidate(); };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.FillRectangle(Gfx.Brush(Theme.Bg), ClientRectangle);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        Color ink = _hover ? Theme.Hi : Theme.Md;

        if (_hover)
        {
            using var hoverPath = CardPanel.RoundedRect(new Rectangle(1, 1, Width - 2, Height - 2), 6f);
            g.FillPath(Gfx.Brush(Theme.Hover), hoverPath);
        }

        // The gear is the user-provided artwork (gear_icon.png), shipped through the
        // same embedded-mask pipeline as the WiFi/Ethernet glyphs: white-RGB shape in
        // the alpha channel, tinted to the theme ink at paint time (cached per colour).
        var glyph = NetGlyphs.GetTinted(NetGlyphs.GetMask("gear_icon.png"), ink);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;

        // Drawn at ~2/3 of the button so its visual weight matches the padlock/plus
        // glyphs beside it (whose strokes span roughly half the design space).
        float side = Math.Min(Width, Height) * 0.68f;
        float gx = (Width - side) / 2f, gy = (Height - side) / 2f;
        g.DrawImage(glyph, new RectangleF(gx, gy, side, side));
    }
}

/// <summary>
/// A small circled "?" button in the header bar, just left of the settings gear.
/// Clicking it toggles global help mode: while help mode is on, every card element
/// with a registered description shows a hover tooltip (see <see cref="HelpTips"/>).
/// The glyph stays lit while help mode is active — the same lit/idle language as the
/// padlock — and reverts to idle ink otherwise. Styled to match GearButton/PlusButton:
/// self-painted in the shared 16x16 design space, hand cursor, hover highlight.
/// </summary>
internal sealed class HelpButton : Panel
{
    private readonly Action _onClick;
    private bool _hover;
    private bool _active; // true = help mode on: the "?" stays lit
    private Font? _qFont;      // the type-set "?", cached by em size (see OnPaint)
    private float _qFontPx;

    public HelpButton(Action onClick)
    {
        _onClick = onClick;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
               | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.Bg;
        Cursor = Cursors.Hand;
        Size = new Size(28, 28);

        Click += (s, e) => _onClick();
        MouseEnter += (s, e) => { _hover = true; Invalidate(); };
        MouseLeave += (s, e) => { _hover = false; Invalidate(); };
    }

    /// <summary>Persistent lit state: while help mode is on, the "?" stays brightened
    /// even without hover (same lit/idle language as the padlock).</summary>
    internal void SetActive(bool active)
    {
        if (_active == active) return;
        _active = active;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.FillRectangle(Gfx.Brush(Theme.Bg), ClientRectangle);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        // Ink follows the padlock's state language exactly: idle (help mode off) uses the
        // darker Theme.Lo — the same shade as the locked padlock; while help mode is on it
        // takes the unlocked-padlock shade (Theme.Md); hover always brightens to Theme.Hi.
        Color ink = _hover ? Theme.Hi : (_active ? Theme.Md : Theme.Lo);

        if (_hover)
        {
            using var hoverPath = CardPanel.RoundedRect(new Rectangle(1, 1, Width - 2, Height - 2), 6f);
            g.FillPath(Gfx.Brush(Theme.Hover), hoverPath);
        }

        float s = Math.Min(Width, Height) / 16f;
        var pen = Gfx.RoundPen(ink, 1.4f * s);

        // Outer circle: same radius language as the circled-X button.
        float r = 5.2f * s;
        g.DrawEllipse(pen, 8f * s - r, 8f * s - r, 2 * r, 2 * r);

        // The "?" itself: a real type-set glyph from the app's typeface (Theme.LightFace,
        // the same Segoe UI Light used everywhere else) — not a hand-drawn path, so it
        // reads unmistakably as the punctuation mark. FontStyle.Bold synthetically
        // emboldens it (the Light family has no true bold face) so the mark carries
        // enough ink to match the ring's pen weight at small sizes. The em size is
        // derived from the design-space scale (s) and cached by size so repaints
        // never allocate fonts.
        float em = 9.0f * s;
        if (_qFont == null || Math.Abs(em - _qFontPx) > 0.01f)
        {
            _qFont?.Dispose();
            _qFont = new Font(Theme.LightFace, em, FontStyle.Bold, GraphicsUnit.Pixel);
            _qFontPx = em;
        }

        using (var sf = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap
        })
        {
            // Centred on the ring's centre (8s, 8s), nudged down slightly: a "?" glyph
            // sits on the baseline with empty descent space below it, so pure box
            // centring would float the mark a touch high inside the circle.
            float nudge = 0.55f * s;
            g.DrawString("?", _qFont, Gfx.Brush(ink),
                        new RectangleF(8f * s - Width, 8f * s - Height + nudge, Width * 2f, Height * 2f), sf);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _qFont?.Dispose();
        base.Dispose(disposing);
    }
}