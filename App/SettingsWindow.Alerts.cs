using System.Windows.Forms;

namespace HwMonitor;

// The Alerts page. Built entirely from AlertMetric.All: one card per hardware card, one row per
// alert, every row reading "If [metric] is [limit] or higher for [time]".
internal sealed partial class SettingsWindow
{
    private sealed record AlertRow(AlertMetric Metric, WindowInput Limit, OptionLabel Comparison, WindowInput Seconds, ToggleSwitch Switch);

    private readonly List<AlertRow> _alertRows = new();

    private OptionCard[] BuildAlerts()
    {
        var about = new OptionCard { Title = "Notifications" };
        about.AddRow(MakeHint("Get a Windows notification when a reading stays past a limit you set."),
            new SegButton("Send Test", _owner.SendTestNotification) { Surface = Theme.Card });

        // The words between the boxes, all of them, so every row lines up on the widest.
        var variants = AlertMetric.All.Select(ComparisonText).Distinct().ToArray();
        return AlertMetric.All.GroupBy(m => m.Card).Select(group =>
        {
            var card = new OptionCard { Title = group.Key };
            foreach (var metric in group)
            {
                if (card.Rows.Count > 0) card.AddDividerRow();
                AddAlertRow(card, metric, variants);
            }
            return card;
        }).Prepend(about).ToArray();
    }

    private void AddAlertRow(OptionCard card, AlertMetric metric, string[] variants)
    {
        var limit = new WindowInput { Surface = Theme.Card, Label = $"{metric.FullName} limit" };
        var comparison = new OptionLabel("") { InlineVariants = variants };
        var seconds = new WindowInput { Surface = Theme.Card, Min = AlertMetric.MinSec, Max = AlertMetric.MaxSec, Label = $"{metric.FullName} time in seconds" };
        var sec = new OptionLabel("sec") { InlineVariants = new[] { "sec" } };
        var toggle = new ToggleSwitch($"{metric.FullName} alert", () => Change(metric, r => r with { on = !r.on }));
        toggle.Surface = Theme.Card;
        limit.Committed += shown => Change(metric, r =>
            shown == metric.Unit.Shown(r.limit) ? r : r with { limit = metric.Unit.FromShown(shown) }); // retyping what's shown isn't a change
        seconds.Committed += value => Change(metric, r => r with { seconds = value });
        card.AddRow(MakeHint($"If {metric.Name} is"), limit, comparison, seconds, sec, toggle);
        _alertRows.Add(new(metric, limit, comparison, seconds, toggle));
    }

    private static string ComparisonText(AlertMetric metric) => $"{metric.Unit.Suffix()} {metric.Comparison} for";

    private void Change(AlertMetric metric, Func<AlertRule, AlertRule> edit)
    {
        Settings.SetAlert(metric, edit(Settings.GetAlert(metric)));
        SyncAlerts();
    }

    /// <summary>Shows the saved rules, in the current temperature unit.</summary>
    internal void SyncAlerts()
    {
        if (IsDisposed) return;
        foreach (var row in _alertRows)
        {
            var rule = Settings.GetAlert(row.Metric);
            var unit = row.Metric.Unit;
            (row.Limit.Min, row.Limit.Max) = (unit.Shown(unit.Min), unit.Shown(unit.Max));
            row.Limit.Value = unit.Shown(rule.limit);
            row.Comparison.Text = ComparisonText(row.Metric);
            row.Seconds.Value = rule.seconds;
            row.Switch.SetOn(rule.on);
        }
    }
}
