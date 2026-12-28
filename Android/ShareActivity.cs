namespace DailyFinds;

/// <summary>Takes a friend's message that was shared to the app, and hands it to the main screen in the app's own window.</summary>
[Activity(Exported = true, Theme = "@android:style/Theme.NoDisplay", TaskAffinity = "", ExcludeFromRecents = true, NoHistory = true)]
[IntentFilter([Intent.ActionSend], Categories = [Intent.CategoryDefault], DataMimeType = "text/plain")]
public sealed class ShareActivity : Activity
{
    protected override void OnCreate(Bundle? saved)
    {
        base.OnCreate(saved);
        // Some apps share text with a style, which is not a plain string.
        string text = Intent?.GetCharSequenceExtra(Intent.ExtraText) ?? "";
        StartActivity(MainActivity.Opening(this, MainActivity.FromFriend).PutExtra("text", text));
        Finish();
    }
}
