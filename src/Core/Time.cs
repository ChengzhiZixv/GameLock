using System.Net.Security;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace GameLock.Core;

public interface IMonotonicClock
{
    /// <summary>Time since boot, including sleep. Unaffected by the Windows clock.</summary>
    TimeSpan Elapsed { get; }
    /// <summary>Total time spent asleep since boot. It grows when the computer sleeps.</summary>
    TimeSpan Slept { get; }
}

public interface ITimeSource { string Name { get; } Task<DateTime?> GetUtcAsync(CancellationToken ct); }
public interface ITimeZoneSource { TimeZoneInfo Current { get; } }
public interface ITrustedClock { DateTime? UtcNow { get; } }

public sealed class SystemMonotonicClock : IMonotonicClock
{
    [DllImport("kernelbase.dll")] static extern void QueryInterruptTime(out ulong t);
    [DllImport("kernel32.dll")] static extern bool QueryUnbiasedInterruptTime(out ulong t);
    public TimeSpan Elapsed { get { QueryInterruptTime(out var t); return TimeSpan.FromTicks((long)t); } }
    public TimeSpan Slept
    {
        get { QueryUnbiasedInterruptTime(out var u); QueryInterruptTime(out var b); return TimeSpan.FromTicks((long)b - (long)u); }
    }
}

/// <summary>The machine-wide Windows time zone, read afresh every time.</summary>
public sealed class WindowsTimeZoneSource : ITimeZoneSource
{
    public TimeZoneInfo Current { get { TimeZoneInfo.ClearCachedData(); return TimeZoneInfo.Local; } }
}

/// <summary>UTC agreed by independent HTTPS servers, advanced by a monotonic clock. Never reads the Windows clock.</summary>
public sealed class TrustedClock(IReadOnlyList<ITimeSource> sources, IMonotonicClock mono) : ITrustedClock
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan SyncEvery = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan RetryEvery = TimeSpan.FromSeconds(10);
    static readonly TimeSpan Agreement = TimeSpan.FromMinutes(2);
    static readonly TimeSpan SleepTolerance = TimeSpan.FromSeconds(2);

    sealed record Sync(DateTime Utc, TimeSpan At, TimeSpan Slept);
    volatile Sync? _last;

    public DateTime? UtcNow
    {
        get
        {
            if (_last is not { } s) return null;
            var age = mono.Elapsed - s.At;
            if (age < TimeSpan.Zero || age > MaxAge) return null;
            if (mono.Slept - s.Slept > SleepTolerance) return null; // woke up: wait for a fresh sync
            return s.Utc + age;
        }
    }

    /// <summary>True when the last good sync is due for renewal.</summary>
    public bool SyncDue => UtcNow is null || _last is not { } s || mono.Elapsed - s.At >= SyncEvery;

    public async Task<bool> SyncAsync(CancellationToken ct)
    {
        var slept = mono.Slept;
        var results = await Task.WhenAll(sources.Select(async s =>
        {
            try
            {
                var utc = await s.GetUtcAsync(ct).ConfigureAwait(false);
                return (utc, at: mono.Elapsed);
            }
            catch (Exception) { return (utc: (DateTime?)null, at: TimeSpan.Zero); }
        })).ConfigureAwait(false);

        // Bring all readings to one instant before comparing them.
        var now = mono.Elapsed;
        var readings = results.Where(r => r.utc is not null).Select(r => r.utc!.Value + (now - r.at)).OrderBy(x => x).ToList();
        if (Agree(readings) is not { } agreed) return false;
        _last = new Sync(DateTime.SpecifyKind(agreed, DateTimeKind.Utc), now, slept);
        return true;
    }

    /// <summary>Median of the largest group lying within 2 minutes. Needs two members, and a tie between separate groups is rejected.</summary>
    public static DateTime? Agree(IReadOnlyList<DateTime> sorted)
    {
        int bestStart = -1, bestCount = 0; bool tie = false;
        for (int i = 0; i < sorted.Count; i++)
        {
            int n = 1;
            while (i + n < sorted.Count && sorted[i + n] - sorted[i] <= Agreement) n++;
            if (n > bestCount) { bestCount = n; bestStart = i; tie = false; }
            else if (n == bestCount && i >= bestStart + bestCount) tie = true;
        }
        return bestCount >= 2 && !tie ? sorted[bestStart + bestCount / 2] : null;
    }

    public static TrustedClock CreateDefault()
    {
        TrustedClock? self = null;
        string[] urls = ["https://www.microsoft.com/", "https://www.cloudflare.com/", "https://www.apple.com/",
                         "https://www.google.com/", "https://www.baidu.com/", "https://www.qq.com/"];
        var c = new TrustedClock(urls.Select(u => (ITimeSource)new HttpsDateSource(u, () => self?.UtcNow)).ToList(), new SystemMonotonicClock());
        self = c;
        return c;
    }
}

public sealed class HttpsDateSource : ITimeSource
{
    readonly HttpClient _http;
    readonly string _url;
    public string Name => _url;

    public HttpsDateSource(string url, Func<DateTime?> trustedNow)
    {
        _url = url;
        _http = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(1),
            SslOptions = { RemoteCertificateValidationCallback = (_, cert, chain, errors) => Validate(cert, chain, errors, trustedNow()) }
        }) { Timeout = TimeSpan.FromSeconds(8) };
    }

    // Certificates are normally judged against the Windows clock. If only that check fails and
    // we already hold trusted time, judge them against trusted time instead.
    static bool Validate(X509Certificate? cert, X509Chain? chain, SslPolicyErrors errors, DateTime? trusted)
    {
        if (errors == SslPolicyErrors.None) return true;
        if (errors != SslPolicyErrors.RemoteCertificateChainErrors || trusted is not { } t || cert is not X509Certificate2 c || chain is null) return false;
        chain.Reset();
        chain.ChainPolicy.VerificationTimeIgnored = false;
        chain.ChainPolicy.VerificationTime = t.ToLocalTime();
        return chain.Build(c);
    }

    public async Task<DateTime?> GetUtcAsync(CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Head, _url);
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        // A cached reply carries an old Date plus an Age header.
        return resp.Headers.Date is { } d ? d.UtcDateTime + (resp.Headers.Age ?? TimeSpan.Zero) : null;
    }
}
