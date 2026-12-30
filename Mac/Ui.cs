namespace DailyFinds;

/// <summary>Small helpers for windows made in code from Apple's own controls, which VoiceOver knows.</summary>
internal static class Ui
{
    internal const float Gap = 8;

    /// <summary>The shared words mark keys for Windows with an ampersand.</summary>
    internal static string Plain(string text) => text.Replace("&", "");

    /// <summary>What VoiceOver calls it.</summary>
    internal static void Name(NSView view, string name)
    {
        ((INSAccessibility)view).AccessibilityLabel = name;
        // For text fields and buttons, VoiceOver is told by the cell inside.
#pragma warning disable CA1422 // Apple advises against cells, but they still answer for these controls.
        if (view is NSControl { Cell: { } cell }) ((INSAccessibility)cell).AccessibilityLabel = name;
#pragma warning restore CA1422
    }

    internal static NSStackView Column(params NSView[] parts)
    {
        var column = new NSStackView { Orientation = NSUserInterfaceLayoutOrientation.Vertical, Alignment = NSLayoutAttribute.Leading, Spacing = Gap, TranslatesAutoresizingMaskIntoConstraints = false };
        foreach (var part in parts) column.AddArrangedSubview(part);
        return column;
    }

    internal static NSStackView Row(params NSView[] parts)
    {
        var row = new NSStackView { Orientation = NSUserInterfaceLayoutOrientation.Horizontal, Alignment = NSLayoutAttribute.CenterY, Spacing = Gap, TranslatesAutoresizingMaskIntoConstraints = false };
        foreach (var part in parts) row.AddArrangedSubview(part);
        return row;
    }

    internal static NSTextField Label(string text) => NSTextField.CreateLabel(text);

    /// <summary>Text that wraps, at a width that suits the settings and the dialogs.</summary>
    internal static NSTextField Note(string text, float width = 520)
    {
        var note = NSTextField.CreateWrappingLabel(text);
        note.PreferredMaxLayoutWidth = width;
        note.Selectable = false;
        return note;
    }

    internal static NSTextField Heading(string text)
    {
        var heading = Label(text);
        heading.Font = NSFont.BoldSystemFontOfSize(NSFont.SystemFontSize)!;
        return heading;
    }

    internal static NSButton Button(string text, Action run) => NSButton.CreateButton(text, run);

    internal static NSButton Check(string text, bool on, Action<bool>? changed = null)
    {
        NSButton? box = null;
        box = NSButton.CreateCheckbox(Plain(text), () => changed?.Invoke(box!.State == NSCellStateValue.On));
        box.State = on ? NSCellStateValue.On : NSCellStateValue.Off;
        return box;
    }

    /// <summary>A pop-up menu with its label, which VoiceOver says with it.</summary>
    internal static NSStackView Choice<T>(string label, IReadOnlyList<(T Value, string Text)> options, T now, Action<T> changed, out NSPopUpButton button)
    {
        var popup = button = new NSPopUpButton { PullsDown = false };
        foreach (var (_, text) in options) popup.Menu!.AddItem(new NSMenuItem(Plain(text)));
        popup.SelectItem(options.Select((row, at) => (row, at)).FirstOrDefault(row => EqualityComparer<T>.Default.Equals(row.row.Value, now)).at);
        popup.Activated += (_, _) => changed(options[(int)popup.IndexOfSelectedItem].Value);
        Name(popup, label);
        return Row(Label(label + ":"), popup);
    }

    internal static NSScrollView Scroll(NSView view)
    {
        var scroll = new NSScrollView { HasVerticalScroller = true, BorderType = NSBorderType.BezelBorder, DocumentView = view, TranslatesAutoresizingMaskIntoConstraints = false };
        return scroll;
    }

    /// <summary>Text to read with the arrow keys.</summary>
    internal static NSScrollView Reading(string name, out ReadingView text)
    {
        text = new() { Editable = false, Selectable = true, RichText = false, Font = NSFont.SystemFontOfSize(14)!, VerticallyResizable = true, AutoresizingMask = NSViewResizingMask.WidthSizable, MinSize = new(0, 0), MaxSize = new(float.MaxValue, float.MaxValue), TextContainerInset = new(6, 6), AccessibilityLabel = name };
        text.TextContainer!.WidthTracksTextView = true;
        return Scroll(text);
    }

    internal static void Fill(NSView into, NSView view, float margin = 16)
    {
        view.TranslatesAutoresizingMaskIntoConstraints = false;
        into.AddSubview(view);
        NSLayoutConstraint.ActivateConstraints([
            view.TopAnchor.ConstraintEqualTo(into.TopAnchor, margin), view.LeadingAnchor.ConstraintEqualTo(into.LeadingAnchor, margin),
            into.TrailingAnchor.ConstraintEqualTo(view.TrailingAnchor, margin), into.BottomAnchor.ConstraintEqualTo(view.BottomAnchor, margin)]);
    }

    internal static void Wide(NSStackView column, params NSView[] parts)
    {
        foreach (var part in parts) part.WidthAnchor.ConstraintEqualTo(column.WidthAnchor).Active = true;
    }

    private static string held = "";
    private static long boxClosed = long.MinValue / 2;

    /// <summary>A box just closed. VoiceOver then reads the window behind it, and would talk over what comes at once.</summary>
    internal static void Closed() => boxClosed = System.Environment.TickCount64;

    /// <summary>Has VoiceOver say something.</summary>
    internal static void Announce(string text)
    {
        if (held != "") { held += " " + text; return; }
        if (System.Environment.TickCount64 - boxClosed > 500) { Post(text); return; }
        held = text;
        NSTimer.CreateScheduledTimer(0.7, _ => { string all = held; held = ""; Post(all); });
    }

    internal static string? Missed { get; set; }

    /// <summary>What could not be said because another app was in front. VoiceOver reads the window first, so what follows waits a little.</summary>
    internal static string? TakeMissed()
    {
        string? text = Missed;
        Missed = null;
        if (text != null) Closed();
        return text;
    }

    private static void Post(string text)
    {
        var application = NSApplication.SharedApplication;
        if (!application.Active) { Missed = text; return; }
        using var words = NSDictionary.FromObjectsAndKeys([new NSString(text), NSNumber.FromInt32(90)], [NSAccessibilityNotificationUserInfoKeys.AnnouncementKey, NSAccessibilityNotificationUserInfoKeys.PriorityKey]);
        NSAccessibility.PostNotification(application.ModalWindow ?? application.MainWindow ?? (NSObject)application, new NSString("AXAnnouncementRequested"), words);
    }

    /// <summary>Tab goes through every control in the order they stand in.</summary>
    internal static void TabOrder(NSWindow window) { window.AutorecalculatesKeyViewLoop = true; window.RecalculateKeyViewLoop(); }

    /// <summary>Brings the app to the front.</summary>
    internal static void Activate()
    {
        if (OperatingSystem.IsMacOSVersionAtLeast(14)) NSApplication.SharedApplication.Activate();
        else NSApplication.SharedApplication.ActivateIgnoringOtherApps(true);
    }

    // ---- Boxes ----

    internal static NSAlert Box(string title, string text, params string[] buttons)
    {
        var box = new NSAlert { MessageText = title, InformativeText = text.ReplaceLineEndings("\n") };
        foreach (string button in buttons) box.AddButton(button);
        // Logging out must not wait for an answer.
        box.Window.PreventsApplicationTerminationWhenModal = false;
        return box;
    }

    /// <returns>True when the first button was chosen.</returns>
    internal static bool Ask(NSAlert box, NSView? inside = null, NSView? first = null)
    {
        if (inside != null)
        {
            inside.TranslatesAutoresizingMaskIntoConstraints = true;
            inside.SetFrameSize(inside.FittingSize);
            box.AccessoryView = inside;
            box.Layout();
            if (first != null) box.Window.InitialFirstResponder = first;
        }
        bool yes = box.RunModal() == (nint)(long)NSAlertButtonReturn.First;
        Closed();
        return yes;
    }

    /// <summary>A longer text in a window of its own.</summary>
    internal static void Show(string title, string text) => Long(Box(title, "", "Close"), title, text);

    /// <summary>Asks something with a longer text to read first.</summary>
    /// <returns>True when the first button was chosen.</returns>
    internal static bool Long(NSAlert box, string title, string text)
    {
        var scroll = Reading(title, out var view);
        view.Value = text.ReplaceLineEndings("\n");
        scroll.TranslatesAutoresizingMaskIntoConstraints = true;
        scroll.SetFrameSize(new(560, 320));
        view.SetFrameSize(new(540, 320));
        box.AccessoryView = scroll;
        box.Layout();
        box.Window.InitialFirstResponder = view;
        var first = box.Buttons[0];
        if (box.Buttons.Length == 1) first.KeyEquivalent = "\u001b";
        view.Done = () => first.PerformClick(first);
        return Ask(box);
    }
}

/// <summary>Text that can be read but not changed. Tab leaves it.</summary>
[Register("ReadingView")]
internal sealed class ReadingView : NSTextView
{
    /// <summary>What Return does here, if anything.</summary>
    internal Action? Done;

    public override void KeyDown(NSEvent theEvent)
    {
        if (Done != null && theEvent.KeyCode is 36 or 76) Done?.Invoke();
        else base.KeyDown(theEvent);
    }

    [Export("insertTab:")]
    public void InsertTab(NSObject? sender) => Window?.SelectNextKeyView(this);
    [Export("insertBacktab:")]
    public void InsertBacktab(NSObject? sender) => Window?.SelectPreviousKeyView(this);
}
