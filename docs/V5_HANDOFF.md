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

## 本轮的复核起点

以下均为合成运行，核心摘要为 `64ff34f6c0207e03cca87194b777cef34f0dbe6acbe298c7d1c00b5668175111`。换核心后重新跑，不要沿用这些结果。

**优先查缺粮后的恢复能力。** 在 1627 联动开局、normal、种子 0、连续 731 日的逐日记录中，区域口粮需求合计 21,686，实食 11,136，差额 10,550，其中有 373 单位主动延食。6,889 个有居民的地区日家庭可用工力为零。16,275 个接驳等待量日中，16,148 个落在无轻劳力的地区日。两者同时出现，尚不能据此判定因果方向。末日仍有 12 区处在连续零工力状态。以上是模拟量，不能折算为史实人数、饥荒率或死亡率。

同一核心还跑了种子 0 和 1 的常态、加压、预存水、提前撤压四组联动对照。按每条轨迹的 40 个取样时点，加压相对常态的首个可见差异在第 44 天，生计指标到第 180 天才有差异。预存水相对加压在开局已改变蓄水，提前撤压在第 391 天出现物理差异。这两组在取样时点的地区人口、粮、银、产出、消耗和缺口均未跟加压组拉开差距。**缓冲和恢复的生计效果仍未证实。** 先核源闸、到田、短缺和收获各环节，不能把改变开局存水直接算作救济成效。

最短复现从 `central_plains` 的第 39 天首次口粮差额开始。第 77 天首次有需求却零实食，第 93 天家庭可用工力降为零，第 98 天出现接驳等待，第 107 天轻劳力降为零。对照 `north_china` 的对应时点为第 68、115、131、136、145 天。接手先查之前已经送达了什么、谁还有资格签单、食物在何地、谁能实际接手。再从同一早期断点只改变一个合法条件，跟到下一餐、下一班和下一季，记录支援方的支出与挤出。以 `python -B tools/v5_shortages.py 路径/normal-0-731-摘要.jsonl.gz` 重算，原始文件与同名清单须相邻。

**长程风险仍未解决。** 单独将同一常态联动开局推到第 6,575 天，九个日内存读点的时刻和状态摘要相同。末次记录为 1645 年 1 月 1 日，开局人口 4,295，出生 200，死亡 2,989，剩余 1,506。总存粮 3,938，19 个有居民地区中仍有 17 个家庭可用工力为零。余额对上只验证了记账，尚须核查实际分布、取得资格、运输、照护和后续产出。按下列参数复跑，记录第一个持续失去供给或工力的地区及恢复失败的原因。检查点之间的首次变化须另取逐日记录。

```bash
dotnet run -c Release --project tests/MingMo.Endurance -- 6575 1627 0 1,45,180,365,731,1826,3652,5478,6575 normal whole
```

| 受控回归 | 可复核的界限 |
|---|---|
| LocalFaculty | 南京第 150 天实际借出 85 个授课班次，4 人累计 340 个学员日，尚未结业。满 90 班后到第 180 天才复核 4 人。关闭自主选择时该组借调为零。 |
| Introduction | 同一地理模式只变合成前季收成。8500 基点组首年 18 笔已签未寄，到期退回全款。7000 基点组实发两笔共 13 单位粮并回款。不能据此断言减产促进贸易。 |
| Duty、Garden | 顺天第 180 天用另 10 笔实发运输构造满载。试种开局存粮 87 时餐后只剩保护口粮，有人无种。二者验证受限时的行为，均非开局设定的运力或播种阈值。 |
| Craft | 保留没有余布就不发报价的对照。异地第 150 天见样而无成纱，第 180 天纺得棉纱，第 210 天才据此复作。 |
| SocialDay、Kin | 普通 V5 的前 360 天未登记新户，出现中途撤回、迁出和成员死亡。苏州按三个月分批成年的受控开局登记 8 户。逐户查满 30 个共同班次及登记当天的同意。保留自然组零登记，尚需复核长期成户率和人员流失的原因。 |
| WageUnit | 受控计件组中，岭南第 270 天收到 6 份可参与的迁入申请，但没有余棉和空纺位。第 390 天有 1 份新增产出，迁入者实领 2 两。分别核对无余量时未雇、可执行时实付及下月读档。日期来自该次观测。 |
| YearAudit | `--credit` 按第 234 天实际死亡核对登记。匹配时冻结并拒绝授信，登记错开一天的对照于第 271 天实收 8 两、第 393 天还清。另用 `--campaign` 和 `1640` 检查相邻年份的连续推演和指定年开局。 |
| 旧模式新局 | 1640 标准开局、种子 0、无干预，四种旧模式各查第 0、1、2、29、30、31、44、45、46、60、90、179、180、181 天，行为投影一致。未据此签收任意历史存档。 |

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
