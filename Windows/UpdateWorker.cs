namespace DailyFinds;

/// <summary>Runs from the unpacked new version while the app is closed: replaces the files and opens the app again.</summary>
internal static class UpdateWorker
{
    private static string Rescue => Words.Of("Download Daily Finds again, extract it to a new folder, and copy the User folder from the old one into it. Your finds are safe in there:");

    /// <returns>False when the app was started normally.</returns>
    internal static bool Run(string[] args)
    {
        UpdateJob? job;
        try { job = UpdateJob.Read(args, AppContext.BaseDirectory); }
        catch (Exception error) when (error is InvalidDataException or IOException or FormatException or ArgumentException or UnauthorizedAccessException) { Tell(error.Message); return true; }
        if (job == null) return false;
        // This runs from the folder of the new version, and the choice is in the old one.
        if (Languages.Chosen(Path.Combine(job.Target, "User"), Languages.All(Path.Combine(job.Target, Languages.Folder))) is { } language) Words.Use(language);
        string? problem = null;
        if (job.Reopen == Reopen.Normal)
        {
            using var window = new WorkingWindow(Words.Of("Installing version {version}. Daily Finds opens again when it is done.", job.Version));
            window.Shown += async (_, _) =>
            {
                problem = await Task.Run(() => job.Apply(AppUpdate.PublicKey()));
                window.Finish();
            };
            Application.Run(window);
        }
        else problem = job.Apply(AppUpdate.PublicKey());

        if (!job.CanReopen)
        {
            Tell(Words.Of("The update was cut off, and Daily Finds may not open.") + $" {problem}\r\n\r\n" + Rescue + "\r\n" + job.Target);
            return true;
        }
        if (job.Reopen == Reopen.No) return true;
        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(job.Target, "DailyFinds.exe")) { WorkingDirectory = job.Target, UseShellExecute = false };
        if (job.Reopen == Reopen.Hidden) start.ArgumentList.Add("--tray");
        try { System.Diagnostics.Process.Start(start)?.Dispose(); }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException) { Tell(Words.Of("Open Daily Finds again from its usual folder.")); }
        return true;
    }

    /// <summary>Looks at what an earlier update left. The app must not open while its files are being replaced.</summary>
    internal static bool MayOpen(AppUpdate updates, Reopen reopen)
    {
        switch (updates.Look(reopen))
        {
            case Interrupted.No: return true;
            case Interrupted.StillInstalling: Tell(Words.Of("Daily Finds is being updated. Open it again in a minute.")); return false;
            case Interrupted.Continued: return false;
            default:
                Tell(Words.Of("An update was cut off, so Daily Finds may not work properly.") + " " + Rescue + "\r\n" + AppContext.BaseDirectory);
                return true;
        }
    }

    private static void Tell(string text) => MessageBox.Show(text, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);

    private sealed class WorkingWindow : AppearanceForm
    {
        private bool done;

        internal WorkingWindow(string text)
        {
            Text = Words.Of("Updating Daily Finds");
            ClientSize = new(460, 110);
            StartPosition = FormStartPosition.CenterScreen;
            ControlBox = false;
            var line = new TextBox { Text = text, ReadOnly = true, Multiline = true, BorderStyle = BorderStyle.None, AccessibleName = Words.Of("Status"), Height = 50 };
            Controls.Add(Ui.Stack(line, line, new ProgressBar { Style = ProgressBarStyle.Marquee, AccessibleName = Words.Of("Installing"), Height = 20 }));
            line.Select(0, 0);
        }

        internal void Finish() { done = true; Close(); }
        protected override void OnFormClosing(FormClosingEventArgs e) { e.Cancel = !done && e.CloseReason == CloseReason.UserClosing; base.OnFormClosing(e); }
    }
}
