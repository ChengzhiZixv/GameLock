using System.Globalization; using System.Runtime.CompilerServices; using System.Text.RegularExpressions;
using GameLock.Core;
namespace GameLock.Tests;

public class LanguageTests
{
    static string Src([CallerFilePath] string me = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(me)!, @"..\..\src"));
    static IEnumerable<string> Files() => Directory.EnumerateFiles(Src(), "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(@"\Launcher\") && !f.Contains(@"\obj\") && !f.Contains(@"\bin\"));
    static readonly string[] NotShown = ["火绒", "奇虎", "帮助", "官网", "修复", "中文", "请选择界面语言。\\nChoose a language."];

    [Fact] public void Every_text_has_a_translation_with_the_same_blanks()
    {
        var words = L.Read("en"); var used = new HashSet<string>();
        foreach (var f in Files()) foreach (var line in File.ReadLines(f).Where(l => !l.TrimStart().StartsWith("//")))
            foreach (Match m in Regex.Matches(line, "(\\$?)\"((?:[^\"\\\\]|\\\\.)*)\""))
            {
                if (!Regex.IsMatch(m.Groups[2].Value, "[一-龥]") || NotShown.Contains(m.Groups[2].Value)) continue; var t = m.Groups[2].Value.Replace("\\n", "\n");
                Assert.True(m.Groups[1].Value == "", $"use T(\"...{{0}}\", x) instead of: {t}"); Assert.True(words.ContainsKey(t), $"{Path.GetFileName(f)}: no English for: {t}"); used.Add(t);
            }
        Assert.True(used.Count > 200); Assert.Equal([], words.Keys.Where(k => Regex.IsMatch(k, "[一-龥]") && !used.Contains(k)));
        static string Blanks(string s) => string.Join(",", Regex.Matches(s, @"\{\d\}").Select(m => m.Value).Order());
        foreach (var (zh, en) in words) { Assert.Equal(Blanks(zh), Blanks(en)); Assert.DoesNotMatch("[一-龥]", en); }
    }

    [Theory] [InlineData("zh-CN", "zh")] [InlineData("zh-TW", "zh")] [InlineData("en-US", "en")] [InlineData("fr-FR", "en")]
    public void Windows_language_decides_at_first(string windows, string want) => Assert.Equal(want, L.Pick(CultureInfo.GetCultureInfo(windows)));

    [Fact] public void Skill_lists_the_same_questions_as_the_window()
    {
        var skill = File.ReadAllText(Path.Combine(Src(), @"..\packaging\skill\SKILL.md")); var words = L.Read("en"); Assert.Equal(10, Questions.All.Length);
        for (int i = 0; i < 10; i++) { Assert.Contains($"{i + 1}. {words[Questions.All[i].Text]}", skill); Assert.InRange(Questions.All[i].Options.Length, 3, 4); Assert.All(Questions.All[i].Impulse, x => Assert.InRange(x, 0, Questions.All[i].Options.Length - 1)); }
    }
}
