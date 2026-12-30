namespace DailyFinds;

/// <summary>What the page for syncing says and does, the same in every app. An &amp; marks the key on Windows.</summary>
public sealed class SyncPage(Syncing syncing, TimeProvider time)
{
    private const int MostWrong = 5;

    public static string Title => Words.Of("Sync with other devices");
    public static string About => Words.Of("Keep your finds, your Never again list, your picks, your listening streak and your music choices the same on all your devices. Turn on one way, or more than one at the same time. After that, syncing happens by itself while Daily Finds is running: when it opens, after each change, when you come back to its window, and every five minutes. Picks that were already shown never change.");
    /// <summary>The same for a phone, where an app does not go on when it is left.</summary>
    public static string AboutOnPhone => Words.Of("Keep your finds, your Never again list, your picks, your listening streak and your music choices the same on all your devices. Turn on one way, or more than one at the same time. After that, syncing happens by itself: when you open Daily Finds, after each change, and every five minutes while it is open. Picks that were already shown never change.");

    public static string WifiTitle => Words.Of("Same Wi-Fi");
    public static string ShowHere => Words.Of("Sho&w a number here...");
    public static string TypeHere => Words.Of("&Type a number from another device...");
    public static string DevicesTitle => Words.Of("Connected &devices:");
    public static string NoDevice => Words.Of("No device is connected yet.");
    public static string ForgetDevice => Words.Of("Disconnect de&vice...");
    public static string SyncAtOnce => Words.Of("&Sync now");
    public static string WifiNext => Words.Of("For the same Wi-Fi, open this window on both devices. Choose Show a number here on one, and Type a number from another device on the other.");

    public static string CloudTitle(SyncWay way) => way == SyncWay.Google ? Words.Of("Your Google account") : Words.Of("Your Dropbox");
    public static string CloudNote(SyncWay way) => way == SyncWay.Google
        ? Words.Of("The devices do not have to be on at the same time. Daily Finds only sees its own hidden folder in your Google Drive, and none of your files.")
        : Words.Of("The devices do not have to be on at the same time. Daily Finds only sees its own folder in your Dropbox.");

    // ---- In the first setup ----

    public static string SetupWhy => Words.Of("Do you use Daily Finds on more than one device? It can keep your finds, picks and music choices the same on all of them. Tick one way or more, or leave this empty.");
    public static string SetupAfter => Words.Of("After you choose Start, Daily Finds helps you connect. From then on it syncs by itself. If another device is connected already, your music choices come from there. You can change this later with Sync with other devices, in the File menu.");
    public static string SetupAfterOnPhone => Words.Of("After you choose Start, Daily Finds helps you connect. From then on it syncs by itself. If another device is connected already, your music choices come from there. You can change this later with Sync with other devices, in Settings.");
    public static string SetupTitle => Words.Of("Sync my devices with");
    public static IReadOnlyList<(SyncWay Way, string Text)> SetupWays(bool google)
    {
        (SyncWay, string)[] ways = [(SyncWay.Google, Words.Of("My &Google account")), (SyncWay.Dropbox, Words.Of("My &Dropbox")), (SyncWay.Wifi, Words.Of("The same &Wi-Fi, without an account"))];
        // A copy that cannot sign in at Google does not offer it.
        return google ? ways : ways[1..];
    }

    // ---- How it is now ----

    /// <summary>Without the marks for keys.</summary>
    public static string Plain(string text) => text.Replace("&", "");

    /// <summary>Copies that others build themselves cannot sign in at Google, but what is connected can always be stopped.</summary>
    public bool HasGoogle => syncing.Google.Available || syncing.Google.Connected;
    public bool CanSync => syncing.Any;
    public IReadOnlyList<(SyncPeer Peer, string Text)> Devices =>
        [.. syncing.Peers.Select(peer => (peer, syncing.Met(peer.Id) is { } at ? Words.Of("{name}, synced at {time}", peer.Name, At(at)) : Words.Of("{name}, not met since Daily Finds was opened", peer.Name)))];
    public bool Connected(SyncWay way) => way == SyncWay.Google ? syncing.Google.Connected : syncing.Dropbox.Connected;

    public string Line(SyncWay way)
    {
        var (problem, synced) = way == SyncWay.Google ? (syncing.GoogleProblem, syncing.GoogleAt) : (syncing.DropboxProblem, syncing.DropboxAt);
        return !Connected(way) ? Words.Of("Not connected.") : problem ?? (synced is { } at ? Words.Of("Connected, synced at {time}.", At(at)) : Words.Of("Connected."));
    }

    public string Button(SyncWay way) => (way, Connected(way)) switch
    {
        (SyncWay.Google, false) => Words.Of("Connect &Google..."),
        (SyncWay.Google, true) => Words.Of("Disconnect &Google..."),
        (_, false) => Words.Of("Connect Dropbo&x..."),
        _ => Words.Of("Disconnect Dropbo&x...")
    };

    private string At(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, time.LocalTimeZone).ToString("t");

    /// <summary>For the row in the settings of a phone.</summary>
    public static string Summary(Syncing syncing) => syncing.Any ? Words.Of("Sync with other devices: on") : Words.Of("Sync with other devices: off");

    // ---- What can be done. Each gives what to say afterwards ----

    public static string Busy => Words.Of("Still busy. One moment.");
    public static string Disconnecting => Words.Of("Disconnecting.");
    public static string SyncingNow => Words.Of("Syncing.");
    public static string Joined(SyncPeer peer) => Words.Of("Connected with {name}, and synced.", peer.Name);
    public static string Joined(SyncWay way) => way == SyncWay.Google ? Words.Of("Google is connected, and synced.") : Words.Of("Dropbox is connected, and synced.");

    public static string AskForget(SyncPeer peer) => Words.Of("Stop syncing with {name}? Everything stays on both devices.", peer.Name);
    public async Task<string> Forget(SyncPeer peer)
    {
        await syncing.Forget(peer.Id, default);
        return Words.Of("{name} is disconnected.", peer.Name);
    }

    public static string AskStop(SyncWay way) => way == SyncWay.Google
        ? Words.Of("Stop syncing with Google on this device? Everything stays on this device, and the copy in your Google Drive stays there for your other devices.")
        : Words.Of("Stop syncing with Dropbox on this device? Everything stays on this device, and the copy in your Dropbox stays there for your other devices.");
    public async Task<string> Stop(SyncWay way)
    {
        if (way == SyncWay.Google) { await syncing.DisconnectGoogle(default); return Words.Of("Google is disconnected."); }
        await syncing.DisconnectDropbox(default);
        return Words.Of("Dropbox is disconnected.");
    }

    public async Task<string> SyncNow()
    {
        var start = time.GetUtcNow();
        await syncing.Now(true);
        var said = new List<string>();
        foreach (var peer in syncing.Peers)
            said.Add(syncing.Met(peer.Id) >= start ? Words.Of("Synced with {name}.", peer.Name) : syncing.WifiProblem ?? Words.Of("{name} was not found. Open Daily Finds on it, on the same Wi-Fi.", peer.Name));
        if (syncing.Dropbox.Connected) said.Add(syncing.DropboxProblem ?? Words.Of("Synced with Dropbox."));
        if (syncing.Google.Connected) said.Add(syncing.GoogleProblem ?? Words.Of("Synced with Google."));
        return string.Join(" ", said.Distinct());
    }

    // ---- Connecting ----

    public static string ConnectTitle => Words.Of("Connect another device");
    public static string Connect => Words.Of("Connect");
    public static string Connecting => Words.Of("Connecting. This can take a few seconds.");
    public static string NoBrowser => Words.Of("Your browser could not be opened.");

    public static string NumberName => Words.Of("Number to type on the other device");
    public static string NumberHow => Words.Of("On the other device, open Sync with other devices, choose Type a number from another device, and type this number. This window closes by itself when it worked.");
    public static string TypeHow => Words.Of("On the other device, open Sync with other devices and choose Show a number here. Then type that number. Your music choices become those of the devices that already sync, or of the one that shows the number.");
    public static string TypeName => Words.Of("Number from the other device");

    /// <summary>Shows a number, and a new one after each wrong try, until another device is connected.</summary>
    /// <param name="show">Gets the number with spaces, so that a screen reader says each digit, and what to say about it. At the end the number is empty when nothing more will come.</param>
    /// <returns>Null when it was stopped, or after too many wrong tries.</returns>
    public static async Task<SyncPeer?> ShowNumber(Syncing syncing, Action<string, string?> show, CancellationToken c)
    {
        for (int wrong = 1; ; wrong++)
        {
            string number = SyncLink.NewNumber(), spaced = string.Join(' ', number.ToCharArray());
            show(spaced, wrong == 1 ? null : Words.Of("That did not work. The new number is {number}.", spaced));
            try { return await syncing.Wifi.Show(number, c); }
            catch (OperationCanceledException) when (c.IsCancellationRequested) { return null; }
            catch (Exception error)
            {
                if (c.IsCancellationRequested) return null;
                // Not a wrong number, or someone who keeps on trying.
                if (error is SyncRefusedException or EndOfStreamException or TimeoutException && wrong < MostWrong) continue;
                show("", (error is SyncRefusedException ? Words.Of("Too many wrong numbers.") : Syncing.Explain(error)) + " " + Words.Of("Close this window and try again."));
                return null;
            }
        }
    }

    public static Task<SyncPeer> TypeNumber(Syncing syncing, string text, CancellationToken c) =>
        SyncLink.Number(text) is { } number ? syncing.Wifi.Join(number, c) : throw new SyncNotFoundException(Words.Of("The number has 6 digits."));

    public static string DropboxTitle => Words.Of("Connect Dropbox");
    public static string DropboxHow => string.Join("\n", Words.Of("1. Choose Open Dropbox. Your browser opens, and you may have to sign in."), Words.Of("2. Choose Allow. Dropbox then shows a code."), Words.Of("3. Copy the code, come back here, and paste it."), Words.Of("4. Choose Connect."));
    public static string OpenDropbox => Words.Of("&Open Dropbox");
    public static string DropboxOpens => Words.Of("Dropbox opens in your browser.");
    public static string CodeName => Words.Of("Code from Dropbox");

    public static string GoogleTitle => Words.Of("Connect Google");
    public static string GoogleHow => string.Join("\n", Words.Of("1. Choose Open Google. Your browser opens, and you may have to sign in."), Words.Of("2. Choose your account there, and let Daily Finds use its own folder."), Words.Of("3. Come back here. This window closes by itself when it worked."));
    public static string OpenGoogle => Words.Of("&Open Google");
    public static string GoogleOpens => Words.Of("Google opens in your browser. Come back here when you are done there. To open the page again, choose Open Google.");
}
