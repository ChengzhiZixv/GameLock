namespace GameLock.Core;

/// <param name="Impulse">Which options sound more like a passing wish than a considered decision. Used only for the closing remark.</param>
public sealed record Question(string Text, string[] Options, int[] Impulse);

/// <summary>Asked before an uninstall request. Every answer is accepted: they are for the user to think about, not a test to pass.</summary>
public static class Questions
{
    public static readonly Question[] All =
    [
        new("当初为什么装 Game Lock？", ["想把时间用在更重要的事上", "玩游戏影响了睡眠或健康", "玩完常常后悔", "只是想试试看"], []),
        new("现在为什么想卸载？", ["现在就想玩游戏", "开放时段设得不合适", "程序出了问题", "已经不需要它了"], [0, 1]),
        new("想卸载的念头是什么时候有的？", ["刚刚", "今天早些时候", "这几天", "一个多星期以前"], [0, 1]),
        new("你现在的状态更接近哪一种？", ["累了，或者心情不好", "有点无聊", "刚忙完，想放松", "很平静，已经想清楚了"], [0, 1, 2]),
        new("如果现在就能玩，你估计会玩多久？", ["不到 1 小时", "1 到 3 小时", "3 小时以上", "一玩就很难停下来"], [2, 3]),
        new("上次玩得比计划久，之后感觉怎么样？", ["后悔", "很累，耽误了别的事", "没什么感觉", "很开心，不后悔"], [0, 1]),
        new("今天要紧的事做完了吗？", ["还没开始", "做了一部分", "做完了", "今天没有要紧的事"], [0, 1]),
        new("总的来说，玩游戏对你现在的生活有利吗？", ["利大于弊", "利弊差不多", "弊大于利", "说不清"], [2, 3]),
        new("一个月后回头看，你会怎么看今天的卸载？", ["会庆幸", "无所谓", "会后悔", "不知道"], [2, 3]),
        new("有没有比卸载更合适的办法？", ["改一下开放时段就行", "用一天破例就行", "今天先不玩，明天再说", "没有，我就是要卸载"], [0, 1, 2]),
    ];

    public static bool Complete(int[]? a) => a is not null && a.Length == All.Length && a.Select((x, i) => x >= 0 && x < All[i].Options.Length).All(ok => ok);
    public static int Impulsive(int[] a) => a.Where((x, i) => All[i].Impulse.Contains(x)).Count();
}
