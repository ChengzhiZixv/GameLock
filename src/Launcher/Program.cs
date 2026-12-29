using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace GameLock.Launcher;

/// <summary>What the user double-clicks. Starts the installer with administrator rights, then opens the window without them.</summary>
static class Program
{
    static string Say(string zh, string en) => CultureInfo.InstalledUICulture.TwoLetterISOLanguageName == "zh" ? zh : en;

    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        var setup = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app", "GameLock.Setup.exe");
        if (!File.Exists(setup)) return Fail(Say("没有找到 app 文件夹里的安装程序。\n\n请先把压缩包完整解压，再双击 Install.exe。如果已经解压，它可能被杀毒软件隔离了。", "The installer in the app folder is missing.\n\nUnzip the whole package first, then double-click Install.exe. If you did, security software may have quarantined it."));
        int result;
        try
        {
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            using var p = Process.Start(new ProcessStartInfo(setup, "\"" + profile + "\"") { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(setup) });
            p.WaitForExit(); result = p.ExitCode;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { return Fail(Say("你没有同意管理员许可，所以没有安装，电脑没有任何改动。\n\n想安装时，请再双击一次 Install.exe，然后点“是”。", "You did not give administrator permission, so nothing was installed or changed.\n\nTo install, double-click Install.exe again and choose Yes.")); }
        catch (Win32Exception e) { return Fail(Say("安装程序打不开：", "The installer could not start: ") + e.Message); }
        var app = Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "GameLock", "GameLock.exe");
        if (result != 2 && File.Exists(app)) Process.Start(new ProcessStartInfo(app) { UseShellExecute = true });
        return result;
    }

    static int Fail(string text) { MessageBox.Show(text, "Game Lock", MessageBoxButtons.OK, MessageBoxIcon.Warning); return 1; }
}
