using System.Security.Cryptography;
using System.Text;
using GameLock.Core;
using static GameLock.Core.L;

namespace GameLock.KeyHelper;

/// <summary>Prints the current uninstall code. The code only starts the six-hour wait; the service does the waiting.</summary>
static class Program
{
    static async Task<int> Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        byte[] key;
        try { key = Convert.FromBase64String(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "key.dat")), null, DataProtectionScope.CurrentUser))); }
        catch (Exception e) when (e is IOException or CryptographicException or UnauthorizedAccessException or FormatException) { Console.WriteLine(T("无法读取密钥。")); return 1; }

        var clock = TrustedClock.CreateDefault();
        await clock.SyncAsync(default);
        if (clock.UtcNow is not { } now) { Console.WriteLine(T("尚未取得可信的网络时间，请联网后再试")); return 1; }
        Console.WriteLine(T("动态密码（最多 10 分钟内有效）：{0}", Totp.Code(key, Totp.Step(now))));
        return 0;
    }
}
