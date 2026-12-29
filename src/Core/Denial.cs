
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace GameLock.Core;

public sealed record FileIdentity(ulong Volume, string FileId);
public sealed record JournalEntry(string Path, FileIdentity Id);
public sealed record DenyState(FileIdentity Id, string RealPath, bool HasOurEntry, bool Supported);

public interface IDenyAcl
{
    /// <summary>Null when the file is missing or cannot be opened.</summary>
    DenyState? Inspect(string path);
    bool Add(string path, FileIdentity id);
    /// <summary>Removes the entry from this exact file, wherever it now lives. True when the entry is certainly gone.</summary>
    bool Remove(string path, FileIdentity id);
}

/// <summary>
/// Adds and removes one exact access entry: Everyone, deny, one fixed right (execute by default), not inherited, first in the list.
/// The rest of the list is copied byte for byte, so existing permissions stay as they were.
/// </summary>
public sealed class NtfsDenyAcl(int mask = NtfsDenyAcl.Execute) : IDenyAcl
{
    public const int AddFile = 0x2, AddFolder = 0x4, Execute = 0x20;
    static readonly SecurityIdentifier Everyone = new(WellKnownSidType.WorldSid, null);

    public DenyState? Inspect(string path)
    {
        using var h = OpenPath(path, write: false);
        if (h is null || Identity(h) is not { } id || FinalPath(h) is not { } real) return null;
        var sd = Read(h);
        return new(id, real, sd?.DiscretionaryAcl is { } acl && IndexOfOurs(acl) >= 0, sd?.DiscretionaryAcl is not null);
    }

    public bool Add(string path, FileIdentity id)
    {
        using var h = OpenPath(path, write: true);
        if (h is null || Identity(h) != id) return false;
        // No list at all means "everyone may do anything"; adding one entry would shut everyone out.
        if (Read(h) is not { DiscretionaryAcl: { } acl } sd) return false;
        if (IndexOfOurs(acl) >= 0) return true;
        acl.InsertAce(0, new CommonAce(AceFlags.None, AceQualifier.AccessDenied, mask, Everyone, false, null));
        return Write(h, sd);
    }

    public bool Remove(string path, FileIdentity id)
    {
        using var atPath = OpenPath(path, write: true);
        bool ok = atPath is null || RemoveFrom(atPath);
        if (atPath is not null && Identity(atPath) == id) return ok;
        // The file was moved or replaced since: follow it by its NTFS identity.
        var root = Path.GetPathRoot(path);
        if (root is null || !Directory.Exists(root)) return false;
        using var byId = OpenById(root, id);
        if (byId is not null) return RemoveFrom(byId) && ok;
        // Nothing opened at either place. Only call it done if the file is really gone, not merely busy.
        return ok && (atPath is not null || !Path.Exists(path));
    }

    /// <summary>The permission list exactly as stored, for comparing before and after. Null when unreadable.</summary>
    public static string? RawSddl(string path)
    {
        using var h = OpenPath(path, write: false);
        return h is null ? null : Read(h)?.GetSddlForm(AccessControlSections.Access);
    }

    bool RemoveFrom(SafeFileHandle h)
    {
        if (Read(h) is not { DiscretionaryAcl: { } acl } sd) return true;
        int i = IndexOfOurs(acl);
        if (i < 0) return true;
        acl.RemoveAce(i);
        return Write(h, sd);
    }

    int IndexOfOurs(RawAcl acl)
    {
        for (int i = 0; i < acl.Count; i++)
            if (acl[i] is CommonAce { AceQualifier: AceQualifier.AccessDenied, AceFlags: AceFlags.None } a && a.AccessMask == mask && a.SecurityIdentifier == Everyone)
                return i;
        return -1;
    }

    static RawSecurityDescriptor? Read(SafeFileHandle h)
    {
        GetKernelObjectSecurity(h, 4, null, 0, out int need);
        if (need <= 0) return null;
        var buf = new byte[need];
        return GetKernelObjectSecurity(h, 4, buf, need, out _) ? new RawSecurityDescriptor(buf, 0) : null;
    }

    static bool Write(SafeFileHandle h, RawSecurityDescriptor sd)
    {
        var flags = sd.ControlFlags;
        // Windows drops the "auto-inherited" marker unless asked to keep it.
        if (flags.HasFlag(ControlFlags.DiscretionaryAclAutoInherited)) sd.SetFlags(flags | ControlFlags.DiscretionaryAclAutoInheritRequired);
        var buf = new byte[sd.BinaryLength];
        sd.GetBinaryForm(buf, 0);
        return SetKernelObjectSecurity(h, 4, buf);
    }

    const uint ReadControl = 0x20000, WriteDac = 0x40000, ReadAttributes = 0x80, ShareAll = 7, Flags = 0x02000000 | 0x00200000; // backup semantics, do not follow links

    static SafeFileHandle? OpenPath(string path, bool write)
    {
        var h = CreateFileW(@"\\?\" + path, ReadControl | ReadAttributes | (write ? WriteDac : 0), ShareAll, 0, 3, Flags, 0);
        if (!h.IsInvalid) return h;
        h.Dispose();
        return null;
    }

    static SafeFileHandle? OpenById(string root, FileIdentity id)
    {
        using var vol = CreateFileW(root, ReadAttributes, ShareAll, 0, 3, 0x02000000, 0);
        if (vol.IsInvalid || Identity(vol)?.Volume != id.Volume) return null;
        var d = new FileIdDescriptor { Size = Marshal.SizeOf<FileIdDescriptor>(), Type = 2 };
        var bytes = Convert.FromHexString(id.FileId);
        d.Low = BitConverter.ToUInt64(bytes, 0); d.High = BitConverter.ToUInt64(bytes, 8);
        var h = OpenFileById(vol, ref d, ReadControl | WriteDac | ReadAttributes, ShareAll, 0, Flags);
        if (!h.IsInvalid) return h;
        h.Dispose();
        return null;
    }

    static FileIdentity? Identity(SafeFileHandle h) =>
        GetFileInformationByHandleEx(h, 18, out var i, Marshal.SizeOf<FileIdInfo>())
            ? new(i.Volume, Convert.ToHexString([.. BitConverter.GetBytes(i.Low), .. BitConverter.GetBytes(i.High)])) : null;

    static string? FinalPath(SafeFileHandle h)
    {
        var sb = new StringBuilder(2048);
        int n = GetFinalPathNameByHandleW(h, sb, sb.Capacity, 0);
        if (n <= 0 || n >= sb.Capacity) return null;
        var s = sb.ToString();
        return s.StartsWith(@"\\?\UNC\") ? null : s.StartsWith(@"\\?\") ? s[4..] : s;
    }

    [StructLayout(LayoutKind.Sequential)] struct FileIdInfo { public ulong Volume, Low, High; }
    [StructLayout(LayoutKind.Sequential)] struct FileIdDescriptor { public int Size, Type; public ulong Low, High; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string n, uint access, uint share, nint sa, uint disp, uint flags, nint t);
    [DllImport("kernel32.dll", SetLastError = true)] static extern SafeFileHandle OpenFileById(SafeFileHandle vol, ref FileIdDescriptor id, uint access, uint share, nint sa, uint flags);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetFileInformationByHandleEx(SafeFileHandle h, int cls, out FileIdInfo i, int size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern int GetFinalPathNameByHandleW(SafeFileHandle h, StringBuilder s, int n, uint f);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool GetKernelObjectSecurity(SafeFileHandle h, int info, byte[]? sd, int len, out int need);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool SetKernelObjectSecurity(SafeFileHandle h, int info, byte[] sd);
}

public interface IDenier
{
    /// <summary>Ensures every blocked file in <paramref name="paths"/> is denied. Returns how many are denied now.</summary>
    int Apply(IEnumerable<string> paths);
    /// <summary>Removes every recorded entry. True when none are left.</summary>
    bool RemoveAll();
    bool HasEntries { get; }
}

public interface IJournalStore { IReadOnlyList<JournalEntry> LoadJournal(); void SaveJournal(IReadOnlyList<JournalEntry> entries); }

/// <summary>Layer 1. The journal is always written before a permission changes.</summary>
public sealed class Denier(IDenyAcl acl, IJournalStore store, Func<string, bool> isBlocked) : IDenier
{
    readonly Lock _gate = new();
    Dictionary<FileIdentity, JournalEntry>? _entries;
    Dictionary<FileIdentity, JournalEntry> Entries => _entries ??= store.LoadJournal().GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.Last());

    public bool HasEntries { get { lock (_gate) return Entries.Count > 0; } }

    public int Apply(IEnumerable<string> paths)
    {
        lock (_gate)
        {
            var byPath = Entries.Values.Select(e => e.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var add = new List<JournalEntry>();
            int denied = 0; bool dirty = false;
            foreach (var path in paths)
            {
                // Judge the real location, so a link cannot steer the service at some other file.
                if (acl.Inspect(path) is not { Supported: true } s || !isBlocked(s.RealPath)) continue;
                bool ours = Entries.ContainsKey(s.Id);
                if (s.HasOurEntry)
                {
                    denied++;
                    // Windows can hand a replaced file's permissions to its replacement: same path, new identity.
                    if (!ours && byPath.Contains(s.RealPath)) { Entries[s.Id] = new(s.RealPath, s.Id); dirty = true; }
                    continue;
                }
                add.Add(new(s.RealPath, s.Id));
                if (!ours) { Entries[s.Id] = add[^1]; dirty = true; }
            }
            if (dirty) store.SaveJournal([.. Entries.Values]);
            foreach (var e in add) if (acl.Add(e.Path, e.Id)) denied++;
            return denied;
        }
    }

    public bool RemoveAll()
    {
        lock (_gate)
        {
            if (Entries.Count == 0) return true;
            foreach (var e in Entries.Values.ToList())
                if (acl.Remove(e.Path, e.Id)) Entries.Remove(e.Id);
            store.SaveJournal([.. Entries.Values]);
            return Entries.Count == 0;
        }
    }
}

public static class ExeScanner
{
    static readonly EnumerationOptions Options = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
    public static List<string> Find(IEnumerable<string> roots)
    {
        var found = new List<string>();
        foreach (var r in roots)
        {
            try { found.AddRange(Directory.EnumerateFiles(r, "*.exe", Options)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return found;
    }
}
