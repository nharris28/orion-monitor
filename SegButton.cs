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
internal sealed class SegButton : Panel
{
    private string _text;
    private readonly Action _onClick;
    private bool _selected;
    private bool _hover;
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

    public SegButton(string text, Action onClick)
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Bg;
        Cursor = Cursors.Hand;
        Size = new Size(UiLayout.BtnW, UiLayout.BtnH);
        _text = text;
        _onClick = onClick;

        Click += (s, e) => _onClick();
        MouseEnter += (s, e) => { _hover = true; Invalidate(); };
        MouseLeave += (s, e) => { _hover = false; Invalidate(); };
    }

    public void SetSelected(bool sel)
    {
        _selected = sel;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;

        // We own the background (AllPaintingInWmPaint), so paint the form colour first;
        // this is what shows through the rounded corners.
        using (var bg = new SolidBrush(Surface)) g.FillRectangle(bg, ClientRectangle);

        g.SmoothingMode = SmoothingMode.AntiAlias;
        Color fill = _selected ? Color.FromArgb(0x24, 0x24, 0x24) : (_hover ? Color.FromArgb(0x1E, 0x1E, 0x1E) : Surface);
        Color pen  = _selected ? Theme.Lo : Theme.Line;
        using (var path = CardPanel.RoundedRect(new Rectangle(1, 1, Width - 2, Height - 2), 8f))
        {
            using var b = new SolidBrush(fill);
            g.FillPath(b, path);
            using var p = new Pen(pen);
            g.DrawPath(p, path);
        }

        // Centre the label text exactly within the button (both axes), DPI-aware.
        // The font scales with the button so text stays proportionate when the window resizes.
        Color fg = _selected ? Theme.Hi : Theme.Md;
        float pt = 9.5f * (TextScale > 0.2f ? TextScale : 1f);
        // Width-fit the label: at narrow window sizes the segmented buttons share the row
        // and shrink, so a fixed font would clip the text. FitFont shrinks it just enough
        // to always fit (fonts are cached, so no per-paint allocation).
        var font = OptionsFonts.FitFont(_text, pt, Width - 10, bold: _selected);
        TextRenderer.DrawText(g, _text, font, new Rectangle(0, 0, Width, Height), fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }
}