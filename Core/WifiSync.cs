using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;

namespace DailyFinds;

/// <summary>What the ways of syncing need from the app. Each part runs where nothing else is being saved.</summary>
public interface ISyncData
{
    /// <returns>True when syncing was off until now.</returns>
    Task<bool> Begin(bool joining);
    /// <summary>Undoes <see cref="Begin"/> when the connection failed.</summary>
    Task End();
    bool On { get; }
    Task<byte[]> Export();
    /// <param name="received">Asked for once it is its turn, because something newer can have come by then.</param>
    Task Import(Func<byte[]> received);
    /// <summary>Takes in the one copy that all devices share.</summary>
    /// <returns>The copy to put in its place, or null when it can stay.</returns>
    Task<byte[]?> Merge(byte[] copy);
    /// <summary>Takes in what other devices keep, each in a file of its own.</summary>
    /// <param name="own">What this device keeps there, or null when it keeps nothing yet.</param>
    /// <returns>What to keep there instead, or null when it can stay.</returns>
    Task<byte[]?> Merge(IReadOnlyList<byte[]> others, byte[]? own);
}

/// <summary>Where to listen and look. Tests stay on this computer.</summary>
/// <param name="Ports">The first is for one copy on a device. The others are for more copies on the same one.</param>
public sealed record WifiPlaces(IPAddress Own, int[] Ports, Func<IReadOnlyList<IPEndPoint>> Near, Func<IReadOnlyList<IPEndPoint>> All)
{
    private const int MostAddresses = 1024;
    private static readonly int[] Usual = [47826, 47827, 47828];
    public static WifiPlaces Real { get; } = new(IPAddress.Any, Usual, Everyone, Each);

    /// <summary>Only copies on this same computer. For trying the real app without going on the network.</summary>
    public static WifiPlaces Here { get; } = new(IPAddress.Loopback, Usual, Local, Local);
    private static List<IPEndPoint> Local() => [.. Usual.Select(port => new IPEndPoint(IPAddress.Loopback, port))];

    private static IEnumerable<(uint Address, uint Mask)> Networks()
    {
        foreach (var card in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (card.OperationalStatus != OperationalStatus.Up || card.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            foreach (var row in card.GetIPProperties().UnicastAddresses)
                if (row.Address.AddressFamily == AddressFamily.InterNetwork && AtHome(row.Address) && row.PrefixLength is > 0 and < 31) yield return (Number(row.Address), uint.MaxValue << 32 - row.PrefixLength);
        }
    }

    private static List<IPEndPoint> Everyone() =>
        [.. Networks().SelectMany(row => new[] { Address(row.Address | ~row.Mask), Address(row.Address) }).Append(IPAddress.Broadcast).Append(IPAddress.Loopback).Distinct().SelectMany(address => Usual.Select(port => new IPEndPoint(address, port)))];

    /// <summary>Some networks and phones do not pass on a message to everyone, so each address is asked. Never outside the home network.</summary>
    private static List<IPEndPoint> Each() =>
        [.. Networks().Where(row => ~row.Mask <= MostAddresses).SelectMany(row => Enumerable.Range(1, (int)~row.Mask - 1).Select(one => Address(row.Address & row.Mask | (uint)one))).Distinct().Select(address => new IPEndPoint(address, Usual[0]))];

    internal static bool AtHome(IPAddress address) => address.MapToIPv4().GetAddressBytes() is
        [10, ..] or [127, ..] or [192, 168, ..] or [169, 254, ..] or [172, >= 16 and <= 31, ..] or [100, >= 64 and <= 127, ..];

    private static uint Number(IPAddress address) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes());

    private static IPAddress Address(uint number)
    {
        byte[] bytes = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes, number);
        return new(bytes);
    }
}

/// <summary>No device was found, or more than one shows a number.</summary>
public sealed class SyncNotFoundException(string message) : Exception(message);

/// <summary>Syncs devices on the same network while the app is open on both.</summary>
public sealed class WifiSync(SyncVault vault, ISyncData data, string name, WifiPlaces? places = null) : IDisposable
{
    private const byte Pairing = 1, Meeting = 2;
    private const int HeadSize = 17, MostGuests = 8, MostName = 60;
    private static readonly byte[] Question = "DailyFinds who 1"u8.ToArray();
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private sealed record Answer(Guid Id, int Port, string? Name);
    private sealed record Hello(Guid Id, string Name, bool On);
    private sealed record Shown(string Number, TaskCompletionSource<SyncPeer> Done, CancellationToken Stop);

    private readonly WifiPlaces places = places ?? WifiPlaces.Real;
    private readonly Lock gate = new();
    private readonly SemaphoreSlim guests = new(MostGuests);
    private CancellationTokenSource? open;
    private TcpListener? door;
    private UdpClient? ear;
    /// <summary>Where it listens, or listened last.</summary>
    internal int Port { get; private set; }
    private Shown? shown;
    private bool asleep;
    // The newest of each device that still has to be taken in.
    private readonly Dictionary<Guid, byte[]> came = [];
    internal bool Listening { get { lock (gate) return open != null; } }

    /// <summary>A device synced with this one, or was connected to it.</summary>
    public event Action<Guid>? Synced;

    /// <summary>Lets other devices find this one, when there is any to be found by.</summary>
    /// <exception cref="IOException">The network cannot be used.</exception>
    public void Listen()
    {
        lock (gate)
        {
            if (asleep || open != null || vault.Ways.Peers.Length == 0 && shown == null) return;
            foreach (int one in places.Ports)
            {
                var listener = new TcpListener(places.Own, one);
                UdpClient? asked = null;
                try
                {
                    listener.ExclusiveAddressUse = true;
                    listener.Start();
                    asked = new(new IPEndPoint(places.Own, one));
                }
                catch (SocketException) { listener.Dispose(); asked?.Dispose(); continue; }
                Port = one;
                open = new();
                (door, ear) = (listener, asked);
                _ = Welcome(listener, open.Token);
                _ = Reply(asked, open.Token);
                return;
            }
        }
        throw new IOException(Words.Of("The network could not be used. Another program may be in the way."));
    }

    private void Rest()
    {
        lock (gate)
        {
            if (shown == null && vault.Ways.Peers.Length == 0) Shut();
        }
    }

    /// <summary>Is not there for others until it listens again. A number that is showing stays good.</summary>
    internal void Sleep() { lock (gate) { asleep = true; Shut(); } }

    internal void Wake()
    {
        lock (gate) asleep = false;
        Listen();
    }

    // Both are closed right here, or the next time would find its own port taken.
    private void Shut()
    {
        open?.Cancel();
        door?.Dispose();
        ear?.Dispose();
        (open, door, ear) = (null, null, null);
    }

    // ---- The first time ----

    /// <summary>Waits until the number is typed on another device. It is good for one try.</summary>
    public async Task<SyncPeer> Show(string number, CancellationToken c)
    {
        var mine = new Shown(number, new(TaskCreationOptions.RunContinuationsAsynchronously), c);
        lock (gate) shown = mine;
        try
        {
            Listen();
            return await mine.Done.Task.WaitAsync(c).ConfigureAwait(false);
        }
        finally
        {
            lock (gate) if (shown == mine) shown = null;
            Rest();
        }
    }

    /// <summary>Connects with the device that shows this number.</summary>
    public async Task<SyncPeer> Join(string number, CancellationToken c)
    {
        var found = (await Look(thorough: true, answers => answers.Any(answer => answer.Name != null), c).ConfigureAwait(false)).Where(row => row.Answer.Name != null).ToList();
        if (found.Count == 0) throw new SyncNotFoundException(Words.Of("No device that shows a number was found. Check that both are on the same Wi-Fi, and that the number is still showing. If it still is not found, try it the other way round, and show the number here."));
        if (found.Count > 1) throw new SyncNotFoundException(Words.Of("More than one device shows a number now. Close it on the others, and try again."));
        var place = found[0].Place;
        using var client = await Connect(place, Pairing, c).ConfigureAwait(false);
        var peer = await Meet(client, false, number, found[0].Answer.Id, c).ConfigureAwait(false);
        Remember(peer.Id, place);
        // The two are connected already. Listening is tried again at the next sync.
        try { Listen(); } catch (IOException) { }
        return peer;
    }

    private async Task<SyncPeer> Meet(TcpClient client, bool host, string number, Guid expected, CancellationToken c)
    {
        using var link = new SyncLink(client.GetStream(), host, Patience);
        byte[] key = await link.Pair(number, c).ConfigureAwait(false);
        var hello = JsonSerializer.Deserialize<Hello>(await link.Swap(JsonSerializer.SerializeToUtf8Bytes(new Hello(vault.Ways.Id, name, data.On)), c).ConfigureAwait(false));
        if (hello == null || hello.Id != expected || hello.Id == vault.Ways.Id) throw new InvalidDataException("This is another device.");
        // Whoever syncs already keeps their choices. When both are new, the one that shows the number does.
        bool began = await data.Begin(joining: !host || hello.On).ConfigureAwait(false), kept = false;
        try
        {
            var peer = new SyncPeer(hello.Id, Tidy(hello.Name), key);
            await Exchange(link, c).ConfigureAwait(false);
            c.ThrowIfCancellationRequested();
            vault.Change(ways => ways with { Peers = [.. ways.Peers.Where(old => old.Id != peer.Id), peer] });
            kept = true;
            // What the one that joined brought back reaches the other only now.
            await Exchange(link, c).ConfigureAwait(false);
            Synced?.Invoke(peer.Id);
            return peer;
        }
        catch when (kept) { return vault.Ways.Peers.First(peer => peer.Id == hello.Id); }
        catch when (began && !vault.Ways.Any) { await data.End().ConfigureAwait(false); throw; }
    }

    private static string Tidy(string? name)
    {
        string clean = string.Concat((name ?? "").Where(sign => !char.IsControl(sign))).Trim();
        return clean == "" ? Words.Of("Another device") : clean.Length > MostName ? clean[..MostName] : clean;
    }

    // ---- Every other time ----

    /// <param name="thorough">Also asks every address in the network.</param>
    /// <returns>The devices that were found and synced.</returns>
    public async Task<IReadOnlyList<Guid>> SyncAll(bool thorough, CancellationToken c)
    {
        Listen();
        var done = new List<Guid>();
        var missing = new List<SyncPeer>();
        Exception? trouble = null;
        bool refused = false;
        foreach (var peer in vault.Ways.Peers)
            if (IPEndPoint.TryParse(peer.Address ?? "", out var place) && await Try(peer, place).ConfigureAwait(false)) done.Add(peer.Id);
            else missing.Add(peer);
        if (missing.Count > 0)
        {
            var found = await Look(thorough, answers => missing.All(peer => answers.Any(answer => answer.Id == peer.Id)), c).ConfigureAwait(false);
            foreach (var peer in missing)
                foreach (var row in found.Where(row => row.Answer.Id == peer.Id))
                    if (await Try(peer, row.Place).ConfigureAwait(false)) { Remember(peer.Id, row.Place); done.Add(peer.Id); break; }
                    else if (refused) trouble ??= new SyncNotFoundException(Words.Of("{name} is there, but did not let this device in. If it was disconnected there, connect the two again.", peer.Name));
        }
        // Not being there is normal. Being there and not being able to sync is not.
        if (trouble != null) throw trouble;
        return done;

        async Task<bool> Try(SyncPeer peer, IPEndPoint place)
        {
            refused = false;
            try
            {
                using var client = await Connect(place, Meeting, c).ConfigureAwait(false);
                using var link = new SyncLink(client.GetStream(), false, Patience);
                await link.Open(peer.Key, c).ConfigureAwait(false);
                await Exchange(link, c).ConfigureAwait(false);
                Synced?.Invoke(peer.Id);
                return true;
            }
            catch (Exception error) when (error is SyncTooNewException || error is InvalidDataException) { trouble = error; return false; }
            catch (Exception error) when (error is IOException or SocketException or TimeoutException or SyncRefusedException) { refused = error is SyncRefusedException or IOException; return false; }
        }
    }

    public void Forget(Guid id)
    {
        vault.Change(ways => ways with { Peers = [.. ways.Peers.Where(peer => peer.Id != id)] });
        Rest();
    }

    private async Task Exchange(SyncLink link, CancellationToken c)
    {
        byte[] received = await Swap(link, c).ConfigureAwait(false);
        await data.Import(() => received).ConfigureAwait(false);
    }

    private async Task<byte[]> Swap(SyncLink link, CancellationToken c) => await link.Swap(await data.Export().ConfigureAwait(false), c).ConfigureAwait(false);

    /// <summary>An open window can make this wait for hours, and the device can come back meanwhile.</summary>
    private async Task TakeIn(Guid id, byte[] received)
    {
        lock (gate)
        {
            bool waits = came.ContainsKey(id);
            came[id] = received;
            if (waits) return;
        }
        bool taken = false;
        try { await data.Import(() => { lock (gate) { taken = true; came.Remove(id, out var newest); return newest!; } }).ConfigureAwait(false); }
        // After that, what is there belongs to someone else.
        finally { lock (gate) if (!taken) came.Remove(id); }
        Synced?.Invoke(id);
    }

    private void Remember(Guid id, IPEndPoint place) =>
        vault.Change(ways => ways.Peers.All(peer => peer.Id != id || peer.Address == place.ToString()) ? ways : ways with { Peers = [.. ways.Peers.Select(peer => peer.Id == id ? peer with { Address = place.ToString() } : peer)] });

    private async Task<TcpClient> Connect(IPEndPoint place, byte why, CancellationToken c)
    {
        var client = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(c);
            limit.CancelAfter(TimeSpan.FromSeconds(3));
            try
            {
                await client.ConnectAsync(place, limit.Token).ConfigureAwait(false);
                await client.GetStream().WriteAsync((byte[])[why, .. vault.Ways.Id.ToByteArray()], limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!c.IsCancellationRequested) { throw new TimeoutException("The other device did not answer."); }
            return client;
        }
        catch { client.Dispose(); throw; }
    }

    private async Task Welcome(TcpListener listener, CancellationToken c)
    {
        using (listener)
            while (!c.IsCancellationRequested)
            {
                try
                {
                    var client = await listener.AcceptTcpClientAsync(c).ConfigureAwait(false);
                    if (!WifiPlaces.AtHome(((IPEndPoint)client.Client.RemoteEndPoint!).Address) || !guests.Wait(0, c)) { client.Dispose(); continue; }
                    _ = Serve(client, c);
                }
                catch (Exception error) when (error is OperationCanceledException or ObjectDisposedException) { return; }
                catch (SocketException) { try { await Task.Delay(500, c).ConfigureAwait(false); } catch (OperationCanceledException) { return; } }
            }
    }

    private async Task Serve(TcpClient client, CancellationToken c)
    {
        Shown? asked = null;
        (Guid Id, byte[] Copy)? received = null;
        try
        {
            using (client)
            {
                byte[] head = new byte[HeadSize];
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(c))
                {
                    limit.CancelAfter(TimeSpan.FromSeconds(5));
                    await client.GetStream().ReadExactlyAsync(head, limit.Token).ConfigureAwait(false);
                }
                var id = new Guid(head.AsSpan(1));
                if (head[0] == Pairing)
                {
                    lock (gate) (asked, shown) = (shown, null);
                    if (asked == null) return;
                    using var either = CancellationTokenSource.CreateLinkedTokenSource(c, asked.Stop);
                    asked.Done.TrySetResult(await Meet(client, true, asked.Number, id, either.Token).ConfigureAwait(false));
                }
                else if (head[0] == Meeting && vault.Ways.Peers.FirstOrDefault(peer => peer.Id == id) is { } peer)
                {
                    using var link = new SyncLink(client.GetStream(), true, Patience);
                    await link.Open(peer.Key, c).ConfigureAwait(false);
                    received = (id, await Swap(link, c).ConfigureAwait(false));
                }
            }
        }
        // Whatever a guest does, the others can still come in.
        catch (Exception error) { asked?.Done.TrySetException(error); }
        finally { guests.Release(); }
        if (received is not var (from, copy)) return;
        try { await TakeIn(from, copy).ConfigureAwait(false); }
        // The next sync brings it again.
        catch (Exception) { }
    }

    // ---- Finding each other ----

    private async Task Reply(UdpClient socket, CancellationToken c)
    {
        using (socket)
            while (!c.IsCancellationRequested)
            {
                try
                {
                    var asked = await socket.ReceiveAsync(c).ConfigureAwait(false);
                    if (!asked.Buffer.AsSpan().SequenceEqual(Question) || !WifiPlaces.AtHome(asked.RemoteEndPoint.Address)) continue;
                    // The name is told only while someone is waiting to be found by a new device.
                    byte[] answer = JsonSerializer.SerializeToUtf8Bytes(new Answer(vault.Ways.Id, Port, shown == null ? null : name));
                    await socket.SendAsync(answer, asked.RemoteEndPoint, c).ConfigureAwait(false);
                }
                catch (Exception error) when (error is OperationCanceledException or ObjectDisposedException) { return; }
                // Windows reports here that an earlier answer did not arrive.
                catch (SocketException) { try { await Task.Delay(20, c).ConfigureAwait(false); } catch (OperationCanceledException) { return; } }
            }
    }

    private async Task<List<(Answer Answer, IPEndPoint Place)>> Look(bool thorough, Func<IEnumerable<Answer>, bool> enough, CancellationToken c)
    {
        var found = new List<(Answer Answer, IPEndPoint Place)>();
        using var socket = new UdpClient(new IPEndPoint(places.Own, 0)) { EnableBroadcast = true };
        await Ask(places.Near(), TimeSpan.FromSeconds(1.5)).ConfigureAwait(false);
        if (thorough && !enough(found.Select(row => row.Answer))) await Ask(places.All(), TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        return found;

        async Task Ask(IReadOnlyList<IPEndPoint> whom, TimeSpan wait)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(c);
            limit.CancelAfter(wait);
            var hearing = Hear(limit.Token);
            for (int one = 0; one < whom.Count && !limit.IsCancellationRequested; one++)
            {
                try { await socket.SendAsync(Question, whom[one], limit.Token).ConfigureAwait(false); }
                catch (Exception error) when (error is SocketException or OperationCanceledException) { }
                if (one % 32 == 31) await Task.Delay(10, c).ConfigureAwait(false);
            }
            await hearing.ConfigureAwait(false);
            c.ThrowIfCancellationRequested();
        }

        async Task Hear(CancellationToken until)
        {
            while (!until.IsCancellationRequested)
            {
                try
                {
                    var heard = await socket.ReceiveAsync(until).ConfigureAwait(false);
                    if (!WifiPlaces.AtHome(heard.RemoteEndPoint.Address) || JsonSerializer.Deserialize<Answer>(heard.Buffer) is not { Port: > 0 and < 65536 } answer
                        || answer.Id == vault.Ways.Id || found.Any(row => row.Answer.Id == answer.Id)) continue;
                    found.Add((answer, new(heard.RemoteEndPoint.Address, answer.Port)));
                    // A moment more for a second one, which would make it unclear which is meant.
                    if (enough(found.Select(row => row.Answer))) { await Task.WhenAny(Task.Delay(150, until)).ConfigureAwait(false); if (socket.Available == 0) return; }
                }
                catch (Exception error) when (error is OperationCanceledException or ObjectDisposedException) { return; }
                catch (Exception error) when (error is SocketException or JsonException) { }
            }
        }
    }

    public void Dispose()
    {
        lock (gate) Shut();
    }
}
