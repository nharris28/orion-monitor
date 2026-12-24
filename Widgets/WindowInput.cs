using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// A small dark numeric entry box that matches the <see cref="SegButton"/> look (rounded
/// border, dark fill). Used for graph lengths and alert limits. Accepts digits
/// only, commits on Enter or when focus leaves, clamps the result to [Min, Max], and
/// snaps back to the last valid value if the entry is cleared or is not a number.
/// </summary>
internal sealed class WindowInput : Panel
{
    private readonly TextBox _box;
    private bool _focused;
    private int _lastValid = 30;
    private Font? _boxFont;
    private float _scale = 1f;

    private Color _surface = Theme.Bg;

    /// <summary>
    /// Colour painted behind the pill and used for the inner text box, so the control
    /// blends into whatever surface it sits on (window background by default, card
    /// background when grouped inside an OptionCard).
    /// </summary>
    public Color Surface
    {
        get => _surface;
        set
        {
            if (_surface == value) return;
            _surface = value;
            if (_box != null) _box.BackColor = value;
            Invalidate();
        }
    }

    public int Min { get; set; } = 5;
    public int Max { get; set; } = 300;

    /// <summary>What the number is, for screen readers.</summary>
    public string Label { set => _box.AccessibleName = value; }

    /// <summary>Raised once the user commits a value (Enter or focus loss) with the clamped number.</summary>
    public event Action<int>? Committed;

    /// <summary>
    /// Multiplier applied to the inner box and its text so the control scales with the
    /// options panel (set from the panel layout on every resize). The inner box is also
    /// repositioned on <see cref="OnSizeChanged"/>, so it stays centred in the rounded
    /// border at any size.
    /// </summary>
    public float TextScale
    {
        get => _scale;
        set
        {
            float v = value > 0.2f ? value : 1f;
            if (Math.Abs(_scale - v) < 0.0001f && _boxFont != null) return;
            _scale = v;
            var nf = new Font("Segoe UI", 10.5f * v);
            if (_boxFont != null) _boxFont.Dispose();
            _boxFont = nf;
            _box.Font = nf;
            PositionBox();
            Invalidate();
        }
    }

    public WindowInput()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Bg;
        Size = new Size(64, UiLayout.BtnH);

        _boxFont = new Font("Segoe UI", 10.5f);
        _box = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Bg,
            ForeColor = Theme.Hi,
            Font = _boxFont,
            TextAlign = HorizontalAlignment.Center
        };
        // Inset the borderless box a few px so the rounded border stays visible around it.
        PositionBox();

        _box.KeyDown += OnKeyDown;
        _box.TextChanged += (s, e) => FilterDigits();
        _box.GotFocus += (s, e) => { _focused = true; Invalidate(); };
        _box.LostFocus += (s, e) => { _focused = false; Invalidate(); Commit(); };
        Controls.Add(_box);
    }

    /// <summary>Current (or last valid) value. Setting it updates the box without firing <see cref="Committed"/>.</summary>
    public int Value
    {
        get => int.TryParse(_box.Text, out int v) ? v : _lastValid;
        set
        {
            int v = Math.Clamp(value, Min, Max);
            _lastValid = v;
            if (_box.Text != v.ToString()) _box.Text = v.ToString();
        }
    }

    // Keep only digits, and no more of them than the maximum has; the rest is handled by clamping.
    private void FilterDigits()
    {
        char[] chars = _box.Text.ToCharArray();
        int n = 0, most = Max.ToString().Length;
        for (int i = 0; i < chars.Length && n < most; i++)
            if (char.IsDigit(chars[i])) chars[n++] = chars[i];
        string t = new string(chars, 0, n);
        if (t != _box.Text)
        {
            int caret = Math.Min(_box.SelectionStart, t.Length);
            _box.Text = t;
            _box.SelectionStart = caret;
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter)
        {
            e.SuppressKeyPress = true;
            Commit();
            _box.SelectAll(); // let the user immediately type a new value
        }
    }

    private void Commit()
    {
        int v = int.TryParse(_box.Text, out int raw) ? Math.Clamp(raw, Min, Max) : _lastValid;
        _box.Text = v.ToString();
        _lastValid = v;
        Committed?.Invoke(v);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        PositionBox();
    }

    /// <summary>Repositions the inner borderless box so it stays centred in the scaled border.</summary>
    private void PositionBox()
    {
        if (_box == null) return;   // OnSizeChanged can fire during construction, before _box exists
        float v = _scale;
        int inset = Math.Max(4, (int)Math.Round(6 * v));
        _box.Width = Math.Max(20, Width - inset * 2); // its height always follows its font
        _box.Location = new Point(inset, (Height - _box.Height) / 2);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = CardPanel.RoundedRect(new Rectangle(1, 1, Width - 2, Height - 2), 8f))
        {
            g.FillPath(Gfx.Brush(_surface), path);
            g.DrawPath(Gfx.Pen(_focused ? Theme.Lo : Theme.Line, 1f), path);
        }
    }
}
