using System.Security.Cryptography;
using System.Text;

namespace DailyFinds;

/// <summary>Locks the keys for syncing to one computer, where the system has no lock of its own that works without asking. A copied folder is of no use elsewhere.</summary>
/// <param name="machine">What only this computer has.</param>
public sealed class SyncLock(string machine)
{
    private const int SaltSize = 16, NonceSize = 12, TagSize = 16, HeadSize = SaltSize + NonceSize + TagSize;

    public byte[] Close(byte[] keys)
    {
        byte[] closed = new byte[HeadSize + keys.Length];
        RandomNumberGenerator.Fill(closed.AsSpan(0, SaltSize + NonceSize));
        using var key = Key(closed);
        key.Encrypt(closed.AsSpan(SaltSize, NonceSize), keys, closed.AsSpan(HeadSize), closed.AsSpan(SaltSize + NonceSize, TagSize));
        return closed;
    }

    /// <exception cref="CryptographicException">It was closed on another computer, or is damaged.</exception>
    public byte[] Open(byte[] closed)
    {
        if (closed.Length < HeadSize) throw new CryptographicException("This is too short.");
        byte[] keys = new byte[closed.Length - HeadSize];
        using var key = Key(closed);
        key.Decrypt(closed.AsSpan(SaltSize, NonceSize), closed.AsSpan(HeadSize), closed.AsSpan(SaltSize + NonceSize, TagSize), keys);
        return keys;
    }

    private AesGcm Key(byte[] closed) => new(HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(machine), 32, closed[..SaltSize], "DailyFinds sync keys"u8.ToArray()), TagSize);
}
