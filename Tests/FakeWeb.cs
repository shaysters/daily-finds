using System.Net;

namespace DailyFinds;

/// <summary>Answers requests from recorded files, matched by part of the address.</summary>
internal sealed class FakeWeb : HttpMessageHandler
{
    private readonly List<(string Part, Func<HttpResponseMessage> Answer)> answers = [];
    internal List<string> Asked { get; } = [];
    internal Action? OnRequest = null;
    /// <summary>It takes every question and never answers.</summary>
    internal bool Silent { get; set; }

    internal FakeWeb File(string part, string name) => Text(part, System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Recorded", name + ".json")));

    internal FakeWeb Text(string part, string body, HttpStatusCode status = HttpStatusCode.OK, params (string, string)[] headers) => Add(part, () =>
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(body) };
        foreach (var (name, value) in headers) response.Headers.Add(name, value);
        return response;
    });

    internal FakeWeb Add(string part, Func<HttpResponseMessage> answer) { answers.Add((part, answer)); return this; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken c)
    {
        string address = request.RequestUri!.AbsoluteUri;
        lock (Asked) Asked.Add(address);
        OnRequest?.Invoke();
        if (Silent) await Task.Delay(Timeout.Infinite, c);
        var match = answers.FirstOrDefault(answer => address.Contains(answer.Part));
        return match.Answer?.Invoke() ?? new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") };
    }
}

/// <summary>A clock where waiting takes no real time but moves the clock on.</summary>
internal sealed class FastClock(DateTimeOffset start) : TimeProvider
{
    private readonly Lock gate = new();
    private DateTimeOffset now = start;
    private long passed;
    internal FastClock() : this(new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero)) { }
    internal void Set(DateTimeOffset next) { lock (gate) now = next; }
    public override DateTimeOffset GetUtcNow() { lock (gate) return now; }
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    // Time that really went by, which setting the clock does not change.
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() { lock (gate) return passed; }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan due, TimeSpan period)
    {
        if (due >= TimeSpan.Zero)
        {
            lock (gate) { now += due; passed += due.Ticks; }
            ThreadPool.QueueUserWorkItem(_ => callback(state));
        }
        return new Done();
    }

    private sealed class Done : ITimer
    {
        public bool Change(TimeSpan due, TimeSpan period) => true;
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
