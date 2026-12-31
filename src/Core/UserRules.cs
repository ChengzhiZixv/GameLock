using System.Text.Json.Serialization;
using static GameLock.Core.L;

namespace GameLock.Core;

/// <summary>One open period the user added.</summary>
/// <param name="Days">Days of the week, 0 = Sunday like <see cref="DayOfWeek"/>.</param>
public sealed record Slot(List<int> Days, TimeSpan From, TimeSpan Until)
{
    /// <summary>Null when these periods can be used, otherwise what is wrong with them.</summary>
    public static string? Problem(List<Slot> slots)
    {
        if (slots.Count is 0 or > 50) return T("请至少添加一个开放时段");
        foreach (var x in slots)
        {
            if (x?.Days is not { Count: > 0 } || x.Days.Any(d => d is < 0 or > 6)) return T("请至少勾选一天");
            if (x.From < TimeSpan.Zero || x.Until > TimeSpan.FromHours(24) || x.Until - x.From < UserRules.ShortestWindow) return T("每个开放时段至少 15 分钟，而且要在同一天之内");
        }
        return null;
    }

    static readonly int[] Order = [1, 2, 3, 4, 5, 6, 0]; // Monday first
    static string[] Names => [T("周日"), T("周一"), T("周二"), T("周三"), T("周四"), T("周五"), T("周六")];

    /// <summary>For example "周一到周五、周日 20:00-22:00".</summary>
    public string Describe()
    {
        var on = Order.Select(d => Days.Contains(d)).ToArray(); var parts = new List<string>();
        for (int i = 0; i < 7; i++)
        {
            if (!on[i]) continue;
            int j = i;
            while (j < 6 && on[j + 1]) j++;
            if (i == 0 && j == 6) parts.Add(T("每天"));
            else if (j - i < 2) for (int k = i; k <= j; k++) parts.Add(Names[Order[k]]);
            else parts.Add(T("{0}到{1}", Names[Order[i]], Names[Order[j]]));
            i = j;
        }
        return $"{string.Join(T("、"), parts)} {Hours.Clock(From)}-{Hours.Clock(Until)}";
    }
}

/// <summary>Open periods. Everything outside them is locked.</summary>
/// <param name="FirstOpenLocal">Locked without exception before this. Only installations made before StartLocal existed use it.</param>
/// <param name="StartLocal">The hours count from here. Null: from the beginning. Before it nothing is locked by the hours.</param>
/// <param name="EndLocal">The hours stop counting here. Null: they count until Game Lock is uninstalled.</param>
[method: JsonConstructor]
public sealed record Hours(DateTime FirstOpenLocal, List<Slot> Slots, DateTime? StartLocal = null, DateTime? EndLocal = null)
{
    /// <summary>The same hours every day.</summary>
    public Hours(DateTime firstOpenLocal, TimeSpan from, TimeSpan until) : this(firstOpenLocal, [new([0, 1, 2, 3, 4, 5, 6], from, until)]) { }

    public bool InForce(DateTime local) => !(local < StartLocal) && !(local >= EndLocal);

    /// <summary>For example "从 2027年1月1日 起，直到您卸载为止". The end is given as the last day.</summary>
    public string Span()
    {
        var from = StartLocal ?? FirstOpenLocal;
        return EndLocal is { } e ? T("从 {0} 到 {1}，之后不再按时段锁定", Day(from), Day(e.AddDays(-1))) : T("从 {0} 起一直有效，直到你卸载为止", Day(from));
    }

    public IEnumerable<Slot> On(DayOfWeek day) => Slots.Where(s => s.Days.Contains((int)day));
    public string Describe() => string.Join(T("；"), Slots.Select(s => s.Describe()));

    /// <summary>The day's periods with touching and overlapping ones joined.</summary>
    public List<(TimeSpan From, TimeSpan Until)> Joined(DayOfWeek day)
    {
        var all = new List<(TimeSpan From, TimeSpan Until)>();
        foreach (var s in On(day).OrderBy(s => s.From))
            if (all.Count > 0 && s.From <= all[^1].Until) all[^1] = (all[^1].From, s.Until > all[^1].Until ? s.Until : all[^1].Until);
            else all.Add((s.From, s.Until));
        return all;
    }

    public static string Clock(TimeSpan t) => $"{(int)t.TotalHours:00}:{t.Minutes:00}";
}

/// <summary>What the user chose in the setup wizard. Written once at installation; no request can change it.</summary>
/// <param name="AllowedGames">Folder names below steamapps\common that may run at any hour.</param>
public sealed record UserRules(Hours Hours, List<string> AllowedGames, bool ForbidInstalls, List<string> Sites)
{
    public static readonly TimeSpan ShortestWindow = TimeSpan.FromMinutes(15);

    /// <summary>Null when the choices can be used, otherwise what is wrong with them.</summary>
    public string? Problem()
    {
        if (Hours?.Slots is null || AllowedGames is null || Sites is null) return T("设置不完整");
        if (Slot.Problem(Hours.Slots) is { } p) return p;
        if (Hours.EndLocal <= (Hours.StartLocal ?? DateTime.MinValue)) return T("结束日期不能早于开始日期");
        if (AllowedGames.Any(g => string.IsNullOrWhiteSpace(g) || g.IndexOfAny(['\\', '/']) >= 0 || g is "." or "..")) return T("游戏名称无效");
        foreach (var s in Sites)
        {
            if (Core.Sites.Normalize(s) != s) return T("网址不正确：{0}", s);
            if (Core.Sites.IsNeeded(s)) return T("这个网站不能封：{0}（对时或 Claude 要用到它）", s);
        }
        return null;
    }
}
