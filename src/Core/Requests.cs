using System.Text.Json;
using System.Text.Json.Serialization;

namespace GameLock.Core;

public static class Wire
{
    public const string PipeName = "GameLock.v1";
    public const int MaxRequestBytes = 64 * 1024;
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
}

public sealed record Request(string? Op, bool Permanent = false, DateTime? Start = null, DateTime? End = null, string? Path = null, string? Code = null, string? Site = null, int[]? Answers = null, List<Slot>? Slots = null,
    string? Game = null, string? Key = null, int Minutes = 0, string? Folder = null, List<LimitItem>? Items = null);

public sealed record LockView(bool Permanent, DateTime Start, DateTime End);
public sealed record MarkView(string FileName, string ProductName);
public sealed record Status(
    bool Locked, bool Synced, DateTime? Utc, DateTime? Local, string ZoneId, DateTime? NextChangeUtc, DateTime? NextChangeLocal,
    bool Permanent, bool Damaged, int DeniedFiles, IReadOnlyList<LockView> Locks, IReadOnlyList<MarkView> Marks, IReadOnlyList<string> Sites, UserRules Rules, IReadOnlyList<BlockEvent> Blocks,
    PendingUninstall? Removal = null, DateTime? RemovalLocal = null, bool Removing = false,
    PendingHours? NewHours = null, DateTime? NewHoursLocal = null, int GraceLeft = 0, IReadOnlyList<LimitView>? Limits = null);

/// <param name="Message">Chinese text, which is also the key for translation. The window translates it.</param>
public sealed record Reply(bool Ok, string? Message = null, Status? Status = null, string[]? Args = null)
{
    public string? Text() => Message is null ? null : L.T(Message, Args ?? []);
}

/// <summary>The requests the service accepts. None of them can shorten or remove an added lock, a mark or a blocked site.
/// Looser hours and removal are only accepted with a wait; exception days are limited to three a month.</summary>
public sealed class RequestHandler(
    Engine engine, IStateStore store, ITrustedClock clock, CodeGate codes,
    Func<string, ExeInfo> info, string windowsDir, string installDir, UninstallTimer timer, Loosening loosening, DailyLimits limits, Action sitesChanged)
{
    const string NoTime = "尚未取得可信的网络时间，请联网后再试";
    const int MaxLocks = 2000, MaxMarks = 2000;

    public Reply Handle(string json)
    {
        Request? r;
        try { r = JsonSerializer.Deserialize<Request>(json, Wire.Json); }
        catch (JsonException) { return new(false, "请求无效"); }
        return r?.Op switch
        {
            "status" => new(true, Status: GetStatus()),
            "addLock" => AddLock(r),
            "addMark" => AddMark(r),
            "addSite" => AddSite(r),
            "uninstall" => Uninstall(r),
            "setHours" => SetHours(r),
            "cancelHours" => loosening.CancelHours() ? new(true, "已撤回，开放时段不变") : new(false, "没有等待生效的新时段"),
            "grace" => Grace(),
            "setLimit" => SetLimit(r),
            "openSite" => limits.OpenSite(r.Key ?? "") is { } no ? new(false, no) : new(true, "开始计时了。打开或刷新网页就能看，不看了记得点“停”。"),
            "closeSite" => CloseSite(r),
            "pauseUninstall" => timer.Pause() ? new(true, "已暂停卸载") : new(false, "现在不能暂停：没有正在进行的倒计时，或者没有网络时间"),
            "resumeUninstall" => timer.Resume() ? new(true, "继续倒计时") : new(false, "现在不能继续：没有暂停的卸载，或者没有网络时间"),
            "cancelUninstall" => timer.Cancel() ? new(true, "已撤回卸载申请") : new(false, "没有可以撤回的卸载申请"),
            _ => new(false, "请求无效"),
        };
    }

    Status GetStatus()
    {
        var s = engine.State();
        DateTime? Loc(DateTime? u) => u is { } x ? Schedule.ToLocal(x, s.Zone) : null;
        var locks = store.Locks; var removal = timer.Pending; var hours = store.LoadPendingHours();
        return new(s.Locked, s.Utc is not null, s.Utc, Loc(s.Utc), s.Zone.Id, s.NextChangeUtc, Loc(s.NextChangeUtc),
            locks.Any(l => l.Permanent), store.Damaged, engine.DeniedFiles,
            [.. locks.Select(l => new LockView(l.Permanent, l.LocalStart, l.LocalEnd)).TakeLast(50)],
            [.. store.Marks.Select(m => new MarkView(m.FileName, m.ProductName)).TakeLast(50)], store.BlockedSites, store.Rules, engine.RecentBlocks,
            removal, Loc(removal?.DueUtc), timer.IsDue, hours, Loc(hours?.DueUtc), loosening.GraceLeft, limits.Views());
    }

    Reply AddLock(Request r)
    {
        if (store.Damaged) return new(false, "锁定记录已损坏，当前保持全部锁定");
        if (store.Locks.Count >= MaxLocks) return new(false, "锁定数量已达上限");
        var state = engine.State();
        if (r.Permanent) store.AddLock(Schedule.MakePermanent(state.Utc));
        else
        {
            if (r.Start is not { } a || r.End is not { } b || b <= a) return new(false, "结束时间必须晚于开始时间");
            if (a.Year < 2020 || b.Year > 2200) return new(false, "日期超出范围");
            var made = Schedule.MakeRange(a, b, state.Zone, state.Utc);
            if (state.Utc is { } now && made.UtcEnd <= now) return new(false, "这段时间已经过去");
            store.AddLock(made);
        }
        engine.Enforce();
        return new(true, "已加锁");
    }

    Reply AddMark(Request r)
    {
        if (store.Damaged) return new(false, "标记记录已损坏");
        if (store.Marks.Count >= MaxMarks) return new(false, "标记数量已达上限");
        if (Program(r, out var path, out var i) is { } wrong) return wrong;
        store.AddMark(new(Path.GetFileName(path), i.ProductName, clock.UtcNow), path);
        engine.NotifyFilesChanged();
        engine.Enforce();
        return new(true, "已标记");
    }

    /// <returns>Null when the request names a program on this computer that may be restricted.</returns>
    Reply? Program(Request r, out string path, out ExeInfo i)
    {
        (path, i) = ("", new("", "", ""));
        try { path = Path.GetFullPath(r.Path ?? ""); }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException) { return new(false, "文件路径无效"); }
        if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return new(false, "请选择本机上的 .exe 文件");
        if (!File.Exists(path)) return new(false, "找不到这个文件");
        i = info(path);
        if (Protected.Is(path, i, windowsDir, installDir)) return new(false, "这个程序受保护，不能限制（系统组件、杀毒软件、浏览器、VS Code、Python、终端、Claude 或 Game Lock）");
        return null;
    }

    /// <summary>A new daily limit for the named game, program or site, or other minutes for the one with this key.</summary>
    Reply SetLimit(Request r)
    {
        if (store.Damaged) return new(false, "锁定记录已损坏，当前保持全部锁定");
        LimitResult result;
        if (r.Items is { } items && WrongItems(items) is { } no) return no;
        if (r.Key is { } key) result = limits.Change(key, r.Minutes, r.Slots, r.Items);
        else
        {
            DailyLimit wanted;
            if (r.Folder is { } f)
            {
                f = f.Trim();
                if (f.Length is 0 or > 40 || f.Any(char.IsControl)) return new(false, "请给夹子起个名字，最多 40 个字");
                if (r.Items is null) return new(false, "请至少选一个软件或网站");
                wanted = new(LimitKind.Folder, f, "", r.Minutes, r.Slots, r.Items);
                if (store.Limits.Any(l => l.Key == wanted.Key)) return new(false, "已经有同名的夹子了");
            }
            else if (r.Game is { } g)
            {
                if (!IsFolderName(g)) return new(false, "游戏名称无效");
                wanted = new(LimitKind.Game, g, "", r.Minutes, r.Slots);
            }
            else if (r.Site is not null)
            {
                if (Sites.Normalize(r.Site) is not { } d) return new(false, "请输入正确的网址，例如 example.com");
                if (Sites.IsNeeded(d)) return new(false, "这个网站不能封：对时或 Claude 要用到它");
                if (store.BlockedSites.Any(b => d == b || d.EndsWith("." + b, StringComparison.Ordinal))) return new(false, "{0} 已经全天封掉了", Args: [d]);
                wanted = new(LimitKind.Site, d, "", r.Minutes, r.Slots);
            }
            else if (Program(r, out var path, out var i) is { } wrong) return wrong;
            else wanted = new(LimitKind.Program, Path.GetFileName(path), i.ProductName, r.Minutes, r.Slots);
            result = limits.Set(wanted);
        }
        return result switch
        {
            LimitResult.Applied => new(true, "限时已经生效"),
            LimitResult.Waiting => new(true, "6 小时后生效。在那之前仍按原来的限制。"),
            LimitResult.Unchanged => new(true, "限制不变"),
            LimitResult.TooMany => new(false, "限时数量已达上限"),
            LimitResult.NoTrustedTime => new(false, NoTime),
            LimitResult.Unknown => new(false, "找不到这个限时"),
            _ => new(false, "设置不正确：每天 1 到 1439 分钟，或者至少一个 15 分钟以上的时段"),
        };
    }

    static bool IsFolderName(string? g) => !string.IsNullOrWhiteSpace(g) && g.Length <= 200 && g.IndexOfAny(['\\', '/']) < 0 && g is not ("." or "..");

    /// <returns>Null when a folder may hold these. Programs are judged again by their real path when they run.</returns>
    Reply? WrongItems(List<LimitItem> items)
    {
        if (items.Count == 0) return new(false, "请至少选一个软件或网站");
        if (items.Count > DailyLimit.MostItems) return new(false, "一个夹子最多放 {0} 个软件和网站", Args: [DailyLimit.MostItems.ToString()]);
        foreach (var i in items)
        {
            if (i is null || !IsFolderName(i.Target) || i.Product is null or { Length: > 300 } || i.Title is null or { Length: > 200 }) return new(false, "请求无效");
            if (i.Kind == LimitKind.Game) continue;
            if (i.Kind == LimitKind.Site)
            {
                if (i.Product != "" || Sites.Normalize(i.Target) != i.Target) return new(false, "请输入正确的网址，例如 example.com");
                if (Sites.IsNeeded(i.Target)) return new(false, "这个网站不能封：对时或 Claude 要用到它");
                continue;
            }
            if (i.Kind != LimitKind.Program || !i.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return new(false, "请求无效");
            if (Protected.Is(i.Target, new(i.Product, "", ""), windowsDir, installDir)) return new(false, "{0} 受保护，不能限制", Args: [i.Title is { Length: > 0 } t ? t : i.Target]);
        }
        return null;
    }

    Reply CloseSite(Request r) { limits.CloseSite(r.Key ?? ""); return new(true, "已停止计时，网站重新封上"); }

    Reply AddSite(Request r)
    {
        if (store.Damaged) return new(false, "网站记录已损坏");
        if (store.BlockedSites.Count >= 500) return new(false, "网站数量已达上限");
        if (Sites.Normalize(r.Site) is not { } d) return new(false, "请输入正确的网址，例如 example.com");
        if (Sites.IsNeeded(d)) return new(false, "这个网站不能封：对时或 Claude 要用到它");
        store.AddSite(d);
        sitesChanged();
        return new(true, "已封 {0}。已经打开的网页，刷新一下就会被拦住。", Args: [d]);
    }

    Reply SetHours(Request r)
    {
        var result = r.Slots is null ? HoursResult.Invalid : loosening.ChangeHours(r.Slots);
        if (result == HoursResult.Applied) engine.Enforce();
        return result switch
        {
            HoursResult.Applied => new(true, "新的开放时段已经生效"),
            HoursResult.Waiting => new(true, "新时段比现在宽，6 小时后生效。在那之前仍按原来的时段，你可以随时撤回。"),
            HoursResult.NoTrustedTime => new(false, NoTime),
            _ => new(false, "时段设置不正确：至少要有一个时段，每个至少 15 分钟"),
        };
    }

    Reply Grace()
    {
        if (loosening.AskGrace() is { } no) return new(false, no);
        engine.Enforce();
        return new(true, "今天可以玩到 24:00，之后自动锁定。这个月还剩 {0} 天破例。", Args: [loosening.GraceLeft.ToString()]);
    }

    /// <summary>Accepts a request for removal: every question answered and a valid code. Removal itself comes only after the wait.</summary>
    Reply Uninstall(Request r)
    {
        if (timer.Pending is not null) return new(false, "已经申请过卸载，正在等待");
        if (!Questions.Complete(r.Answers)) return new(false, "请先回答全部 10 道题");
        switch (codes.Try(r.Code ?? ""))
        {
            case CodeResult.Ok: return timer.Start() ? new(true, "申请已通过，6 小时后自动卸载。这段时间照常锁定，你可以随时暂停或撤回。") : new(false, NoTime);
            case CodeResult.Wrong: return new(false, "动态密码不正确或已过期");
            case CodeResult.LockedOut: return new(false, "错误次数过多，请 1 小时后再试");
            default: return new(false, NoTime);
        }
    }
}
