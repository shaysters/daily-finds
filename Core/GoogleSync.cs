using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DailyFinds;

/// <summary>Google said no, with words for the user.</summary>
public sealed class GoogleException(string message, Exception? inner = null, bool ended = false) : Exception(message, inner)
{
    /// <summary>Whether the user has to connect again.</summary>
    public bool Ended => ended;
}

/// <summary>Says to Google which app is asking.</summary>
/// <param name="Secret">Only for apps on a computer. It is only in finished apps, and never in the code. The others are known by where the browser goes back to.</param>
public sealed record GoogleApp(string Id, string? Secret = null)
{
    private const string Computer = "607984612134-2v8ka0rc0b20qnjobhd48lodv3l69bsj.apps.googleusercontent.com", End = ".apps.googleusercontent.com";

    /// <summary>On a Mac, an iPhone and an iPad. Apple's own page for signing in gives the answer only to the app that asked, so there is no secret.</summary>
    public static GoogleApp Apple { get; } = new("607984612134-orvnvnl7og47tebsvbqsdcjnpd6rosds" + End);

    internal static GoogleApp Desktop(string secret) => new(Computer, secret);
    /// <returns>Null while there is no id, and then Google is not offered.</returns>
    public static GoogleApp? Of(string id) => id.EndsWith(End, StringComparison.Ordinal) ? new(id) : null;
    /// <summary>The kind of address that brings the browser back to the app, or null when it goes through this computer.</summary>
    public string? Scheme => Secret == null ? "com.googleusercontent.apps." + Id[..^End.Length] : null;

    /// <summary>The secret from the file that Google gives out for this app, or null when it is missing or for another app.</summary>
    public static string? ReadSecret(string? file)
    {
        if (file == null) return null;
        try
        {
            using var doc = JsonDocument.Parse(file);
            return doc.RootElement.TryGetProperty("installed", out var app) && app.GetProperty("client_id").GetString() == Computer ? app.GetProperty("client_secret").GetString() : null;
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    /// <summary>What was put in this copy when it was made, or next to it.</summary>
    public static GoogleApp? BuiltIn()
    {
        using var stream = typeof(GoogleSync).Assembly.GetManifestResourceStream("DailyFinds.Google.json");
        string? file = null;
        if (stream != null) { using var reader = new StreamReader(stream); file = reader.ReadToEnd(); }
        else
        {
            try { file = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Google.json")); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        return ReadSecret(file) is { } secret ? Desktop(secret) : null;
    }
}

/// <summary>What lets the app in for a short while.</summary>
/// <param name="Scopes">What the user allowed.</param>
public sealed record GooglePass(string Access, IReadOnlyList<string> Scopes);

/// <summary>Google's own part of an Android phone went wrong.</summary>
public sealed class GooglePhoneException(bool offline, string message, Exception? inner = null) : Exception(message, inner)
{
    public bool Offline => offline;
}

/// <summary>Google's own part of an Android phone. It signs in, remembers the account, and gives the app a pass whenever it needs one.</summary>
public interface IGooglePhone
{
    /// <summary>False on phones without Google.</summary>
    bool Available { get; }
    /// <param name="ask">True when the user just asked for it, so Google may show its own box.</param>
    /// <returns>Null when the user said no, or would have to be asked.</returns>
    Task<GooglePass?> Access(bool ask, CancellationToken c);
    /// <summary>Google did not accept this one, so it must not be given again.</summary>
    Task Refused(string access);
}

/// <summary>Keeps one file for each device in the app's hidden folder in the user's Google Drive. Each device writes only its own, so none can write over another.</summary>
/// <param name="app">Who signs in through a browser. Without this and <paramref name="phone"/>, Google is not offered.</param>
/// <param name="phone">Signs in instead of a browser.</param>
public sealed class GoogleSync(SyncVault vault, ISyncData data, GoogleApp? app, HttpMessageHandler? web = null, IGooglePhone? phone = null) : IDisposable
{
    private const string Scope = "https://www.googleapis.com/auth/drive.appdata";
    private const string Files = "https://www.googleapis.com/drive/v3/files", Sending = "https://www.googleapis.com/upload/drive/v3/files";
    // Kept in place of a key, because the phone keeps the real one.
    private const string OnPhone = "phone";
    private const int MostBytes = 100_000_000, DaysToKeep = 180;
    private readonly HttpClient client = new(web ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromMinutes(2), MaxResponseContentBufferSize = MostBytes };
    // The files as they were when they were last taken in.
    private readonly Dictionary<string, string> seen = [];
    private string? access;
    private DateTime accessEnds;
    private byte[]? own;
    // The clock of this device can be wrong.
    private DateTimeOffset googleNow;
    // Someone is at Google in the browser now.
    private volatile Asked? asked;

    private sealed record Asked(string State, TaskCompletionSource<string?> Code);

    /// <param name="Sum">Changes whenever what is in the file does.</param>
    private sealed record Row(string Id, string Name, string Sum, DateTimeOffset At);

    public bool Available => phone?.Available ?? app != null;
    public string? Scheme => app?.Scheme;
    public bool Connected => vault.Ways.Google != null;
    private string OwnName => $"device-{vault.Ways.Id:N}.sync";

    /// <summary>Opens Google in the browser or the phone's own box, and waits until the user has chosen there.</summary>
    /// <returns>What lets this device in from now on.</returns>
    public async Task<string> SignIn(Action<Uri> open, CancellationToken c)
    {
        if (phone != null)
        {
            if (await Pass(ask: true, c).ConfigureAwait(false) == null) throw NotAllowed();
            return OnPhone;
        }
        if (app == null) throw new InvalidOperationException("This copy cannot use Google.");
        string verifier = Url(RandomNumberGenerator.GetBytes(48)), state = Url(RandomNumberGenerator.GetBytes(24));
        using var door = app.Scheme == null ? new BrowserDoor(state) : null;
        string back = door?.Address ?? app.Scheme + ":/signed-in";
        var mine = new Asked(state, new(TaskCreationOptions.RunContinuationsAsynchronously));
        if (door == null) asked = mine;
        open(new($"https://accounts.google.com/o/oauth2/v2/auth?client_id={app.Id}&redirect_uri={Uri.EscapeDataString(back)}&response_type=code&scope={Uri.EscapeDataString(Scope)}&state={state}&access_type=offline&prompt=consent&code_challenge_method=S256&code_challenge={Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))}"));
        string code = await (door?.Answer(c) ?? mine.Code.Task.WaitAsync(c)).ConfigureAwait(false) ?? throw NotAllowed();
        using var answer = await Token(new() { ["grant_type"] = "authorization_code", ["code"] = code, ["code_verifier"] = verifier, ["redirect_uri"] = back }, c).ConfigureAwait(false)
            ?? throw new GoogleException(Words.Of("Google did not finish the sign-in. Try again."));
        if (!answer.RootElement.TryGetProperty("scope", out var scope) || scope.GetString()?.Split(' ').Contains(Scope) != true) throw NoFolder();
        return answer.RootElement.TryGetProperty("refresh_token", out var row) && row.GetString() is { } refresh ? refresh : throw Strange();
    }

    /// <summary>Asks the phone for a pass, and keeps it for a moment.</summary>
    private async Task<string?> Pass(bool ask, CancellationToken c)
    {
        access = null;
        GooglePass? pass;
        try { pass = await phone!.Access(ask, c).ConfigureAwait(false); }
        catch (GooglePhoneException error)
        {
            throw new GoogleException(error.Offline ? Words.Of("Google could not be reached. Check your internet connection.") : Words.Of("Google's sign-in on this phone did not work. Try again later."), error);
        }
        if (pass == null) return null;
        if (!pass.Scopes.Contains(Scope)) throw NoFolder();
        // The phone knows how long it lasts and has a new one in time, so it is soon asked again.
        accessEnds = DateTime.UtcNow.AddMinutes(1);
        return access = pass.Access;
    }

    private static GoogleException NotAllowed() => new(Words.Of("Daily Finds was not allowed to use your Google account, so nothing was connected."));
    private static GoogleException NoFolder() => new(Words.Of("Google did not let Daily Finds use its own folder. Try again, and tick the box about Google Drive if there is one."));

    /// <summary>The browser went back to the app.</summary>
    /// <param name="address">Null when the user closed the page.</param>
    /// <returns>False when nobody was waiting for this.</returns>
    public bool Returned(Uri? address)
    {
        if (asked is not { } waiting) return false;
        var parts = address == null ? [] : BrowserDoor.Parts(address.Query.TrimStart('?'));
        if (address != null && parts.GetValueOrDefault("state") != waiting.State) return false;
        asked = null;
        return waiting.Code.TrySetResult(parts.GetValueOrDefault("code"));
    }

    private static string Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Syncs for the first time with what <see cref="SignIn"/> gave.</summary>
    public async Task Connect(string refresh, CancellationToken c)
    {
        Forget(keepAccess: true);
        bool began = false;
        try
        {
            // Whoever syncs already keeps their choices, and that includes devices that are there.
            IReadOnlyList<Row> there;
            try { there = await List(refresh, c).ConfigureAwait(false); }
            // The phone gave an old pass, and that one is thrown away now.
            catch (GoogleException) when (phone != null && access == null) { there = await List(refresh, c).ConfigureAwait(false); }
            began = await data.Begin(joining: there.Count > 0).ConfigureAwait(false);
            await Exchange(refresh, there, c).ConfigureAwait(false);
            vault.Change(ways => ways with { Google = refresh });
        }
        catch when (began && !vault.Ways.Any) { await data.End().ConfigureAwait(false); throw; }
    }

    public async Task Sync(CancellationToken c)
    {
        if (vault.Ways.Google is { } refresh) await Exchange(refresh, await List(refresh, c).ConfigureAwait(false), c).ConfigureAwait(false);
    }

    /// <summary>Only forgets it here. Telling Google would shut out the user's other devices too.</summary>
    public void Disconnect()
    {
        vault.Change(ways => ways with { Google = null });
        Forget(keepAccess: false);
    }

    private void Forget(bool keepAccess)
    {
        seen.Clear();
        own = null;
        if (!keepAccess) access = null;
    }

    private async Task Exchange(string refresh, IReadOnlyList<Row> there, CancellationToken c)
    {
        var mine = there.FirstOrDefault(row => row.Name == OwnName);
        // The own file is only read when this copy did not write it like that itself.
        var (copies, read) = (new List<byte[]>(), new List<Row>());
        if (mine == null) own = null;
        foreach (var row in there.Where(row => seen.GetValueOrDefault(row.Id) != row.Sum))
        {
            if (await Download(refresh, row.Id, c).ConfigureAwait(false) is not { } copy) continue;
            bool sound = true;
            try { DailyFinds.Sync.Look(copy); }
            // The device it belongs to makes it again. Until then the others go on.
            catch (UnreadableCopyException) { sound = false; }
            if (row == mine) own = sound ? copy : null;
            if (sound) copies.Add(copy);
            read.Add(row);
        }
        // All at once, because one after another only the first would meet a device that joins.
        byte[]? next = await data.Merge(copies, own).ConfigureAwait(false);
        foreach (var row in read) seen[row.Id] = row.Sum;
        if (next != null)
        {
            var sent = await Upload(refresh, next, mine?.Id, c).ConfigureAwait(false)
                // It was removed just now.
                ?? await Upload(refresh, next, null, c).ConfigureAwait(false) ?? throw Strange();
            seen[sent.Id] = sent.Sum;
            own = next;
        }
        // Everything in them is in the own file by now, and a device that comes back makes its file again.
        foreach (var row in there.Where(row => row != mine && row.At < googleNow.AddDays(-DaysToKeep) && seen.ContainsKey(row.Id)))
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, $"{Files}/{Uri.EscapeDataString(row.Id)}");
            (await Send(request, refresh, c).ConfigureAwait(false)).Dispose();
        }
    }

    private async Task<IReadOnlyList<Row>> List(string refresh, CancellationToken c)
    {
        var rows = new List<Row>();
        string? page = null;
        do
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{Files}?spaces=appDataFolder&pageSize=1000&fields=nextPageToken,files(id,name,md5Checksum,modifiedTime)" + (page == null ? "" : "&pageToken=" + Uri.EscapeDataString(page)));
            using var answer = await Send(request, refresh, c).ConfigureAwait(false);
            googleNow = answer.Headers.Date ?? DateTimeOffset.UnixEpoch;
            using var doc = await Read(answer, c).ConfigureAwait(false);
            try
            {
                foreach (var row in doc.RootElement.GetProperty("files").EnumerateArray())
                    if (row.GetProperty("name").GetString() is { } name && name.StartsWith("device-", StringComparison.Ordinal))
                        rows.Add(new(row.GetProperty("id").GetString()!, name, row.GetProperty("md5Checksum").GetString()!, row.GetProperty("modifiedTime").GetDateTimeOffset()));
                page = doc.RootElement.TryGetProperty("nextPageToken", out var next) ? next.GetString() : null;
            }
            catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException or FormatException) { throw Strange(); }
        } while (page != null);
        return rows;
    }

    /// <returns>Null when it is gone.</returns>
    private async Task<byte[]?> Download(string refresh, string id, CancellationToken c)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Files}/{Uri.EscapeDataString(id)}?alt=media");
        using var answer = await Send(request, refresh, c).ConfigureAwait(false);
        return answer.StatusCode == HttpStatusCode.NotFound ? null : await Guard(() => answer.Content.ReadAsByteArrayAsync(c), c).ConfigureAwait(false);
    }

    /// <returns>Null when the file to replace is gone.</returns>
    private async Task<(string Id, string Sum)?> Upload(string refresh, byte[] copy, string? over, CancellationToken c)
    {
        // First what it is, then the file itself, because only this way has no limit of 5 MB.
        using var ask = new HttpRequestMessage(over == null ? HttpMethod.Post : HttpMethod.Patch, $"{Sending}{(over == null ? "" : "/" + Uri.EscapeDataString(over))}?uploadType=resumable&fields=id,md5Checksum");
        string about = over == null ? JsonSerializer.Serialize(new { name = OwnName, parents = new[] { "appDataFolder" } }) : "{}";
        ask.Content = new StringContent(about, Encoding.UTF8, "application/json");
        ask.Headers.Add("X-Upload-Content-Type", "application/octet-stream");
        using var place = await Send(ask, refresh, c).ConfigureAwait(false);
        if (place.StatusCode == HttpStatusCode.NotFound) return null;
        // What the user keeps only goes to Google.
        if (place.Headers.Location is not { IsAbsoluteUri: true, Scheme: "https" } to || !to.Host.EndsWith(".googleapis.com", StringComparison.Ordinal)) throw Strange();
        using var file = new HttpRequestMessage(HttpMethod.Put, to) { Content = new ByteArrayContent(copy) };
        file.Content.Headers.ContentType = new("application/octet-stream");
        using var answer = await Send(file, refresh, c).ConfigureAwait(false);
        if (answer.StatusCode == HttpStatusCode.NotFound) return null;
        using var doc = await Read(answer, c).ConfigureAwait(false);
        try { return (doc.RootElement.GetProperty("id").GetString()!, doc.RootElement.GetProperty("md5Checksum").GetString()!); }
        catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException) { throw Strange(); }
    }

    /// <summary>Success, or something that is not there.</summary>
    private async Task<HttpResponseMessage> Send(HttpRequestMessage request, string refresh, CancellationToken c)
    {
        string used = await Access(refresh, c).ConfigureAwait(false);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", used);
        var answer = await Guard(() => client.SendAsync(request, c), c).ConfigureAwait(false);
        if (answer.IsSuccessStatusCode || answer.StatusCode == HttpStatusCode.NotFound) return answer;
        using (answer)
        {
            if (answer.StatusCode == HttpStatusCode.Unauthorized)
            {
                access = null;
                if (phone != null) await phone.Refused(used).ConfigureAwait(false);
                throw new GoogleException(Words.Of("Google could not be used this time. Daily Finds will try again."));
            }
            string why = await Guard(() => answer.Content.ReadAsStringAsync(c), c).ConfigureAwait(false);
            if (why.Contains("storageQuotaExceeded")) throw new GoogleException(Words.Of("Your Google storage is full."));
            throw answer.StatusCode == HttpStatusCode.TooManyRequests || (int)answer.StatusCode >= 500 || why.Contains("ateLimitExceeded") ? new GoogleException(Words.Of("Google is busy. Daily Finds will try again.")) : Strange();
        }
    }

    private async Task<string> Access(string refresh, CancellationToken c)
    {
        if (access is { } ready && DateTime.UtcNow < accessEnds) return ready;
        if (phone != null) await Pass(ask: false, c).ConfigureAwait(false);
        else (await Token(new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh }, c).ConfigureAwait(false))?.Dispose();
        return access ?? throw new GoogleException(Words.Of("Google no longer lets this device in. Disconnect Google and connect it again."), ended: true);
    }

    /// <returns>Null when Google does not accept what was given.</returns>
    private async Task<JsonDocument?> Token(Dictionary<string, string> form, CancellationToken c)
    {
        access = null;
        form["client_id"] = app?.Id ?? throw new GoogleException(Words.Of("This copy of Daily Finds cannot use Google."));
        if (app.Secret != null) form["client_secret"] = app.Secret;
        using var body = new FormUrlEncodedContent(form);
        using var answer = await Guard(() => client.PostAsync(new Uri("https://oauth2.googleapis.com/token"), body, c), c).ConfigureAwait(false);
        if (answer.StatusCode == HttpStatusCode.BadRequest) return null;
        if (!answer.IsSuccessStatusCode) throw Strange();
        var doc = await Read(answer, c).ConfigureAwait(false);
        try
        {
            access = doc.RootElement.GetProperty("access_token").GetString();
            // A minute early, so it never ends on the way.
            accessEnds = DateTime.UtcNow.AddSeconds(doc.RootElement.GetProperty("expires_in").GetInt64() - 60);
            return doc;
        }
        catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException) { doc.Dispose(); throw Strange(); }
    }

    private static async Task<JsonDocument> Read(HttpResponseMessage answer, CancellationToken c)
    {
        try { return JsonDocument.Parse(await Guard(() => answer.Content.ReadAsByteArrayAsync(c), c).ConfigureAwait(false)); }
        catch (JsonException) { throw Strange(); }
    }

    private static async Task<T> Guard<T>(Func<Task<T>> work, CancellationToken c)
    {
        try { return await work().ConfigureAwait(false); }
        catch (Exception error) when (error is HttpRequestException || error is OperationCanceledException && !c.IsCancellationRequested)
        {
            throw new GoogleException(Words.Of("Google could not be reached. Check your internet connection."), error);
        }
    }

    private static GoogleException Strange() => new(Words.Of("Google gave an answer that Daily Finds does not understand. It will try again."));

    public void Dispose() => client.Dispose();
}

/// <summary>Where the browser brings the answer from Google. Only this computer can reach it, and only while someone is signing in.</summary>
internal sealed class BrowserDoor : IDisposable
{
    private const int MostRead = 16_384;
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly TaskCompletionSource<string?> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource closed = new();
    private readonly string state;

    internal string Address { get; }

    internal BrowserDoor(string state)
    {
        this.state = state;
        listener.Start();
        Address = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
        _ = Listen();
    }

    /// <returns>The code, or null when the user said no.</returns>
    internal Task<string?> Answer(CancellationToken c) => answer.Task.WaitAsync(c);

    private async Task Listen()
    {
        try { while (true) _ = Serve(await listener.AcceptTcpClientAsync(closed.Token).ConfigureAwait(false)); }
        catch (Exception error) when (error is OperationCanceledException or ObjectDisposedException) { }
        catch (SocketException error) { answer.TrySetException(error); }
    }

    private async Task Serve(TcpClient browser)
    {
        using (browser)
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(closed.Token);
                limit.CancelAfter(TimeSpan.FromSeconds(10));
                var stream = browser.GetStream();
                byte[] read = new byte[MostRead];
                int size = 0;
                while (size < MostRead && !read.AsSpan(0, size).EndsWith("\r\n\r\n"u8))
                {
                    int more = await stream.ReadAsync(read.AsMemory(size), limit.Token).ConfigureAwait(false);
                    if (more == 0) return;
                    size += more;
                }
                string[] line = Encoding.ASCII.GetString(read, 0, size).Split("\r\n")[0].Split(' ');
                var asked = line is ["GET", var target, _] && target.StartsWith("/?", StringComparison.Ordinal) ? Parts(target[2..]) : [];
                bool ours = asked.GetValueOrDefault("state") == state;
                string? code = asked.GetValueOrDefault("code");
                string text = !ours ? Words.Of("Nothing is here.") : code != null ? Words.Of("Go back to Daily Finds now. It finishes connecting there, and you can close this page.")
                    : Words.Of("Daily Finds was not allowed to use your Google account, so nothing was connected.") + " " + Words.Of("You can close this page.");
                byte[] page = Encoding.UTF8.GetBytes($"<!DOCTYPE html><html lang=\"{Words.Now.Code}\"><head><meta charset=\"utf-8\"><title>Daily Finds</title></head><body><main><h1>Daily Finds</h1><p>{WebUtility.HtmlEncode(text)}</p></main></body></html>");
                string head = $"HTTP/1.1 {(ours ? "200 OK" : "404 Not Found")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {page.Length}\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync((byte[])[.. Encoding.ASCII.GetBytes(head), .. page], limit.Token).ConfigureAwait(false);
                if (ours) answer.TrySetResult(code);
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException or SocketException) { }
    }

    internal static Dictionary<string, string> Parts(string query)
    {
        var parts = new Dictionary<string, string>();
        foreach (string part in query.Split('&'))
            if (part.Split('=', 2) is [var name, var value]) parts[name] = Uri.UnescapeDataString(value.Replace('+', ' '));
        return parts;
    }

    public void Dispose()
    {
        closed.Cancel();
        listener.Dispose();
    }
}
