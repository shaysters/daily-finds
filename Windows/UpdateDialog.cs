using System.Text.RegularExpressions;
using System.Windows.Forms.Automation;
using Onj.SignedUpdater;

namespace DailyFinds;

/// <summary>Tells what is new in a version, and downloads it when asked to.</summary>
internal sealed class UpdateDialog : ChoiceDialog
{
    private readonly UpdateOffer offer;
    private readonly IUpdates updates;
    private readonly ProgressBar bar = new() { AccessibleName = "Download", Visible = false, Height = 20 };
    private CancellationTokenSource? stop;

    internal TextBox Notes { get; } = new() { AccessibleName = "What is new", Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
    internal TextBox Progress { get; } = new() { AccessibleName = "Status", ReadOnly = true, BorderStyle = BorderStyle.FixedSingle };
    internal Button Install => Ok;
    internal Button Later => Cancel;
    internal StagedUpdate? Staged { get; private set; }

    internal UpdateDialog(UpdateOffer offer, IUpdates updates) : base($"Version {offer.Version.ToString(3)} is available", new(560, 420))
    {
        (this.offer, this.updates) = (offer, updates);
        Notes.Text = Plain(offer.Notes);
        Progress.Text = $"{AppInfo.Name} closes, updates and opens again. Your finds and settings are not touched.";
        Ok.Text = "&Install and restart";
        Cancel.Text = "Later";
        Controls.Add(Ui.Stack(Notes, Notes, Progress, bar, Ui.Row(Ok, Cancel)));
        Shown += (_, _) => { Notes.Select(0, 0); Notes.Focus(); };
        FormClosed += (_, _) => stop?.Cancel();
    }

    /// <summary>Release notes without the signs that only mark headings and bold text.</summary>
    private static string Plain(string notes) => notes.Trim() == "" ? "There are no notes for this version." :
        Regex.Replace(notes.Trim(), @"^#+\s*|\*\*|`", "", RegexOptions.Multiline).ReplaceLineEndings("\r\n");

    protected override bool Accept() { _ = Download(); return false; }

    internal async Task Download()
    {
        if (stop != null) return;
        var mine = stop = new();
        Say("Downloading.");
        Cancel.Text = "Stop download";
        Cancel.Focus();
        Ok.Enabled = false;
        bar.Visible = true;
        try
        {
            Staged = await updates.Download(offer, Show, mine.Token);
            if (!IsDisposed && !mine.IsCancellationRequested) DialogResult = DialogResult.OK;
        }
        catch (Exception error)
        {
            if (IsDisposed || mine.IsCancellationRequested) return;
            bar.Visible = false;
            Ok.Enabled = true;
            Cancel.Text = "Later";
            Ok.Focus();
            Say(AppUpdate.Explain(error));
        }
        finally { stop = null; }

        void Show(int percent)
        {
            if (InvokeRequired) { try { BeginInvoke(() => Show(percent)); } catch (InvalidOperationException) { } return; }
            if (stop != mine) return;
            Progress.Text = $"Downloading, {percent} percent.";
            bar.Value = Math.Clamp(percent, 0, 100);
        }
    }

    private void Say(string text)
    {
        Progress.Text = text;
        if (Visible) Progress.AccessibilityObject.RaiseAutomationNotification(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.MostRecent, text);
    }
}
