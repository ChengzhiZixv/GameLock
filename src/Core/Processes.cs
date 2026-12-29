using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace GameLock.Core;

public interface IProcessSystem
{
    int[] ListPids();
    /// <summary>Full path of the executable, or null when it cannot be read.</summary>
    string? PathOf(int pid);
    /// <summary>Terminates the process only if it still runs from <paramref name="expectedPath"/>.</summary>
    bool Terminate(int pid, string expectedPath);
}

public sealed class WindowsProcesses : IProcessSystem
{
    const uint Query = 0x1000, TerminateRight = 1;

    public int[] ListPids()
    {
        var buf = new int[2048];
        while (true)
        {
            if (!K32EnumProcesses(buf, buf.Length * 4, out int bytes)) return [];
            if (bytes < buf.Length * 4) return buf[..(bytes / 4)];
            buf = new int[buf.Length * 2];
        }
    }

    public string? PathOf(int pid)
    {
        if (pid <= 4) return null;
        using var h = OpenProcess(Query, false, pid);
        return h.IsInvalid ? null : ImagePath(h);
    }

    public bool Terminate(int pid, string expectedPath)
    {
        // One handle for both the check and the kill, so a reused process id cannot be hit.
        using var h = OpenProcess(Query | TerminateRight, false, pid);
        return !h.IsInvalid && string.Equals(ImagePath(h), expectedPath, StringComparison.OrdinalIgnoreCase) && TerminateProcess(h, 1);
    }

    static string? ImagePath(SafeProcessHandle h)
    {
        var sb = new StringBuilder(4096);
        int n = sb.Capacity;
        return QueryFullProcessImageNameW(h, 0, sb, ref n) ? sb.ToString() : null;
    }

    [DllImport("kernel32.dll")] static extern bool K32EnumProcesses([Out] int[] pids, int cb, out int needed);
    [DllImport("kernel32.dll", SetLastError = true)] static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool TerminateProcess(SafeProcessHandle h, uint code);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool QueryFullProcessImageNameW(SafeProcessHandle h, uint f, StringBuilder s, ref int n);
}
