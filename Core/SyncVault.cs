using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;

namespace DailyFinds;

/// <summary>A device this one syncs with on the same network.</summary>
/// <param name="Address">Where it was last, to try first.</param>
public sealed record SyncPeer(Guid Id, string Name, byte[] Key, string? Address = null);

/// <param name="Id">Only for this copy of the app, and made by chance.</param>
/// <param name="Dropbox">What lets this device into its own folder in the user's Dropbox.</param>
/// <param name="Google">The same for its hidden folder in the user's Google Drive.</param>
/// <param name="Planned">What was ticked in setup and has not been gone through yet.</param>
/// <param name="Code">The sync code.</param>
/// <param name="OldCodes">Those that were changed for a new one, and still have to be stopped.</param>
/// <param name="CodeEnded">The code was changed on another device.</param>
public sealed record SyncWays(Guid Id, ImmutableArray<SyncPeer> Peers, string? Dropbox = null, string? Google = null, SyncWay[]? Planned = null, string? Code = null, string[]? OldCodes = null, bool CodeEnded = false)
{
    internal bool Any => Peers.Length > 0 || Dropbox != null || Google != null || Code != null;
}

/// <summary>Keeps the keys for syncing, locked by the system. On another computer they cannot be read, and syncing starts as new.</summary>
public sealed class SyncVault
{
    private readonly Lock gate = new();
    private readonly JsonStore<string[]> store;
    private readonly Func<byte[], byte[]> close;

    public SyncWays Ways { get; private set; } = new(Guid.NewGuid(), []);

    public SyncVault(string folder, Func<byte[], byte[]> close, Func<byte[], byte[]> open)
    {
        this.close = close;
        store = new(folder, "SyncKeys.json", [], rows => rows.All(row => row is not null), disposable: true);
        if (store.Value is not [var locked]) return;
        try
        {
            if (JsonSerializer.Deserialize<SyncWays>(open(Convert.FromBase64String(locked))) is { Peers.IsDefault: false } ways && ways.Peers.All(peer => peer is { Name: not null, Key.Length: SyncLink.KeySize })) Ways = ways;
        }
        catch (Exception error) when (error is CryptographicException or FormatException or JsonException) { }
    }

    internal void Change(Func<SyncWays, SyncWays> change)
    {
        lock (gate)
        {
            var next = change(Ways);
            if (next == Ways) return;
            store.Save([Convert.ToBase64String(close(JsonSerializer.SerializeToUtf8Bytes(next)))]);
            Ways = next;
        }
    }
}
