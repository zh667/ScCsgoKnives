# 1.6.0 补充修复：武器箱抽到别的模组物品/未知方块、装配台枪械按等级排序（2026-12-04）

版本仍叫 1.6.0，不发 Release（用户决定）。分支 `fix/feedback-1204-160`，基于 main d37a4ac。

## 玩家反馈
1. 装配台的枪械列表建议按制作等级排序。
2. 武器箱希望只抽原版物品，现在会刷模组物品和未知方块。用户确认：修这个 bug，保留 CS 自己的奖品（枪、刀、配件、弹药）。

## 武器箱：根因
- 每次进世界，引擎都会重建全部方块对象，并按这个世界存档里的编号表给模组方块重新分配编号（`SubsystemBlocksManager.Initialize` → `BlocksManager.InitializeBlocks`，1.9.3.1/1.9.4/1.9.5.1 都一样）。
- 武器箱奖品表只在主菜单加载完时算一次（`CaseRegistry.Reload`，在 `OnLoadingFinished` 里），CS 奖品存的是当时的方块编号。
- 世界如果是在另一套模组组合下存的（先装了别的带方块的模组、或装卸过模组），CS 方块在这个世界里的编号就和主菜单不同；旧编号此时要么是空号（显示“未知方块(数字)”），要么被别的模组方块占着（开出别的模组物品）。原版物品编号固定，不受影响。
- 原来的“只放原版和 CS 物品”过滤也只在主菜单查了一次，所以没拦住。

## 改动
- `CaseRegistry`：进世界时（`OnProjectLoaded`）重新解析奖品；另外每次取奖品表时比对“武器箱方块对象是不是解析时那个”，方块被重建过就再解析一次（加锁）。
- 开箱（`SubsystemScCaseBlockBehavior.OnUse`）：只抽“编号仍然指向自己那个方块、且是原版或 CS 方块”的奖品（`CaseRegistry.Resolves`），滚动条也一样；一个都不剩时提示无效且不消耗箱子。
- 装配台：`ScWeaponCrafting.WorkbenchOrder` = 刀照旧在前，枪按制作等级从低到高，同等级保持原来的顺序；“全部”和各分类页都按这个顺序。
- 更新日志 `docs/changelog-1.6.0.md` 加了装配台排序一条（武器箱那条原本就写着“不会开出其他模组的物品”，这次让它成立）。
- 流水线：`tools/completion_140.py` 的基线换成 11-27 交付的 1.6.0（r170t：全量 b44da41f…、轻量 4fd79f65…、探员 bbb88a4f…），历次正式版清单里的 1.6.0 也换成它（11-20 内部版从没公开，已移到 output/history-1.6.0-internal-20261120/）。11-27 替换正式包时漏了这一步，流水线 prepare 会直接报 “delivery changed”。

## 验证
- 阶段 r1204c（`deathmatch_140.py r1204c prepare,build,clips,appearance,package,dmbuild,dmpackage,baseline,gates`）：失败步骤为空；主套件全量 3/14334、精简 3/14646 失败，都是已知 smoke-view，无新失败；ai 97/97、vf 292/292、c4 140/140；tactical-full-suite 4 个已知失败，无其他。新增自检 cases/stale-value-not-drawn、cases/resolved-again-after-blocks-rebuilt、workbench/guns-by-crafting-level 通过（无头套件里没有武器箱方块时第二条只报告后通过，真正的检查在实机探针）。
- compat（`deathmatch_140.py r1204c compat`）：family 251/251，switching-140 249/249，switching-150/151/152/153/160 各 251/251，其余全过。
- 实机探针 `tools/MpM0/sp_case1204.py`（隔离副本、静音）：第一次只装 CS 建生存世界并存档，把存档里 CS 方块编号整体挪到 700 以后；第二次装 CS + 泰拉工作台 1.1.1（它的方块占到旧编号 300）进这个世界。
  - 修复前（output/ 里交付的 r170t 轻量+探员，1.9.3.1）：225 个奖品里 193 个指向空号；满级掷 4000 次有 1435 次中奖物是未知方块、滚动条坏格 70409 个；20 次真实开箱有 7 次领到“未知方块(49467)”之类；装配台枪械乱序。截图 `.tmp/mp-m0-20260929/run/case1204-before-r170t-131-20261204-201608/pictures/`（滚动条上有“未知方块(114995)”）。
  - 修复后（r1204c）：1.9.3.1 轻量+探员、1.9.3.1 全量、1.9.5.1 轻量+探员各 9/9：坏奖品 0，4000 次 0 坏中奖物 0 坏格，20 次真实开箱和领取全部是原版或 CS 物品；装配台按等级排序。截图 `.tmp/mp-m0-20260929/run/case1204-after-r1204c-*/pictures/`。
  - 开箱概率回归（`sp_case1125.py`，r1204c 轻量+探员，1.9.3.1）5/5，数字和 11-25 相同（满级原厂枪 3.231%、涂装+计数器枪 1.389%、刀 0.5%）。
- 没测：联机（开箱本来就只在单机）、手机、安卓版引擎。

## 候选包
`output/candidate-1.6.0-20261204-feedback1204/`（manifest.json 有哈希），来自阶段 r1204c。output/ 根目录的正式 1.6.0 没有替换。
