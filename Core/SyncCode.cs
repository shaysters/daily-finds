using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace DailyFinds;

/// <summary>Thirty digits that let devices share one locked copy. Whoever keeps the copy only gets <see cref="Place"/> and <see cref="Pass"/>, and can neither open it nor work out the code.</summary>
public sealed class SyncCode
{
    private const int Digits = 30, NonceSize = 12, TagSize = 16, Head = 1 + NonceSize + TagSize;
    private const byte Way = 1;
    private readonly string digits;
    private readonly byte[] key;

    /// <summary>Where the copy is.</summary>
    internal string Place { get; }
    /// <summary>Lets this device read and change it.</summary>
    internal string Pass { get; }

    private SyncCode(string digits)
    {
        this.digits = digits;
        // 28 digits by chance are 93 bits, which nobody can try out, so nothing has to make trying slower.
        byte[] Part(string name) => HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.ASCII.GetBytes(digits), 32, "Daily Finds sync code 1"u8.ToArray(), Encoding.ASCII.GetBytes(name));
        (Place, Pass, key) = (Convert.ToHexStringLower(Part("place")), Convert.ToHexStringLower(Part("pass")), Part("lock"));
    }

    public static SyncCode New()
    {
        string some = RandomNumberGenerator.GetString("0123456789", Digits - 2);
        // The last two are such that one wrong digit, or two that changed places, are always found.
        return new(some + (98 - (int)(BigInteger.Parse(some, CultureInfo.InvariantCulture) * 100 % 97)).ToString("00", CultureInfo.InvariantCulture));
    }

    /// <returns>Null when this is not a code, or was not typed right.</returns>
    public static SyncCode? Read(string? text)
    {
        var found = new StringBuilder();
        foreach (char sign in text ?? "")
        {
            if (char.IsDigit(sign)) found.Append((char)('0' + (int)char.GetNumericValue(sign)));
            else if (!char.IsWhiteSpace(sign) && !char.IsPunctuation(sign) && char.GetUnicodeCategory(sign) != UnicodeCategory.Format) return null;
        }
        return found.Length == Digits && BigInteger.Parse(found.ToString(), CultureInfo.InvariantCulture) % 97 == 1 ? new(found.ToString()) : null;
    }

    /// <summary>A screen reader says each digit, with a pause after five.</summary>
    public static string Spaced(string text) => string.Join(", ", text.Split(' ').Select(group => string.Join(' ', group.ToCharArray())));

    /// <summary>In groups of five, for reading and writing down.</summary>
    public override string ToString() => string.Join(' ', digits.Chunk(5).Select(group => new string(group)));

    internal byte[] Lock(byte[] plain)
    {
        byte[] locked = new byte[Head + plain.Length];
        locked[0] = Way;
        RandomNumberGenerator.Fill(locked.AsSpan(1, NonceSize));
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(locked.AsSpan(1, NonceSize), plain, locked.AsSpan(Head), locked.AsSpan(1 + NonceSize, TagSize), locked.AsSpan(0, 1));
        return locked;
    }

    internal byte[] Open(byte[] locked)
    {
        if (locked.Length > 0 && locked[0] > Way) throw new SyncTooNewException();
        try
        {
            if (locked.Length < Head) throw new CryptographicException("This is too short.");
            byte[] plain = new byte[locked.Length - Head];
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(locked.AsSpan(1, NonceSize), locked.AsSpan(Head), locked.AsSpan(1 + NonceSize, TagSize), plain, locked.AsSpan(0, 1));
            return plain;
        }
        catch (CryptographicException error) { throw new UnreadableCopyException(error); }
    }
}
