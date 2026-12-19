using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// Card rearrangement ("move mode"). A padlock icon in the footer toggles move mode;
/// while it is on, every card shows a brighter border and the cursor becomes a move
/// cursor. Dragging a card onto another slot snaps it into that slot and swaps the
/// card that was there into the dragged card's original slot. The arrangement is
/// validated and persisted (Settings.SetCardOrder) and restored on the next launch.
///
/// Dragging is driven by an application-wide message filter (IMessageFilter) rather
/// than per-control mouse events. WinForms mouse events don't bubble from child
/// controls, so any control that swallows or reshapes a mouse message leaves a
/// "dead spot" where a drag can't begin. The filter sees EVERY raw mouse message in
/// the app's message queue no matter which control it was addressed to, so any point
/// inside a card — including its rounded corner cut-outs and child controls — can
/// start a drag. Messages are never consumed, so normal control behaviour (dropdowns,
/// rename, options) is unaffected. A small movement threshold (~6px) separates a click
/// from a drag, and a physical key-state check cancels a pending drag whose button was
/// released outside the window, so a stale press can never produce a phantom drag.
/// </summary>
public sealed partial class MainForm
{
    // --- state ---
    private bool _moveMode;
    private LockButton _lockBtn = null!;
    private string[] _cardOrder = null!;                          // slot index -> card id
    private readonly List<CardEntry> _cards = new();                 // live card entries, index-aligned with _cardOrder (duplicates allowed)
    private readonly List<Rectangle> _slotRects = new();             // filled by LayoutMonitorPanel

    private CardPanel? _pendingDrag;   // pressed but below the movement threshold
    private CardPanel? _dragCard;      // actively dragging (has mouse capture)
    private Point _pendingStart;        // screen position of the press that may become a drag
    private Point _dragGrab;            // offset from the dragged card's origin to the cursor
    private int _dragSourceSlot = -1;
    private const int DragThresholdSq = 36; // 6px squared: clicks stay clicks, drags start decisively

    // Raw Win32 mouse message ids (seen by PreFilterMessage below).
    private const int WM_MOUSEMOVE = 0x0200;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_CAPTURECHANGED = 0x0231;
    private const int MK_LBUTTON = 0x0001;

    // --- move mode ---

    private void DragLog(string msg)
    {
        // Privacy-safe diagnostic log (OFF by default): toggled from Options > Diagnostics
        // and session-only, so every launch starts with zero writes and no mouse tracking.
        // When ON it appends timestamped drag/move events (never per-mouse-move) to
        // %TEMP%\orion_drag.log, doubling as a support tool for "cards do not move".
        if (!_dragLogEnabled) return;
        try { System.IO.File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "orion_drag.log"), DateTime.Now.ToString("HH:mm:ss") + "  " + msg + "\n"); } catch { }
    }

    /// <summary>QA-harness entry point: enables move mode so the per-card X buttons render
    /// for off-screen pixel verification (used by the --qa-move flag).</summary>
    public void QaToggleMoveMode() => ToggleMoveMode();

    private void ToggleMoveMode()
    {
        DragLog("ToggleMoveMode -> " + (!_moveMode ? "ON" : "OFF"));
        CancelDrag(); // defensive: a capture lost mid-drag would otherwise leave highlights on
        _pendingDrag = null;
        _moveMode = !_moveMode;
        _lockBtn.Locked = !_moveMode; // closed padlock = locked; open padlock = move mode on
        ApplyMoveModeVisuals();
        if (!_moveMode) ClearDropHighlights();
    }

    /// <summary>Single place that applies the move-mode visuals to every card: border,
    /// cursor, the footer "+" button, and each card's remove (X) button. The X buttons
    /// only appear while move mode is on AND more than one card remains — the last card
    /// can never be removed.</summary>
    private void ApplyMoveModeVisuals()
    {
        if (_monitorPanel is null) return;
        _plusBtn.SetActive(_moveMode);
        bool showX = _moveMode && _cardOrder.Length > 1;
        foreach (CardEntry e in _cards)
        {
            e.Panel.MoveMode = _moveMode;
            e.Panel.Cursor = _moveMode ? Cursors.SizeAll : Cursors.Default;
            if (e.CloseBtn != null) e.CloseBtn.Visible = showX;
        }
    }

    /// <summary>
    /// The application message filter that drives card dragging. It observes every mouse
    /// message in the app's queue regardless of which child control it was addressed to,
    /// so there are no dead spots. It never consumes messages (always returns false);
    /// child controls keep their normal behaviour.
    /// </summary>
    public bool PreFilterMessage(ref Message m)
    {
        if (!_moveMode || _addMenuOpen) return false;
        switch (m.Msg)
        {
            case WM_LBUTTONDOWN:
            {
                // Win32 packs the pointer position into lParam in the CLIENT coordinates
                // of the window that received the message (not screen coordinates!). The
                // message may be addressed to any child control under the cursor, so convert
                // to screen coordinates before hit-testing against the card rects.
                long lp = m.LParam.ToInt64();
                var client = new Point(unchecked((short)(lp & 0xFFFF)), unchecked((short)((lp >> 16) & 0xFFFF)));
                Point p = client;
                if (m.HWnd != IntPtr.Zero)
                {
                    var sp = client;
                    if (ClientToScreen(m.HWnd, ref sp)) p = sp;
                }
                CardPanel? card = CardAtScreenPoint(p);
                DragLog("BUTTONDOWN at " + p + " card=" + (card == null ? "null" : "hit"));
                if (card != null) { _pendingDrag = card; _pendingStart = p; }
                break;
            }
            case WM_MOUSEMOVE:
            {
                if (_pendingDrag == null) break;
                // The button must still be physically held: a press released outside the
                // window never delivers WM_LBUTTONUP, and the stale press must not be
                // resurrected by hovering later.
                if ((unchecked((int)m.WParam.ToInt64()) & MK_LBUTTON) == 0 || !LeftButtonDown())
                {
                    _pendingDrag = null;
                    break;
                }
                if (_dragCard == null)
                {
                    Point cur = Cursor.Position;
                    int dx = cur.X - _pendingStart.X, dy = cur.Y - _pendingStart.Y;
                    if (dx * dx + dy * dy < DragThresholdSq) break;
                    DragLog("threshold exceeded -> BeginDrag");
                    BeginDrag(_pendingDrag);
                }
                UpdateDrag();
                break;
            }
            case WM_LBUTTONUP:
            {
                DragLog("BUTTONUP pending=" + (_pendingDrag != null) + " dragging=" + (_dragCard != null));
                _pendingDrag = null;
                if (_dragCard != null) CompleteDrag();
                break;
            }
            case WM_CAPTURECHANGED:
            {
                // The system revoked mouse capture (focus loss, Alt-Tab) mid-drag:
                // snap the card back to its slot instead of stranding it.
                if (_dragCard != null && m.LParam == _dragCard.Handle) CancelDrag();
                break;
            }
        }
        return false;
    }

    /// <summary>The card whose on-screen rectangle contains the given screen point, or
    /// null. Only meaningful while the monitor tab is visible.</summary>
    private CardPanel? CardAtScreenPoint(Point screenPt)
    {
        if (!_monitorPanel.Visible) return null;
        foreach (CardEntry e in _cards)
        {
            if (!e.Panel.Visible) continue;
            if (e.Panel.RectangleToScreen(e.Panel.ClientRectangle).Contains(screenPt)) return e.Panel;
        }
        return null;
    }

    // --- drag mechanics ---

    private void BeginDrag(CardPanel card)
    {
        _dragCard = card;
        _dragSourceSlot = SlotOfCard(card);
        Point mouse = Cursor.Position;
        Point origin = card.PointToScreen(Point.Empty);
        _dragGrab = new Point(mouse.X - origin.X, mouse.Y - origin.Y); // where on the card was grabbed
        _pendingDrag = null;
        card.Capture = true;      // all further mouse messages route to the card (keeps hover effects off children)
        card.BringToFront();      // paint it above the other cards while it flies
    }

    /// <summary>Moves the dragged card with the cursor (clamped inside the panel) and
    /// highlights the slot it would land in.</summary>
    private void UpdateDrag()
    {
        if (_dragCard == null) return;
        Point client = _monitorPanel.PointToClient(Cursor.Position);
        CardPanel card = _dragCard;
        int x = Math.Clamp(client.X - _dragGrab.X, 0, Math.Max(0, _monitorPanel.ClientSize.Width - card.Width));
        int y = Math.Clamp(client.Y - _dragGrab.Y, 0, Math.Max(0, _monitorPanel.ClientSize.Height - card.Height));
        card.Bounds = new Rectangle(x, y, card.Width, card.Height);
        SetDropHighlight(NearestSlot(client));
    }

    private void CompleteDrag()
    {
        CardPanel card = _dragCard!;
        int source = _dragSourceSlot;
        int target = NearestSlot(_monitorPanel.PointToClient(Cursor.Position));
        _dragCard = null;
        _dragSourceSlot = -1;
        _pendingDrag = null;
        card.Capture = false; // fires WM_CAPTURECHANGED; the filter no-ops (_dragCard already null)
        ClearDropHighlights();
        DragLog("CompleteDrag source=" + source + " target=" + target);
        if (target >= 0 && source >= 0 && source != target)
        {
            // Swap BOTH the persisted order and the live panel list — they are index-aligned
            // (_cards[i] pairs with _cardOrder[i]). Swapping only _cardOrder left the layout
            // drawing each panel in its original slot, so the swap was invisible on screen.
            (_cards[source], _cards[target]) = (_cards[target], _cards[source]);
            (_cardOrder[source], _cardOrder[target]) = (_cardOrder[target], _cardOrder[source]);
            Settings.SetCardOrder(_cardOrder); // validated; skips the disk write when unchanged
        }
        LayoutMonitorPanel(); // snap every card (including the dragged one) into its slot
    }

    private void CancelDrag()
    {
        if (_dragCard == null) return;
        _dragCard = null;
        _dragSourceSlot = -1;
        _pendingDrag = null;
        ClearDropHighlights();
        LayoutMonitorPanel();
    }

    private void ClearDropHighlights()
    {
        foreach (CardEntry e in _cards) e.Panel.DropTarget = false;
    }

    private void SetDropHighlight(int targetSlot)
    {
        for (int i = 0; i < _slotRects.Count; i++)
            _cards[i].Panel.DropTarget = (i == targetSlot);
    }

    /// <summary>Index of the slot whose centre is closest to the given panel-client point.
    /// Returns -1 only when no slot rect has been laid out yet.</summary>
    private int NearestSlot(Point p)
    {
        int best = -1;
        long bestDist = long.MaxValue;
        for (int i = 0; i < _slotRects.Count; i++)
        {
            Rectangle r = _slotRects[i];
            if (r.Width <= 0 || r.Height <= 0) continue;
            long dx = (long)p.X - (r.X + r.Width / 2);
            long dy = (long)p.Y - (r.Y + r.Height / 2);
            long d = dx * dx + dy * dy;
            if (d < bestDist) { bestDist = d; best = i; }
        }
        return best;
    }

    private int SlotOfCard(CardPanel card)
    {
        for (int i = 0; i < _cards.Count; i++)
            if (ReferenceEquals(_cards[i].Panel, card)) return i;
        return -1;
    }

    // --- helpers ---

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr hWnd, ref Point pt);
    private const int VK_LBUTTON = 0x01;

    /// <summary>True while the left mouse button is physically held down, regardless of
    /// where the release happened (inside or outside the window).</summary>
    private static bool LeftButtonDown() => (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;
}