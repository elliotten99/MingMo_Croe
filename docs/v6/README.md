# V6 世界重构协作区

[排期、待办与可领工作](BOARD.md) · [核心设计](DESIGN.md) · [全域责任](DOMAINS.md) · [粮食与劳动](FOOD_LOOP.md) · [进展记录](PROGRESS.md) · [Issue #9](https://github.com/elliotten99/MingMo_Croe/issues/9) · [六条反馈与验收](DRIVERS.md)

## 先看这里

1. 在看板查「可领取任务」，在 [#9](https://github.com/elliotten99/MingMo_Croe/issues/9) 与[开放 PR](https://github.com/elliotten99/MingMo_Croe/pulls)核对占用。已有同任务 PR 就接续它。看板中的角色表示责任范围，具体接手人和路径写入私有任务卡。
2. 按[协作规范](../CONTRIBUTING.md)固定基线、核心指纹和输入，创建独立 worktree，先验卡。跨域共享契约先与 CORE 约定唯一写入口、受影响读者、旧档与恢复方式。QA 只读事实，独立重算。
3. 领取、受阻、交审、签收或调整排期时，由 INT 同步[唯一任务表](tasks.csv)和生成的看板。每轮合入前更新[结果记录](PROGRESS.md)，附版本、原始失败、实际下游、复跑命令、代价、未恢复者、下一步。以任务编号关联 PR。原始存档、轨迹、任务卡、模型回执与未公开材料留在私有交接处。
4. 退出前用 `check-task CARD.json --check-diff` 与 `check-receipt RECEIPT.json` 核交接。未达标保留失败和恢复条件。只经 PR 集成，独立验收与合并分别记录。

## 排期约定

T0 为本轮确认重启的 2026-12-22（UTC）。日期为可并行准备的估算窗口，沿用 V5 的 36 周主计划，加上代际跟踪复核点。首次重估在 2027-01-04，此后每两周或发生阻断时更新依赖与日期。到期未发生的历史事件继续观察。日期不会自动改变任务状态。

| 阶段 | 工作与退出要求 |
|---|---|
| 0 | 冻结输入、诊断共同根因。能定位失工前的现实选择和同症异因 |
| 1 | 连续过程与资源竞争。重放一致，多个领域共用现实余量 |
| 2 | 需求与个人行动。不同方法、拒绝、失败改选均可追溯 |
| 3 | 家庭、商号与治理。授权到实作，换人后义务延续 |
| 4 | 经营、自生成与空间分化。真实投资、退出、受益与挤出 |
| 5 | 自然、知识、社会长程反馈。跨季与跨代保留代价 |
| 6 | 同版全域、历史、性能与交付。分别签收 W01–W12、宿主和长期缺口 |

## 分工与同步

七条线分别覆盖共同运行、自然与设施、人口与家庭、经营与技术、市场与运输、财政与对外、资料与独验。INT 汇总和发行。CORE 独管世界事实、身份、时间和存档。NAT 负责自然与生命，ECO 负责生产和交换，LOC 负责组织与执行，DATA 核资料和单位，QA 独验。具体权限按仓库任务卡执行。

`todo` 待领，依赖全完成才可领取。执行中用 `doing`，遇阻用 `blocked` 并在 evidence 写原因及解除条件。提交独立复核用 `review`，复核通过后才标 `done`，两者都须列证据。复核人与负责人不同。结论被推翻时同步退回受影响的下游。汇总仅统计任务，不能代替底座验收。

在仓库根目录执行以下命令。看板只由任务表生成，合并冲突先解 CSV 再重新生成。CI 经现有 Python 发现测试检查同步，不需要外部服务或令牌。

```sh
python -B tools/v6_board.py --write
python -B tools/v6_board.py --check
python -B -m unittest discover -s tests -p 'test_v6*.py'
python -B tools/agent_policy.py lint
python -B tools/core_check.py core --plan
```

跨领域改动优先用 [V5 选测](../../tools/v5_select.py)与[面板缓存](../../tools/v5_panel.py)。候选与公开基线分开取证。专门设计、复核与发布仍按 [AGENTS](../../AGENTS.md) 执行。
