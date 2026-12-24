using System.Drawing;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// A grouped container card for the Options tab. It reuses the Monitor tab's card
/// look (rounded boundary via <see cref="CardPanel"/>) and adds a small title line
/// drawn at the top-left, matching the monitor card titles.
///
/// The card's child controls are organised into full-width "rows" (see <see cref="AddRow"/>).
/// <see cref="UiLayout.LayoutSettingsStack"/> positions the cards and lays out each card's
/// rows inside it, so this class owns no layout logic of its own beyond painting its title.
/// It is deliberately NOT draggable — the move/swap affordance is exclusive to the
/// Monitor tab's hardware cards.
/// </summary>
internal sealed class OptionCard : CardPanel
{
    private readonly List<Control[]> _rows = new();
    private string _title = "";
    private float _textScale = 1f;

    /// <summary>The rows to lay out, top to bottom. Each row's controls share one Y line.</summary>
    internal IReadOnlyList<Control[]> Rows => _rows;

    /// <summary>
    /// Y positions (card client coords) of the hairline dividers, recorded by the
    /// layout pass on every resize and painted here. Empty until the first layout.
    /// </summary>
    internal int[] DividerYs = Array.Empty<int>();

    /// <summary>
    /// Marks a hairline divider between the surrounding rows. A divider row holds no
    /// controls and no height; <see cref="UiLayout.LayoutOptionCard"/> records its Y
    /// position and <see cref="OptionCard.OnPaint"/> paints the line.
    /// </summary>
    internal void AddDividerRow() => _rows.Add(Array.Empty<Control>());

    /// <summary>Small title drawn at the card's top-left (same style as the monitor card titles). Setting it repaints the card.</summary>
    internal string Title
    {
        get => _title;
        set { if (_title != value) { _title = value ?? ""; Invalidate(); } }
    }

    /// <summary>
    /// Scale applied to the title text. Set by the layout pass; changing it repaints
    /// the card so the title grows/shrinks with the window like everything else.
    /// </summary>
    internal float TextScale
    {
        get => _textScale;
        set { if (Math.Abs(_textScale - value) > 0.0001f) { _textScale = value; Invalidate(); } }
    }

    /// <summary>Appends a row of controls and adds them to the card.</summary>
    internal void AddRow(params Control[] controls)
    {
        _rows.Add(controls);
        Controls.AddRange(controls);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        int pad = CardScale.L(UiLayout.Padding, _textScale);

        // Hairline dividers between grouped preference rows. Positions are recorded
        // by the layout pass; the line sits centred in the gap above its row.
        if (DividerYs.Length > 0)
        {
            int lineW = Math.Max(1, Width - pad * 2);
            for (int i = 0; i < DividerYs.Length; i++)
                e.Graphics.FillRectangle(Gfx.Brush(Theme.Line), pad, DividerYs[i], lineW, 1);
        }

        if (string.IsNullOrEmpty(_title)) return;

        // Same title font as the monitor cards (ScaledFonts caches one set per scale step).
        var f = ScaledFonts.Get(_textScale > 0.2f ? _textScale : 1f);
        TextRenderer.DrawText(e.Graphics, _title, f.Title,
            new Rectangle(pad, CardScale.L(UiLayout.TitleTop, _textScale),
                          Math.Max(1, Width - pad * 2), f.Title.Height),
            Theme.Lo, TextFormatFlags.NoPadding);
    }
}