using System.Net;
using System.Net.Http.Headers;

namespace DailyFinds;

/// <summary>Syncing by code did not work, with words for the user.</summary>
public sealed class CodeException(string message, bool offline = false, bool lasting = false, bool again = false) : Exception(message)
{
    /// <summary>Works later without anything else. Who tries again depends on who asked.</summary>
    public bool Again => again;
    /// <summary>Trying again changes nothing until the user does something.</summary>
    public bool Lasting => lasting;
    /// <summary>Nothing got as far as the service.</summary>
    public bool Offline => offline;
}

/// <summary>What became of the old code when a new one was made.</summary>
public enum OldCode { Stopped, Later, ChangedElsewhere }

/// <summary>Keeps one locked copy for all devices that have the same code, at our own small service. It cannot open the copy.</summary>
/// <param name="service">Without it, codes are not offered.</param>
public sealed class CodeSync : IDisposable
{
    private const int MostTries = 4, MostBytes = 7_000_000;
    private readonly SyncVault vault;
    private readonly ISyncData data;
    private readonly Uri? service;
    private readonly HttpClient client;
    private (string Place, EntityTagHeaderValue Version, byte[] Copy)? last;

    /// <summary>Where the service is. While this is empty, codes are not offered. For trying it, one on this computer can be used.</summary>
#if TRY_CODES
    public static Uri? Service => Trying(Environment.GetEnvironmentVariable("DAILYFINDS_SERVICE")) ?? online;
#else
    public static Uri? Service => Trying(Environment.GetEnvironmentVariable("DAILYFINDS_SERVICE"));
#endif
    private static readonly Uri online = new("https://dailyfinds.shaysters.workers.dev/");
    internal static Uri? Trying(string? address) => Uri.TryCreate(address, UriKind.Absolute, out var there) && (there.IsLoopback || there == online) ? there : null;

    public CodeSync(SyncVault vault, ISyncData data, Uri? service, HttpMessageHandler? web = null)
    {
        if (service is { Scheme: not "https", IsLoopback: false }) throw new ArgumentException("The service needs a secure address.", nameof(service));
        (this.vault, this.data, this.service) = (vault, data, service);
        client = new(web ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromMinutes(2), MaxResponseContentBufferSize = MostBytes + 1_000_000 };
        // Cloudflare turns away what does not say what it is.
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DailyFinds");
    }

    public bool Available => service != null;
    public bool Connected => vault.Ways.Code != null;
    /// <summary>The code this device uses, in groups of five.</summary>
    public string? Text => Mine?.ToString();
    /// <summary>The code was changed on another device, and this one needs the new one.</summary>
    public bool Ended => vault.Ways.CodeEnded && Connected;
    internal static string EndedText => Words.Of("The code was changed on another device. Type the new code here.");
    /// <summary>An old code still works, because nobody could tell the service yet.</summary>
    public bool OldWorks => vault.Ways.OldCodes is { Length: > 0 };
    private SyncCode? Mine => SyncCode.Read(vault.Ways.Code);

    /// <summary>Makes a code, and the first copy for it.</summary>
    public async Task Make(CancellationToken c)
    {
        var code = SyncCode.New();
        bool began = await data.Begin(joining: false).ConfigureAwait(false);
        try
        {
            await First(code, c).ConfigureAwait(false);
            Use(code);
        }
        catch when (began && !vault.Ways.Any) { await data.End().ConfigureAwait(false); throw; }
    }

    /// <summary>Uses the code of another device.</summary>
    /// <returns>Null, or why what this device has could not be sent yet.</returns>
    public async Task<Exception?> Join(string text, CancellationToken c)
    {
        if (text.Count(char.IsDigit) != 30) throw new CodeException(Words.Of("The code has 30 digits, in six groups of five."));
        var code = SyncCode.Read(text) ?? throw new CodeException(Words.Of("The code is not right. One or more digits are different. Check it group by group."));
        (EntityTagHeaderValue Version, byte[] Copy)? found;
        try { found = await Download(code, c).ConfigureAwait(false); }
        catch (UnreadableCopyException) { throw Damaged(); }
        var there = found ?? throw new CodeException(Words.Of("Nothing is kept for this code. Open Daily Finds on the device that has it, choose Sync now there, and try again."));
        c.ThrowIfCancellationRequested();
        var before = vault.Ways;
        bool began = await data.Begin(joining: true).ConfigureAwait(false), used = false;
        try
        {
            // As soon as something came in, this device is connected. What it has itself can also go out later.
            await Exchange(code, there, () => { Use(code); used = true; }, c).ConfigureAwait(false);
            // It can have been stopped at the very end.
            c.ThrowIfCancellationRequested();
            return null;
        }
        catch (Exception error) when (used && !c.IsCancellationRequested) { return error; }
        catch when (used)
        {
            // Whoever stops it is not connected.
            vault.Change(ways => ways with { Code = before.Code, CodeEnded = before.CodeEnded, OldCodes = before.OldCodes });
            if (began && !vault.Ways.Any) await data.End().ConfigureAwait(false);
            throw;
        }
        catch (Exception error)
        {
            if (began && !vault.Ways.Any) await data.End().ConfigureAwait(false);
            if (error is UnreadableCopyException) throw Damaged();
            throw;
        }
    }

    // A code in use must never be stopped as an old one.
    private void Use(SyncCode code) => vault.Change(ways => ways with { Code = code.ToString(), CodeEnded = false, OldCodes = Without(ways.OldCodes, code.ToString()) });

    private static string[]? Without(string[]? codes, string text) => codes?.Where(one => one != text).ToArray() is { Length: > 0 } rest ? rest : null;

    public async Task Sync(CancellationToken c)
    {
        await Retire(c).ConfigureAwait(false);
        if (Mine is not { } code) return;
        // Asking again would not change that.
        if (Ended) throw Gone();
        await Exchange(code, await Download(code, c).ConfigureAwait(false), null, c).ConfigureAwait(false);
    }

    /// <summary>Moves everything to a new code, and stops the old one.</summary>
    /// <returns>Whether the old one could be stopped. If not, that is tried again each time.</returns>
    public async Task<OldCode> Change(CancellationToken c)
    {
        if (Mine is not { } old) return OldCode.Stopped;
        // What others put there comes along. A copy that is damaged is no reason to stay with it.
        try { await Exchange(old, await Download(old, c).ConfigureAwait(false), null, c).ConfigureAwait(false); }
        catch (UnreadableCopyException) { }
        var code = SyncCode.New();
        await First(code, c).ConfigureAwait(false);
        // Both at once, so there is never a moment without a code that works.
        vault.Change(ways => ways with { Code = code.ToString(), OldCodes = [.. ways.OldCodes ?? [], old.ToString()] });
        return await Retire(c, old.ToString()).ConfigureAwait(false);
    }

    /// <param name="delete">Also takes away the copy, for when no other device uses it.</param>
    public async Task Disconnect(bool delete, CancellationToken c)
    {
        if (Mine is { } code && delete) (await Send(HttpMethod.Delete, code, "", c, null, HttpStatusCode.NotFound, HttpStatusCode.Gone).ConfigureAwait(false)).Dispose();
        vault.Change(ways => ways with { Code = null, CodeEnded = false });
        last = null;
        await Retire(c).ConfigureAwait(false);
    }

    /// <summary>Puts everything there for the first time, and looks whether it can be read back.</summary>
    private async Task First(SyncCode code, CancellationToken c)
    {
        byte[] copy = await data.Export().ConfigureAwait(false);
        if (!await Upload(code, copy, null, c).ConfigureAwait(false)) throw Strange();
        last = null;
        if (await Download(code, c).ConfigureAwait(false) is not { } there || !there.Copy.AsSpan().SequenceEqual(copy)) throw Strange();
    }

    /// <summary>Stops the codes that were changed for a new one.</summary>
    /// <param name="now">The one that was changed just now. That another one is stopped already says nothing about other devices.</param>
    private async Task<OldCode> Retire(CancellationToken c, string? now = null)
    {
        var became = OldCode.Stopped;
        foreach (string text in vault.Ways.OldCodes ?? [])
        {
            try
            {
                if (SyncCode.Read(text) is { } old)
                {
                    using var answer = await Send(HttpMethod.Post, old, "/replaced", c, null, HttpStatusCode.NotFound, HttpStatusCode.Gone).ConfigureAwait(false);
                    if (answer.StatusCode == HttpStatusCode.Gone && text == now) became = OldCode.ChangedElsewhere;
                }
            }
            catch (CodeException) { return OldCode.Later; }
            vault.Change(ways => ways with { OldCodes = Without(ways.OldCodes, text) });
        }
        return became;
    }

    private async Task Exchange(SyncCode code, (EntityTagHeaderValue Version, byte[] Copy)? there, Action? cameIn, CancellationToken c)
    {
        for (int turn = 1; ; turn++)
        {
            byte[]? next = there is { } copy ? await data.Merge(copy.Copy).ConfigureAwait(false) : await data.Export().ConfigureAwait(false);
            cameIn?.Invoke();
            if (next == null || await Upload(code, next, there?.Version, c).ConfigureAwait(false)) return;
            // Another device was first. Its changes are taken in before trying again.
            if (turn == MostTries) throw new CodeException(Words.Of("Another device is syncing right now."), again: true);
            await Task.Delay(TimeSpan.FromMilliseconds(200 * turn), c).ConfigureAwait(false);
            there = await Download(code, c).ConfigureAwait(false);
        }
    }

    private async Task<(EntityTagHeaderValue Version, byte[] Copy)?> Download(SyncCode code, CancellationToken c)
    {
        var known = last is { } old && old.Place == code.Place ? last : null;
        using var answer = await Send(HttpMethod.Get, code, "", c, request => { if (known is { } copy) request.Headers.IfNoneMatch.Add(copy.Version); }, HttpStatusCode.NotFound, HttpStatusCode.NotModified).ConfigureAwait(false);
        if (answer.StatusCode == HttpStatusCode.NotFound) return null;
        if (answer.StatusCode == HttpStatusCode.NotModified) return known is { } same ? (same.Version, same.Copy) : throw Strange();
        var version = answer.Headers.ETag ?? throw Strange();
        byte[] opened = code.Open(await Guard(() => answer.Content.ReadAsByteArrayAsync(c), c).ConfigureAwait(false));
        last = (code.Place, version, opened);
        return (version, opened);
    }

    /// <returns>False when another device changed it in the meantime.</returns>
    private async Task<bool> Upload(SyncCode code, byte[] copy, EntityTagHeaderValue? over, CancellationToken c)
    {
        byte[] locked = code.Lock(copy);
        if (locked.Length > MostBytes) throw TooMuch();
        using var answer = await Send(HttpMethod.Put, code, "", c, request =>
        {
            request.Content = new ByteArrayContent(locked);
            request.Content.Headers.ContentType = new("application/octet-stream");
            if (over == null) request.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Any); else request.Headers.IfMatch.Add(over);
        }, HttpStatusCode.PreconditionFailed).ConfigureAwait(false);
        if (answer.StatusCode == HttpStatusCode.PreconditionFailed) return false;
        last = (code.Place, answer.Headers.ETag ?? throw Strange(), copy);
        return true;
    }

    private async Task<HttpResponseMessage> Send(HttpMethod method, SyncCode code, string what, CancellationToken c, Action<HttpRequestMessage>? with, params HttpStatusCode[] also)
    {
        using var request = new HttpRequestMessage(method, new Uri(service ?? throw new CodeException(Words.Of("This copy of Daily Finds cannot use sync codes.")), $"v1/{code.Place}{what}"));
        request.Headers.Authorization = new("Bearer", code.Pass);
        with?.Invoke(request);
        var answer = await Guard(() => client.SendAsync(request, c), c).ConfigureAwait(false);
        if (answer.IsSuccessStatusCode || also.Contains(answer.StatusCode)) return answer;
        using (answer)
        {
            if (answer.StatusCode == HttpStatusCode.Gone && code.ToString() == vault.Ways.Code) vault.Change(ways => ways with { CodeEnded = true });
            throw answer.StatusCode switch
            {
                HttpStatusCode.Gone => Gone(),
                HttpStatusCode.RequestEntityTooLarge => TooMuch(),
                HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError => new CodeException(Words.Of("The service for sync codes is busy."), again: true),
                _ => Strange()
            };
        }
    }

    private static async Task<T> Guard<T>(Func<Task<T>> work, CancellationToken c)
    {
        try { return await work().ConfigureAwait(false); }
        catch (Exception error) when (error is HttpRequestException || error is OperationCanceledException && !c.IsCancellationRequested)
        {
            throw new CodeException(Words.Of("The service for sync codes could not be reached. Check your internet connection."), offline: true);
        }
    }

    private static CodeException Damaged() => new(Words.Of("The copy for this code could not be read. Make a new code on the device that has it, and type that one here."));
    private static CodeException Gone() => new(EndedText, lasting: true);
    private static CodeException TooMuch() => new(Words.Of("You have saved more than fits with a sync code. Use another way to sync."), lasting: true);
    private static CodeException Strange() => new(Words.Of("The service for sync codes gave an answer that Daily Finds does not understand."), again: true);

    public void Dispose() => client.Dispose();
}
