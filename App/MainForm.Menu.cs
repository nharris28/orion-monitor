using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace HwMonitor;

public sealed partial class MainForm
{

    // cards: a dynamic set (at most one per type), built from the persisted card order.
    // Cards are added/removed at runtime via the footer "+" button and the in-card X.
    private PlusButton _plusBtn = null!;
    private bool _addMenuOpen;
    private int _rowPitch = 257;   // client-height delta of one grid row (recomputed in the ctor)
    private int _displayRows = 2;  // grid rows currently laid out; the window height follows it

    // footer
    private Panel _footerLine = null!;
    private Label _footerLeft = null!;

    // ---------------- dynamic cards: add / remove / resize ----------------

    // Card lookup helpers. Duplicate cards are allowed, so a type id is not unique:
    // FindCard returns the first match (one-off uses), while FindCards/FindCardPanels
    // return every card of that type (live sensor updates must reach ALL duplicates).
    private CardEntry? FindCard(string id)
    {
        foreach (var e in _cards) if (string.Equals(e.Id, id, StringComparison.Ordinal)) return e;
        return null;
    }
    private List<CardEntry> FindCards(string id)
    {
        var list = new List<CardEntry>();
        foreach (var e in _cards) if (string.Equals(e.Id, id, StringComparison.Ordinal)) list.Add(e);
        return list;
    }
    private T? FindCardPanel<T>(string id) where T : CardPanel => FindCard(id)?.Panel as T;
    private IEnumerable<T> FindCardPanels<T>(string id) where T : CardPanel => FindCards(id).Select(e => e.Panel).OfType<T>();

    private CardEntry CreateCardEntry(string id) => id switch
    {
        "cpu" => CreateBasicCard("cpu", GlyphKind.Cpu),
        "cpucore" => CreateSelectorCard(new CpuCoreCard(), "cpucore"),
        "ram" => CreateBasicCard("ram", GlyphKind.Ram),
        "gpu" => CreateSelectorCard(new GpuSelector(), "gpu"),
        "power" => CreateSelectorCard(new PowerCard(), "power"),
        "storage" => CreateSelectorCard(new DriveSelector(), "storage"),
        "health" => CreateSelectorCard(new HealthCard(), "health"),
        "net" => CreateSelectorCard(new NetworkCard(), "net"),
        _ => throw new ArgumentOutOfRangeException(nameof(id), id, "Unknown card id")
    };

    /// <summary>The simple line-art cards (CPU / RAM): text, glyph, temperature bar, and
    /// usage ring, wired through the shared ScaleCard resize pass.</summary>
    private CardEntry CreateBasicCard(string id, GlyphKind kind)
    {
        var entry = new CardEntry();
        entry.Panel = MakeCard(id, kind, out Label titleL, out Label big, out Label sub1, out Label sub2, out Label sub3, out LoadBar bar, out UsageRing ring, out Label hdrL, out Action relayout);
        entry.Title = titleL; entry.Hdr = hdrL; entry.Relayout = relayout; entry.Big = big; entry.Sub1 = sub1; entry.Sub2 = sub2; entry.Sub3 = sub3;
        entry.Bar = bar; entry.Ring = ring;
        entry.Slots = entry.Panel.Controls.OfType<RamSlots>().FirstOrDefault(); // RAM cards only; null for CPU
        // Right-click the title to rename it; the name is remembered across launches.
        titleL.MouseClick += (s, e) => { if (e.Button == MouseButtons.Right) RenameCardTitle(titleL, id, titleL.Text, n => titleL.Text = n); };
        return entry;
    }

    /// <summary>The selector cards (GPU / storage drive): they own their internals, so
    /// only the bar and ring are registered for the shared animation pass.</summary>
    private CardEntry CreateSelectorCard(CardPanel panel, string id)
    {
        var entry = new CardEntry { Panel = panel };
        switch (panel)
        {
            case GpuSelector g:
                entry.Bar = g.GetBar();
                entry.Ring = g.GetRing();
                g.RenameRequested += () => RenameDevice(g.Picker, g.SelectedRealName, "gpu", g.SelectedDisplayName(), g.RefreshTemps);
                if (_computer != null) g.Populate(_computer.Hardware);
                break;
            case DriveSelector d:
                entry.Bar = d.GetBar();
                entry.Ring = d.GetRing();
                d.RenameRequested += () => RenameDevice(d.Picker, d.SelectedRealName, "storage", d.SelectedDisplayName(), d.RefreshTemps);
                if (_computer != null) d.Populate(_computer.Hardware);
                break;
            case HealthCard hc:
                entry.Ring = hc.GetRing(); // no temperature bar — the health ring is this card's gauge
                hc.Populate();
                break;
            case CpuCoreCard cc:
                entry.Title = cc.TitleLabel;
                entry.Bar = cc.GetBar(); // average-utilisation bar (same element as the temp cards')
                entry.Strip = cc.GetStrip(); // per-core utilisation strip
                cc.TitleLabel.MouseClick += (s, e) => { if (e.Button == MouseButtons.Right) { cc.UserRenamed = true; RenameCardTitle(cc.TitleLabel, id, cc.TitleLabel.Text, n => cc.TitleLabel.Text = n); } };
                break;
            case NetworkCard:
                break; // no bar or ring — the network card paints its own glyph, metrics, and graph
            case PowerCard pw:
                entry.Title = pw.TitleLabel;
                pw.TitleLabel.MouseClick += (s, e) => { if (e.Button == MouseButtons.Right) RenameCardTitle(pw.TitleLabel, "power", pw.TitleLabel.Text, n => pw.TitleLabel.Text = n); };
                if (_computer != null) pw.Populate(_computer.Hardware);
                break;
        }
        return entry;
    }

    private void CreateAndRegisterCard(string id)
    {
        CardEntry entry = CreateCardEntry(id);
        entry.Id = id;
        _cards.Add(entry); // _cards stays index-aligned with _cardOrder
        _monitorPanel.Controls.Add(entry.Panel);
        AttachCloseButton(entry);
    }

    /// <summary>Attaches the circled-X remove button (visible only in move mode) and keeps
    /// it pinned to the card's upper-right corner through every resize.</summary>
    private void AttachCloseButton(CardEntry entry)
    {
        var x = new CloseCircleButton(() => RemoveCard(entry));
        entry.CloseBtn = x;
        entry.Panel.Controls.Add(x);
        x.BringToFront();
        entry.Panel.SizeChanged += (s, e) => PositionCloseButton(entry);
        PositionCloseButton(entry);
    }

    private static void PositionCloseButton(CardEntry entry)
    {
        if (entry.CloseBtn == null) return;
        int s = entry.CloseBtn.Width;
        entry.CloseBtn.Bounds = new Rectangle(entry.Panel.ClientSize.Width - s - 6, 6, s, s);
    }

    private void AddCard(string id)
    {
        // Duplicates are allowed: the same card type may appear more than once
        // (e.g. two storage cards, each showing a different drive).
        CreateAndRegisterCard(id);
        _cardOrder = _cardOrder.Concat(new[] { id }).ToArray();
        Settings.SetCardOrder(_cardOrder);
        ResizeForCardCount();
        LayoutMonitorPanel();
        ApplyMoveModeVisuals();
        if (_computer != null) SetFooter();
    }

    private void RemoveCard(CardEntry entry)
    {
        if (_cardOrder.Length <= 1) return; // the last card can never be removed
        int idx = _cards.IndexOf(entry);   // reference equality: CardEntry doesn't override Equals
        if (idx < 0) return;               // already removed
        CancelDrag(); // defensive: the card being removed may be mid-drag
        _cards.RemoveAt(idx);
        _monitorPanel.Controls.Remove(entry.Panel);
        entry.Panel.Dispose();
        _cardOrder = _cardOrder.Where((_, i) => i != idx).ToArray();
        Settings.SetCardOrder(_cardOrder);
        ResizeForCardCount();
        LayoutMonitorPanel();
        ApplyMoveModeVisuals();
    }

    /// <summary>Makes the live card set match the given order: removes unlisted cards and
    /// recreates any that are missing. Used by Restore Defaults.</summary>
    private void SyncCardsToOrder()
    {
        // Rebuild from scratch so the live cards match _cardOrder exactly, duplicates
        // included: index i of _cards always pairs with _cardOrder[i].
        foreach (CardEntry e in _cards)
        {
            _monitorPanel.Controls.Remove(e.Panel);
            e.Panel.Dispose();
        }
        _cards.Clear();
        foreach (string id in _cardOrder) CreateAndRegisterCard(id);
    }

    /// <summary>Grows/shrinks the window by whole row pitches so the card grid keeps its
    /// standard proportions when cards are added or removed (height stays within the
    /// 600px default; MinimumSize still governs the user's own resizing).</summary>
    private void ResizeForCardCount()
    {
        int n = _cardOrder.Length;
        int cols = n <= 1 ? 1 : 2;
        int rows = (n + cols - 1) / cols;
        if (rows == _displayRows) return;
        int deltaRows = rows - _displayRows;
        _displayRows = rows;
        int targetH = Math.Max(300, ClientSize.Height + deltaRows * _rowPitch);
        MinimumSize = new Size(MinimumSize.Width, Math.Min(targetH, 600));
        ClientSize = new Size(ClientSize.Width, targetH);
    }

    /// <summary>Card types grouped by hardware family for the nested "+" menu: a small
    /// dimmed heading row per family, with that family's cards listed beneath it.
    /// Order here is the order shown in the menu.</summary>
    private static readonly (string Heading, (string Id, string Label)[] Items)[] CardGroups =
    {
        ("CPU",        new[] { ("cpu", "CPU Temp"), ("cpucore", "CPU Cores") }),
        ("GPU",        new[] { ("gpu", "GPU Temp"), ("power", "Power Draw") }),
        ("MEMORY",     new[] { ("ram", "RAM Temp") }),
        ("STORAGE",    new[] { ("storage", "Storage Temp"), ("health", "Drive Health") }),
        ("NETWORK",    new[] { ("net", "Network") }),
        ("SYS TRAY",   new[] { ("cpu", "CPU Sys Tray"), ("gpu", "GPU Sys Tray") }),
    };

    /// <summary>Flat list of every addable card type (derived from <see cref="CardGroups"/>).
    /// Used by the QA hook validation; the menu itself renders the grouped view.</summary>
    private static readonly (string Id, string Label)[] CardTypes =
        Array.ConvertAll(CardGroups, g => g.Items).SelectMany(items => items).ToArray();

    /// <summary>The menu shown by the footer "+" button: a nested list — dimmed, non-
    /// interactive heading rows group cards by hardware family, with the clickable cards
    /// indented beneath them. Duplicates are allowed; tray entries dim while live.
    /// Only reachable while the app is unlocked.</summary>
    private Form? _addMenuForm;

    /// <summary>QA hook: the live add-card menu form, or null when closed.</summary>
    internal Form? AddMenuFormForTest => _addMenuForm;

    /// <summary>QA hook: opens the add-card menu on demand (must be unlocked).</summary>
    internal void OpenAddCardMenuForTest() => ShowAddCardMenu();

    private void ShowAddCardMenu()
    {
        if (_addMenuOpen || !_moveMode) return;
        _addMenuOpen = true;
        try
        {
            // ONE rounded surface, same pattern as CardPanel: the form's own Region is the
            // curved boundary, and a 1px Line-coloured border is painted along the same path
            // in the form's Paint handler. No square inner layers, so the curved corner is
            // the final visual containment at every corner.
            const int rowH = 30, headH = 24, groupGap = 6;

            // Total height: per group — one heading row + its item rows, plus a small gap
            // between groups. Computed from the group table so the menu stays in sync
            // automatically if groups are ever added or removed.
            int contentH = groupGap;
            foreach (var grp in CardGroups) contentH += headH + grp.Items.Length * rowH + groupGap;

            var face = Theme.Surface;
            var form = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.Manual,
                ShowInTaskbar = false,
                TopMost = true,
                BackColor = face,
                Size = new Size(176, contentH)
            };
            var regionRect = new Rectangle(Point.Empty, form.Size);
            regionRect.Inflate(2, 2); // slightly larger than the painted shape, so the AA edge isn't hard-clipped
            using (var path = CardPanel.RoundedRect(regionRect, UiLayout.CardRadius + 2f))
                form.Region = new Region(path);
            form.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                var b = form.ClientRectangle;
                b.Inflate(-1, -1);
                using var path = CardPanel.RoundedRect(b, UiLayout.CardRadius);
                var pen = Gfx.Pen(Line, 1f);
                e.Graphics.DrawPath(pen, path);
            };
            _addMenuForm = form;

            bool closed = false;
            Action close = () => { if (!closed) { closed = true; form.Close(); } };
            form.FormClosed += (s, e) => _addMenuForm = null;
            form.Deactivate += (s, e) => close();
            form.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) close(); };

            // Build rows top-down, tracking rowY as we go. Headings are dimmed, smaller and
            // inert (no hover, default cursor) so they read clearly as grouping, not items;
            // card rows are indented beneath their heading and keep the hover/click feel.
            int rowY = 2;

            void AddHeading(string text)
            {
                var h = new Label
                {
                    Text = text,
                    AutoSize = false,
                    Bounds = new Rectangle(2, rowY, form.Width - 4, headH),
                    TextAlign = ContentAlignment.MiddleLeft,
                    Padding = new Padding(10, 0, 0, 0),
                    Font = new Font("Segoe UI", 7.5f),
                    ForeColor = Theme.Lo,
                    BackColor = face
                };
                form.Controls.Add(h);
                rowY += headH;
            }

            void AddCardRow(string label, Action onClick)
            {
                // Card rows are always clickable — duplicates are allowed. Rows are inset 2px
                // so the painted border line stays visible around the whole list.
                var item = new Label
                {
                    Text = label,
                    AutoSize = false,
                    Bounds = new Rectangle(2, rowY, form.Width - 4, rowH),
                    TextAlign = ContentAlignment.MiddleLeft,
                    Padding = new Padding(22, 0, 0, 0),
                    Font = new Font("Segoe UI", 9f),
                    ForeColor = Theme.Hi,
                    BackColor = face,
                    Cursor = Cursors.Hand
                };
                item.MouseEnter += (s, e) => item.BackColor = Theme.Hover;
                item.MouseLeave += (s, e) => item.BackColor = face;
                item.Click += (s, e) => { onClick(); close(); };
                form.Controls.Add(item);
                rowY += rowH;
            }

            void AddTrayRow(string label, TempTrayIcon? icon)
            {
                // Tray rows: "add" means putting a removed icon back in the tray. While an
                // icon is live the row is dimmed and inert; removal happens via the icon's
                // own right-click menu ("Remove from System Tray").
                bool live = icon != null && !icon.Removed;
                var item = new Label
                {
                    Text = label,
                    AutoSize = false,
                    Bounds = new Rectangle(2, rowY, form.Width - 4, rowH),
                    TextAlign = ContentAlignment.MiddleLeft,
                    Padding = new Padding(22, 0, 0, 0),
                    Font = new Font("Segoe UI", 9f),
                    ForeColor = live ? Theme.Lo : Theme.Hi,
                    BackColor = face,
                    Cursor = live ? Cursors.Default : Cursors.Hand
                };
                if (!live)
                {
                    item.MouseEnter += (s, e) => item.BackColor = Theme.Hover;
                    item.MouseLeave += (s, e) => item.BackColor = face;
                    item.Click += (s, e) => { icon?.Restore(); close(); };
                }
                form.Controls.Add(item);
                rowY += rowH;
            }

            // The flat CardTypes list feeds the QA hook; the menu renders the grouped view.
            // Tray rows come from the live instance fields, matched by id against the group.
            foreach (var (heading, items) in CardGroups)
            {
                AddHeading(heading);
                foreach (var (id, label) in items)
                {
                    if (id == "cpu" && heading == "SYS TRAY") AddTrayRow(label, _cpuTray);
                    else if (id == "gpu" && heading == "SYS TRAY") AddTrayRow(label, _gpuTray);
                    else AddCardRow(label, () => AddCard(id));
                }
            }

            // Position: right edge aligned under the "+" button, opening downward; flips
            // above the button if it would overflow the bottom of the monitor.
            Point sp = _plusBtn.PointToScreen(Point.Empty);
            int fh = form.Height;
            int y = sp.Y + _plusBtn.Height + 4;
            var wa = Screen.FromPoint(sp).WorkingArea;
            if (y + fh > wa.Bottom) y = sp.Y - fh - 4;
            form.Location = new Point(sp.X + _plusBtn.Width - form.Width, y);
            form.Show();
            form.Activate(); // take focus so clicking away raises Deactivate and closes the menu
        }
        finally
        {
            _addMenuOpen = false;
        }
    }

    internal static Icon? LoadIcon()
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            string? name = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith(".ico", StringComparison.OrdinalIgnoreCase));
            if (name != null)
            {
                using var stream = asm.GetManifestResourceStream(name);
                if (stream != null) return new Icon(stream);
            }
        }
        catch { }
        return null;
    }

    // ---------------- rename card titles (right-click) ----------------

    private void RenameCardTitle(Control anchor, string key, string current, Action<string> apply)
    {
        string? result = RenamePrompt(anchor, current);
        if (result == null) return;
        Settings.Set(key, result);
        apply(result);
    }

    private void RenameDevice(Control anchor, string? realName, string prefix, string current, Action refresh)
    {
        if (string.IsNullOrEmpty(realName)) return;
        string key = prefix + "::" + realName;
        string? result = RenamePrompt(anchor, current);
        if (result == null) return;
        Settings.Set(key, result);
        refresh();
    }

    // A compact, on-theme inline editor anchored just below the title.
    // Enter commits, Esc cancels, clicking away commits if the text changed.
    private string? RenamePrompt(Control anchor, string current)
    {
        string? result = null;
        bool decided = false;

        int w = Math.Max(180, anchor.Width);
        var form = new Form
        {
            FormBorderStyle = FormBorderStyle.None,
            StartPosition = FormStartPosition.Manual,
            ShowInTaskbar = false,
            TopMost = true,
            BackColor = Theme.Surface,
            Size = new Size(w + 2, 36)
        };
        var border = new Panel { Dock = DockStyle.Fill, BackColor = Line, Padding = new Padding(1) };
        var box = new TextBox
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Input,
            ForeColor = Hi,
            BorderStyle = BorderStyle.None,
            Font = new Font("Segoe UI", 9f),
            Text = current
        };
        border.Controls.Add(box);
        form.Controls.Add(border);
        form.Location = anchor.PointToScreen(new Point(0, anchor.Height + 3));

        Action<bool> finish = commit =>
        {
            if (decided) return;
            decided = true;
            if (commit)
            {
                string t = box.Text.Trim();
                result = (!string.IsNullOrWhiteSpace(t) && t != current.Trim()) ? t : null;
            }
            form.Close();
        };

        box.KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; finish(true); }
            else if (e.KeyCode == Keys.Escape) finish(false);
        };

        form.Shown += (s, e) => { box.Focus(); box.SelectAll(); };
        form.ShowDialog(this);
        return result;
    }
}
