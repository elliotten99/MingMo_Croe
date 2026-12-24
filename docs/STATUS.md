# 工程基线与证据索引

V6 的 [PR #36 合入基线及解释更正](v6/PROGRESS.md#复核基线)区分整班转正、实际作业与持续恢复。后续验收见[设计判据](v6/EVOLUTION.md#验证与退回)。

V5 后端请从[交接与复跑](V5_HANDOFF.md)进入，范围、未完成部分和建议排期见[长期计划](V5_ROADMAP.md)。具体提交及平台结果以对应 PR 和 Actions 为准。

本页只维护已合基线和按版本保存的证据，不维护实时进度。做发行或验收时，先在 [Issue #9](https://github.com/elliotten99/MingMo_Croe/issues/9) 找对应 PR、代码提交、规则指纹和原始证据，再进入该版本；不要把下面各行当成同一次实测。

| 版本 | 写入与用途 | 已核边界 |
| --- | --- | --- |
| [C# 工程基线 #12](https://github.com/elliotten99/MingMo_Croe/pull/12) | 已合 `main`，合并提交 `c6df8332b16f7de76b51b2c4dc1b5a41af16dcd6`；与已测提交 `700c87952428d14a7afbb5f4fed356ba4b37f63d` 文件一致 | [Windows / Ubuntu](https://github.com/elliotten99/MingMo_Croe/actions/runs/47885629033) 已过。Unity 6000.0.85f2 的 Mono 与 IL2CPP 均实跑，第 360→720 日双向读档与直跑相同；见 Issue #9 回执。这不是全域验收或试玩结论。 |
| [候选 #13（历史）](https://github.com/elliotten99/MingMo_Croe/pull/13) | 已关闭，未合入。 | [候选 CI](https://github.com/elliotten99/MingMo_Croe/actions/runs/47906374381) 仅对应当时的候选，不继承其他版本证据。 |
| [后续候选 #18](https://github.com/elliotten99/MingMo_Croe/pull/18) | 历史评审链：[#13](https://github.com/elliotten99/MingMo_Croe/pull/13) → [#15](https://github.com/elliotten99/MingMo_Croe/pull/15) → [#16](https://github.com/elliotten99/MingMo_Croe/pull/16) → #18。尚未合进 `main`。 | 该版只记录 Linux 候选证据；严格持续就业门槛未过，不能沿用 #12 的 Windows、Unity 回执。以 [Issue #9](https://github.com/elliotten99/MingMo_Croe/issues/9) 和精确提交为准。 |
| [已合 #26](https://github.com/elliotten99/MingMo_Croe/pull/26) | 合并提交 `367b96e32876507bbd04e015a6b8fa03a2dca85a` | [Windows / Ubuntu CI](https://github.com/elliotten99/MingMo_Croe/actions/runs/48610327541) 通过；不证明完整日演化或现代宿主实跑。 |
| [候选 #27](https://github.com/elliotten99/MingMo_Croe/pull/27) | 未合入；现有模拟工作暂停 | [双平台回归](https://github.com/elliotten99/MingMo_Croe/actions/runs/48633326582) 未过，不是主线证据。 |
| [Unity 工程入口 #24](https://github.com/elliotten99/MingMo_Croe/pull/24) | 已合入，合并提交 `97fbcd13ec5bbefb34853130003b11b7d90bbe91`。 | [工程入口](../unity/README.md)；Unity 接入和互读验证不等于无 AI 全域底座验收。 |
| [旧 Python 七区世界](WORLD_HANDOFF.md) | 旧版复跑和迁移对照，不是正式运行核心 | 前版证据保留，不冒充新版成绩。 |

当前候选的完整链与回执以 [Issue #9](https://github.com/elliotten99/MingMo_Croe/issues/9) 为准，不从旧 PR 的打开状态推断是否待合。老样件、在用对照和可清理生成物的处置见[仓库保留与清理](REPOSITORY_HYGIENE.md)。

**首关未验收。** 初始区域覆盖、史料校准、真实设施修复后的供给与财政、以及长期跨政体反馈分别核验。完整验收需要同版常态／复合压力／缓冲恢复，以及四条双向回路的独立签核。建筑与失所联动、扩图及性能测试不是已合功能。

- 开工：先看 [README 启动命令](../README.md) 和[仓库约束](../AGENTS.md)。
- 设计边界：[当前工程约束](CORE_SCOPE.md)、[宏观结算](MACRO_WORLD.md)；[早期分线复盘](GATE_ONE_EXECUTION.md)仅作历史。
- 历史证据：[二十项固定快照](WORLD_GATE_ONE.md)、[首批 C# 迁移报告](MANAGED_RESULT.md)、[前版产权信用复验](REGIONAL_WORLD.md)。
- 实时结果：[Issue #9](https://github.com/elliotten99/MingMo_Croe/issues/9) 与对应 GitHub Actions。文档不复制临时状态，也不公开私有设计、原始材料与个人路径。
