namespace DailyFinds;

/// <summary>Menu items that run a command, and menus that are filled when they open.</summary>
internal static class Menus
{
    /// <summary>True while a box or the settings are open. The commands of the main window then wait.</summary>
    private static bool Busy => NSApplication.SharedApplication.ModalWindow != null;

    internal static NSMenuItem Item(string text, Action run, string key = "", bool shift = false, Func<bool>? can = null) =>
        // A capital letter is how the Mac is told that Shift belongs to it.
        new(text, shift ? key.ToUpperInvariant() : key, (_, _) => run(), _ => !Busy && can?.Invoke() != false)
        {
            KeyEquivalentModifierMask = key == "" ? 0 : NSEventModifierMask.CommandKeyMask
        };

    /// <summary>One of the Mac's own commands, such as Copy, for whatever has the focus.</summary>
    internal static NSMenuItem Own(string text, string selector, string key = "", NSEventModifierMask keys = NSEventModifierMask.CommandKeyMask) =>
        new(text, new Selector(selector), key) { KeyEquivalentModifierMask = keys };

    internal static NSMenuItem Sub(string title, params NSMenuItem[] items) => new(title) { Submenu = Menu(title, items) };

    internal static NSMenu Menu(string title, params NSMenuItem[] items)
    {
        var menu = new NSMenu(title);
        foreach (var item in items) menu.AddItem(item);
        return menu;
    }

    internal sealed class Filler(Action<NSMenu> fill) : NSMenuDelegate
    {
        public override void NeedsUpdate(NSMenu menu) => fill(menu);
        public override void MenuWillHighlightItem(NSMenu menu, NSMenuItem item) { }
    }
}
