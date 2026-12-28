namespace DailyFinds;

/// <summary>Small helpers for windows made in code from Apple's own controls, which VoiceOver knows.</summary>
internal static class Ui
{
    internal const float Gap = 8;

    /// <summary>The shared words mark keys for Windows with an ampersand.</summary>
    internal static string Plain(string text) => text.Replace("&", "");

    /// <summary>What VoiceOver calls it.</summary>
    internal static void Name(NSView view, string name) => ((INSAccessibility)view).AccessibilityLabel = name;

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
        text = new() { Editable = false, Selectable = true, RichText = false, Font = NSFont.SystemFontOfSize(14)!, VerticallyResizable = true, AutoresizingMask = NSViewResizingMask.WidthSizable, TextContainerInset = new(6, 6), AccessibilityLabel = name };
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

    /// <summary>Has VoiceOver say something, in whichever window is in front.</summary>
    internal static void Announce(string text)
    {
        if (NSApplication.SharedApplication.KeyWindow is not { } window || !NSApplication.SharedApplication.Active) return;
        using var words = NSDictionary.FromObjectsAndKeys([new NSString(text), NSNumber.FromInt32(90)], [NSAccessibilityNotificationUserInfoKeys.AnnouncementKey, NSAccessibilityNotificationUserInfoKeys.PriorityKey]);
        NSAccessibility.PostNotification(window, new NSString("AXAnnouncementRequested"), words);
    }

    // ---- Boxes ----

    internal static NSAlert Box(string title, string text, params string[] buttons)
    {
        var box = new NSAlert { MessageText = title, InformativeText = text.ReplaceLineEndings("\n") };
        foreach (string button in buttons) box.AddButton(button);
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
        return box.RunModal() == (nint)(long)NSAlertButtonReturn.First;
    }

    /// <summary>A longer text in a window of its own.</summary>
    internal static void Show(string title, string text)
    {
        var box = Box(title, "", "Close");
        var scroll = Reading(title, out var view);
        view.Value = text.ReplaceLineEndings("\n");
        scroll.TranslatesAutoresizingMaskIntoConstraints = true;
        scroll.SetFrameSize(new(560, 320));
        view.SetFrameSize(new(540, 320));
        box.AccessoryView = scroll;
        box.Layout();
        box.Window.InitialFirstResponder = view;
        box.RunModal();
    }
}

/// <summary>Text that can be read but not changed. Tab leaves it.</summary>
[Register("ReadingView")]
internal sealed class ReadingView : NSTextView
{
    [Export("insertTab:")]
    public void InsertTab(NSObject? sender) => Window?.SelectNextKeyView(this);
    [Export("insertBacktab:")]
    public void InsertBacktab(NSObject? sender) => Window?.SelectPreviousKeyView(this);
}
