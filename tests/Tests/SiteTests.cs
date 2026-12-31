using GameLock.Core; using Microsoft.Win32;
namespace GameLock.Tests;

/// <summary>Uses a throwaway registry key under the current user and a temporary hosts file, never the real ones.</summary>
public class SiteTests : IDisposable
{
    readonly TempDir _d = new(); readonly string _name = @"Software\GameLockTest-" + Guid.NewGuid().ToString("N"); readonly RegistryKey _root; readonly string _hosts;
    public SiteTests() { _root = Registry.CurrentUser.CreateSubKey(_name); _hosts = Path.Combine(_d.Path, "hosts"); }
    public void Dispose() { _root.Dispose(); Registry.CurrentUser.DeleteSubKeyTree(_name, false); _d.Dispose(); }
    FileStateStore Store() => Sch.Store(Path.Combine(_d.Path, "state"));
    SiteBlocker New() { var s = Store(); return new(_root, "Policies", _hosts, s.LoadSiteJournal, s.SaveSiteJournal); }
    string[] Values(string key) { using var k = _root.OpenSubKey(@"Policies\" + key); return k is null ? [] : [.. k.GetValueNames().Select(n => (string)k.GetValue(n)!).Order()]; }
    const string Chrome = @"Google\Chrome\URLBlocklist", Edge = @"Microsoft\Edge\URLBlocklist";

    [Fact] public void Chosen_sites_are_blocked_from_the_start() => Assert.Equal(["qidian.com"], Store().BlockedSites);

    [Fact] public void Applies_once_restores_when_deleted_and_removes_cleanly()
    {
        var original = "# 我的 hosts\r\n127.0.0.1 localhost"; File.WriteAllText(_hosts, original); var b = New();
        b.Apply(["qidian.com"]); b.Apply(["qidian.com"]); Assert.Equal(["qidian.com"], Values(Chrome)); Assert.Equal(["qidian.com"], Values(Edge)); Assert.Equal(["*://*.qidian.com/*"], Values(@"Mozilla\Firefox\WebsiteFilter\Block"));
        Assert.StartsWith(original, File.ReadAllText(_hosts)); Assert.Contains("0.0.0.0 www.qidian.com", File.ReadAllText(_hosts));
        using (var k = _root.OpenSubKey(@"Policies\" + Chrome, true)!) k.DeleteValue("1"); File.WriteAllText(_hosts, original);
        New().Apply(["qidian.com", "example.com"]); Assert.Equal(["example.com", "qidian.com"], Values(Chrome)); Assert.Contains("0.0.0.0 example.com", File.ReadAllText(_hosts));
        Assert.True(New().RemoveAll()); Assert.Equal(original, File.ReadAllText(_hosts)); using var p = _root.OpenSubKey("Policies"); Assert.True(p is null || p.SubKeyCount == 0);
    }

    [Fact] public void Open_browsers_are_told_only_when_something_changed()
    {
        var s = Store(); int told = 0; string[] seen = []; var b = new SiteBlocker(_root, "Policies", _hosts, s.LoadSiteJournal, s.SaveSiteJournal, () => { told++; seen = Values(Edge); });
        b.Apply([]); Assert.Equal(0, told); b.Apply(["qidian.com"]); Assert.Equal(1, told); Assert.Equal(["qidian.com"], seen); // told after writing, not before
        b.Apply(["qidian.com"]); Assert.Equal(1, told); b.Apply(["qidian.com", "example.com"]); Assert.Equal(2, told); b.RemoveAll(); Assert.Equal(3, told); Assert.Empty(seen);
    }

    [Fact] public void A_limited_site_can_be_opened_and_blocked_again_without_touching_the_others()
    {
        using (var k = _root.CreateSubKey(@"Policies\" + Chrome)) k.SetValue("1", "other.com"); File.WriteAllText(_hosts, "127.0.0.1 localhost"); var s = Store(); int told = 0; var b = new SiteBlocker(_root, "Policies", _hosts, s.LoadSiteJournal, s.SaveSiteJournal, () => told++);
        b.Apply(["qidian.com", "example.com"]); b.Apply(["qidian.com"]); Assert.Equal(2, told); Assert.Equal(["other.com", "qidian.com"], Values(Chrome)); Assert.Equal(["qidian.com"], Values(Edge)); Assert.DoesNotContain("example.com", File.ReadAllText(_hosts));
        b.Apply(["qidian.com", "example.com"]); Assert.Equal(["example.com", "other.com", "qidian.com"], Values(Chrome)); Assert.Contains("0.0.0.0 example.com", File.ReadAllText(_hosts)); b.RemoveAll(); Assert.Equal(["other.com"], Values(Chrome)); Assert.Equal("127.0.0.1 localhost", File.ReadAllText(_hosts));
    }

    [Fact] public void Existing_policies_are_kept()
    {
        using (var k = _root.CreateSubKey(@"Policies\" + Chrome)) { k.SetValue("1", "other.com"); k.SetValue("2", "qidian.com"); } using (var k = _root.CreateSubKey(@"Policies\Google\Chrome")) k.SetValue("HomepageLocation", "x");
        var b = New(); b.Apply(["qidian.com", "example.com"]); Assert.Equal(["example.com", "other.com", "qidian.com"], Values(Chrome)); b.RemoveAll(); Assert.Equal(["other.com", "qidian.com"], Values(Chrome));
        using var g = _root.OpenSubKey(@"Policies\Google\Chrome")!; Assert.Equal("x", g.GetValue("HomepageLocation"));
    }

    [Theory] [InlineData("https://book.qidian.com/info/1010868264/?source=x#top", "book.qidian.com", "qidian.com")] [InlineData("https://www.qidian.com/", "qidian.com", "qidian.com")] [InlineData("看这个 https://m.bilibili.com/video/1 真好看", "m.bilibili.com", "bilibili.com")]
    [InlineData("http://user@news.example.co.uk:8080/a", "news.example.co.uk", "example.co.uk")] [InlineData("https://a.b.example.com.cn", "a.b.example.com.cn", "example.com.cn")] [InlineData("https://docs.google.com/document", "docs.google.com", "docs.google.com")] [InlineData("https://someone.github.io/blog", "someone.github.io", "someone.github.io")] [InlineData("https://go.co", "go.co", "go.co")] [InlineData("https://play.go.co", "play.go.co", "go.co")]
    public void Pasted_links_give_the_site(string pasted, string part, string whole) { Assert.Equal(part, Sites.Normalize(pasted)); Assert.Equal(whole, Sites.Whole(part)); }

    [Theory]
    [InlineData("https://www.Qidian.com/book/1?a=b", "qidian.com")] [InlineData("v.qq.com", "v.qq.com")] [InlineData(" example.com. ", "example.com")] [InlineData("例子.中国", "xn--fsqu00a.xn--fiqs8s")]
    [InlineData("com", null)] [InlineData("com.cn", null)] [InlineData("*", null)] [InlineData("", null)] [InlineData(null, null)] [InlineData("a b.com", null)] [InlineData("1.2.3.4", null)] [InlineData("x.com\r\n0.0.0.0 claude.ai", null)]
    public void Normalizes(string? input, string? expected) => Assert.Equal(expected, Sites.Normalize(input));

    [Fact] public void Sites_needed_for_time_cannot_be_blocked()
    {
        foreach (var d in new[] { "microsoft.com", "google.com", "baidu.com", "qq.com", "apple.com", "cloudflare.com", "claude.ai", "anthropic.com" }) Assert.True(Sites.IsNeeded(d), d);
        Assert.False(Sites.IsNeeded("v.qq.com")); Assert.False(Sites.IsNeeded("qidian.com"));
    }
}
