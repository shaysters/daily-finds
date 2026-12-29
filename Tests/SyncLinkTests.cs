using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace DailyFinds;

public class SyncLinkTests
{
    private static readonly TimeSpan Short = TimeSpan.FromSeconds(5);

    private static async Task<(TcpClient Host, TcpClient Join)> Wire()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var join = new TcpClient();
        var coming = listener.AcceptTcpClientAsync();
        await join.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
        return (await coming, join);
    }

    private static async Task<(SyncLink Host, SyncLink Join)> Links(TimeSpan? patience = null)
    {
        var (host, join) = await Wire();
        return (new(host.GetStream(), true, patience ?? Short), new(join.GetStream(), false, patience ?? Short));
    }

    [Fact]
    public async Task TheRightNumberConnectsAndTheKeyWorksNextTime()
    {
        var (host, join) = await Links();
        using (host) using (join)
        {
            byte[][] keys = await Task.WhenAll(host.Pair("012301", default), join.Pair("012301", default));
            Assert.Equal(keys[0], keys[1]);
            Assert.Equal(SyncLink.KeySize, keys[0].Length);
            byte[] large = RandomNumberGenerator.GetBytes(3_000_000);
            byte[][] got = await Task.WhenAll(host.Swap(large, default), join.Swap([7], default));
            Assert.Equal([7], got[0]);
            Assert.Equal(large, got[1]);

            var (again, back) = await Links();
            using (again) using (back)
            {
                await Task.WhenAll(again.Open(keys[0], default), back.Open(keys[1], default));
                got = await Task.WhenAll(again.Swap([1], default), back.Swap([], default));
                Assert.Equal([], got[0]);
                Assert.Equal([1], got[1]);
            }
        }
    }

    [Theory]
    [InlineData("012345", "012344")]
    [InlineData("000000", "999999")]
    [InlineData("524288", "000000")]
    public async Task AWrongNumberIsRefusedOnBothSides(string shown, string typed)
    {
        var (host, join) = await Links(TimeSpan.FromSeconds(1));
        var one = Closing(host, host.Pair(shown, default));
        var other = Closing(join, join.Pair(typed, default));
        await Assert.ThrowsAnyAsync<Exception>(() => one);
        await Assert.ThrowsAnyAsync<Exception>(() => other);
        Assert.IsType<SyncRefusedException>(one.Exception!.InnerException);
        Assert.IsType<SyncRefusedException>(other.Exception!.InnerException);
    }

    private static async Task Closing(SyncLink link, Task work) { using (link) await work; }

    [Fact]
    public async Task AnotherKeyIsRefused()
    {
        var (host, join) = await Links();
        using (host) using (join)
        {
            var one = host.Open(new byte[32], default);
            var other = join.Open([.. new byte[31], 1], default);
            await Assert.ThrowsAsync<SyncRefusedException>(() => one);
            await Assert.ThrowsAsync<SyncRefusedException>(() => other);
        }
    }

    [Fact]
    public async Task SomeoneInBetweenCannotReadOrChangeIt()
    {
        var (host, middleA) = await Wire();
        var (middleB, join) = await Wire();
        using var one = new SyncLink(host.GetStream(), true, Short);
        using var other = new SyncLink(join.GetStream(), false, Short);
        var seen = new MemoryStream();
        long passed = 0;
        async Task Pass(NetworkStream from, NetworkStream to, bool change)
        {
            byte[] part = new byte[4096];
            try
            {
                for (int read; (read = await from.ReadAsync(part)) > 0;)
                {
                    // Everything up to the last message goes through as it is.
                    if (change && Interlocked.Read(ref passed) == 1) part[read - 1] ^= 1;
                    lock (seen) seen.Write(part, 0, read);
                    await to.WriteAsync(part.AsMemory(0, read));
                }
            }
            catch (Exception error) when (error is IOException or ObjectDisposedException) { }
        }
        _ = Pass(middleA.GetStream(), middleB.GetStream(), true);
        _ = Pass(middleB.GetStream(), middleA.GetStream(), false);
        await Task.WhenAll(one.Pair("123402", default), other.Pair("123402", default));
        byte[] plain = "a very private note that is easy to find"u8.ToArray();
        await Task.WhenAll(one.Swap(plain, default), other.Swap(plain, default));
        Assert.Equal(-1, seen.ToArray().AsSpan().IndexOf(plain));
        Interlocked.Exchange(ref passed, 1);
        var hostSide = one.Swap(plain, default);
        await Assert.ThrowsAsync<SyncRefusedException>(() => other.Swap(plain, default));
        await hostSide;
        middleA.Dispose(); middleB.Dispose();
    }

    /// <summary>They pass on every promise as it is. Only the keys of the connection, which are part of each promise, give them away.</summary>
    [Fact]
    public async Task SomeoneInBetweenWithTheirOwnKeysIsRefused()
    {
        var (host, middleA) = await Wire();
        var (middleB, join) = await Wire();
        Task[] both = [Closing(new(host.GetStream(), true, Short), "123403"), Closing(new(join.GetStream(), false, Short), "123403")];
        await Task.WhenAll(Greet(middleA.GetStream()), Greet(middleB.GetStream()));
        long passed = 0;
        _ = Task.WhenAll(Pass(middleA, middleB), Pass(middleB, middleA));
        foreach (var task in both) await Assert.ThrowsAsync<SyncRefusedException>(() => task);
        // At the very first bit. Any later, and they could finish it with keys of their own.
        Assert.InRange(Interlocked.Read(ref passed), 1, 4 * 32);

        async Task Pass(TcpClient from, TcpClient to)
        {
            byte[] part = new byte[4096];
            try
            {
                for (int read; (read = await from.GetStream().ReadAsync(part)) > 0;)
                {
                    Interlocked.Add(ref passed, read);
                    await to.GetStream().WriteAsync(part.AsMemory(0, read));
                }
            }
            catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException) { }
            to.Close();
        }
    }

    private static async Task Closing(SyncLink link, string number) { using (link) await link.Pair(number, default); }

    /// <summary>What a stranger sends first.</summary>
    private static async Task Greet(Stream stream)
    {
        using var own = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var point = own.ExportParameters(false).Q;
        byte[] mine = [.. "DailyFinds 1"u8, .. point.X!, .. point.Y!];
        await stream.WriteAsync(mine);
        await stream.ReadExactlyAsync(new byte[mine.Length]);
    }

    /// <summary>Each try tells a stranger a bit more, on either side.</summary>
    [Theory]
    [InlineData(true, "123404")]
    [InlineData(false, "123405")]
    public async Task ANumberIsNeverUsedTwice(bool host, string number)
    {
        var (one, other) = await Wire();
        var first = Closing(new(one.GetStream(), host, Short), number);
        await Greet(other.GetStream());
        await other.GetStream().WriteAsync(new byte[32]);
        if (host) await other.GetStream().WriteAsync(new byte[32]);
        await Task.Delay(100);
        other.Dispose();
        await Assert.ThrowsAnyAsync<Exception>(() => first);

        var (again, watching) = await Wire();
        using (watching)
        {
            await Assert.ThrowsAsync<SyncRefusedException>(() => Closing(new(again.GetStream(), host, Short), number));
            Assert.Equal(0, await watching.GetStream().ReadAsync(new byte[1]));
        }
    }

    [Fact]
    public async Task AConnectionThatNeverStartedDoesNotUseUpTheNumber()
    {
        var (one, other) = await Wire();
        other.Dispose();
        await Assert.ThrowsAnyAsync<Exception>(() => Closing(new(one.GetStream(), false, Short), "123406"));
        var (host, join) = await Links();
        await Task.WhenAll(Closing(host, "123406"), Closing(join, "123406"));
    }

    [Fact]
    public async Task AStrangerCannotFillTheMemory()
    {
        var (one, other) = await Wire();
        using (other) using (var link = new SyncLink(one.GetStream(), true, Short))
        {
            var open = link.Open(new byte[32], default);
            await Greet(other.GetStream());
            await other.GetStream().WriteAsync(new byte[] { 7, 0, 0, 0 });
            // It does not wait for the rest of it.
            await Assert.ThrowsAsync<InvalidDataException>(() => open.WaitAsync(TimeSpan.FromSeconds(2)));
        }
    }

    [Fact]
    public async Task ASlowStrangerCannotHoldItForLong()
    {
        var (one, other) = await Wire();
        using (other) using (var link = new SyncLink(one.GetStream(), true, Short) { MeetingLimit = TimeSpan.FromMilliseconds(400) })
        {
            var pair = link.Pair("123407", default);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 40 && !pair.IsCompleted; i++) { await other.GetStream().WriteAsync(new byte[1]); await Task.Delay(50); }
            await Assert.ThrowsAsync<TimeoutException>(() => pair);
            Assert.True(watch.ElapsedMilliseconds < 1500, watch.ElapsedMilliseconds + " ms");
        }
    }

    [Fact]
    public async Task StoppingItYourselfIsNotATimeout()
    {
        var (one, other) = await Wire();
        using (other) using (var link = new SyncLink(one.GetStream(), true, Short) { MeetingLimit = Short })
        {
            using var stop = new CancellationTokenSource(50);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => link.Pair("123408", stop.Token));
        }
    }

    [Fact]
    public async Task SomethingElseOrSilenceEndsQuickly()
    {
        var (host, join) = await Wire();
        using (var link = new SyncLink(host.GetStream(), true, Short))
        {
            await join.GetStream().WriteAsync(new byte[500]);
            await Assert.ThrowsAsync<InvalidDataException>(() => link.Pair("123456", default));
        }
        join.Dispose();
        var (quiet, silent) = await Wire();
        using (silent) using (var link = new SyncLink(quiet.GetStream(), true, TimeSpan.FromMilliseconds(200))) await Assert.ThrowsAsync<TimeoutException>(() => link.Pair("123456", default));
    }

    [Fact]
    public void TypedNumbersAreForgiving()
    {
        Assert.Equal("012345", SyncLink.Number(" 012-345 "));
        foreach (string wrong in new[] { "", "12345", "1234567", "12345a", "１２３４５６" }) Assert.Null(SyncLink.Number(wrong));
        Assert.Equal(6, SyncLink.NewNumber().Length);
    }
}
