namespace DailyFinds;

/// <summary>Pages that go round: after the last one comes the first again, with the arrow keys as well as with Ctrl+Tab.</summary>
internal sealed class PageTabs : TabControl
{
    protected override bool ProcessCmdKey(ref Message message, Keys key) => Focused && GoRound(key) || base.ProcessCmdKey(ref message, key);

    /// <summary>Only the step over the end. Windows itself does every other one.</summary>
    internal bool GoRound(Keys key)
    {
        int? to = key == Keys.Right && SelectedIndex == TabCount - 1 ? 0 : key == Keys.Left && SelectedIndex == 0 ? TabCount - 1 : null;
        if (to is { } page) SelectedIndex = page;
        return to != null;
    }
}
