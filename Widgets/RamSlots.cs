using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace HwMonitor;

/// <summary>
/// One physical DIMM socket as reported by the firmware's SMBIOS Type 17 table.
/// <see cref="Name"/> is the cell's channel label — a short channel/slot name
/// ("A1", "B2") derived from the firmware's locator when it has a known shape,
/// otherwise the locator verbatim; <see cref="SizeMB"/> is the socket's
/// populated size in MB — 0 means the socket is VACANT, 0xFFFF means the
/// firmware reports the size as unknown. Nothing here is invented: whatever
/// the board publishes is what gets drawn.
/// </summary>
internal readonly record struct RamDimm(string Name, uint SizeMB);

/// <summary>
/// Per-slot RAM population map for the RAM card: one cell per socket the
/// firmware enumerates, the channel/slot name beneath each cell, and the
/// stick's capacity ABOVE every filled cell. Vacant sockets are drawn as
/// hollow outlines; filled sockets ease their block in from the bottom via
/// the shared 30 fps animation pass, so the card's base animation now
/// reflects population state.
///
/// Data source: SMBIOS Type 17 through LibreHardwareMonitor — the same
/// table the card title already summarises (MainForm.RamName). No new
/// dependencies.
/// </summary>
internal sealed class RamSlots : Control
{
    private RamDimm[] _model = Array.Empty<RamDimm>();
    private double _anim; // eased 0→1 entrance progress of the filled blocks

    public RamSlots()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
               | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.Card;
    }

    // Two firmware locator shapes are translated to the silkscreen names
    // (A1, A2, B1, B2) read off the board:
    //  • ASUS/AMI: "Controller0-DIMM1" — the controller index picks the
    //    channel (0→A, 1→B, …) and the DIMM index is the 0-based slot.
    //  • Gigabyte: "ChannelA-DIMM0" — the channel letter is explicit and the
    //    slot index is 0-based. Separators/space between the parts vary,
    //    so they are optional.
    // Every other board keeps its own locator string verbatim — nothing is invented.
    private static readonly Regex ControllerDimm =
        new(@"^Controller(\d+)-DIMM(\d+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ChannelDimm =
        new(@"^Channel[\s_\-]*([A-H])[\s_\-]*DIMM[\s_\-]*(\d+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Maps a firmware Device Locator to a short channel label
    /// ("A1", "B2", …). Returns null when the string doesn't have a known
    /// shape, so the caller can fall back to the verbatim locator.</summary>
    internal static string? ChannelLabel(string? locator)
    {
        if (string.IsNullOrWhiteSpace(locator)) return null;
        var m = ControllerDimm.Match(locator);
        if (m.Success)
        {
            int channel = int.Parse(m.Groups[1].Value);
            int slot = int.Parse(m.Groups[2].Value) + 1; // firmware is 0-based, silkscreen is 1-based
            if (channel is < 0 or > 25 || slot < 1) return null;
            return $"{(char)('A' + channel)}{slot}";
        }
        m = ChannelDimm.Match(locator);
        if (m.Success)
        {
            char channel = char.ToUpperInvariant(m.Groups[1].Value[0]);
            int slot = int.Parse(m.Groups[2].Value) + 1; // firmware is 0-based, silkscreen is 1-based
            if (slot < 1) return null;
            return $"{channel}{slot}";
        }
        return null;
    }

    /// <summary>Parses the firmware's SMBIOS Type 17 devices into the slot model.
    /// Returns null when the table is unavailable. Cell names are channel labels:
    /// the "ControllerN-DIMMn" locator shape is translated to A1…; any other
    /// board falls back DeviceLocator → BankLocator → positional "Slot n" so a
    /// cell always has a label.</summary>
    internal static RamDimm[]? FromMemoryDevices(LibreHardwareMonitor.Hardware.MemoryDevice[]? devices)
    {
        if (devices is null || devices.Length == 0) return null;
        var list = new List<RamDimm>(devices.Length);
        for (int i = 0; i < devices.Length; i++)
        {
            var d = devices[i];
            string name = ChannelLabel(d.DeviceLocator) ?? d.DeviceLocator ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name)) name = d.BankLocator;
            if (string.IsNullOrWhiteSpace(name)) name = $"Slot {i + 1}";
            list.Add(new RamDimm(name.Trim(), d.Size));
        }
        return list.ToArray();
    }

    /// <summary>Replaces the slot model. Restarts the fill animation only when
    /// the CONTENT changes — the SMBIOS table is static firmware data, so live
    /// ticks pass an identical model and never retrigger the animation.</summary>
    internal void SetModel(RamDimm[]? model)
    {
        var m = model ?? Array.Empty<RamDimm>();
        if (SameModel(m, _model)) return;
        _model = m;
        _anim = 0;
        Invalidate();
    }

    private static bool SameModel(RamDimm[] a, RamDimm[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (!a[i].Equals(b[i])) return false;
        return true;
    }

    /// <summary>Eases the filled blocks toward full height. Returns true while
    /// still animating (same ease as LoadBar/UsageRing).</summary>
    internal bool Animate(float dt)
    {
        double diff = 1.0 - _anim;
        if (diff < 0.004) { _anim = 1.0; return false; }
        _anim = Motion.Ease(_anim, 1.0, dt);
        Invalidate();
        return true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (_model.Length == 0 || Width <= 0 || Height <= 0) return;

        int n = _model.Length;
        // Two text rows (size above, slot name below) around a socket that can get very thin:
        // shrink the text on a short card so the slot names are never pushed out of view.
        Font font = UiLayout.FitSubStack(Font, Height, lines: 2).font;
        // Cell geometry: N equal cells across the width; each cell is three
        // stacked zones — capacity text (filled only), the socket block, and
        // the channel name. The block group is vertically centred in the
        // control so it reads as one row at any card size / DPI.
        // Reserve 1px on each side before laying out cells: the 1px pen stroke
        // is centred on the path, so a cell edge flush against the control
        // boundary loses its outer half to clipping — the last cell's right
        // edge lands exactly on Width whenever (Width - gap*(n-1)) divides
        // evenly by n, which is why the clip only appeared at certain sizes.
        // Every other outlined widget in the app (WindowInput, SegButton,
        // IconButtons, LockButton) insets its path by 1px for the same reason.
        int inner = Math.Max(0, Width - 2);
        int gap = Math.Max(6, inner / (n * 8));
        int cellW = (inner - gap * (n - 1)) / n;
        int textH = font.Height;
        int textGap = Math.Max(2, textH / 4);
        // The block zone takes the space left over after the two text rows, but
        // never collapses: on a pathologically short card it degrades to a thin
        // pill line (still legible as a population bar) instead of a negative
        // rect that would draw a stray 1px artefact.
        int avail = Height - 2 * textH - 2 * textGap;
        int blockH = Math.Max(3, Math.Min(avail, Math.Max(textH, (int)(avail * 0.62))));
        int groupH = textH + textGap + blockH + textGap + textH;
        int top = Math.Max(0, (Height - groupH) / 2);
        int gbTop = top;
        int blockTop = top + textH + textGap;
        int nameTop = blockTop + blockH + textGap;
        const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                                     | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;

        for (int i = 0; i < n; i++)
        {
            int x = 1 + i * (cellW + gap);
            var cell = new Rectangle(x, blockTop, cellW, blockH);
            var d = _model[i];

            if (d.SizeMB == 0)
            {
                // Vacant socket: hollow outline only — the board says the slot
                // exists and nothing is installed in it.
                float r = Math.Min(5f, cellW / 2f);
                using (var path = CardPanel.RoundedRect(cell, r))
                    g.DrawPath(Gfx.Pen(Theme.Line, 1f), path);
            }
            else
            {
                // Filled socket: solid block that eases in from the bottom.
                int fillH = (int)Math.Round(blockH * _anim);
                if (fillH > 0)
                {
                    var fr = new Rectangle(cell.X, cell.Bottom - fillH, cell.Width, fillH);
                    float r = Math.Min(5f, Math.Min(fr.Width / 2f, fr.Height / 2f));
                    using (var path = CardPanel.RoundedRect(fr, r))
                    {
                        g.FillPath(Gfx.Brush(Theme.Surface), path);
                        g.DrawPath(Gfx.Pen(Theme.Divider, 1f), path);
                    }
                }
                // Capacity above the block — only when the firmware states a
                // real size (0xFFFF = unknown is shown as a filled block with
                // no number rather than a fabricated one).
                if (d.SizeMB != 0xFFFF)
                {
                    double gb = d.SizeMB / 1024.0;
                    TextRenderer.DrawText(g, $"{gb:0.#} GB", font,
                        new Rectangle(x, gbTop, cellW, textH), Theme.Hi, flags);
                }
            }

            // Channel / slot name beneath every cell, filled or vacant.
            TextRenderer.DrawText(g, d.Name, font,
                new Rectangle(x, nameTop, cellW, textH), Theme.Lo, flags);
        }
    }
}