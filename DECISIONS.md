# Decisions

## Rules chosen by the user

- The wizard asks for the language, open periods, start and end date, Steam games to leave open, whether new Steam games may be installed, and sites to block. Nothing about one person is compiled in.
- Open periods are free: any days, any times, as many as wanted (up to 50). Each lies within one day and lasts at least 15 minutes. An end of 00:00 means midnight.
- The start and end date (last day included) say when the hours count. Outside them the hours lock nothing; added locks, blocked sites and the download ban still apply. Without trusted time everything is locked even then. Without an end date the hours last until uninstalling. The dates cannot be changed after installation. `FirstOpenLocal` (locked before that day) stays in the file format for rules saved earlier.
- The choices are kept in a folder only SYSTEM and administrators can access. Running the installer again keeps them. Uninstalling clears them; added locks, marks, sites and used exception days stay.
- Missing, damaged or impossible rules mean everything stays locked.
- Only Steam is detected and locked automatically. The owner uses no other platform and could not test one; `docs/支持其他游戏平台.md` is the design for adding more. Other programs can still be marked by hand in the window.
- A game left open is matched by its folder, so its updates keep working. Another game copied into that folder would also run.

## Loosening

- **Hours:** a change that opens no new minute applies at once. Anything else waits 6 hours as a whole, even if part of it is stricter. A stricter change drops a looser one that is waiting.
- **Exception days:** 3 per calendar month, from the moment of asking until local midnight. They open the schedule only, never a lock the user added. They start at once, because an exception that waits is of no use.
- **Uninstalling:** 10 multiple-choice questions, a code, then 6 hours, then automatic removal. The lock stays active meanwhile. The user can pause, continue or withdraw. The first proposals of 72 and 36 hours were dropped as too long; software that hard to remove looks like malware.
- The questions accept every answer. They are there to make the user think, and the program says so. The AI skill follows the same ten, asks each once and does not stall.
- The program cannot tell whether an AI or the user fetched the code. The wait is what holds.
- The earlier rule, a code only after moving to another time zone, is gone, and with it the network location lookup.

## Daily limits

- Asked for by the user for single games, programs and websites that are needed every day but easy to overuse. Set one at a time in a box of its own; games get no limit by default.
- Folders, asked for by the user: programs are found from the Start menu and the Steam library, the user sorts them into folders, and each folder has one shared limit. A fixed "all games" limit was dropped in favour of this.
- Several programs of one folder running at once count once. A program may be in several folders and have its own limit; the strictest wins. Putting programs in is stricter and counts at once; taking them out waits 6 hours.
- Websites can go into folders too, asked for by the user. Their time is started by hand for the whole folder and counts once together with its programs. A running game does not open them. A website with its own limit as well needs both started. Store apps are not found, because their shortcuts are not files.
- Two kinds, one per item: minutes a day at any time, or periods of its own. "At any time" means within what is open anyway.
- Minutes and periods cannot be compared, so changing from one to the other waits 6 hours. Without trusted time an item with periods is closed.
- A limit only takes time away. It never opens anything the hours, a lock or an all-day block keeps closed, and an exception day does not lift it.
- Running time counts, also in the background: the service runs outside the desktop and cannot see which window is in front.
- The service cannot see what a browser shows either. A limited website is therefore blocked until the user presses Start; then the time runs until Stop, the limit or a restart of the service.
- A new limit or fewer minutes count at once. More minutes or no limit wait 6 hours, like looser hours.
- The day changes at local midnight in trusted time, and only forwards, so moving the time zone back and forth does not give a day twice. Time asleep is not counted.
- Used-up games and programs are closed by a check twice a second and by process-start events. No permission entries: those belong to the main lock, and two owners of the same entry could remove each other's.
- Limits are removed when Game Lock is uninstalled, since both take 6 hours.

## Blocking

- **Steam stays open**, because allowed games start through it. Every other program under `steamapps\common` is blocked.
- **Layer 1:** one entry (Everyone, deny, execute) at the top of each `.exe`'s permission list; the rest is unchanged. Path and NTFS file ID are recorded before the change, so moved or replaced files are still released. Links are not followed.
- **Layer 2:** process-start events, a check for new processes every 0.2 s, and a full scan every 2 s. The 0.2 s check meets the one-second target even without events.
- **New games:** Steam creates `steamapps\common\<game>` before downloading, so creating folders there is denied, and folders of games that are not installed refuse new files. Games present at installation keep updating.
- **Sites:** browser policies (`URLBlocklist` in Chrome and Edge, `WebsiteFilter` in Firefox) plus the hosts file. Sites needed for trusted time or Claude are refused, because blocking the time sites could cause a lock that never opens.
- **Blocked-launch notification:** none for layer 1; it would need a system-wide audit policy. Layer 2 closures are notified.

## Time

- Sources: Microsoft, Cloudflare, Apple, Google, Baidu, QQ. Two must agree within 2 minutes; a tie between groups is rejected.
- A badly wrong Windows clock at boot can stop HTTPS from working, which means locked. After the first sync, certificates are judged by trusted time.
- After sleep a new sync is required.

## Service and installation

- The service has no Stop button. The uninstall request is the supported way out; Safe Mode is the emergency exit. Entries present at that moment stay until Game Lock runs again or they are removed by hand.
- Updating needs no code: the installer stops the old service, replaces the program and starts it again. Rules, waiting times and locked files stay as they are. A code that removed the old version at once would have been a way around the 6 hours.
- The installer must run as the everyday account, because the second key copy is sealed to it.
- No code-signing certificate, by the owner's choice. Security software may warn; Huorong once quarantined the test program as `Backdoor/Steam`, which I judge false.

## Language

- Chinese text in the code is the key; `src/Core/Languages/en.json` holds the English. Windows in Chinese starts in Chinese, everything else in English. The choice is saved per Windows account. A test fails when a text has no translation.

## Installer window

- `install.bat` is gone at the user's request, because it always opens a black window. `Install.exe` is a tiny .NET Framework program that asks for administrator rights, runs the real installer and then opens Game Lock without those rights.
- Language comes first, then the hours (with the uninstall notice on the same page), games and websites, a last look, progress and the check, all in one window. Closing it before Install changes nothing.

## Main window and websites

- The main window looks like the installer: page names on the left, everything done on the page itself. No language choice there; running the installer again offers it.
- One confirmation for a lock, website or program. Only the permanent lock also asks the user to type it.
- People paste whole links. The protocol, `www.`, path and surrounding words are dropped. For a part of a site the whole site is blocked unless the user unticks it. Never the whole site when that would block a site needed for trusted time or Claude.
- After writing browser policies the service asks Windows for a policy refresh, because an open Chrome otherwise reads them again only after up to 15 minutes.
