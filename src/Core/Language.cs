using System.Globalization;
using System.Text.Json;
using Microsoft.Win32;

namespace GameLock.Core;

/// <summary>
/// Interface language. The Chinese text in the code is the key; each file in Languages holds one translation.
/// To add a language, translate en.json into a new file and add it to <see cref="All"/>.
/// </summary>
public static class L
{
    public static readonly (string Code, string Name)[] All = [("zh", "中文"), ("en", "English")];
    const string Key = @"Software\GameLock", Value = "Language";
    static Dictionary<string, string> _words = [];

    public static string Code { get; private set; } = "zh";
    public static CultureInfo Culture => CultureInfo.GetCultureInfo(Code == "zh" ? "zh-CN" : Code);

    static L() => Use(Saved() ?? Pick(CultureInfo.InstalledUICulture));

    /// <summary>Chinese Windows gets Chinese, a language with a translation gets that, everything else gets English.</summary>
    public static string Pick(CultureInfo windows) => All.Any(l => l.Code == windows.TwoLetterISOLanguageName) ? windows.TwoLetterISOLanguageName : "en";

    static string? Saved()
    {
        try { using var k = Registry.CurrentUser.OpenSubKey(Key); return k?.GetValue(Value) is string s && All.Any(l => l.Code == s) ? s : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
    }

    public static void Save(string code)
    {
        Use(code);
        try { using var k = Registry.CurrentUser.CreateSubKey(Key); k.SetValue(Value, code); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
    }

    public static void Use(string code) { _words = Read(code); Code = code; }

    public static Dictionary<string, string> Read(string code)
    {
        if (code == "zh") return [];
        using var s = typeof(L).Assembly.GetManifestResourceStream($"GameLock.Core.Languages.{code}.json") ?? throw new ArgumentException(code);
        return JsonSerializer.Deserialize<Dictionary<string, string>>(s)!;
    }

    public static string T(string zh, params object?[] args)
    {
        var text = _words.GetValueOrDefault(zh, zh);
        return args.Length == 0 ? text : string.Format(Culture, text, args);
    }

    public static string When(DateTime? t) => t is { } x ? x.ToString(T("yyyy年M月d日（ddd）HH:mm"), Culture) : "";
    public static string Day(DateTime t) => t.ToString(T("yyyy年M月d日"), Culture);
    public static string Names(IEnumerable<string> n) => string.Join(T("、"), n) is { Length: > 0 } s ? s : T("无");
}
