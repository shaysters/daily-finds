namespace DailyFinds;

/// <summary>What the page for syncing says and does, the same in every app. An &amp; marks the key on Windows.</summary>
public sealed class SyncPage(Syncing syncing, TimeProvider time)
{
    private const int MostWrong = 5;

    public static string Title => Words.Of("Sync with other devices");
    public static string About => Words.Of("Keep your finds, your Never again list, your picks, your listening streak and your music choices the same on all your devices. Turn on one way, or more than one at the same time. After that, syncing happens by itself while Daily Finds is running: when it opens, after each change, when you come back to its window, and every few minutes. Picks that were already shown never change.");
    /// <summary>The same for a phone, where an app does not go on when it is left.</summary>
    public static string AboutOnPhone => Words.Of("Keep your finds, your Never again list, your picks, your listening streak and your music choices the same on all your devices. Turn on one way, or more than one at the same time. After that, syncing happens by itself: when you open Daily Finds, after each change, and every few minutes while it is open. Picks that were already shown never change.");

    public static string PrivacyButton => Words.Of("&Privacy policy");
    /// <summary>Opens the privacy policy, and says what happened.</summary>
    /// <param name="open">Opens a page in the browser. False when there is none.</param>
    public static string ReadPrivacy(Func<Uri, bool> open) => PrivacyOpened(open(AppInfo.Privacy));
    public static string PrivacyOpened(bool worked) => worked ? Words.Of("Opened the privacy policy in your browser.") : Words.Of("The privacy policy could not be opened. It is {address}", AppInfo.Privacy.AbsoluteUri);

    public static string WifiTitle => Words.Of("Same Wi-Fi");
    public static string ShowHere => Words.Of("Sho&w a number here...");
    public static string TypeHere => Words.Of("&Type a number from another device...");
    public static string DevicesTitle => Words.Of("Connected &devices:");
    public static string NoDevice => Words.Of("No device is connected yet.");
    public static string ForgetDevice => Words.Of("Disconnect de&vice...");
    public static string SyncAtOnce => Words.Of("&Sync now");
    public static string WifiNext => Words.Of("For the same Wi-Fi, open Sync with other devices on both of them. Choose Show a number here on one, and Type a number from another device on the other.");

    public static string CloudTitle(SyncWay way) => way == SyncWay.Google ? Words.Of("Your Google account") : Words.Of("Your Dropbox");
    public static string CloudNote(SyncWay way) => way == SyncWay.Google
        ? Words.Of("The devices do not have to be on at the same time. Daily Finds only sees its own hidden folder in your Google Drive, and none of your files.")
        : Words.Of("The devices do not have to be on at the same time. Daily Finds only sees its own folder in your Dropbox.");

    // ---- Sync codes ----

    /// <summary>Codes are only offered when there is a service for them, but what is connected can always be stopped.</summary>
    public bool HasCode => syncing.Code.Available || syncing.Code.Connected;
    public static string CodeTitle => Words.Of("Sync code");
    public static string CodeNote => Words.Of("No account is needed, and the devices do not have to be on at the same time. A copy is kept on the internet for you. It is locked on your device first, so only your devices can open it. Make a code on one device, and type it on the others. Daily Finds looks about every 15 minutes whether other devices changed something, and sends your own changes at once.");
    /// <summary>What the first button does: make a code, or show the one there is.</summary>
    public string CodeButton => syncing.Code.Connected ? Words.Of("Show m&y code...") : Words.Of("&Make a code...");
    public static string TypeCodeHere => Words.Of("Type a &code from another device...");
    public static string NewCode => Words.Of("Make a &new code...");
    public static string StopCode => Words.Of("Disconnect sync cod&e...");
    public static string CodeNext => Words.Of("For a sync code, choose Make a code on your first device. On the others, choose Type a code from another device.");

    public static string CodeShownTitle => Words.Of("Your sync code");
    public string CodeShownHow => syncing.Code.Ended ? Words.Of("This code no longer works, because it was changed on another device. Choose Show my code on that device, and type the new code here.") : string.Join("\n", [.. Old is { } old ? new[] { old } : [], Words.Of("On your other device, open Sync with other devices, choose Type a code from another device, and type or paste these 30 digits."), Words.Of("Keep the code somewhere safe. Anyone who has it can open your copy."), Words.Of("If you lose it, a connected device can show it again or make a new one. With no code and no connected device, nobody can open the copy, not even us.")]);
    /// <summary>What has to be known about the code from before. It is in the box with the new one, because what is said while a box opens gets lost.</summary>
    private string? Old => syncing.Code.OldWorks ? Words.Of("Your old code could not be stopped yet, so it still works. Daily Finds will try that again.")
        : elsewhere ? Words.Of("Another device made a new code at the same time. To keep them together, type this code on that device.") : null;
    private bool elsewhere;
    public static string CodeShownName => Words.Of("Your code, 30 digits");
    public static string CopyCode => Words.Of("&Copy code");
    public static string CodeCopied => Words.Of("The code is copied.");
    public static string CodeTypeTitle => Words.Of("Type a sync code");
    public static string CodeTypeHow => Words.Of("On the device that has the code, open Sync with other devices and choose Show my code. Then type or paste the code here. Spaces do not matter. If this device does not sync with anything yet, your music choices become those of the devices that do.");
    public static string CodeTypeName => Words.Of("Sync code, 30 digits");

    public static string MakingCode => Words.Of("Making a code. This can take a few seconds.");
    public static string AskNewCode => Words.Of("Make a new code? The old code stops working, and your other devices ask for the new one. Do this when someone else may have your code, or when you lost a device. What is already on a lost device stays on it.");
    public static string AskNewYes => Words.Of("Make a new code");
    public static string AskStopCode => Words.Of("Stop syncing with your sync code on this device? Everything stays on this device. To connect again later, you need the code.");
    public static string AskDelete => Words.Of("Also delete the locked copy from the internet? Do this only when no other device uses the code.");
    public static string AskDeleteYes => Words.Of("Delete the copy");
    public static string AskDeleteNo => Words.Of("Keep the copy");

    /// <summary>What to say when a code was just made or typed. Not everything has to have been sent by then.</summary>
    public string JoinedCode => syncing.CodeProblem is { } problem ? Words.Of("Your sync code is connected, but what is on this device could not be sent yet.") + " " + problem : Joined(SyncWay.Code);

    /// <summary>The code in a way that is easy to hear, or null when there is none.</summary>
    public string? CodeText => syncing.Code.Text is { } text ? SyncCode.Spaced(text) : null;
    /// <summary>The code as it is copied.</summary>
    public string CodeToCopy => syncing.Code.Text ?? "";
    /// <summary>Only a code that still works can be changed for a new one.</summary>
    public bool CanChangeCode => syncing.Code.Connected && syncing.Code.Available && !syncing.Code.Ended;

    public Task MakeCode() => syncing.MakeCode(default);
    public async Task<string> ChangeCode()
    {
        elsewhere = await syncing.ChangeCode(default) == OldCode.ChangedElsewhere;
        string ready = Words.Of("Your new code is ready. Type it on your other devices.");
        return Old is { } old ? ready + " " + old : ready;
    }
    public async Task<string> DisconnectCode(bool delete)
    {
        await syncing.DisconnectCode(delete, default);
        string done = delete ? Words.Of("Your sync code is disconnected, and the copy is deleted.") : Words.Of("Your sync code is disconnected.");
        return syncing.Code.OldWorks ? done + " " + Words.Of("Your old code could not be stopped yet, so it still works. Daily Finds will try that again.") : done;
    }

    // ---- In the first setup ----

    public static string SetupWhy => Words.Of("Do you use Daily Finds on more than one device? It can keep your finds, picks and music choices the same on all of them. Tick one way or more, or leave this empty.");
    public static string SetupAfter => Words.Of("After you choose Start, Daily Finds helps you connect. From then on it syncs by itself. If another device is connected already, your music choices come from there. You can change this later with Sync with other devices, in the File menu.");
    public static string SetupAfterOnPhone => Words.Of("After you choose Start, Daily Finds helps you connect. From then on it syncs by itself. If another device is connected already, your music choices come from there. You can change this later with Sync with other devices, in Settings.");
    public static string SetupTitle => Words.Of("Sync my devices with");
    public static IReadOnlyList<(SyncWay Way, string Text)> SetupWays(bool google, bool code = false)
    {
        List<(SyncWay, string)> ways = [(SyncWay.Google, Words.Of("My &Google account")), (SyncWay.Dropbox, Words.Of("My &Dropbox")), (SyncWay.Wifi, Words.Of("The same &Wi-Fi, without an account"))];
        if (code) ways.Insert(2, (SyncWay.Code, Words.Of("A sync &code, without an account")));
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
    public bool Connected(SyncWay way) => way switch { SyncWay.Google => syncing.Google.Connected, SyncWay.Code => syncing.Code.Connected, _ => syncing.Dropbox.Connected };

    public string Line(SyncWay way)
    {
        var (problem, synced) = way switch
        {
            SyncWay.Google => (syncing.GoogleProblem, syncing.GoogleAt),
            SyncWay.Code => (syncing.CodeProblem ?? (syncing.Code.Ended ? CodeSync.EndedText : null), syncing.CodeAt),
            _ => (syncing.DropboxProblem, syncing.DropboxAt)
        };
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
    public static string Joined(SyncWay way) => way switch
    {
        SyncWay.Google => Words.Of("Google is connected, and synced."),
        SyncWay.Code => Words.Of("Your sync code is connected, and synced."),
        _ => Words.Of("Dropbox is connected, and synced.")
    };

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
        if (syncing.Code.Connected) said.Add(syncing.CodeProblem ?? Words.Of("Synced with your sync code."));
        if (syncing.Google.Connected) said.Add(syncing.GoogleProblem ?? Words.Of("Synced with Google."));
        return string.Join(" ", said.Distinct());
    }

    // ---- Connecting ----

    public static string ConnectTitle => Words.Of("Connect another device");
    public static string Connect => Words.Of("Connect");
    public static string Connecting => Words.Of("Connecting. This can take a few seconds.");
    public static string NoBrowser => Words.Of("Your browser could not be opened.");

    public static string NumberName => Words.Of("Number to type on the other device");
    public static string NumberHow => Words.Of("On the other device, open Sync with other devices, choose Type a number from another device, and type this number. This closes by itself when it worked.");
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
                show("", (error is SyncRefusedException ? Words.Of("Too many wrong numbers.") : Syncing.Explain(error)) + " " + Words.Of("Close this and try again."));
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
    private static string GoogleKeeps => Words.Of("Daily Finds keeps a copy of your finds, picks and music choices there. Its privacy policy is in Sync with other devices.");
    public static string GoogleHow => string.Join("\n", GoogleKeeps, Words.Of("1. Choose Open Google. Your browser opens, and you may have to sign in."), Words.Of("2. Choose your account there, and let Daily Finds use its own folder."), Words.Of("3. Come back here. This closes by itself when it worked."));
    public static string GoogleHowOnPhone => string.Join("\n", GoogleKeeps, Words.Of("1. Choose Open Google. Google asks which account to use."), Words.Of("2. Choose your account, and let Daily Finds use its own folder."), Words.Of("3. Wait a moment. This closes by itself when it worked."));
    public static string GoogleAgain => Words.Of("Google is not connected yet. Choose Connect Google again.");
    public static string GoogleOpensOnPhone => Words.Of("Google opens now.");
    public static string OpenGoogle => Words.Of("&Open Google");
    public static string GoogleOpens => Words.Of("Google opens in your browser. Come back here when you are done there. To open the page again, choose Open Google.");
}
