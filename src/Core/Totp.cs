using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace GameLock.Core;

/// <summary>RFC 6238: HMAC-SHA256, 8 digits, 5-minute step.</summary>
public static class Totp
{
    public const int StepSeconds = 300;
    public static long Step(DateTime utc) => (long)Math.Floor((utc - DateTime.UnixEpoch).TotalSeconds / StepSeconds);

    public static string Code(ReadOnlySpan<byte> key, long step)
    {
        Span<byte> msg = stackalloc byte[8], mac = stackalloc byte[32];
        BinaryPrimitives.WriteInt64BigEndian(msg, step);
        HMACSHA256.HashData(key, msg, mac);
        int o = mac[^1] & 0xf;
        int bin = BinaryPrimitives.ReadInt32BigEndian(mac[o..]) & 0x7fffffff;
        return (bin % 100_000_000).ToString("D8");
    }

    public static bool Verify(ReadOnlySpan<byte> key, DateTime utc, string code)
    {
        var given = Encoding.ASCII.GetBytes(code.Trim());
        bool ok = false;
        for (int back = 0; back <= 1; back++)
            ok |= CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(key, Step(utc) - back)), given);
        return ok;
    }
}

public sealed record AttemptState(int Wrong, DateTime? RefuseUntilUtc);
public enum CodeResult { Ok, Wrong, LockedOut, NoTrustedTime }

/// <summary>Checks uninstall codes, with a one-hour refusal after five wrong ones.</summary>
public sealed class CodeGate(byte[] key, ITrustedClock clock, Func<AttemptState> load, Action<AttemptState> save)
{
    public const int MaxWrong = 5;
    readonly Lock _gate = new();

    public CodeResult Try(string code)
    {
        lock (_gate)
        {
            if (clock.UtcNow is not { } now) return CodeResult.NoTrustedTime;
            var s = load();
            if (s.RefuseUntilUtc is { } until)
            {
                if (now < until) return CodeResult.LockedOut;
                s = new(0, null);
            }
            if (Totp.Verify(key, now, code)) { save(new(0, null)); return CodeResult.Ok; }
            int wrong = s.Wrong + 1;
            save(new(wrong, wrong >= MaxWrong ? now.AddHours(1) : null));
            return wrong >= MaxWrong ? CodeResult.LockedOut : CodeResult.Wrong;
        }
    }
}
