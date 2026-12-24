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
    private float _scale = 1f, _textScale = 1f;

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

    /// <summary>Set by the layout pass: the scale for spacing, and the one for text (they
    /// differ when monitors use different scaling).</summary>
    internal void SetScale(float scale, float textScale)
    {
        if (_scale == scale && _textScale == textScale) return;
        (_scale, _textScale) = (scale, textScale);
        Invalidate();
    }

    /// <summary>Removes and disposes every row, to fill the card again.</summary>
    internal void ClearRows()
    {
        var old = _rows.SelectMany(r => r).ToArray();
        _rows.Clear();
        foreach (var c in old) c.Dispose(); // also takes it off the card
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
        int pad = CardScale.L(UiLayout.Padding, _scale);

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
        var f = ScaledFonts.Get(_textScale);
        TextRenderer.DrawText(e.Graphics, _title, f.Title,
            new Rectangle(pad, CardScale.L(UiLayout.TitleTop, _scale),
                          Math.Max(1, Width - pad * 2), f.Title.Height),
            Theme.Lo, TextFormatFlags.NoPadding);
    }
}