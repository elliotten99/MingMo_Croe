# V6 进展与复跑

[协作区](README.md) · [实时任务表](BOARD.md) · [设计](DESIGN.md)

## 2026-12-22　启动与基线

**V6-001。** 公开基线 `6758549b0e1236ec61a43dbe3ddbfce1cedcfe04`，核心 SHA-256 `64ff34f6c0207e03cca87194b777cef34f0dbe6acbe298c7d1c00b5668175111`。核对 [#9](https://github.com/elliotten99/MingMo_Croe/issues/9) 及开放 [#19](https://github.com/elliotten99/MingMo_Croe/pull/19)、[#23](https://github.com/elliotten99/MingMo_Croe/pull/23)。后两项仍分别跟踪产物归属、工资时点。V6 在独立工作树推进，不接管旧分支。普通 V5 显式传 `--world-baseline daily-world-v5`，联动用 `--whole`。

**V6-002。** 设计与责任表接续 V5。看板按依赖排序领取，按任务分别复核。重建与检查命令见[协作区](README.md)。

**V6-003。** 复用上述公开核心的联动自然组，1627 起、种子 0 和 1，各 19 区 × 731 日。采集器 SHA-256 `170fe43ddcbb3a5233be757dd3e141e44eb8bc240e7dac0fd51f4fb81e7a1c2e`。这是同一合成开局的两个种子。下表的零工班指地区有人且家庭可用工班字段为零。一次回升只表示该字段转正。

| 种子 | 有居民地区日 | 零工班地区日 | 零工班段 | 回升 | 回升后再断 | 末日仍为零 | 窗末回升待观察 |
|---|---:|---:|---:|---:|---:|---:|---:|
| 0 | 13,889 | 6,889 | 19 | 7 | 6 | 12 | 1 |
| 1 | 13,889 | 6,875 | 19 | 7 | 6 | 12 | 1 |

未观察到再次中断的两段均为截尾，不能判持续恢复。两组西南第 692 日出现正工力，观察止于第 731 日。下一步据最后可用日核食物总量、照护与适任、实际农工、在途、接驳及下一季再投入。相邻时点不证明因果。跨核心的未发布候选单独验证，不混入上表。

**V6-006。** 公开基线普通 V5，1640 年、种子 0、六次月结、19 区。独立检查在 114 个区月中发现 16 次零案卷超额。第 60 日中原实到 5 人、税册 7 人。第 180 日南京与松江实到为零却各占公共事务一班。不能据此断言已多收税。 月末登记的可用人力在当日没有案卷班时绕过出勤与修渠扣除。先核出勤、当日渠班和资格变化，再比较公共事务、市场、税册与迁入核验。可征额、报告送达、上级授权、实际解付分别取证。

## 复核与交接

V6-003 固定在 `5e95cc7`，该版本的生产核与公开起点相同，已含新观察器。运行前核对上文的核心与采集器，结果目录置于工作树外。已有对应原账先传 `--cached-only` 配合 `--cache-dir`，没有匹配时另采。每份原账和同名清单必须成对保留。

```sh
python -B tools/core_identity.py
python -B tools/v5_panel.py --whole --cases normal --seeds 0 1 --days 731 --out ../v6-panel
python -B tools/v6_work_windows.py "$RUN"
python -B tools/v5_shortages.py "$RUN"
```

`RUN` 为一份对应的 `normal-*-731-*.jsonl.gz`。为每个种子分别运行后两条命令。仅靠工作量统计不判恢复。私有交接留运行配置、完整日志、回执、首次分歧与仍未解释的负例。全域第一关、长期恢复、史料校准、Unity 和跨平台交付分别开放。

## V6-102　首项共用规则调整

**生产提交** `d624013`，核心 SHA-256 `0a8551afe5e89f04a92d54e68452456a6d60a466643f9d8e5f056c9ea0841cbd`。观察器固定在 `e2a1bd6`。公共和市场投影、实耗上限与迁入核验都取 [World 的月末余量](../../src/MingMo.Core/World.DeskCalendar.cs)。只要进入世界日结，即使案卷用时为零也要核对实际在场人数与已占渠班。新增合格人员沿用原来的复核时点。下期预约仍需执行时另核。

普通 V5，1640 开局、种子 0、无外加参数，19 区、240 日。两组使用完全相同的观察器。早期六次月结的 16 次超额包含在下表八次月结中。税册人员是扣除此前公务和市场占用后的余量，晚于税册的迁入复核不能倒扣到税前。

| 独立观测 | 公开旧核 | 修改核 |
|---|---:|---:|
| 观察区月 | 152 | 152 |
| 税册人力加之前已用班次越过出勤上限 | 28 | 0 |
| 实际公共和市场用班越过上限 | 2 | 0 |
| 第 240 日全域各地区累计实解合计 | 30 | 26 |

- 第 60 日中原的可征额从 3 到 2。同日发出报告，第 90 日才进入相应上级已知记录。共 18 个区月的可征额发生差异，观察窗内 15 个区月的上级已知记录出现差异。
- 第 180 日南京、松江没有到岗人员，原先各记一班。新核当日各零班，下一月两地各用一班。第八月江淮、南京实际生效的征收限额从 3 到 2。终点江淮累计实解从 9 到 7、南京和朝鲜各从 5 到 4。不能把这些变化全归于中原的一封报告，也不能把少解的银记为家庭受益或国库实收。
- 本次约束实际当班人数。未证明所有新增资格都能即时到岗、支援方没有额外损失或长期恢复。退回条件包括旧约重扣、未送达先响应、回放首差和同一人时复用。失败时保留原档，使用匹配版本复跑，禁止跨规则覆写。

在独立测试工作树中分别使用旧生产核 `6758549` 和新生产核 `e2a1bd6`，为旧核仅取同一观察器。旧核预期输出全部 152 行后以超额失败。新核应退出 0。工作目录内的原始 JSONL 不得提交。

```sh
# 仅在旧核的独立复核树中准备同一观察器
git restore --source=e2a1bd6 -- tests/MingMo.DeskCalendarChecks/Program.cs
# 两棵树分别构建，在不同目录留证
dotnet build -c Release tests/MingMo.DeskCalendarChecks
dotnet run --no-build -c Release --project tests/MingMo.DeskCalendarChecks -- --audit > "../office-$(git rev-parse --short HEAD).jsonl"
# 新核另跑正常套件和跨期检查
dotnet run --no-build -c Release --project tests/MingMo.DeskCalendarChecks
python -B tools/v5_workflow.py v5 --out ../v6-replay --only identity clock python-coverage python-skills python-time-scope TimelineChecks CalendarChecks --keep-going
```

## V6-004　待复核的旧证据

`python -B tools/v5_clock_audit.py` 和 `python -B tools/v5_time_scope.py --current` 已重新定位 124 项，旧分类没有随定位自动升级。首先核 R03.flow、R06.health 和本轮影响的 R15、R16。旧档读取、开关、历史留出资料与逐项动态证据仍开放。下一项普通世界工作是 V6-005，核总量下界与家庭能动用的资源之间的差异，再追到真实劳动、下一季收成和再次停工。

## 2026-12-23　主线复核和跨域排查

**V6-102 已复核。** [PR #31](https://github.com/elliotten99/MingMo_Croe/pull/31) 的独立复核以旧核和同一观察器分别重建。两份 152 区月记录与首轮原账逐字节吻合。超额 28 → 0、实用超额 2 → 0，可征额变化 18 个区月，已知回报变化 15 个区月。新核 61 日五路回放一致。[分支检查](https://github.com/elliotten99/MingMo_Croe/actions/runs/51199528505)和 [PR 检查](https://github.com/elliotten99/MingMo_Croe/actions/runs/51203549637)均在两平台通过。主线提交 `57acf27af7425cc34231dfb702028fee60ae18f5` 与受审 `9c9d94e` 文件树相同。自然样本未出现迁入复核实班，正案卷仅一个区月。迁入预约后缺岗、复岗另留受控复验。

**V6-004 继续。** 主线运行 `python -B tools/v5_time_scope.py --current` 和 `python -B tools/v5_clock_audit.py` 定位 124 项。另用两条命令各加 `--book` 对照七卷冻结原件，哈希和条文位置均通过。再跑 `python -B tools/v5_clock_probe.py` 核对 CLI 停表、读回、日界、收付冲突、真实交接、月末、播种和地图开关。R03 的河段在途和 R06 的分组营养仍需分项动态证据。未据静态定位认定旧档、历史校准、留出样本或全部责任通过。

**V6-005 提前启动。** 见[粮食、劳动与次季供给](FOOD_LOOP.md)。同一开局出现了两类代价。错过询价可能提前失工，抢在收获前调走粮食也可能让供方更早断粮。按两地和全域的实际读数同时验收。
