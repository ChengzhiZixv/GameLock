# Game Lock

[中文](README.md)

A Windows program that helps you play fewer Steam games: outside the hours you choose, games do not open.

> **Before you install:** to uninstall, you answer 10 multiple-choice questions and then **wait 6 hours**. You can pause or withdraw during that time. Looser hours also take 6 hours.

> This is a personal learning project.

## What it does

- **Your own hours:** each period has its days and times, add as many as you like; all other times are locked
- **Start and end date:** without an end date the rules last until you uninstall
- **Your own exceptions:** it finds your installed Steam games and you choose which are always allowed
- **3 exception days a month:** play until 24:00 that day; when they are used up, you wait for the next month
- **No new Steam games** (optional)
- **Websites blocked all day** (optional, just paste the link; works best in Chrome and Edge)
- **Single limits:** for one game, program or website, choose either minutes a day at any time, or set hours only. A limit only makes things stricter: locked hours stay locked
- **Folders:** it lists the games and programs on your computer; tick some, add websites if you like, and they share one limit, for example 1 hour a day for all games together
- **Changing the computer's clock does not help;** without network time everything stays locked
- **Chinese and English interface**

Your rules and the list of games stay on your computer. The program only contacts a few large websites to check the time.

## Install

You need 64-bit Windows 10 or 11.

1. Save and quit your games.
2. [Download GameLock.zip](../../releases/latest), unzip it, double-click `Install.exe`, and choose Yes in the Windows administrator prompt.
3. Choose a language and your rules, check them, and press Install.
4. `Game Lock check report.txt` appears on the desktop. Every line should say "passed".

The program has no code-signing certificate, so Windows or security software may warn you. Decide for yourself. Running the installer again updates the program and keeps your rules.

## Changing the rules later

| What | When it takes effect |
|---|---|
| Stricter hours, a lock, another program or website | at once |
| A single limit or folder, more in a folder, or a stricter limit | at once |
| Looser hours | after 6 hours; can be withdrawn |
| A looser limit, the other kind, none, or less in a folder | after 6 hours; enter the present setting again to withdraw |
| Exception today | at once, 3 days a month; not through a lock you added |
| Uninstall | 6 hours after the questions and the [code](docs/动态密码.md) (page in Chinese) |

Locks you added, blocked websites, the always-allowed list and the download ban cannot be loosened one by one; you would have to uninstall. Locks you added and websites blocked after installation come back if you reinstall.

**How minutes count:** games and programs count while they are open, even in the background. Several programs of one folder open at once count once. A program can have its own limit and be in a folder; whichever runs out first closes it. Websites in a folder also open only when you press Start, and share its time. The program cannot see how long you use a website, so a limited one stays blocked until you press Start, and is blocked again when you press Stop or the time runs out. A website with set hours opens and closes by itself. Pages already open are stopped only when refreshed.

If a fault stops you from using your computer, start Windows in Safe Mode. Game Lock does not run there.

## Epic and other platforms

Only Steam is supported, because the author uses nothing else and could not test it. A [design](docs/支持其他游戏平台.md) (in Chinese) is ready for you to hand to an AI together with the code. Contributions are welcome.

## Build it yourself

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download), then run:

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

License: [MIT](LICENSE).
