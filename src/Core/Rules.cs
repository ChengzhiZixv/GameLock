namespace GameLock.Core;

/// <summary>An owner-added lock. Active when the local interval OR the UTC interval covers now. Never edited once stored.</summary>
public sealed record OwnerLock(
    string Id, bool Permanent,
    DateTime LocalStart, DateTime LocalEnd,
    DateTime UtcStart, DateTime UtcEnd,
    DateTime? AddedUtc);

public static class Schedule
{
    static bool BaseOpen(Hours h, DateTime local) =>
        !h.InForce(local) || local >= h.FirstOpenLocal && h.On(local.DayOfWeek).Any(w => local.TimeOfDay >= w.From && local.TimeOfDay < w.Until);

    static DateTime Local(DateTime utc, TimeZoneInfo tz) =>
        DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz), DateTimeKind.Unspecified);

    static bool Covers(OwnerLock l, DateTime utc, DateTime local) =>
        l.Permanent || (local >= l.LocalStart && local < l.LocalEnd) || (utc >= l.UtcStart && utc < l.UtcEnd);

    static bool InGrace(IReadOnlyList<GraceDay>? grace, DateTime utc) => grace is not null && grace.Any(g => utc >= g.StartUtc && utc < g.EndUtc);

    public static bool IsCovered(DateTime utc, TimeZoneInfo tz, IReadOnlyList<OwnerLock> locks) { var local = Local(utc, tz); return locks.Any(l => Covers(l, utc, local)); }

    /// <summary>Added locks always win; then exception days and the weekly hours decide. No trusted time means locked.</summary>
    public static bool IsLocked(Hours h, DateTime? utc, TimeZoneInfo tz, IReadOnlyList<OwnerLock> locks, IReadOnlyList<GraceDay>? grace = null)
    {
        if (utc is not { } u) return true;
        var local = Local(u, tz);
        return !(BaseOpen(h, local) || InGrace(grace, u)) || locks.Any(l => Covers(l, u, local));
    }

    /// <summary>Next moment the state flips, or null when it never does.</summary>
    public static DateTime? NextChange(Hours h, DateTime utc, TimeZoneInfo tz, IReadOnlyList<OwnerLock> locks, IReadOnlyList<GraceDay>? grace = null)
    {
        if (locks.Any(l => l.Permanent)) return null;
        bool now = IsLocked(h, utc, tz, locks, grace);
        var t = utc;
        // Past every one-off date the weekly pattern only repeats, so two weeks without a change mean there is none.
        var settled = utc;
        foreach (var l in locks) { settled = Max(settled, l.UtcEnd); settled = Max(settled, UtcCandidates(l.LocalEnd, tz)[^1]); }
        foreach (var g in grace ?? []) settled = Max(settled, g.EndUtc);
        foreach (var date in Dates(h)) settled = Max(settled, UtcCandidates(date, tz)[^1]);
        settled = settled < DateTime.MaxValue.AddDays(-15) ? settled.AddDays(15) : DateTime.MaxValue;
        for (int guard = 0; guard < 200_000; guard++)
        {
            var next = NextBoundary(h, t, tz, locks, grace);
            if (next is not { } n || n > settled) return null;
            if (IsLocked(h, n, tz, locks, grace) != now) return n;
            t = n;
        }
        return null;
    }

    static IEnumerable<DateTime> Dates(Hours h) => new[] { h.FirstOpenLocal, h.StartLocal, h.EndLocal }.OfType<DateTime>();

    static DateTime? NextBoundary(Hours h, DateTime utc, TimeZoneInfo tz, IReadOnlyList<OwnerLock> locks, IReadOnlyList<GraceDay>? grace)
    {
        if (utc.Year >= 9000) return null;
        var local = Local(utc, tz);
        // While a lock covers now nothing can open before it ends, so jump straight there.
        DateTime? jump = null;
        foreach (var l in locks)
        {
            if (utc >= l.UtcStart && utc < l.UtcEnd) jump = Max(jump, l.UtcEnd);
            if (local >= l.LocalStart && local < l.LocalEnd) jump = Max(jump, FirstUtcAtOrAfter(l.LocalEnd, utc, tz));
        }
        if (jump is { } j) return j;
        bool graceAhead = grace is not null && grace.Any(g => g.EndUtc > utc);
        if (!graceAhead && h.StartLocal is null && h.EndLocal is null && local.AddDays(1) < h.FirstOpenLocal) return FirstUtcAtOrAfter(h.FirstOpenLocal, utc, tz);

        DateTime? best = null;
        void Consider(DateTime candidate) { if (candidate > utc && (best is null || candidate < best)) best = candidate; }
        foreach (var date in Dates(h)) foreach (var u in UtcCandidates(date, tz)) Consider(u);
        foreach (var g in grace ?? []) { Consider(g.StartUtc); Consider(g.EndUtc); }
        // A whole week, because some days may not open at all.
        for (int d = 0; d <= 7; d++)
        {
            foreach (var edge in h.On(local.Date.AddDays(d).DayOfWeek).SelectMany(w => new[] { w.From, w.Until }))
                foreach (var u in UtcCandidates(local.Date.AddDays(d) + edge, tz)) Consider(u);
        }
        foreach (var l in locks)
        {
            Consider(l.UtcStart);
            foreach (var u in UtcCandidates(l.LocalStart, tz)) Consider(u);
        }
        return best;
    }

    /// <summary>First UTC moment at which the wall clock reads this time.</summary>
    public static DateTime FirstUtcAt(DateTime local, TimeZoneInfo tz) => UtcCandidates(local, tz)[0];

    static DateTime Max(DateTime? a, DateTime b) => a is { } x && x > b ? x : b;

    static DateTime FirstUtcAtOrAfter(DateTime local, DateTime utc, TimeZoneInfo tz)
    {
        foreach (var c in UtcCandidates(local, tz)) if (c > utc) return c;
        return utc.AddMinutes(1);
    }

    /// <summary>UTC moments at which the wall clock reads <paramref name="local"/>, earliest first. A skipped time maps to the end of the gap.</summary>
    static DateTime[] UtcCandidates(DateTime local, TimeZoneInfo tz)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (tz.IsAmbiguousTime(local))
            return tz.GetAmbiguousTimeOffsets(local).OrderByDescending(o => o).Select(o => ToUtc(local, o)).ToArray();
        int guard = 0;
        while (tz.IsInvalidTime(local) && guard++ < 1500)
            local = new DateTime(local.Ticks - local.Ticks % TimeSpan.TicksPerMinute).AddMinutes(1);
        return [ToUtc(local, tz.GetUtcOffset(local))];
    }

    static DateTime ToUtc(DateTime local, TimeSpan offset)
    {
        long ticks = Math.Clamp(local.Ticks - offset.Ticks, DateTime.MinValue.Ticks, DateTime.MaxValue.Ticks);
        return new DateTime(ticks, DateTimeKind.Utc);
    }

    /// <summary>Builds a lock from local times, using the widest UTC interval those times can mean.</summary>
    public static OwnerLock MakeRange(DateTime localStart, DateTime localEnd, TimeZoneInfo tz, DateTime? nowUtc)
    {
        localStart = DateTime.SpecifyKind(localStart, DateTimeKind.Unspecified);
        localEnd = DateTime.SpecifyKind(localEnd, DateTimeKind.Unspecified);
        return new(Guid.NewGuid().ToString("N"), false, localStart, localEnd,
            UtcCandidates(localStart, tz)[0], UtcCandidates(localEnd, tz)[^1], nowUtc);
    }

    public static OwnerLock MakePermanent(DateTime? nowUtc) =>
        new(Guid.NewGuid().ToString("N"), true, DateTime.MinValue, DateTime.MaxValue, DateTime.MinValue, DateTime.MaxValue, nowUtc);

    public static DateTime ToLocal(DateTime utc, TimeZoneInfo tz) => Local(utc, tz);
}
