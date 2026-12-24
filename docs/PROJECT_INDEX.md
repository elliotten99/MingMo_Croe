# 项目文档导航

这是公开工程文档的导航，不是游戏设计总册或实时进度表。

| 要找什么 | 唯一维护入口 |
| --- | --- |
| 项目用途、首次启动 | [README](../README.md) |
| 已合基线、历史验收证据 | [STATUS](STATUS.md) |
| V6 自主世界重构 | [协作与任务](v6/README.md) · [核心设计](v6/DESIGN.md) · [自主演化](v6/EVOLUTION.md) · [排期与待办](v6/BOARD.md) · [进度与复跑](v6/PROGRESS.md) |
| V5 后端交接与长期计划 | [复跑与故障定位](V5_HANDOFF.md) · [开放项和排期](V5_ROADMAP.md) |
| 当前任务、候选及新回执 | [Issue #9](https://github.com/elliotten99/MingMo_Croe/issues/9) |
| 隔离协作、验证与 CI | [CONTRIBUTING](CONTRIBUTING.md) |
| 资料查询命令；史料适用范围 | [README 查询入口](../README.md#逐期盘面与史料查询)；[来源边界](REGIONAL_SOURCE_BOUNDS.md) |
| 现行开发依据与验收边界 | [CORE_SCOPE](CORE_SCOPE.md) |

## 按模块查阅

编号仅用于导航，不等于服务边界、开发顺序或验收状态。

| ID | 范围 | 公开入口 |
| --- | --- | --- |
| MM-01 | 世界推进、阶段、账本与存档 | [宏观结算](MACRO_WORLD.md) · [World](../src/MingMo.Core/World.cs) · [WorldSave](../src/MingMo.Core/WorldSave.cs) |
| MM-02 | 地理、走廊、季节、水土及灾害 | [地理](../src/MingMo.Core/Geography.cs) · [自然规则](../src/MingMo.Core/EnvironmentRules.cs) · [冻融和灾损复验](../tests/MingMo.Tests/EnvironmentDynamicsChecks.cs) |
| MM-03 | 人口、土地、生产、信用、市场与运输 | [全域产权、信用和产业](DEPTH_WORLD.md) · [分区复验](REGIONAL_WORLD.md) |
| MM-04 | 地方制度、公共工程、司法与政体 | [地方制度](LOCAL_INSTITUTIONS_REVIEW.md) · [民事执行](../src/MingMo.Core/CivilJustice.cs) · [宏观结算与权属](MACRO_WORLD.md) |
| MM-05 | 历史压力、开局资料和已送达见闻 | [历史规则](../src/MingMo.Core/History.cs) · [史料适用范围](REGIONAL_SOURCE_BOUNDS.md) · [资料查询](../README.md#逐期盘面与史料查询) |
| MM-06 | CLI、Unity 接入与同版验收 | [工程约束](CORE_SCOPE.md) · [平台回执入口](STATUS.md) · [验收程序](../tests/MingMo.Tests) |
| MM-07 | 多线协作、变更评审与证据维护 | [仓库约束](../AGENTS.md) · [交接规范](CONTRIBUTING.md) · [旧版分线复盘](GATE_ONE_EXECUTION.md) · [保留与清理](REPOSITORY_HYGIENE.md) |

## 版本与维护

- 复验固定源码提交、规则或内容标识和运行方式。候选、已合并和已验收分别记录；Ubuntu、Windows、Unity Player 各自绑定版本。
- 规则或接口改动时更新其权威说明，在 PR 标出涉及的模块、影响和实测回执。本页只维护路径和范围，不复制进度。固定版本回执和工具仍读取的迁移材料不作为现行开发依据，例如[早期第一关快照](WORLD_GATE_ONE.md)和[迁移对照入口](WORLD_HANDOFF.md)。
- 公开工程文档随 Git 提交同步。未公开游戏设计、史料原稿与内部运维资料在独立受控资料区维护，本页不登记私有地址和原稿。
