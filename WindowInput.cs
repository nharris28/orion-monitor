using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// A small dark numeric entry box that matches the <see cref="SegButton"/> look (rounded
/// border, dark fill). Used for the custom storage graph window length. Accepts digits
/// only, commits on Enter or when focus leaves, clamps the result to [Min, Max], and
/// snaps back to the last valid value if the entry is cleared or is not a number.
/// </summary>
internal sealed class WindowInput : Panel
{
    private readonly TextBox _box;
    private bool _focused;
    private int _lastValid = 30;

    public int Min { get; set; } = 5;
    public int Max { get; set; } = 300;

    /// <summary>Raised once the user commits a value (Enter or focus loss) with the clamped seconds.</summary>
    public event Action<int>? Committed;

    public WindowInput()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Bg;
        Size = new Size(64, UiLayout.BtnH);

        _box = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Bg,
            ForeColor = Theme.Hi,
            Font = new Font("Segoe UI", 10.5f),
            TextAlign = HorizontalAlignment.Center
        };
        // Inset the borderless box a few px so the rounded border stays visible around it.
        _box.Size = new Size(Width - 12, 24);
        _box.Location = new Point(6, (Height - _box.Height) / 2);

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

    // Keep only digits and at most three of them (the max is 300); the rest is handled by clamping.
    private void FilterDigits()
    {
        char[] chars = _box.Text.ToCharArray();
        int n = 0;
        for (int i = 0; i < chars.Length && n < 3; i++)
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

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = CardPanel.RoundedRect(new Rectangle(1, 1, Width - 2, Height - 2), 8f))
        {
            using (var b = new SolidBrush(Theme.Bg)) g.FillPath(b, path);
            using (var p = new Pen(_focused ? Theme.Lo : Theme.Line)) g.DrawPath(p, path);
        }
    }
}
