using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace DailyFinds;

/// <summary>Whole devices that find each other, only inside this computer, with a pretend Dropbox and a pretend Google.</summary>
public abstract class SyncDevices : IDisposable
{
    // Below the numbers that Linux gives to any program, which begin at 32768.
    private protected static int nextPort = 20_000 + Random.Shared.Next(10_000);
    private protected readonly int[] ports = [Interlocked.Increment(ref nextPort), Interlocked.Increment(ref nextPort), Interlocked.Increment(ref nextPort)];
    private protected readonly List<Device> made = [];
    private protected readonly PretendDropbox cloud = new();
    private protected readonly PretendGoogle google = new();
    private protected readonly PretendService service = new();
    private protected readonly Clock clock = new();
    private protected static readonly GenreCatalogue Genres = new([new("g1", "dream pop", "Rock", [], 100, null)]);

    private protected sealed class Clock : TimeProvider
    {
        internal TimeSpan By;
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + By;
    }

    private protected sealed class Device : IDisposable
    {
        internal readonly TempFolder Folder = new();
        internal readonly string Name;
        private readonly WifiPlaces places;
        private readonly PretendDropbox cloud;
        private readonly PretendGoogle google;
        private readonly Clock clock;
        private readonly GoogleApp? app;
        private readonly IGooglePhone? phone;
        private readonly PretendService service;
        // Stands in for the thread of the window: one thing at a time.
        private readonly SemaphoreSlim window = new(1);
        internal Library Library;
        internal DayService Days;
        internal SyncVault Vault;
        internal Syncing Syncing;
        internal bool Busy;

        internal Device(string name, WifiPlaces places, PretendDropbox cloud, PretendGoogle google, Clock clock, GoogleApp? app, PretendService service, IGooglePhone? phone = null)
        {
            (Name, this.places, this.cloud, this.google, this.clock, this.app, this.phone, this.service) = (name, places, cloud, google, clock, app, phone, service);
            Restart();
        }

        [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(Library), nameof(Days), nameof(Vault), nameof(Syncing))]
        internal void Restart()
        {
            Syncing?.Dispose();
            Library = new(Folder.Path);
            Days = new(Library, null!, Genres, clock);
            Vault = new(Folder.Path, Turn, Turn);
            Syncing = new(Library, Days, Vault, Window, Name, clock, places, new Pass(cloud, google, service), app, phone, PretendService.Address);
        }

        private static byte[] Turn(byte[] bytes) => [.. bytes.Select(one => (byte)(one ^ 0x5A))];

        private async Task Window(Action work, bool whenFree)
        {
            while (whenFree && Volatile.Read(ref Busy)) await Task.Delay(20);
            await window.WaitAsync();
            try { work(); }
            finally { window.Release(); }
        }

        internal void Save(string id, string note = "") => Library.Keep(Sample.Pick(id: id), Days.Today, note);
        internal string Finds => string.Join(' ', Library.Finds.Select(find => find.Pick.Id + (find.Note == "" ? "" : "=" + find.Note)).Order());
        public void Dispose() { Syncing.Dispose(); Folder.Dispose(); }
    }

    /// <summary>Lets several devices use the same pretend Dropbox and Google.</summary>
    private protected sealed class Pass(PretendDropbox cloud, PretendGoogle google, PretendService service) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken c) =>
            request.RequestUri!.Host == PretendService.Address.Host ? service.Answer(request, c) : request.RequestUri!.Host.EndsWith(".googleapis.com", StringComparison.Ordinal) ? google.Answer(request) : cloud.Answer(request);
    }

    private protected sealed class PretendDropbox
    {
        internal byte[]? File;
        internal int Rev, Uploads;
        internal bool Offline, Ended;
        /// <summary>Makes every answer wait.</summary>
        internal TaskCompletionSource? Hold;
        internal Action? BeforeUpload;
        internal readonly ConcurrentBag<string> Asked = [];
        private readonly Lock gate = new();

        internal async Task<HttpResponseMessage> Answer(HttpRequestMessage request)
        {
            if (Hold is { } hold) { Asked.Add("held"); await hold.Task; }
            if (Offline) throw new HttpRequestException("offline");
            string path = request.RequestUri!.AbsolutePath, arg = request.Headers.TryGetValues("Dropbox-API-Arg", out var values) ? values.First() : "";
            byte[] body = request.Content == null ? [] : await request.Content.ReadAsByteArrayAsync();
            Asked.Add(path);
            if (path == "/oauth2/token")
            {
                string form = Encoding.UTF8.GetString(body);
                if (form.Contains("client_secret") || !form.Contains("client_id=")) return new(HttpStatusCode.InternalServerError);
                if (Ended || form.Contains("code=wrong")) return Say(HttpStatusCode.BadRequest, """{"error":"invalid_grant"}""");
                return Say(HttpStatusCode.OK, form.Contains("grant_type=authorization_code") && form.Contains("code_verifier=") ? """{"access_token":"a","expires_in":14400,"refresh_token":"r"}""" : """{"access_token":"a","expires_in":14400}""");
            }
            if (request.Headers.Authorization?.Parameter != "a") return new(HttpStatusCode.Unauthorized);
            if (path == "/2/auth/token/revoke") return Say(HttpStatusCode.OK, "null");
            if (path == "/2/files/upload") { var before = BeforeUpload; BeforeUpload = null; before?.Invoke(); }
            lock (gate)
            {
                if (path == "/2/files/download")
                {
                    if (File == null) return Say(HttpStatusCode.Conflict, """{"error_summary":"path/not_found/."}""");
                    var answer = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(File) };
                    answer.Headers.Add("Dropbox-API-Result", $$"""{"rev":"{{Rev}}"}""");
                    return answer;
                }
                var mode = JsonDocument.Parse(arg).RootElement.GetProperty("mode");
                bool fits = mode.ValueKind == JsonValueKind.String ? File == null : mode.GetProperty("update").GetString() == Rev.ToString();
                if (!fits) return Say(HttpStatusCode.Conflict, """{"error_summary":"path/conflict/file/."}""");
                (File, Rev, Uploads) = (body, Rev + 1, Uploads + 1);
                return Say(HttpStatusCode.OK, $$"""{"rev":"{{Rev}}"}""");
            }
        }

        private static HttpResponseMessage Say(HttpStatusCode code, string text) => new(code) { Content = new StringContent(text) };
    }

    /// <summary>The service for sync codes. With DAILYFINDS_SERVICE, everything goes to the real one that runs on this computer.</summary>
    private protected sealed class PretendService
    {
        private static readonly string? Real = Environment.GetEnvironmentVariable("DAILYFINDS_SERVICE");
        internal static readonly Uri Address = new(Real ?? "https://codes.example/");
        private static readonly HttpClient there = new(new SocketsHttpHandler { UseCookies = false });
        private readonly Dictionary<string, (string Pass, string Version, byte[]? Copy)> kept = [];
        private readonly string who = $"10.{Random.Shared.Next(256)}.{Random.Shared.Next(256)}.{Random.Shared.Next(256)}";
        private readonly Lock gate = new();
        private int last;
        internal bool Offline, Busy, LoseAnswer, LoseReplaced;
        internal int Most = 7_000_000;
        internal Action? BeforeUpload, BeforeReplace;
        /// <summary>Which request does not get there, by its kind.</summary>
        internal string? Stop;
        internal readonly ConcurrentQueue<string> Asked = [];
        internal readonly ConcurrentQueue<byte[]> Sent = [];

        internal void Damage() { lock (gate) foreach (var (place, row) in kept.ToArray()) kept[place] = (row.Pass, $"\"v{++last}\"", [.. row.Copy!.Select((one, at) => at == 40 ? (byte)(one ^ 1) : one)]); }

        internal async Task<HttpResponseMessage> Answer(HttpRequestMessage request, CancellationToken c)
        {
            string way = request.Method.Method + (request.RequestUri!.AbsolutePath.EndsWith("/replaced", StringComparison.Ordinal) ? " replaced" : "");
            Asked.Enqueue(way);
            Assert.NotEmpty(request.Headers.UserAgent);
            if (Offline || Stop == way) throw new HttpRequestException("offline");
            if (Busy) return new(HttpStatusCode.TooManyRequests);
            byte[] body = request.Content == null ? [] : await request.Content.ReadAsByteArrayAsync(c);
            if (way == "PUT") { Sent.Enqueue(body); var before = BeforeUpload; BeforeUpload = null; before?.Invoke(); }
            if (way == "POST replaced") { var before = BeforeReplace; BeforeReplace = null; before?.Invoke(); }
            if (body.Length > Most) return new(HttpStatusCode.RequestEntityTooLarge);
            HttpResponseMessage answer;
            if (Real != null)
            {
                using var same = new HttpRequestMessage(request.Method, request.RequestUri) { Content = request.Content == null ? null : new ByteArrayContent(body) };
                foreach (var (name, values) in request.Headers) same.Headers.TryAddWithoutValidation(name, values);
                // Only on this computer can a test say who it is.
                if (Address.IsLoopback) same.Headers.TryAddWithoutValidation("CF-Connecting-IP", who);
                answer = await there.SendAsync(same, c);
            }
            else lock (gate) answer = Own(way, request, body);
            if (LoseAnswer && way == "PUT") { LoseAnswer = false; throw new HttpRequestException("lost"); }
            if (LoseReplaced && way == "POST replaced") { LoseReplaced = false; throw new HttpRequestException("lost"); }
            return answer;
        }

        private HttpResponseMessage Own(string way, HttpRequestMessage request, byte[] body)
        {
            string place = request.RequestUri!.AbsolutePath.Split('/')[2], pass = request.Headers.Authorization!.Parameter!;
            string over = request.Headers.IfMatch.ToString(), none = request.Headers.IfNoneMatch.ToString();
            if (!kept.TryGetValue(place, out var row) && way == "POST replaced") { kept[place] = (pass, "", null); return new(HttpStatusCode.NoContent); }
            if (row.Pass == null) return way != "PUT" ? new(HttpStatusCode.NotFound) : none != "*" ? new(HttpStatusCode.PreconditionFailed) : Keep();
            if (row.Pass != pass) return new(HttpStatusCode.Unauthorized);
            if (row.Copy == null) return new(HttpStatusCode.Gone);
            if (way == "POST replaced") { kept[place] = (pass, "", null); return new(HttpStatusCode.NoContent); }
            if (way == "DELETE") { kept.Remove(place); return new(HttpStatusCode.NoContent); }
            if (way == "GET") return none == row.Version ? new(HttpStatusCode.NotModified) : Tagged(row.Version, row.Copy);
            return none == "*" || over != row.Version ? new(HttpStatusCode.PreconditionFailed) : Keep();
            HttpResponseMessage Keep() { string version = $"\"v{++last}\""; kept[place] = (pass, version, body); return Tagged(version, []); }
            static HttpResponseMessage Tagged(string version, byte[] copy) { var answer = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(copy) }; answer.Headers.ETag = new(version); return answer; }
        }
    }

    /// <summary>One account at Google, with the app's hidden folder.</summary>
    private protected sealed class PretendGoogle
    {
        internal const string Secret = "pretend-secret";
        internal sealed record Kept(string Id, string Name, byte[] Bytes, DateTimeOffset At);
        internal readonly List<Kept> Files = [];
        internal int Uploads, Downloads;
        internal bool Offline, Ended, Full, Unticked, TurnedOff;
        internal Action? BeforeUpload;
        /// <summary>What Google says the time is.</summary>
        internal DateTimeOffset? Now;
        private readonly Dictionary<string, (string? Id, string Name)> uploading = [];
        private readonly Lock gate = new();
        private int last;

        internal async Task<HttpResponseMessage> Answer(HttpRequestMessage request)
        {
            if (Offline) throw new HttpRequestException("offline");
            var uri = request.RequestUri!;
            string path = uri.AbsolutePath, query = Uri.UnescapeDataString(uri.Query), way = request.Method.Method;
            byte[] body = request.Content == null ? [] : await request.Content.ReadAsByteArrayAsync();
            if (uri.Host == "oauth2.googleapis.com")
            {
                string form = Encoding.UTF8.GetString(body);
                if (path != "/token") return new(HttpStatusCode.NotFound);
                if (form.Contains("client_id=123-abc") ? form.Contains("client_secret") : !form.Contains("client_secret=" + Secret)) return Say(HttpStatusCode.BadRequest, """{"error":"invalid_request","error_description":"client_secret is missing."}""");
                if (Ended) return Say(HttpStatusCode.BadRequest, """{"error":"invalid_grant"}""");
                if (form.Contains("grant_type=refresh_token")) return Say(HttpStatusCode.OK, """{"access_token":"a","expires_in":3599}""");
                if (!form.Contains("code=good") || !form.Contains("code_verifier=") || !form.Contains(form.Contains("client_id=123-abc") ? "redirect_uri=com.googleusercontent.apps.123-abc%3A%2Fsigned-in" : "redirect_uri=http%3A%2F%2F127.0.0.1%3A")) return Say(HttpStatusCode.BadRequest, """{"error":"invalid_grant"}""");
                string scope = Unticked ? "openid" : "https://www.googleapis.com/auth/drive.appdata";
                return Say(HttpStatusCode.OK, $$"""{"access_token":"a","expires_in":3599,"refresh_token":"g","scope":"{{scope}}"}""");
            }
            if (request.Headers.Authorization?.Parameter != "a") return Say(HttpStatusCode.Unauthorized, "{}");
            if (TurnedOff) return Say(HttpStatusCode.Forbidden, """{"error":{"code":403,"errors":[{"reason":"somethingElse"}]}}""");
            if (path.StartsWith("/upload/") && way != "PUT")
            {
                if (Full) return Say(HttpStatusCode.Forbidden, """{"error":{"code":403,"errors":[{"reason":"storageQuotaExceeded"}]}}""");
                var before = BeforeUpload; BeforeUpload = null; before?.Invoke();
                lock (gate)
                {
                    string? id = way == "PATCH" ? path.Split('/')[^1] : null;
                    if (id != null && Files.All(file => file.Id != id)) return Say(HttpStatusCode.NotFound, "{}");
                    string name = "";
                    if (id == null)
                    {
                        var about = JsonDocument.Parse(body).RootElement;
                        Assert.Equal("appDataFolder", about.GetProperty("parents")[0].GetString());
                        name = about.GetProperty("name").GetString()!;
                    }
                    string place = "u" + ++last;
                    uploading[place] = (id, name);
                    var answer = Say(HttpStatusCode.OK, "");
                    answer.Headers.Location = new("https://www.googleapis.com/upload/drive/v3/files?upload_id=" + place);
                    return answer;
                }
            }
            lock (gate)
            {
                if (way == "PUT")
                {
                    var (id, name) = uploading[query.Split("upload_id=")[1]];
                    int at = Files.FindIndex(file => file.Id == id);
                    var kept = new Kept(id ?? "f" + ++last, at < 0 ? name : Files[at].Name, body, DateTimeOffset.UtcNow);
                    if (at < 0) Files.Add(kept); else Files[at] = kept;
                    Uploads++;
                    return Say(HttpStatusCode.OK, $$"""{"id":"{{kept.Id}}","md5Checksum":"{{Sum(body)}}"}""");
                }
                if (path == "/drive/v3/files")
                {
                    Assert.Contains("spaces=appDataFolder", query);
                    // Two on each page, so all pages have to be read.
                    int from = query.Contains("pageToken=") ? int.Parse(query.Split("pageToken=")[1].Split('&')[0]) : 0;
                    var rows = Files.Skip(from).Take(2).Select(file => new { id = file.Id, name = file.Name, md5Checksum = Sum(file.Bytes), modifiedTime = file.At.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'") });
                    var listed = Say(HttpStatusCode.OK, from + 2 < Files.Count ? JsonSerializer.Serialize(new { files = rows, nextPageToken = (from + 2).ToString() }) : JsonSerializer.Serialize(new { files = rows }));
                    listed.Headers.Date = Now ?? DateTimeOffset.UtcNow;
                    return listed;
                }
                var asked = Files.Find(file => file.Id == path.Split('/')[^1]);
                if (asked == null) return Say(HttpStatusCode.NotFound, "{}");
                if (way == "DELETE") { Files.Remove(asked); return new(HttpStatusCode.NoContent); }
                Assert.Contains("alt=media", query);
                Downloads++;
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(asked.Bytes) };
            }
        }

        private static string Sum(byte[] bytes) => Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(bytes));
        private static HttpResponseMessage Say(HttpStatusCode code, string text) => new(code) { Content = new StringContent(text) };
    }

    /// <summary>Google's own part of a phone, which signs in without a browser.</summary>
    private protected sealed class PretendPhone : IGooglePhone
    {
        internal bool Allowed, SaysNo, Unticked, Lost;
        internal Exception? Fails;
        internal string Pass = "a";
        internal readonly List<string> Said = [];
        public bool Available => !Lost;

        public Task<GooglePass?> Access(bool ask, CancellationToken c)
        {
            Said.Add(ask ? "ask" : "quiet");
            if (Fails != null) throw Fails;
            if (ask && !SaysNo) Allowed = true;
            return Task.FromResult(Allowed ? new GooglePass(Pass, Unticked ? ["openid"] : ["https://www.googleapis.com/auth/drive.appdata"]) : null);
        }

        public Task Refused(string pass) { Said.Add("refused " + pass); Pass = "a"; return Task.CompletedTask; }
    }

    private protected static Dictionary<string, string> Asked(Uri page) => page.Query[1..].Split('&').Select(part => part.Split('=')).ToDictionary(part => part[0], part => Uri.UnescapeDataString(part[1]));

    /// <summary>Stands in for the browser: the user allows it, and Google sends the browser back to the app.</summary>
    private protected static async Task<string> Allow(Uri page, string answer = "code=good")
    {
        Assert.StartsWith("https://accounts.google.com/o/oauth2/v2/auth?", page.AbsoluteUri);
        var asked = Asked(page);
        Assert.Equal(("S256", "https://www.googleapis.com/auth/drive.appdata", "offline"), (asked["code_challenge_method"], asked["scope"], asked["access_type"]));
        Assert.DoesNotContain(PretendGoogle.Secret, page.Query);
        using var browser = new HttpClient();
        return await browser.GetStringAsync($"{asked["redirect_uri"]}/?state={asked["state"]}&{answer}");
    }

    private protected static async Task ConnectGoogle(Device device)
    {
        Task<string>? browser = null;
        await device.Syncing.ConnectGoogle(page => browser = Allow(page), default);
        Assert.Contains("Daily Finds", await browser!);
    }

    private protected Device Make(string name, GoogleApp? app = null, IGooglePhone? phone = null)
    {
        List<IPEndPoint> here = [.. ports.Select(port => new IPEndPoint(IPAddress.Loopback, port))];
        var device = new Device(name, new(IPAddress.Loopback, ports, () => here, () => here), cloud, google, clock, phone != null ? null : app ?? GoogleApp.Desktop(PretendGoogle.Secret), service, phone);
        made.Add(device);
        return device;
    }

    public void Dispose() { foreach (var device in made) device.Dispose(); }

    private protected static async Task Pair(Device shows, Device types, string number = "482910")
    {
        var showing = shows.Syncing.Wifi.Show(number, default);
        await types.Syncing.Wifi.Join(number, default);
        await showing;
    }

    private protected static string Number() => SyncLink.NewNumber();

    private protected static async Task Until(Func<bool> done)
    {
        for (int turn = 0; !done(); turn++) { Assert.True(turn < 400, "This took too long."); await Task.Delay(25); }
    }

    // ---- Wi-Fi ----

    private protected static async Task Connect(Device device)
    {
        var page = device.Syncing.Dropbox.SignIn();
        Assert.StartsWith("https://www.dropbox.com/oauth2/authorize?", page.AbsoluteUri);
        Assert.Contains("code_challenge_method=S256", page.Query);
        await device.Syncing.ConnectDropbox(" good code\r\n", default);
    }
}
