using System.Text.RegularExpressions;

namespace DailyFinds;

public class SyncCodeWindowTests
{
    private static readonly Uri There = new("https://codes.example/");

    private static void Wait(Task task)
    {
        var limit = DateTime.UtcNow.AddSeconds(25);
        while (!task.IsCompleted && DateTime.UtcNow < limit) { Application.DoEvents(); Thread.Sleep(10); }
        Assert.True(task.IsCompleted, "This took too long.");
        task.GetAwaiter().GetResult();
    }

    [Fact]
    public void ACodeIsMadeTypedChangedAndDisconnected() => Sta.Run(() =>
    {
        var shelf = new PretendShelf();
        using var a = new SyncWindowTests.Device("A", SyncWindowTests.Port(), codes: There, web: shelf.Door());
        using var b = new SyncWindowTests.Device("B", SyncWindowTests.Port(), codes: There, web: shelf.Door());
        a.Saved.Library.SaveFinds([new(TempLibrary.Pick(), new(2026, 12, 30), "")]);
        List<string> shown = [], asked = [];
        string copied = "";
        using var window = new SyncDialog(a.Syncing, _ => { }, TimeProvider.System);
        var page = new SyncPage(a.Syncing, TimeProvider.System);
        window.ShowCode = () =>
        {
            using var box = new ShowCodeDialog(page, text => copied = text);
            _ = box.Handle;
            shown.Add(box.Code.Text);
            // A button of a window that is not open cannot be pressed in the usual way.
            typeof(Button).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(box.Copy, [EventArgs.Empty]);
            Assert.Equal("The code is copied.", box.Status.Text);
        };
        window.Ask = window.AskCarefully = text => { asked.Add(text); return true; };
        _ = window.Handle;
        Assert.Equal(("&Make a code...", false, false), (window.CodeButton.Text, window.NewCode.Enabled, window.StopCode.Enabled));
        Wait(window.MakeOrShowCode());
        Assert.Equal(("Show m&y code...", true, true), (window.CodeButton.Text, window.NewCode.Enabled, window.StopCode.Enabled));
        Assert.Matches(@"^\d{5}( \d{5}){5}$", copied);

        using var types = new TypeCodeDialog(b.Syncing);
        _ = types.Handle;
        types.Code.Text = "12 34";
        Wait(types.Try());
        Assert.Contains("30 digits", types.Status.Text);
        types.Code.Text = shown[0];
        Wait(types.Try());
        Assert.Single(b.Saved.Library.Finds);

        Wait(window.ChangeCode());
        Assert.Equal(2, shown.Count);
        Assert.NotEqual(shown[0], shown[1]);
        shelf.Offline = true;
        Assert.Throws<CodeException>(() => Wait(window.DisconnectCode()));
        shelf.Offline = false;
        Wait(window.DisconnectCode());
        Assert.Contains("the copy is deleted", window.Status.Text);
        Assert.Contains(SyncPage.AskDelete, asked);
        Assert.Equal("&Make a code...", window.CodeButton.Text);
        Assert.False(a.Syncing.Any);
    });

    [Fact]
    public void WithoutAServiceThereIsNoPlaceForCodes() => Sta.Run(() =>
    {
        using var a = new SyncWindowTests.Device("A", SyncWindowTests.Port());
        using var b = new SyncWindowTests.Device("B", SyncWindowTests.Port(), codes: There);
        using var without = new SyncDialog(a.Syncing, _ => { }, TimeProvider.System);
        using var with = new SyncDialog(b.Syncing, _ => { }, TimeProvider.System);
        Assert.Null(without.CodeButton.Parent);
        Assert.NotNull(with.CodeButton.Parent);
        // Alt with a letter does only one thing.
        var keys = All(with).Where(control => control is Button or Label).Select(control => Regex.Match(control.Text, "&([A-Za-z])").Groups[1].Value.ToUpperInvariant()).Where(key => key != "").ToList();
        Assert.Equal(keys.Distinct().Count(), keys.Count);
    });

    private static IEnumerable<Control> All(Control top) => top.Controls.Cast<Control>().SelectMany(one => All(one).Prepend(one));
}
