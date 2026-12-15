# V5 世界后端交接

**交接状态为本批收尾，下一批待决定。** 本次范围是无界面、可单独运行的世界核心、命令行查询、数据、复核工具和测试。已有普通开局和联动开局。全域第一关仍开放，完整连续性、历史可信度和跨平台宿主分别验收。接手先读[未收口清单及排期](V5_ROADMAP.md)，再按问题查源码。

本批公开起点为 [9910ff4](https://github.com/elliotten99/MingMo_Croe/commit/9910ff4d249955f053b5d9c742d3413fced4e9e5)，保留 #29 的公共照护边界。用合并 PR 的 head、merge commit 和 Actions 记录定位交付版，另用 `python -B tools/core_identity.py` 核实核心摘要。早期 P21 快照的三个模式和后续候选的四个模式不能混用。私有修订号、旧行号都不能当公开历史定位，按 `Game` 常量、文件、方法和用例重新找。旧的 [Python 交接](WORLD_HANDOFF.md) 只供追溯。

## 先从一份新世界复跑

仓库根目录，.NET 8 SDK、Python 3.12。以下为 Bash。使用新的输出目录，存档和回执留在源码树外。`--whole` 和 `--world-baseline daily-world-v5` 均须显式选择。

```bash
dotnet build -c Release src/MingMo.Cli
cli=src/MingMo.Cli/bin/Release/net8.0/MingMo.Cli.dll
run=$(mktemp -d)
dotnet "$cli" --whole --start-year 1627 --at 32 13:01:02 --clock --save "$run/world.mms" > "$run/clock.json"
dotnet "$cli" --load "$run/world.mms" --clock > "$run/reload.json"
cmp "$run/clock.json" "$run/reload.json"
dotnet "$cli" --load "$run/world.mms" --place-history 3000 > "$run/places.json"
dotnet "$cli" --whole --start-year 1627 --map > "$run/map.json"
dotnet "$cli" --whole --start-year 1627 --site-route suzhou qingpu
dotnet "$cli" --whole --start-year 1627 --region-route suzhou jianghuai
```

上例的 `now` 应为 2725262，`closed_day` 为 31，重载输出相同。地点路线给出物理路径，区域路线给出尚未预订的服务。`reachable=1` 只说明可达。是否出发、能否接货、何时清付要去看实际订位、在途和收讫。查询不会预订或倒转世界。接续只传 `--load` 和新的目标或查询，不重新传年份和开局参数。

| 要检查的入口 | 实际作用 |
|---|---|
| [Game.OpenNew](../src/MingMo.Core/Game.cs) | 默认 `daily-livelihood-v1`。另保留 `monthly-legacy`、`daily-qualification-v2`、`daily-employment-v3` 的新局路径。新局对照与旧存档可读性须分别测。 |
| `Game.OpenNew(options, Game.WorldBaseline)` | 普通 V5。定位共同机制时，先在此复核，再跑联动开局，防止只改一个预设。 |
| [Game.OpenWorld](../src/MingMo.Core/Continuity/WholeWorld.cs) | `--whole`，由同一核心联动建筑、修缮、收入、迁移与治理反馈。显式选项可能改变启用组合。 |
| `Game.Restore` | 读存档中的有效参数及规则身份。保留原版和原档验证，遇指纹不符先找准确构建，不改摘要硬读。 |
| [WorldTimeInput](../src/MingMo.Cli/WorldTimeInput.cs) | `--world-input` 有白名单。部分实验只能用 C# 的 `WorldOptions`。`v5/autonomy` 的 `enabled=0` 只关闭接入该开关的选择。`v5/atlas` 关闭时走兼容运输。播种试验等须另记开关。 |

## 时钟、权限和事实

1. `World` 是事实的唯一写入口。第 1 天从 0 秒开始，日终为当日序号乘 86400。`AdvanceToSecond` 可在日内停止，`AdvanceTo` 以闭日为目标。验收对同一输入比较直推、任意切段和读档续推，尤其要比较事件前一秒、发生时与后一秒。
2. [当天两段](../src/MingMo.Core/World.DayPhases.cs)以日号、阶段和基准令牌相连。P1 准备口粮等待结记录，P2 完成本日。重投相同请求应取回原回执，错序和冲突必须拒绝。预订、到达、开工、完工、送达与使用各取自身时点，禁止把计划量当实收。
3. [历法](V5Calendar.md)负责换算，[审议窗口](../src/MingMo.Core/Continuity/Calendar/ReviewCalendar.cs)和[地方复核](../src/MingMo.Core/World.Reviews.cs)另行消费。有效窗口内用重建旬月，越出完整窗口有 10／30 日后备。现有工资、经营结算与部分生产仍走 30 日批次。指定年用于新局，跨年应延续存量、旧约、在途和消息。逐年独立重建与连续推演是两组试验。
4. 《现行决定表》1.4 的正式模型职责保留在上层，模型可提出意图，核心据权限、可知事实和可用资源核定。无人基线可离线运行。2.1、2.2 要求的旬末修正和月末深入推演仍需逐域查接收方，特别是迟到消息、远方提案和已锁定亲历。日内可查不能证明每条生产过程都已经按耗时发生。

## 按故障找最短路径

下列用例名对应 `tests/MingMo.<名称>Checks`。受控样本证明局部因果，普通样本用来查实际发生率。两者分列。

| 现象 | 从哪里查 | 首个应排除的错误 |
|---|---|---|
| 地图可达却不通行 | [地图](../src/MingMo.Core/World.Map.cs)、`World.MapBookings`、`World.Carriers`，BookingTime、Carrier、SharedRoad | 把开局参考量当永恒配额，或越过占用、磨损、路段关闭和沿途地方支出。 |
| 到站缺工、随行或返乡 | [现场处理](../src/MingMo.Core/World.Handling.cs)、`World.LandingOrders`、`World.Outstations`、`World.StationMail`、`World.Companions`，Outstation、Rescue、Escort、Duty | 到站发现问题应先停等，临雇要有钱和实际班次。发端得先收到回讯才能据此改派。随行者占工、吃粮，返程也需运力。 |
| 人或官署总作相同选择 | [LocalChoice](../src/MingMo.Core/Continuity/Initiative/LocalChoice.cs)、`World.LocalPeople`，LocalChoice、DistrictChoice、DeskCalendar、Hearth | 查谁知情、谁当值、任期、余班和拒绝理由。保持物资不变，只换经办人再追到实际扣账及下次改选。 |
| 有人迁入却没有工资或粮食 | HostNotice、WageUnit、PersonalWork、Kitchen、GrainBuyer、GrainMandate | 分开记录在途口粮、床位、到场资格、每班工价、实付银、雇主余额与家庭可用粮。核对上次闭账，避免切段改变当日资格。 |
| 经营权、来水或产出跳变 | LeaseDecision、WaterTurn、Basin、FieldDecision、Apprentice、Craft | 旧权到期、续约、闸上来水、到田、投入与产出逐笔核。学徒与师傅各占工时，选择纺织须付放弃农事的代价。 |
| 名声、报价、欠账或治理脱节 | Trade、CreditTime、Justice、Handover、YearAudit | 追消息的来源和到达，区分愿付、要价、成交、实际履约、偿债与回讯。换人不能抹掉旧债。 |

示例开局的地图读数为 19 个区域、132 个地点、171 个物理段、66 条有向服务和 17 个流域。数据边界与署名见[图册来源](../tools/atlas/sources.json)。位置、区域归并、合成人口、角色席位和运行参数的证据精度不同。不能据此推断县级历史交通量或每个人的生平。

## 验证和交接流程

```bash
python -B tools/agent_policy.py lint
python -B tools/core_identity.py
python -B tools/v5_clock_audit.py
python -B tools/v5_workflow.py v5 --list-groups
python -B tools/v5_workflow.py v5 --only autonomy relay --plan
python -B tools/v5_workflow.py v5 --keep-going --out ../v5-check
python -B tools/v5_receipts.py ../v5-check/summary.json
python -B tools/core_check.py core
```

- 按变更先用 `python -B tools/v5_select.py --since BASE` 看建议，再按需加 `--run --out ../v5-check`。六组为 `autonomy relay grain settlement water replay`，可混合具体步骤名。`--only` 只产出子集回执，`--plan` 不执行。相同输出目录可复核并复用匹配的成功步骤。改核心须先运行 `python -B tools/core_identity.py --write`，再验证。
- 长对照用 `python -B tools/v5_workflow.py extended --whole --days 731 --seeds 0 1 --only panel --out ../v5-panel`。用 `tools/v5_receipts.py` 检查命令回报的清单。旧四模式对照需另备准确的冻结树，以 `full --base 路径 --core --only audit core` 运行。缺失时标明未验，禁止拿现树代替。
- 用 [四个短技能](../.agents/skills/)复用定位、合入、选测、因果取证。先跑 `python -B tools/v5_skills.py --list`。脚本核硬约束，人复核同源、越权、优先级和反例。CI 只按 [core.yml](../.github/workflows/core.yml) 在 Ubuntu 和 Windows 跑 `core`，其绿灯不覆盖整套 V5、长期历史、Unity 或第一关。
- 接班先核 [Issue #9](https://github.com/elliotten99/MingMo_Croe/issues/9)、公开主线及现有 PR，尤其 #19 的归属和 #23 的工资截点，逐项对照再决定如何处理。任务卡与回执按 [AGENTS](../AGENTS.md) 查验。保留原始失败、最早分歧、修复前后和独立反证。公开仓库只放可公开的实现和结论，私有原件、存档、日志与回执在授权范围内单独移交。
