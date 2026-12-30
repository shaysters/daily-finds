using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DailyFinds;

/// <summary>Dropbox said no, with words for the user.</summary>
public sealed class DropboxException(string message, bool ended = false) : Exception(message)
{
    /// <summary>Whether the user has to connect again.</summary>
    public bool Ended { get; } = ended;
}

/// <summary>Keeps one copy for all devices in the app's own folder in the user's Dropbox.</summary>
public sealed class DropboxSync(SyncVault vault, ISyncData data, HttpMessageHandler? web = null) : IDisposable
{
    // This only says which app is asking. It is not a secret.
    private const string App = "sdx8na9tr48g0w3", Place = "/Daily Finds.sync", Api = "https://api.dropboxapi.com/", Content = "https://content.dropboxapi.com/";
    private const int MostTries = 4, MostBytes = 100_000_000;
    // The same on every system. The one of Android would add a kind of content where Dropbox accepts none.
    private readonly HttpClient client = new(web ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromMinutes(2), MaxResponseContentBufferSize = MostBytes };
    private string? verifier, access;
    private DateTime accessEnds;
    private (string Rev, byte[] Copy)? last;

    public bool Connected => vault.Ways.Dropbox != null;

    /// <summary>The page where the user lets the app in. It shows a code to bring back.</summary>
    public Uri SignIn()
    {
        // Opening the page again must not make a code from the first one useless.
        verifier ??= Url(RandomNumberGenerator.GetBytes(48));
        return new($"https://www.dropbox.com/oauth2/authorize?client_id={App}&response_type=code&token_access_type=offline&code_challenge_method=S256&code_challenge={Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))}");
    }

    private static string Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Connects with the code from Dropbox, and syncs for the first time.</summary>
    public async Task Connect(string code, CancellationToken c)
    {
        code = string.Concat(code.Where(sign => !char.IsWhiteSpace(sign)));
        if (code == "" || verifier == null) throw new DropboxException(Words.Of("Open Dropbox first, and bring back the code it shows."));
        var answer = await Token(new() { ["grant_type"] = "authorization_code", ["code"] = code, ["code_verifier"] = verifier }, c).ConfigureAwait(false)
            ?? throw new DropboxException(Words.Of("Dropbox did not accept this code. It works only once and for a few minutes, so open Dropbox again for a new one."));
        string refresh = answer.RootElement.TryGetProperty("refresh_token", out var row) ? row.GetString()! : throw Strange();
        verifier = null;
        last = null;
        bool began = false;
        try
        {
            // Whoever syncs already keeps their choices, and that includes a copy that is there.
            var there = await Download(refresh, c).ConfigureAwait(false);
            began = await data.Begin(joining: there != null).ConfigureAwait(false);
            await Exchange(refresh, there, c).ConfigureAwait(false);
            vault.Change(ways => ways with { Dropbox = refresh });
        }
        catch when (began && !vault.Ways.Any) { await data.End().ConfigureAwait(false); throw; }
    }

    public async Task Sync(CancellationToken c)
    {
        if (vault.Ways.Dropbox is { } refresh) await Exchange(refresh, await Download(refresh, c).ConfigureAwait(false), c).ConfigureAwait(false);
    }

    /// <summary>The copy in Dropbox stays there, for the other devices.</summary>
    public async Task Disconnect(CancellationToken c)
    {
        if (vault.Ways.Dropbox is not { } refresh) return;
        try
        {
            // Only this device's own way in ends. If that fails, it is still forgotten here.
            using var request = new HttpRequestMessage(HttpMethod.Post, Api + "2/auth/token/revoke");
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(c);
            limit.CancelAfter(TimeSpan.FromSeconds(10));
            (await Send(request, refresh, limit.Token).ConfigureAwait(false)).Dispose();
        }
        catch (Exception error) when (error is DropboxException or HttpRequestException || error is OperationCanceledException && !c.IsCancellationRequested) { }
        vault.Change(ways => ways with { Dropbox = null });
        (access, last) = (null, null);
    }

    private async Task Exchange(string refresh, (string Rev, byte[] Copy)? there, CancellationToken c)
    {
        for (int turn = 1; ; turn++)
        {
            byte[]? next;
            try { next = there is { } copy ? await data.Merge(copy.Copy).ConfigureAwait(false) : await data.Export().ConfigureAwait(false); }
            catch (UnreadableCopyException error)
            {
                throw new DropboxException(Words.Of("The copy in your Dropbox could not be read, so it was left as it is. To start with a new one, delete the file in the folder Apps, Daily Finds in your Dropbox.") + " " + error.Message);
            }
            last = there;
            if (next == null || await Upload(refresh, next, there?.Rev, c).ConfigureAwait(false)) return;
            // Another device was first. Its changes are taken in before trying again.
            if (turn == MostTries) throw new DropboxException(Words.Of("Another device is using Dropbox right now. Daily Finds will try again."));
            await Task.Delay(TimeSpan.FromMilliseconds(200 * turn), c).ConfigureAwait(false);
            there = await Download(refresh, c).ConfigureAwait(false);
        }
    }

    private async Task<(string Rev, byte[] Copy)?> Download(string refresh, CancellationToken c)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Content + "2/files/download");
        request.Headers.Add("Dropbox-API-Arg", JsonSerializer.Serialize(new { path = Place }));
        using var answer = await Send(request, refresh, c, HttpStatusCode.Conflict).ConfigureAwait(false);
        if (answer.StatusCode == HttpStatusCode.Conflict)
            return (await answer.Content.ReadAsStringAsync(c).ConfigureAwait(false)).Contains("not_found") ? null : throw Strange();
        return (Rev(answer.Headers.TryGetValues("Dropbox-API-Result", out var about) ? about.First() : ""), await answer.Content.ReadAsByteArrayAsync(c).ConfigureAwait(false));
    }

    /// <returns>False when another device changed it in the meantime.</returns>
    private async Task<bool> Upload(string refresh, byte[] copy, string? over, CancellationToken c)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Content + "2/files/upload") { Content = new ByteArrayContent(copy) };
        request.Content.Headers.ContentType = new("application/octet-stream");
        object mode = over == null ? "add" : new Dictionary<string, string> { [".tag"] = "update", ["update"] = over };
        // Strict, so a file that is just the same is also a conflict, and never put beside the other one.
        request.Headers.Add("Dropbox-API-Arg", JsonSerializer.Serialize(new { path = Place, mode, autorename = false, mute = true, strict_conflict = true }));
        using var answer = await Send(request, refresh, c, HttpStatusCode.Conflict).ConfigureAwait(false);
        string body = await answer.Content.ReadAsStringAsync(c).ConfigureAwait(false);
        if (answer.StatusCode != HttpStatusCode.Conflict) { last = (Rev(body), copy); return true; }
        if (body.Contains("insufficient_space")) throw new DropboxException(Words.Of("Your Dropbox is full."));
        return body.Contains("conflict") ? false : throw Strange();
    }

    private static string Rev(string about)
    {
        try { using var row = JsonDocument.Parse(about); return row.RootElement.GetProperty("rev").GetString() ?? throw Strange(); }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException) { throw Strange(); }
    }

    private async Task<HttpResponseMessage> Send(HttpRequestMessage request, string refresh, CancellationToken c, HttpStatusCode? also = null)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await Access(refresh, c).ConfigureAwait(false));
        var answer = await client.SendAsync(request, c).ConfigureAwait(false);
        if (answer.IsSuccessStatusCode || answer.StatusCode == also) return answer;
        using (answer)
        {
            access = null;
            throw answer.StatusCode switch
            {
                HttpStatusCode.Unauthorized => new DropboxException(Words.Of("Dropbox could not be used this time. Daily Finds will try again.")),
                HttpStatusCode.TooManyRequests => new DropboxException(Words.Of("Dropbox is busy. Daily Finds will try again.")),
                _ => Strange()
            };
        }
    }

    private async Task<string> Access(string refresh, CancellationToken c)
    {
        if (access is { } ready && DateTime.UtcNow < accessEnds) return ready;
        await Token(new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh }, c).ConfigureAwait(false);
        return access ?? throw new DropboxException(Words.Of("Dropbox no longer lets this device in. Disconnect Dropbox and connect it again."), ended: true);
    }

    /// <returns>Null when Dropbox does not accept what was given.</returns>
    private async Task<JsonDocument?> Token(Dictionary<string, string> form, CancellationToken c)
    {
        access = null;
        form["client_id"] = App;
        using var body = new FormUrlEncodedContent(form);
        using var answer = await client.PostAsync(new Uri(Api + "oauth2/token"), body, c).ConfigureAwait(false);
        if (answer.StatusCode == HttpStatusCode.BadRequest) return null;
        if (!answer.IsSuccessStatusCode) throw Strange();
        try
        {
            var row = JsonDocument.Parse(await answer.Content.ReadAsByteArrayAsync(c).ConfigureAwait(false));
            access = row.RootElement.GetProperty("access_token").GetString();
            // A minute early, so it never ends on the way.
            accessEnds = DateTime.UtcNow.AddSeconds(row.RootElement.GetProperty("expires_in").GetInt64() - 60);
            return row;
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException) { throw Strange(); }
    }

    private static DropboxException Strange() => new(Words.Of("Dropbox gave an answer that Daily Finds does not understand. It will try again."));

    public void Dispose() => client.Dispose();
}

/// <summary>The copy that all devices share is damaged.</summary>
public sealed class UnreadableCopyException(Exception inner) : Exception(inner.Message, inner);
