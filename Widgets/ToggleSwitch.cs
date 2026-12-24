using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// A Fluent-style on/off switch for binary settings (startup, tray, always-on-top, logs).
///
/// Unlike a SegButton — which shows selection via fill and forces the user to read the
/// label to learn the state — a switch carries its state visually: an off track reads
/// as "recessed", an on track carries the app accent, and the knob physically slides
/// between the two ends (130 ms smoothstep). State is legible at a glance from any
/// distance, which is the Windows 11 / macOS System Settings convention for this kind
/// of preference.
///
/// The control is purely presentational: the caller supplies an onClick action (same
/// pattern as <see cref="SegButton"/>) and pushes state back in via <see cref="SetOn"/>
/// whenever the underlying value changes elsewhere.
/// </summary>
internal sealed class ToggleSwitch : PressableControl
{
    private const int AnimMs = 130; // knob travel time (design space feel, not DPI-scaled)

    private bool _on;
    private float _anim;            // 0 = knob left (off), 1 = knob right (on)
    private float _animFrom;        // animation start value (allows mid-flight retarget)
    private System.Windows.Forms.Timer? _timer;
    private readonly Stopwatch _watch = new();

    // Cached track path — rebuilt only when the control's size changes, so painting
    // allocates nothing per frame (same discipline as Gfx's pen/brush cache).
    private GraphicsPath? _trackPath;
    private int _pathW, _pathH;

    /// <summary>Colour painted behind the track so the control blends into whatever
    /// surface it sits on (window background by default, card background inside an
    /// OptionCard). Mirrors <see cref="SegButton.Surface"/>.</summary>
    public Color Surface { get; set; } = Theme.Bg;

    public ToggleSwitch(string name, Action onClick)
        : base(name, new Size(UiLayout.OptSwitchW, UiLayout.OptSwitchH), onClick)
    {
        AccessibleRole = AccessibleRole.CheckButton;
    }

    /// <summary>Pushes the authoritative state in (called by the settings sync layer).
    /// A change animates the knob; a no-op change repaints nothing.</summary>
    internal void SetOn(bool on)
    {
        if (_on == on) return;
        _on = on;
        AccessibleDescription = on ? "On" : "Off";
        _animFrom = _anim;
        _watch.Restart();
        _timer ??= new System.Windows.Forms.Timer { Interval = 15 };
        _timer.Stop();
        _timer.Tick -= OnAnimTick;
        _timer.Tick += OnAnimTick;
        _timer.Start();
    }

    private void OnAnimTick(object? sender, EventArgs e)
    {
        float p = Math.Clamp(_watch.ElapsedMilliseconds / (float)AnimMs, 0f, 1f);
        float ease = p * p * (3f - 2f * p); // smoothstep — starts/ends gently
        float target = _on ? 1f : 0f;
        _anim = _animFrom + (target - _animFrom) * ease;
        if (p >= 1f) { _timer?.Stop(); _anim = target; }
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int w = Width, h = Height;
        if (w <= 2 || h <= 2) return;

        // Own the background (AllPaintingInWmPaint): paint the host surface first so
        // the pill's rounded ends blend seamlessly, exactly like SegButton.
        g.FillRectangle(Gfx.Brush(Surface), ClientRectangle);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        EnsureTrackPath(w, h);
        Color track = _on ? Theme.Accent : (Hovered ? Theme.Ok : Theme.TrackOff);
        g.FillPath(Gfx.Brush(track), _trackPath!);
        if (KeyboardFocused)
        {
            using var focus = ChipPath(h / 2f);
            g.DrawPath(Gfx.Pen(Theme.Hi, 1.5f), focus);
        }

        // The knob: a circle inset by the track's end radius, sliding between the ends.
        int margin = Math.Max(2, h / 7);
        int d = Math.Max(4, h - margin * 2);
        int travel = Math.Max(0, w - d - margin * 2);
        int kx = margin + (int)Math.Round(travel * _anim);
        g.FillEllipse(Gfx.Brush(Theme.Hi), kx, margin, d, d);
    }

    private void EnsureTrackPath(int w, int h)
    {
        if (_trackPath is not null && _pathW == w && _pathH == h) return;
        _trackPath?.Dispose();
        // Pill geometry shared with the rest of the app via CardPanel.RoundedRect.
        _trackPath = CardPanel.RoundedRect(new Rectangle(0, 0, w, h), h / 2f);
        _pathW = w;
        _pathH = h;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer?.Dispose();
            _trackPath?.Dispose();
            _trackPath = null;
        }
        base.Dispose(disposing);
    }
}
