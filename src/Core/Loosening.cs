namespace GameLock.Core;

/// <summary>A day on which the user asked for an exception. Opens the schedule until that local day ends. Never opens an added lock.</summary>
public sealed record GraceDay(string Month, DateTime StartUtc, DateTime EndUtc);

/// <summary>New hours that are looser than the present ones and so have to wait.</summary>
public sealed record PendingHours(Hours New, DateTime DueUtc);

public enum HoursResult { Applied, Waiting, Invalid, NoTrustedTime }

/// <summary>The only two ways to loosen anything short of uninstalling: later hours after a wait, and three exception days a month.</summary>
public sealed class Loosening(IStateStore store, ITrustedClock clock, ITimeZoneSource zones)
{
    public const int GracePerMonth = 3;
    readonly Lock _gate = new();

    static string Month(DateTime local) => local.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);

    public int GraceLeft => clock.UtcNow is { } now && !store.Damaged ? Left(Month(Schedule.ToLocal(now, zones.Current))) : 0;
    int Left(string month) => Math.Max(0, GracePerMonth - store.Grace.Count(g => g.Month == month));

    /// <returns>Null when granted, otherwise the reason.</returns>
    public string? AskGrace()
    {
        lock (_gate)
        {
            if (store.Damaged) return "锁定记录已损坏，当前保持全部锁定";
            if (clock.UtcNow is not { } now) return "尚未取得可信的网络时间，请联网后再试";
            var zone = zones.Current; var local = Schedule.ToLocal(now, zone);
            if (store.Grace.Any(g => now >= g.StartUtc && now < g.EndUtc)) return "今天已经破例了";
            if (Schedule.IsCovered(now, zone, store.Locks)) return "现在有你自己加的锁，不能破例";
            if (Left(Month(local)) == 0) return "这个月的 3 天破例已经用完";
            // At most one real day, even when the clocks change or the time zone moves.
            var end = Schedule.FirstUtcAt(local.Date.AddDays(1), zone);
            store.AddGrace(new(Month(local), now, end < now.AddHours(25) ? end : now.AddHours(25)));
            return null;
        }
    }

    /// <summary>True when every minute open under <paramref name="b"/> is also open under <paramref name="a"/>.</summary>
    public static bool Within(Hours b, Hours a) => b.FirstOpenLocal >= a.FirstOpenLocal && b.StartLocal == a.StartLocal && b.EndLocal == a.EndLocal
        && Enum.GetValues<DayOfWeek>().All(d => b.On(d).All(n => a.Joined(d).Any(o => n.From >= o.From && n.Until <= o.Until)));

    public HoursResult ChangeHours(List<Slot> slots)
    {
        lock (_gate)
        {
            var now = store.Rules.Hours; var wanted = now with { Slots = slots };
            if (store.Damaged || (store.Rules with { Hours = wanted }).Problem() is not null) return HoursResult.Invalid;
            if (Within(wanted, now)) { store.SetHours(wanted); store.SavePendingHours(null); return HoursResult.Applied; }
            if (clock.UtcNow is not { } utc) return HoursResult.NoTrustedTime;
            store.SavePendingHours(new(wanted, utc + UninstallTimer.Wait));
            return HoursResult.Waiting;
        }
    }

    public bool CancelHours() { lock (_gate) { if (store.LoadPendingHours() is null) return false; store.SavePendingHours(null); return true; } }

    /// <summary>Called every second by the service.</summary>
    public bool ApplyDueHours()
    {
        lock (_gate)
        {
            if (store.LoadPendingHours() is not { } p || clock.UtcNow is not { } now || now < p.DueUtc) return false;
            if (!store.Damaged && (store.Rules with { Hours = p.New }).Problem() is null) store.SetHours(p.New);
            store.SavePendingHours(null);
            return true;
        }
    }
}
