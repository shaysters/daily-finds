// A small trial window, to learn what Orca says about each kind of control.
using System;
using System.Runtime.InteropServices;
using Gtk;

Application.Init();
var window = new Window("Trial window");
window.SetDefaultSize(700, 500);
var column = new Box(Orientation.Vertical, 8);
var bar = new MenuBar();
var pick = new MenuItem("_Pick") { Submenu = new Menu() };
((Menu)pick.Submenu).Append(new MenuItem("_Open"));
bar.Append(pick);
column.PackStart(bar, false, false, 0);

var tabs = new Notebook();
var page = new Box(Orientation.Vertical, 8);
var store = new ListStore(typeof(string));
foreach (string text in new[] { "Song: Blue Song by Anna, 1991, dream pop", "Artist: Bill, dream pop", "Album: Long Album by Carla, 1991" }) store.AppendValues(text);
var list = new TreeView(store) { HeadersVisible = false, EnableSearch = false };
list.AppendColumn("Pick", new CellRendererText(), "text", 0);
list.Accessible.Name = "Today";
page.PackStart(new ScrolledWindow { Child = list }, true, true, 0);
var details = new TextView { Editable = false, WrapMode = WrapMode.Word, AcceptsTab = false };
details.Buffer.Text = "About dream pop: a style of music.\nAbout Anna: Singer from Oslo.";
details.Accessible.Name = "Details";
page.PackStart(new ScrolledWindow { Child = details }, true, true, 0);
var button = new Button("Play Preview");
page.PackStart(button, false, false, 0);
tabs.AppendPage(page, new Label("Today"));

var second = new Box(Orientation.Vertical, 8);
var ticks = new ListStore(typeof(bool), typeof(string));
foreach (string text in new[] { "afrobeat", "agbadza", "apala" }) ticks.AppendValues(true, text);
var tickList = new TreeView(ticks) { HeadersVisible = false, EnableSearch = false };
var toggle = new CellRendererToggle { Activatable = true };
toggle.Toggled += (_, e) => { ticks.GetIterFromString(out var at, e.Path); ticks.SetValue(at, 0, !(bool)ticks.GetValue(at, 0)); };
tickList.AppendColumn("Ticked", toggle, "active", 0);
tickList.AppendColumn("Genre", new CellRendererText(), "text", 1);
tickList.Accessible.Name = "Genres";
second.PackStart(new ScrolledWindow { Child = tickList }, true, true, 0);
var boxes = new ListBox();
foreach (string text in new[] { "afro fusion", "assiko", "azonto" }) { var row = new ListBoxRow { Child = new CheckButton(text) { Active = true } }; boxes.Add(row); }
boxes.Accessible.Name = "Genres as boxes";
second.PackStart(boxes, false, false, 0);
var choice = new ComboBoxText();
choice.AppendText("Balanced"); choice.AppendText("Hidden"); choice.Active = 0;
var label = new Label("How _well known:") { UseUnderline = true, MnemonicWidget = choice };
second.PackStart(label, false, false, 0);
second.PackStart(choice, false, false, 0);
tabs.AppendPage(second, new Label("Genres"));
column.PackStart(tabs, true, true, 0);
var status = new Label("");
column.PackStart(status, false, false, 0);
button.Clicked += (_, _) => { status.Text = "Saved to Finds."; Native.Announce(window.Accessible.Handle, "Saved to Finds."); };
window.Add(column);
window.DeleteEvent += (_, _) => Application.Quit();
window.ShowAll();
list.GrabFocus();
Application.Run();

static class Native
{
    [DllImport("libgobject-2.0.so.0")] private static extern void g_signal_emit_by_name(IntPtr thing, string signal, string text);
    [DllImport("libgobject-2.0.so.0")] private static extern void g_signal_emit_by_name(IntPtr thing, string signal, string text, int politeness);
    internal static void Announce(IntPtr thing, string text) { g_signal_emit_by_name(thing, "notification", text, 2); }
}
