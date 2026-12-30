namespace DailyFinds;

/// <summary>Small helpers so every window builds its controls the same way.</summary>
internal static class Ui
{
    internal static FlowLayoutPanel Column(params Control[] controls)
    {
        var panel = new FlowLayoutPanel { AccessibleName = "", Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new(8) };
        Number(panel, controls);
        return panel;
    }

    internal static FlowLayoutPanel Row(params Control[] controls)
    {
        var panel = new FlowLayoutPanel { AccessibleName = "", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        Number(panel, controls);
        return panel;
    }

    internal static GroupBox Group(string title, params Control[] controls)
    {
        var inner = new FlowLayoutPanel { AccessibleName = "", FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        Number(inner, controls);
        return new GroupBox { Text = title, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Controls = { inner } };
    }

    /// <summary>Controls stacked from top to bottom. The one marked Fill takes the space left over.</summary>
    internal static TableLayoutPanel Stack(Control fill, params Control[] controls)
    {
        var grid = new TableLayoutPanel { AccessibleName = "", Dock = DockStyle.Fill, ColumnCount = 1, RowCount = controls.Length, Padding = new(6) };
        for (int row = 0; row < controls.Length; row++)
        {
            grid.RowStyles.Add(controls[row] == fill ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            controls[row].Dock = DockStyle.Fill;
            controls[row].TabIndex = row;
            grid.Controls.Add(controls[row], 0, row);
        }
        return grid;
    }

    internal static Label Label(string text) => new() { Text = text, AutoSize = true, UseMnemonic = text.Contains('&'), MaximumSize = new(620, 0), Margin = new(3, 6, 3, 3) };
    internal static CheckBox Check(string text, bool on = false) => new() { Text = text, Checked = on, AutoSize = true };
    internal static RadioButton Radio(string text, bool on = false) => new() { Text = text, Checked = on, AutoSize = true };
    internal static Button Button(string text, Action action)
    {
        var button = new Button { Text = text, AutoSize = true };
        button.Click += (_, _) => action();
        return button;
    }

    /// <summary>Puts a message in a status line and has a screen reader say it.</summary>
    internal static void Say(TextBox line, string text)
    {
        line.Text = text;
        if (line.Visible) line.AccessibilityObject.RaiseAutomationNotification(System.Windows.Forms.Automation.AutomationNotificationKind.ActionCompleted,
            System.Windows.Forms.Automation.AutomationNotificationProcessing.MostRecent, text);
    }

    private static void Number(Panel panel, Control[] controls)
    {
        for (int index = 0; index < controls.Length; index++) controls[index].TabIndex = index;
        panel.Controls.AddRange(controls);
    }
}

/// <summary>A window with OK and Cancel along the bottom.</summary>
internal class ChoiceDialog : AppearanceForm
{
    protected readonly Button Ok = new() { Text = Words.Of("OK"), AutoSize = true };
    protected readonly Button Cancel = new() { Text = Words.Of("Cancel"), AutoSize = true, DialogResult = DialogResult.Cancel };

    protected ChoiceDialog(string title, Size size)
    {
        Text = title;
        ClientSize = size;
        MinimumSize = new(420, 260);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = MaximizeBox = false;
        AcceptButton = Ok;
        CancelButton = Cancel;
        Ok.Click += (_, _) => { if (Accept()) DialogResult = DialogResult.OK; };
    }

    /// <returns>False to stay open.</returns>
    protected virtual bool Accept() => true;

    protected void Fill(Control body)
    {
        Controls.Add(Ui.Stack(body, body, Ui.Row(Ok, Cancel)));
    }
}
