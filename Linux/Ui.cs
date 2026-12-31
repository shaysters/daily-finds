namespace DailyFinds;

/// <summary>Small helpers for windows made in code from GTK's own controls, which Orca knows.</summary>
internal static class Ui
{
    internal const int Gap = 8;
    private static readonly List<Window> Open = [];

    /// <summary>The window that new boxes belong to.</summary>
    internal static Window? Front => Open.Count > 0 ? Open[^1] : null;
    /// <summary>The box that has to be answered first, if there is one.</summary>
    internal static Dialog? Box => Front as Dialog;
    internal static void Opened(Window window) => Open.Add(window);
    internal static void Gone(Window window) { Open.Remove(window); boxClosed = System.Environment.TickCount64; }

    /// <summary>The shared words mark keys for Windows with an ampersand. GTK uses an underscore.</summary>
    /// <remarks>Two ampersands stand for a real one.</remarks>
    internal static string Keyed(string text) => text.Replace("_", "__").Replace("&&", "\0").Replace("&", "_").Replace("\0", "&");

    /// <summary>The same words without the mark, for places that have no keys.</summary>
    internal static string Unkeyed(string text) => text.Replace("&&", "\0").Replace("&", "").Replace("\0", "&");

    /// <summary>What Orca calls it.</summary>
    internal static T Named<T>(T widget, string name) where T : Widget { widget.Accessible.Name = name; return widget; }

    internal static Box Column(params Widget[] parts)
    {
        var column = new Box(Orientation.Vertical, Gap);
        foreach (var part in parts) column.PackStart(part, false, false, 0);
        return column;
    }

    internal static Box Row(params Widget[] parts)
    {
        var row = new Box(Orientation.Horizontal, Gap);
        foreach (var part in parts) row.PackStart(part, false, false, 0);
        return row;
    }

    /// <summary>Gives one part of a column the height that is left.</summary>
    internal static void Grow(Box column, Widget part) => column.SetChildPacking(part, true, true, 0, PackType.Start);

    internal static Label Label(string text) => new(text) { Xalign = 0, UseUnderline = false };

    /// <summary>Text that wraps. It can be reached with Tab, so that nobody misses it.</summary>
    internal static Label Note(string text) => new(text) { Xalign = 0, UseUnderline = false, Wrap = true, MaxWidthChars = 70, Selectable = true };

    internal static Label Heading(string text)
    {
        var heading = Label(text);
        var look = new Pango.AttrList();
        look.Insert(new Pango.AttrWeight(Pango.Weight.Bold));
        heading.Attributes = look;
        return heading;
    }

    internal static Button Button(string text, Action run)
    {
        var button = new Button(Keyed(text));
        button.Clicked += (_, _) => run();
        return button;
    }

    internal static CheckButton Check(string text, bool on, Action<bool>? changed = null)
    {
        var box = new CheckButton(Keyed(text)) { Active = on };
        box.Toggled += (_, _) => changed?.Invoke(box.Active);
        return box;
    }

    /// <summary>A list to choose one thing from, with its label.</summary>
    internal static Box Choice<T>(string label, IReadOnlyList<(T Value, string Text)> options, T now, Action<T> changed, out ComboBoxText list)
    {
        var choice = list = new ComboBoxText();
        foreach (var (_, text) in options) choice.AppendText(Unkeyed(text));
        choice.Active = options.Select((row, at) => (row, at)).FirstOrDefault(row => EqualityComparer<T>.Default.Equals(row.row.Value, now)).at;
        choice.Changed += (_, _) => { if (choice.Active >= 0) changed(options[choice.Active].Value); };
        // The label names the list for Orca.
        return Row(new Label(Keyed(label) + ":") { UseUnderline = true, MnemonicWidget = choice }, choice);
    }

    internal static ScrolledWindow Scroll(Widget view, int height = 120) => new() { Child = view, ShadowType = ShadowType.In, HscrollbarPolicy = PolicyType.Automatic, VscrollbarPolicy = PolicyType.Automatic, MinContentHeight = height };

    /// <summary>Text to read with the arrow keys. Tab leaves it.</summary>
    internal static ScrolledWindow Reading(string name, out TextView text, int height = 120)
    {
        text = Named(new TextView { Editable = false, CursorVisible = true, WrapMode = WrapMode.WordChar, AcceptsTab = false, LeftMargin = 6, RightMargin = 6, TopMargin = 6, BottomMargin = 6 }, name);
        var scroll = Scroll(text, height);
        scroll.HscrollbarPolicy = PolicyType.Never;
        return scroll;
    }

    internal static bool Plain(Gdk.EventKey key) => (key.State & (Gdk.ModifierType.ControlMask | Gdk.ModifierType.Mod1Mask | Gdk.ModifierType.SuperMask)) == 0;
    internal static bool Enter(Gdk.EventKey key) => key.Key is Gdk.Key.Return or Gdk.Key.KP_Enter or Gdk.Key.ISO_Enter;

    // ---- Speech ----

    private static string held = "";
    private static long boxClosed = long.MinValue / 2;

    /// <summary>Has Orca say something. Just after a box closes, Orca reads the window behind it, and would talk over what comes at once.</summary>
    internal static void Announce(string text)
    {
        if (held != "") { held += " " + text; return; }
        if (System.Environment.TickCount64 - boxClosed > 500) { Post(text); return; }
        held = text;
        GLib.Timeout.Add(700, () => { string all = held; held = ""; Post(all); return false; });
    }

    internal static string? Missed { get; set; }

    /// <summary>What could not be said because another program was in front. Orca reads the window first, so what follows waits a little.</summary>
    internal static string? TakeMissed()
    {
        string? text = Missed;
        Missed = null;
        if (text != null) boxClosed = System.Environment.TickCount64;
        return text;
    }

    private static void Post(string text)
    {
        if (Front is not { IsActive: true } window) { Missed = text; return; }
        Native.Announce(window.Accessible, text);
    }

    // ---- Boxes ----

    /// <summary>Closes a window for good. Never use Destroy for a window: GtkSharp then gives back a reference that is not its own, and the app crashes later.</summary>
    internal static void Finish(Window window)
    {
        window.Hide();
        // Later, because a key or a button of this window may still be at work.
        GLib.Idle.Add(() => { window.Dispose(); return false; });
    }

    /// <summary>Asks something. Escape is the same as the last button.</summary>
    /// <returns>True when the first button was chosen.</returns>
    internal static bool Ask(string title, string text, string yes, string? no = null, Widget? inside = null, Widget? first = null, bool safe = false)
    {
        // Run closes it.
        var box = new MessageDialog(Front, DialogFlags.Modal, MessageType.Other, ButtonsType.None, false, "{0}", title) { Title = title };
        if (text != "") box.SecondaryText = text.ReplaceLineEndings("\n");
        box.SecondaryUseMarkup = false;
        if (inside != null) ((Box)box.ContentArea).PackStart(inside, false, false, 0);
        return Run(box, yes, no, first, safe: safe);
    }

    /// <summary>Asks something with two answers and Cancel.</summary>
    /// <returns>True for the first answer, false for the second, null for Cancel and Escape.</returns>
    internal static bool? Ask3(string title, string text, string first, string second, string no, Widget inside)
    {
        var box = new MessageDialog(Front, DialogFlags.Modal, MessageType.Other, ButtonsType.None, false, "{0}", title) { Title = title, SecondaryText = text, SecondaryUseMarkup = false };
        ((Box)box.ContentArea).PackStart(inside, false, false, 0);
        bool other = false;
        box.Response += (_, args) => other = args.ResponseId == ResponseType.No;
        bool yes = Run(box, first, no, null, null, second);
        return yes ? true : other ? false : null;
    }

    /// <summary>A longer text in a window of its own.</summary>
    internal static void Show(string title, string text) => Long(title, text, "Close");

    /// <summary>Asks something with a longer text to read first.</summary>
    internal static bool Long(string title, string text, string yes, string? no = null)
    {
        var box = new Dialog { Title = title, TransientFor = Front, Modal = true };
        box.SetDefaultSize(600, 420);
        var scroll = Reading(title, out var view, 320);
        view.Buffer.Text = text.ReplaceLineEndings("\n");
        view.Buffer.PlaceCursor(view.Buffer.StartIter);
        view.KeyPressEvent += Done;
        ((Box)box.ContentArea).PackStart(scroll, true, true, 0);
        return Run(box, yes, no, view);

        [GLib.ConnectBefore]
        void Done(object sender, KeyPressEventArgs args) { if (Enter(args.Event) && Plain(args.Event)) { box.Respond(ResponseType.Accept); args.RetVal = true; } }
    }

    internal static bool Run(FileChooserDialog box, string yes, string? no, Widget? first, out string path)
    {
        string chosen = "";
        bool done = Run(box, yes, no, first, () => chosen = box.Filename ?? "");
        path = chosen;
        return done && path != "";
    }

    internal static bool Run(Dialog box, string yes, string? no, Widget? first, Action? before = null, string? other = null, bool safe = false)
    {
        var back = no != null ? box.AddButton(Keyed(no), ResponseType.Cancel) : null;
        if (other != null) box.AddButton(Keyed(other), ResponseType.No);
        var main = box.AddButton(Keyed(yes), ResponseType.Accept);
        // For what cannot be undone, Enter alone goes back.
        safe &= back != null;
        box.DefaultResponse = safe ? ResponseType.Cancel : ResponseType.Accept;
        box.ContentArea.BorderWidth = 12;
        box.ContentArea.ShowAll();
        if (box is not FileChooserDialog) (first ?? (safe ? back! : main)).GrabFocus();
        Opened(box);
        try { bool done = box.Run() == (int)ResponseType.Accept; if (done) before?.Invoke(); return done; }
        finally { Gone(box); Finish(box); }
    }
}
