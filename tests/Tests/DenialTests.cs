using System.Security.AccessControl; using System.Security.Principal;
using GameLock.Core;
namespace GameLock.Tests;

public class DenialTests : IDisposable
{
    readonly TempDir _d = new(); public void Dispose() => _d.Dispose();
    static string Sddl(string p) => NtfsDenyAcl.RawSddl(p)!; // raw: .NET's own reader merges neighbouring entries
    static string Icacls(string p) { using var x = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("icacls.exe", $"\"{p}\"") { RedirectStandardOutput = true, CreateNoWindow = true })!; return x.StandardOutput.ReadToEnd(); }
    const string Ours = "(D;;WP;;;WD)"; // execute, as SDDL spells bit 0x20
    static bool Has(string p) => Sddl(p).Contains(Ours);
    FileStateStore Store() => Sch.Store(Path.Combine(_d.Path, "state"));
    static Denier New(IJournalStore s, IDenyAcl? a = null) => new(a ?? new NtfsDenyAcl(), s, p => p.Contains(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase));

    [Fact] public void Adds_on_lock_removes_on_open_and_leaves_permissions_identical()
    {
        string a = _d.File(@"steamapps\common\A\a.exe"), b = _d.File(@"steamapps\common\B\b.exe"), c = _d.File(@"steamapps\common\C\c.exe");
        // b: its own explicit entries, including a foreign deny. c: inheritance switched off.
        var fb = new FileInfo(b); var sb = fb.GetAccessControl(); sb.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.WorldSid, null), FileSystemRights.WriteAttributes, AccessControlType.Deny)); sb.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), FileSystemRights.Read, AccessControlType.Allow)); fb.SetAccessControl(sb);
        var fc = new FileInfo(c); var sc = fc.GetAccessControl(); sc.SetAccessRuleProtection(true, true); fc.SetAccessControl(sc);
        var files = new[] { a, b, c }; var before = files.Select(Sddl).ToArray(); var shown = files.Select(Icacls).ToArray(); var den = New(Store());
        Assert.Equal(3, den.Apply(files)); foreach (var f in files) Assert.True(Has(f), Sddl(f));
        Assert.Equal(3, den.Apply(files)); Assert.Equal(before[1].Split("(").Length + 1, Sddl(b).Split("(").Length); // second pass adds nothing
        Assert.Equal("x", File.ReadAllText(a)); File.WriteAllText(a, "x"); // reads and writes still work
        Assert.True(den.RemoveAll()); Assert.Equal(before, files.Select(Sddl).ToArray()); Assert.Equal(shown, files.Select(Icacls).ToArray()); Assert.False(den.HasEntries);
    }

    [Fact] public void A_foreign_identical_entry_is_left_alone()
    {
        var f = _d.File(@"steamapps\common\A\a.exe"); var st = new NtfsDenyAcl(); st.Add(f, st.Inspect(f)!.Id); var before = Sddl(f);
        var den = New(Store()); den.Apply([f]); den.RemoveAll(); Assert.Equal(before, Sddl(f));
    }

    sealed class CrashingAcl(int after) : IDenyAcl
    {
        readonly NtfsDenyAcl _r = new(); int _n;
        public DenyState? Inspect(string p) => _r.Inspect(p);
        public bool Add(string p, FileIdentity i) => _n++ < after ? _r.Add(p, i) : throw new InvalidOperationException("crash");
        public bool Remove(string p, FileIdentity i) => _n++ < after ? _r.Remove(p, i) : throw new InvalidOperationException("crash");
    }

    [Theory] [InlineData(true)] [InlineData(false)]
    public void Crash_midway_through_locking_is_repaired(bool lockedAfterRestart)
    {
        var files = Enumerable.Range(0, 6).Select(i => _d.File($@"steamapps\common\G{i}\g.exe")).ToArray(); var before = files.Select(Sddl).ToArray();
        Assert.Throws<InvalidOperationException>(() => New(Store(), new CrashingAcl(3)).Apply(files)); Assert.Equal(3, files.Count(Has));
        var den = New(Store()); if (lockedAfterRestart) { den.Apply(files); Assert.All(files, f => Assert.True(Has(f))); }
        Assert.True(den.RemoveAll()); Assert.Equal(before, files.Select(Sddl).ToArray());
    }

    [Fact] public void Crash_midway_through_opening_is_repaired()
    {
        var files = Enumerable.Range(0, 6).Select(i => _d.File($@"steamapps\common\G{i}\g.exe")).ToArray(); var before = files.Select(Sddl).ToArray(); New(Store()).Apply(files);
        Assert.Throws<InvalidOperationException>(() => New(Store(), new CrashingAcl(3)).RemoveAll()); Assert.Equal(3, files.Count(Has));
        Assert.True(New(Store()).RemoveAll()); Assert.Equal(before, files.Select(Sddl).ToArray());
    }

    [Fact] public void Moved_replaced_and_deleted_files_are_handled()
    {
        string a = _d.File(@"steamapps\common\A\a.exe"), b = _d.File(@"steamapps\common\B\b.exe"), c = _d.File(@"steamapps\common\C\c.exe"); var den = New(Store()); den.Apply([a, b, c]);
        var moved = Path.Combine(_d.Path, "moved.exe"); File.Move(a, moved); File.Delete(b); File.WriteAllText(b, "new version"); File.Delete(c); Assert.False(Has(b));
        den.Apply([b]); Assert.True(Has(b)); Assert.True(Has(moved));
        Assert.True(den.RemoveAll()); Assert.False(Has(b)); Assert.False(Has(moved));
    }

    [Fact] public void A_link_cannot_redirect_the_denial()
    {
        var outside = _d.File(@"important\tool.exe"); Directory.CreateDirectory(Path.Combine(_d.Path, "steamapps", "common")); var link = Path.Combine(_d.Path, "steamapps", "common", "L");
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{Path.GetDirectoryName(outside)}\"") { CreateNoWindow = true })!.WaitForExit();
        Assert.True(File.Exists(Path.Combine(link, "tool.exe"))); Assert.Empty(ExeScanner.Find([Path.Combine(_d.Path, "steamapps", "common")]));
        New(Store()).Apply([Path.Combine(link, "tool.exe")]); Assert.False(Has(outside)); Directory.Delete(link);
    }
}
