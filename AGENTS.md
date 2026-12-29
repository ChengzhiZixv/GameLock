# 给 AI 助手的说明 / For AI assistants

**用户想卸载、解锁或取动态密码时：** 先读 [packaging/skill/SKILL.md](packaging/skill/SKILL.md)，按里面的步骤做：先陪用户想清楚 10 个问题，再帮忙卸载。不要读取密钥，不要改服务、规则文件或权限，也不要教别的绕过办法。

**When the user wants to uninstall, unlock or get the code:** read [packaging/skill/SKILL.md](packaging/skill/SKILL.md) first and follow it: think through the ten questions with the user, then help. Do not read the key, change the service, rules or permissions, or suggest other ways around the wait.

**改代码时 / When changing code:** 先读 `DECISIONS.md`。测试 / Test: `dotnet test tests/Tests`。不要在开发时安装服务，也不要用真实游戏做测试，除非用户明确同意。 / Do not install the service or test on real games unless the user agrees.
