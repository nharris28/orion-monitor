using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// Card-title dropdown: a faded grey control that looks like a title, with a small caret.
/// Clicking it drops down a greyscale popup menu of the available devices; picking one
/// raises <see cref="Picked"/> with the item's index. Right-click raises
/// <see cref="RenameRequested"/>.
/// </summary>
internal sealed class TitleDropdown : Control
{
    private static readonly Font _fontReg = new("Segoe UI", 8f);
    private static readonly Font _fontBold = new("Segoe UI", 8f, FontStyle.Bold);

    private readonly List<string> _items = new();
    private int _selected = -1;
    private Form? _popup;
    private ListBox? _popupList;
    private int _reopenGuardUntil; // suppress an instant reopen caused by the same click that closed it

    public event Action<int>? Picked;
    public event Action? RenameRequested; // right-click the title to rename it

    public TitleDropdown()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
               | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        AccessibleRole = AccessibleRole.ComboBox;
        AccessibleName = "Choose device";
        BackColor = Theme.Card;
        ForeColor = Theme.Lo;          // the same faded grey as a card title
        Font = new Font("Segoe UI", 8f);
        TabStop = true;
        Cursor = Cursors.Hand;
        Height = 20;
    }

    public int SelectedIndex => _selected;
    public bool HasItems => _items.Count > 0;

    // Test-only: open the menu programmatically and hand back the popup form.
    internal Form? OpenForTest() { OpenPopup(); return _popup; }

    // Replace the item list. `selected` is the index to show; -1 means none.
    public void SetItems(IReadOnlyList<string> items, int selected)
    {
        int newSel = (selected >= 0 && selected < items.Count) ? selected : (items.Count > 0 ? 0 : -1);
        // Fast path: the once-per-second refresh calls this even when nothing has changed.
        // Skip the list rebuild and the forced redraw when the labels and selection are
        // already identical, so a steady-state tick does essentially zero work.
        if (_popupList == null && SameItems(items) && newSel == _selected)
            return;

        _items.Clear();
        _items.AddRange(items);
        _selected = newSel;

        if (_popupList != null) // keep an already-open menu in sync
        {
            int keep = _selected;
            _popupList.BeginUpdate();
            _popupList.Items.Clear();
            foreach (var it in _items) _popupList.Items.Add(it);
            _popupList.SelectedIndex = (keep >= 0 && keep < _popupList.Items.Count) ? keep : 0;
            _popupList.EndUpdate();
        }
        Invalidate();
    }

    // Element-wise equality between an incoming label list and the current one.
    private bool SameItems(IReadOnlyList<string> items)
    {
        if (items is null) return false;
        if (items.Count != _items.Count) return false;
        for (int i = 0; i < items.Count; i++)
            if (!string.Equals(_items[i], items[i], StringComparison.Ordinal)) return false;
        return true;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        FocusCues.NoteMouse();
        Focus();
        base.OnMouseDown(e);
        // Clicking the title while the menu is open closes it (the guard prevents an instant reopen).
        if (_popup != null) { _reopenGuardUntil = Environment.TickCount + 350; ClosePopup(); }
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Right) { RenameRequested?.Invoke(); return; } // right-click renames; left picks
        if (_items.Count == 0) return;
        if (_popup != null) return; // just closed in MouseDown
        if (Environment.TickCount < _reopenGuardUntil) return; // same click that closed it
        OpenPopup();
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); UpdateInk(true); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); UpdateInk(false); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); UpdateInk(false); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); UpdateInk(false); }

    private void UpdateInk(bool hovered)
    {
        ForeColor = Focused && FocusCues.Visible ? Theme.Accent : hovered ? Theme.Md : Theme.Lo;
        Invalidate();
    }

    protected override bool IsInputKey(Keys keyData)
    {
        FocusCues.NoteKey(keyData);
        return keyData is Keys.Enter or Keys.Down || base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is not (Keys.Enter or Keys.Space or Keys.Down)) return;
        e.Handled = e.SuppressKeyPress = true;
        if (_popup == null) OpenPopup();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        string text = _selected >= 0 ? _items[_selected] : "select…";
        var r = new Rectangle(0, 0, ClientSize.Width - 16, ClientSize.Height);
        TextRenderer.DrawText(e.Graphics, text, Font, r, ForeColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

        // a small downward caret on the right so the title reads as a menu
        int cx = ClientSize.Width - 11, cy = ClientSize.Height / 2;
        var pen = Gfx.RoundPen(ForeColor, 1.3f);
        e.Graphics.DrawLines(pen, new[] { new Point(cx - 3, cy - 2), new Point(cx, cy + 2), new Point(cx + 3, cy - 2) });
    }

    private void OpenPopup()
    {
        if (_items.Count == 0) return;
        float scale = DeviceDpi > 0 ? DeviceDpi / 96f : 1f;
        int rowH = Math.Max(18, (int)Math.Round((Font.Height + 6) * scale));
        int maxRows = 8;
        int visibleRows = Math.Min(_items.Count, maxRows);
        int width = 200;
        foreach (var it in _items) { int tw = TextRenderer.MeasureText(it, Font).Width; if (tw > width) width = tw; }
        width += 24;
        int height = rowH * visibleRows + 2;

        var form = new Form
        {
            FormBorderStyle = FormBorderStyle.None,
            StartPosition = FormStartPosition.Manual,
            ShowInTaskbar = false,
            TopMost = true,
            BackColor = Theme.Surface,
            Size = new Size(width, height)
        };

        // 1px border via a parent panel, with the darker menu face inside
        var border = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Line, Padding = new Padding(1) };
        var inner = new Panel { Dock = DockStyle.Fill, BackColor = form.BackColor };

        var list = new ListBox
        {
            Dock = DockStyle.Fill,
            BackColor = form.BackColor,
            ForeColor = Theme.Md,
            Font = Font,
            BorderStyle = BorderStyle.None,
            IntegralHeight = false,
            DrawMode = DrawMode.OwnerDrawFixed,
            SelectionMode = SelectionMode.One
        };
        list.ItemHeight = rowH;
        foreach (var it in _items) list.Items.Add(it);
        list.DrawItem += PopupDrawItem;
        void Commit()
        {
            int idx = list.SelectedIndex;
            if (idx < 0) return;
            this.BeginInvoke(new Action(() =>
            {
                _selected = idx;
                ClosePopup();
                Invalidate();
                Picked?.Invoke(idx);
            }));
        }
        list.MouseClick += (s, ev) => Commit();
        list.KeyDown += (s, ev) =>
        {
            if (ev.KeyCode == Keys.Enter) Commit();
            else if (ev.KeyCode == Keys.Escape) ClosePopup();
        };

        inner.Controls.Add(list);
        border.Controls.Add(inner);
        form.Controls.Add(border);

        // Place just below the title, left-aligned with it, then clamp the
        // popup into the screen's working area so it never lands off-screen
        // (cards near the bottom/right edge, or a window dragged partly off
        // a monitor, would otherwise make the menu items unclickable). If it
        // doesn't fit below, flip it above the title.
        var anchor = PointToScreen(new Point(0, ClientSize.Height));
        var area = Screen.FromControl(this).WorkingArea;
        int x = anchor.X, y = anchor.Y;
        if (x + width > area.Right) x = area.Right - width;
        if (x < area.Left) x = area.Left;
        if (y + height > area.Bottom && anchor.Y - height >= area.Top)
            y = anchor.Y - ClientSize.Height - height; // flip above the title
        if (y + height > area.Bottom) y = area.Bottom - height; // still doesn't fit: pin to the edge
        if (y < area.Top) y = area.Top;
        form.Location = new Point(x, y);

        int init = (_selected >= 0 && _selected < list.Items.Count) ? _selected : 0;
        list.SelectedIndex = init;
        list.TopIndex = Math.Max(0, init - 1);

        form.Deactivate += (s, e) => { _reopenGuardUntil = Environment.TickCount + 350; ClosePopup(); };

        _popup = form;
        _popupList = list;
        form.Show(this);
        form.Activate();
        list.Focus();
        form.Select();
    }

    private void ClosePopup()
    {
        if (_popup != null)
        {
            var f = _popup;
            _popup = null;
            _popupList = null;
            f.Close();
            f.Dispose();
        }
    }

    private void PopupDrawItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _items.Count) return;
        bool active = e.State.HasFlag(DrawItemState.Selected);
        bool current = e.Index == _selected;
        var bg = Gfx.Brush(active ? Theme.Hover : Theme.Surface);
            e.Graphics.FillRectangle(bg, e.Bounds);
        if (current)
        {
            var bar = Gfx.Brush(Theme.Hi);
            e.Graphics.FillRectangle(bar, e.Bounds.Left, e.Bounds.Top, 2, e.Bounds.Height);
        }
        Color text = current ? Theme.Hi : Theme.Md;
        var font = current ? _fontBold : _fontReg;
        var rect = new Rectangle(e.Bounds.Left + 9, e.Bounds.Top + 1, e.Bounds.Width - 14, e.Bounds.Height - 2);
        TextRenderer.DrawText(e.Graphics, _items[e.Index], font, rect, text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}
