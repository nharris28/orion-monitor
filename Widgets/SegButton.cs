using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// A small pill-shaped segmented button used for option toggles (unit, window size).
///
/// The label text is drawn directly in <see cref="OnPaint"/> instead of using a child
/// <see cref="Label"/>. A child label sitting in the middle of the button swallows the
/// mouse clicks that land on the text (so the centre of the button became a "dead
/// spot"), and it can only be roughly centred. Painting the text ourselves removes the
/// dead spot entirely (the whole button surface raises <see cref="Control.Click"/>) and
/// lets us centre the text exactly, both horizontally and vertically, at any DPI.
/// </summary>
internal sealed class SegButton : PressableControl
{
    private readonly string _text;
    private bool _selected;
    private float _scale = 1f;

    /// <summary>
    /// Colour painted behind the pill so the button blends into whatever surface it sits
    /// on (window background by default, card background when grouped inside an OptionCard).
    /// </summary>
    public Color Surface { get; set; } = Theme.Bg;

    /// <summary>
    /// Multiplier applied to the label text size so the button scales with the window
    /// (set from the options panel layout on every resize). Defaults to 1. Changing it
    /// invalidates the button so the label repaints at the new size even if its bounds
    /// happen to be unchanged.
    /// </summary>
    public float TextScale
    {
        get => _scale;
        set { if (Math.Abs(_scale - value) > 0.0001f) { _scale = value; Invalidate(); } }
    }

    /// <summary>
    /// Red "destructive action" styling: red outline + red label, red-tinted hover fill
    /// (Theme.Danger / Theme.DangerTint). Used by the single destructive control in the
    /// app (Restore Defaults) so danger reads consistently without per-site literals.
    /// </summary>
    public bool Danger { get; set; }

    public SegButton(string text, Action onClick) : base(text, new Size(UiLayout.BtnW, UiLayout.BtnH), onClick)
    {
        _text = text;
    }

    public void SetSelected(bool sel)
    {
        _selected = sel;
        Invalidate();
    }

    /// <summary>
    /// The width this button needs at the given scale: its label at the natural size
    /// plus comfortable padding. The settings layout uses this to right-align control
    /// clusters (Win11 preference rows) instead of stretching buttons edge to edge.
    /// </summary>
    internal int NaturalWidth(float scale)
    {
        float pt = 9.5f * (scale > 0.2f ? scale : 1f);
        var font = OptionsFonts.FitFont(_text, pt, int.MaxValue, bold: false);
        return TextRenderer.MeasureText(_text, font).Width + 32;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;

        // We own the background (AllPaintingInWmPaint), so paint the form colour first;
        // this is what shows through the rounded corners.
        g.FillRectangle(Gfx.Brush(Surface), ClientRectangle);

        g.SmoothingMode = SmoothingMode.AntiAlias;
        // Selected = accent-tinted fill + accent outline + Hi text (Fluent-style choice).
        Color fill = _selected ? Theme.AccentTint : (Hovered ? (Danger ? Theme.DangerTint : Theme.Hover) : Surface);
        Color pen  = _selected || KeyboardFocused ? Theme.Accent : (Danger ? Theme.Danger : Theme.Line);
        using (var path = ChipPath(8f))
        {
            g.FillPath(Gfx.Brush(fill), path);
            g.DrawPath(Gfx.Pen(pen, KeyboardFocused ? 2f : 1f), path);
        }

        // Centre the label text exactly within the button (both axes), DPI-aware.
        // The font scales with the button so text stays proportionate when the window resizes.
        Color fg = _selected ? Theme.Hi : (Danger ? Theme.Danger : Theme.Md);
        float pt = 9.5f * (TextScale > 0.2f ? TextScale : 1f);
        // Width-fit the label: at narrow window sizes the segmented buttons share the row
        // and shrink, so a fixed font would clip the text. FitFont shrinks it just enough
        // to always fit (fonts are cached, so no per-paint allocation).
        var font = OptionsFonts.FitFont(_text, pt, Width - 10, bold: _selected);
        TextRenderer.DrawText(g, _text, font, new Rectangle(0, 0, Width, Height), fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }
}