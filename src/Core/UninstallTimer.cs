namespace GameLock.Core;

/// <param name="DueUtc">When Game Lock removes itself. Null while paused.</param>
/// <param name="Left">What remained when it was paused.</param>
public sealed record PendingUninstall(DateTime? DueUtc, TimeSpan Left);

/// <summary>
/// The waiting time between an accepted uninstall request and the removal. Counts trusted time, so it also runs while the
/// computer is off, and changing the Windows clock does nothing. The lock stays fully active until the end.
/// </summary>
public sealed class UninstallTimer(ITrustedClock clock, Func<PendingUninstall?> load, Action<PendingUninstall?> save)
{
    public static readonly TimeSpan Wait = TimeSpan.FromHours(6);
    readonly Lock _gate = new();

    public PendingUninstall? Pending { get { lock (_gate) return load(); } }
    /// <summary>Never true without trusted time.</summary>
    public bool IsDue { get { lock (_gate) return Due(load()); } }
    bool Due(PendingUninstall? p) => p?.DueUtc is { } d && clock.UtcNow is { } now && now >= d;

    public bool Start()
    {
        lock (_gate)
        {
            if (load() is not null || clock.UtcNow is not { } now) return false;
            save(new(now + Wait, Wait));
            return true;
        }
    }

    public bool Pause()
    {
        lock (_gate)
        {
            if (load() is not { DueUtc: { } due } || clock.UtcNow is not { } now || now >= due) return false;
            var left = due - now;
            save(new(null, left < Wait ? left : Wait));
            return true;
        }
    }

    public bool Resume()
    {
        lock (_gate)
        {
            if (load() is not { DueUtc: null } p || clock.UtcNow is not { } now) return false;
            save(new(now + p.Left, p.Left));
            return true;
        }
    }

    public bool Cancel()
    {
        lock (_gate)
        {
            if (load() is not { } p || Due(p)) return false;
            save(null);
            return true;
        }
    }
}
