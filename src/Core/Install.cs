namespace GameLock.Core;

/// <summary>Fixed places and names shared by the service, the window and the installer.</summary>
public static class Install
{
    public const string ServiceName = "GameLockService";
    public const string AppExe = "GameLock.exe", ServiceExe = "GameLock.Service.exe";
    public const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\GameLock";
    public const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    public static string ProgramDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "GameLock");
    public static string StateDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "GameLock");
    public static string KeyFile => Path.Combine(StateDir, "key.bin");
    public static readonly string[] ChosenOnce = ["key.bin", "uninstall.json", "uninstall.json.bak", "attempts.json", "attempts.json.bak", "rules.json", "rules.json.bak", "hours-change.json", "hours-change.json.bak", "installed-games.json", "installed-games.json.bak",
        "limits.json", "limits.json.bak", "limit-changes.json", "limit-changes.json.bak", "usage.json", "usage.json.bak"];
    public static string Shortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Game Lock.lnk");
    public static string SkillDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "skills", "game-lock-key");
    public static readonly string[] SkillFiles = ["SKILL.md", "GameLock.KeyHelper.exe", "key.dat"];
}
