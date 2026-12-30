using System.Buffers.Binary;
using System.Security.Cryptography;

namespace DailyFinds;

/// <summary>The other side is not who it should be, or the number was wrong.</summary>
public sealed class SyncRefusedException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// A locked connection between two devices on the same network.
/// The first time, a six digit number shown on one is typed on the other. As with Bluetooth's passkey entry, both sides commit to one bit
/// of it at a time, and the keys of the connection are part of that. Someone in between, talking to both, gets through once in about 50,000 times,
/// and has one try, because no number is used twice. After that a stored key does it.
/// </summary>
public sealed class SyncLink : IDisposable
{
    public const int Digits = 6, KeySize = 32;
    private const int Bits = 20, NonceSize = 32, MostBytes = 120_000_000;
    private static ReadOnlySpan<byte> Hello => "DailyFinds 1"u8;

    // A failed try tells a stranger part of the number, whichever side they pretended to be.
    private static readonly HashSet<(bool Host, string Number)> Used = [];

    private readonly Stream stream;
    private readonly bool host;
    private readonly TimeSpan patience;
    private AesGcm? sending, receiving;
    private long sent, received;

    /// <param name="patience">How long the other side may be silent.</param>
    public SyncLink(Stream stream, bool host, TimeSpan patience) => (this.stream, this.host, this.patience) = (stream, host, patience);

    public static string NewNumber() => RandomNumberGenerator.GetInt32(1_000_000).ToString("D6");

    /// <summary>What someone typed, with any spaces or dashes, or null when it cannot be right.</summary>
    public static string? Number(string typed)
    {
        string digits = string.Concat(typed.Where(sign => !char.IsWhiteSpace(sign) && sign != '-'));
        return digits.Length == Digits && digits.All(char.IsAsciiDigit) ? digits : null;
    }

    /// <summary>How long getting to know each other may take in all.</summary>
    public TimeSpan MeetingLimit { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>The first meeting. A number may be used once: after any failure, show a new one.</summary>
    /// <returns>The key for the next times. Keep it after the first <see cref="Swap"/>, and let people pair again: when the connection breaks at the very end, only one side has it.</returns>
    /// <exception cref="SyncRefusedException">The number was not the same, or was used before.</exception>
    public Task<byte[]> Pair(string number, CancellationToken c) => Limited(token => PairNow(number, token), c);

    private async Task<byte[]> PairNow(string number, CancellationToken c)
    {
        lock (Used) if (Used.Contains((host, number))) throw UsedBefore();
        int code = int.Parse(number, System.Globalization.CultureInfo.InvariantCulture);
        var (secret, keys) = await Meet(c).ConfigureAwait(false);
        lock (Used) if (!Used.Add((host, number))) throw UsedBefore();
        try { await Compare(code, keys, c).ConfigureAwait(false); }
        // The one who shows the number notices first that it is wrong, and stops.
        catch (IOException error) when (!host) { throw new SyncRefusedException("The number was probably not the same.", error); }
        Lock(secret, keys, []);
        byte[] kept = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, KeySize, SHA256.HashData(keys), "kept"u8.ToArray());
        await Prove(c).ConfigureAwait(false);
        return kept;
    }

    private static SyncRefusedException UsedBefore() => new("This number was used before. A new one is needed.");

    private async Task Compare(int code, byte[] keys, CancellationToken c)
    {
        for (int turn = 0; turn < Bits; turn++)
        {
            byte bit = (byte)(code >> turn & 1);
            byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize), mine = Promise(nonce, host, keys, turn, bit), theirs, opened;
            if (host)
            {
                // The one who joins always goes first, so the one who shows the number gives nothing away.
                theirs = await Read(NonceSize, c).ConfigureAwait(false);
                await Write(mine, c).ConfigureAwait(false);
                Same(theirs, Promise(opened = await Read(NonceSize, c).ConfigureAwait(false), false, keys, turn, bit));
                await Write(nonce, c).ConfigureAwait(false);
            }
            else
            {
                await Write(mine, c).ConfigureAwait(false);
                theirs = await Read(NonceSize, c).ConfigureAwait(false);
                await Write(nonce, c).ConfigureAwait(false);
                Same(theirs, Promise(opened = await Read(NonceSize, c).ConfigureAwait(false), true, keys, turn, bit));
            }
        }
    }

    /// <summary>Every later time, with the key from the first.</summary>
    /// <exception cref="SyncRefusedException">The other side does not have that key.</exception>
    public Task Open(byte[] kept, CancellationToken c) => Limited(token => OpenNow(kept, token), c);

    private async Task<int> OpenNow(byte[] kept, CancellationToken c)
    {
        var (secret, keys) = await Meet(c).ConfigureAwait(false);
        Lock(secret, keys, kept);
        await Prove(c).ConfigureAwait(false);
        return 0;
    }

    // Patience alone starts again with every byte.
    private async Task<T> Limited<T>(Func<CancellationToken, Task<T>> work, CancellationToken c)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(c);
        limit.CancelAfter(MeetingLimit);
        try { return await work(limit.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!c.IsCancellationRequested) { throw new TimeoutException("The other device took too long."); }
    }

    /// <summary>Sends what is here and gets what is there, at the same time.</summary>
    public async Task<byte[]> Swap(byte[] mine, CancellationToken c)
    {
        var sending = Send(mine, c);
        byte[] theirs;
        try { theirs = await Receive(c).ConfigureAwait(false); }
        catch { _ = sending.ContinueWith(task => task.Exception, TaskScheduler.Default); throw; }
        await sending.ConfigureAwait(false);
        return theirs;
    }

    private async Task<(byte[] Secret, byte[] Keys)> Meet(CancellationToken c)
    {
        using var own = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var point = own.ExportParameters(false).Q;
        byte[] mine = [.. Hello, .. point.X!, .. point.Y!];
        await Write(mine, c).ConfigureAwait(false);
        byte[] theirs = await Read(mine.Length, c).ConfigureAwait(false);
        if (!theirs.AsSpan(0, Hello.Length).SequenceEqual(Hello)) throw new InvalidDataException("This is not Daily Finds.");
        // Its own words sent back would make it talk to itself.
        if (theirs.AsSpan().SequenceEqual(mine)) throw new SyncRefusedException("This is the same device.");
        try
        {
            using var other = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new() { X = theirs[Hello.Length..(Hello.Length + 32)], Y = theirs[(Hello.Length + 32)..] } });
            return (own.DeriveKeyFromHash(other.PublicKey, HashAlgorithmName.SHA256), host ? [.. mine, .. theirs] : [.. theirs, .. mine]);
        }
        catch (CryptographicException error) { throw new InvalidDataException("This is not a key.", error); }
    }

    private static byte[] Promise(byte[] nonce, bool host, byte[] keys, int turn, byte bit) => HMACSHA256.HashData(nonce, (byte[])[host ? (byte)1 : (byte)0, (byte)turn, bit, .. keys]);

    private static void Same(byte[] promised, byte[] shown)
    {
        if (!CryptographicOperations.FixedTimeEquals(promised, shown)) throw new SyncRefusedException("The number was not the same.");
    }

    private void Lock(byte[] secret, byte[] keys, byte[] kept)
    {
        byte[] salt = SHA256.HashData([.. keys, .. kept]);
        AesGcm Key(string name) => new(HKDF.DeriveKey(HashAlgorithmName.SHA256, [.. secret, .. kept], KeySize, salt, System.Text.Encoding.UTF8.GetBytes(name)), 16);
        var (fromHost, fromOther) = (Key("host"), Key("join"));
        (sending, receiving) = host ? (fromHost, fromOther) : (fromOther, fromHost);
    }

    private async Task Prove(CancellationToken c)
    {
        await Send([], c).ConfigureAwait(false);
        // Until this is right it can be anyone, so nothing longer is even read.
        await Receive(c, 16).ConfigureAwait(false);
    }

    private async Task Send(byte[] plain, CancellationToken c)
    {
        byte[] nonce = Nonce(sent++), locked = new byte[4 + plain.Length + 16];
        BinaryPrimitives.WriteInt32BigEndian(locked, plain.Length + 16);
        sending!.Encrypt(nonce, plain, locked.AsSpan(4, plain.Length), locked.AsSpan(4 + plain.Length));
        await Write(locked, c).ConfigureAwait(false);
    }

    private async Task<byte[]> Receive(CancellationToken c, int most = MostBytes)
    {
        int length = BinaryPrimitives.ReadInt32BigEndian(await Read(4, c).ConfigureAwait(false));
        if (length < 16 || length > most) throw new InvalidDataException("This is too large.");
        byte[] locked = await Read(length, c).ConfigureAwait(false), plain = new byte[length - 16];
        try { receiving!.Decrypt(Nonce(received++), locked.AsSpan(0, plain.Length), locked.AsSpan(plain.Length), plain); }
        catch (AuthenticationTagMismatchException) { throw new SyncRefusedException("The other device does not have the same key."); }
        return plain;
    }

    // Each key is used for one connection and one direction, so counting is enough.
    private static byte[] Nonce(long count)
    {
        byte[] nonce = new byte[12];
        BinaryPrimitives.WriteInt64BigEndian(nonce.AsSpan(4), count);
        return nonce;
    }

    private async Task<byte[]> Read(int length, CancellationToken c)
    {
        // It grows with what really comes, so a false length costs nothing.
        using var all = new MemoryStream();
        byte[] part = new byte[Math.Min(length, 65536)];
        while (all.Length < length)
        {
            int read = await InTime(token => stream.ReadAsync(part.AsMemory(0, (int)Math.Min(part.Length, length - all.Length)), token).AsTask(), c).ConfigureAwait(false);
            if (read == 0) throw new EndOfStreamException("The other device stopped.");
            all.Write(part, 0, read);
        }
        return all.ToArray();
    }

    private async Task Write(byte[] bytes, CancellationToken c)
    {
        for (int at = 0; at < bytes.Length; at += 65536)
        {
            var part = bytes.AsMemory(at, Math.Min(65536, bytes.Length - at));
            await InTime(async token => { await stream.WriteAsync(part, token).ConfigureAwait(false); return 0; }, c).ConfigureAwait(false);
        }
    }

    private async Task<int> InTime(Func<CancellationToken, Task<int>> work, CancellationToken c)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(c);
        limit.CancelAfter(patience);
        try { return await work(limit.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!c.IsCancellationRequested) { throw new TimeoutException("The other device did not answer."); }
    }

    public void Dispose()
    {
        sending?.Dispose();
        receiving?.Dispose();
        stream.Dispose();
    }
}
