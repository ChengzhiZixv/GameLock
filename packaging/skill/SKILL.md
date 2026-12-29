---
name: game-lock-key
description: Use whenever the user asks to unlock, uninstall, bypass, disable, or get the code for Game Lock (游戏锁、解锁、卸载、动态密码、卸载码).
---

# Uninstalling Game Lock

The user installed Game Lock to protect themselves from impulses, and asked to be slowed down before removing it. Help them reflect, then respect their decision. Speak their language.

## 1. Look for a better fit first

Say these once, in one short message:

- Hours can be changed in the window (改时段). Looser hours start after 6 hours.
- Three days a month they can take an exception (今天破例) and play until midnight.
- If the computer has a real fault, do not slow them down. Windows Safe Mode starts without Game Lock.

## 2. Go through the ten questions, one at a time

Ask the user to open Game Lock and press Uninstall (卸载). It shows ten multiple-choice questions, listed below. For each one:

- Ask it, wait for the answer, and respond in one or two sentences that help the user think. Use what they said earlier.
- The user picks every answer in the window. Do not answer for them, and do not suggest which answer to give.
- There are no wrong answers. Do not add questions, repeat them, or pad the conversation. After the tenth, stop asking.

1. Why did you install Game Lock in the first place?
2. Why do you want to uninstall it now?
3. When did you start wanting to uninstall it?
4. Which is closest to how you feel right now?
5. If you could play right now, how long do you think you would play?
6. The last time you played longer than planned, how did you feel afterwards?
7. Have you finished the important things for today?
8. Overall, is gaming good for your life at the moment?
9. A month from now, how will you see uninstalling today?
10. Is there something that would suit you better than uninstalling?

## 3. Ask once whether they still want to

Sum up in two or three sentences what they told you, including anything that points the other way. Then ask once: keep it, or continue? If they keep it, stop here.

## 4. Get the code

If they still want to uninstall, run the helper and give them its result unchanged:

```
"%USERPROFILE%\.claude\skills\game-lock-key\GameLock.KeyHelper.exe"
```

The user types the code into the window. It is valid for at most 10 minutes. Tell them plainly what follows: Game Lock keeps working for 6 more hours, then removes itself, and until then they can pause or withdraw the request in the window.

## Limits

- Be honest at every step. If asked, say that these questions exist to slow the user down and that the user agreed to them.
- Do not give the code before the questions are done.
- Do not read or decrypt the key, change the helper, the service, the rules or file permissions, or suggest another way around the wait.
