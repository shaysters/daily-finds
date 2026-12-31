using System.Security.Cryptography;

namespace DailyFinds;

public class SyncCodeTests
{
    [Fact]
    public void ACodeHasThirtyDigitsInGroupsOfFive()
    {
        for (int turn = 0; turn < 200; turn++)
        {
            string text = SyncCode.New().ToString();
            Assert.Matches(@"^\d{5}( \d{5}){5}$", text);
            Assert.Equal(text, SyncCode.Read(text)!.ToString());
        }
        Assert.Equal(500, Enumerable.Range(0, 500).Select(_ => SyncCode.New().ToString()).Distinct().Count());
    }

    [Fact]
    public void HowItIsTypedDoesNotMatter()
    {
        var code = SyncCode.New();
        string text = code.ToString();
        foreach (string typed in new[] { text.Replace(" ", ""), "  " + text + "\r\n", text.Replace(" ", "-"), text.Replace(" ", "\n"), text.Replace(' ', '\u00A0'), string.Concat(text.Select(one => char.IsDigit(one) ? (char)('\u0660' + one - '0') : one)) })
            Assert.Equal(text, SyncCode.Read(typed)?.ToString());
    }

    [Fact]
    public void EveryWrongDigitAndEveryTwoThatChangedPlacesAreFound()
    {
        string right = SyncCode.New().ToString().Replace(" ", "");
        for (int at = 0; at < 30; at++)
        {
            for (char other = '0'; other <= '9'; other++) if (other != right[at]) Assert.Null(SyncCode.Read(right[..at] + other + right[(at + 1)..]));
            if (at < 29 && right[at] != right[at + 1]) Assert.Null(SyncCode.Read(right[..at] + right[at + 1] + right[at] + right[(at + 2)..]));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("hello")]
    [InlineData("000000000000000000000000000000")]
    public void SomethingElseIsNoCode(string text) => Assert.Null(SyncCode.Read(text));

    [Fact]
    public void AMissingOrExtraDigitIsNoCode()
    {
        string text = SyncCode.New().ToString();
        Assert.Null(SyncCode.Read(text[..^1]));
        Assert.Null(SyncCode.Read(text + "1"));
        Assert.Null(SyncCode.Read(text + "x"));
    }

    [Fact]
    public void ThePlaceThePassAndTheLockSayNothingAboutEachOther()
    {
        var code = SyncCode.Read("12345 67890 12345 67890 12345 678" + Check("1234567890123456789012345678"))!;
        // These never change, or the devices of people who use codes would no longer find their copy.
        Assert.Equal(64, code.Place.Length);
        Assert.Equal(64, code.Pass.Length);
        Assert.NotEqual(code.Place, code.Pass);
        Assert.Equal((code.Place, code.Pass), (SyncCode.Read(code.ToString())!.Place, SyncCode.Read(code.ToString())!.Pass));
        Assert.NotEqual(code.Place, SyncCode.New().Place);
    }

    [Fact]
    public void OnlyTheSameCodeOpensACopy()
    {
        var (code, other) = (SyncCode.New(), SyncCode.New());
        byte[] plain = RandomNumberGenerator.GetBytes(5000), locked = code.Lock(plain);
        Assert.Equal(plain, code.Open(locked));
        Assert.NotEqual(locked, code.Lock(plain));
        Assert.Throws<UnreadableCopyException>(() => other.Open(locked));
        foreach (int at in new[] { 0, 1, 14, 40, locked.Length - 1 })
        {
            byte[] changed = [.. locked];
            changed[at] ^= 1;
            Assert.ThrowsAny<Exception>(() => code.Open(changed));
        }
        Assert.Throws<UnreadableCopyException>(() => code.Open([1, 2, 3]));
    }

    [Fact]
    public void ACopyLockedInANewerWayAsksForAnUpdate()
    {
        var code = SyncCode.New();
        byte[] locked = code.Lock([1]);
        locked[0] = 2;
        Assert.Throws<SyncTooNewException>(() => code.Open(locked));
    }

    private static string Check(string digits) => (98 - (int)(System.Numerics.BigInteger.Parse(digits) * 100 % 97)).ToString("00");
}
