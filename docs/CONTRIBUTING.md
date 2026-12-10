# 并行开发与交接

[Issue #9](https://github.com/elliotten99/MingMo_Croe/issues/9) 是现行分工与证据入口。既有 PR 优先接续；使用独立 worktree 或独立克隆，不共用可写 checkout。只通过 PR 集成，不强推；先声明共享契约兼容性，再通知调用方。关键改动需要独立复核。

## 机械校验

```sh
python -B tools/agent_policy.py example task
python -B tools/agent_policy.py example receipt
python -B tools/agent_policy.py check-task CARD.json --check-diff
python -B tools/agent_policy.py check-receipt RECEIPT.json
python -B tools/agent_policy.py lint
python -B tools/core_check.py core --plan
```

`example` 打印占位模板；将真实任务卡和原始回执放在私有交接处，不提交内部卡或凭据。省略 `--check-diff` 可在开工前单验卡；带它时检查相对固定祖先提交的所有路径，包含本地未跟踪文件。目录授权以 `/` 结尾。校验只管可观察的格式、声明和路径，不能证明负责人真的经过授权、模型确实被调用、历史材料可公开，或验收测试真的跑过。依赖、公开边界和是否合并仍由责任人判断。

`smoke` 只编译 CLI 和核核心指纹；`core` 去掉 `--plan` 后执行与 CI 相同的离线项目检查。线上 Windows/Linux、Unity Editor、真实 Player、第一关和长档性能各自绑定版本；失败或未跑分开写。涉及时间、回执或存档时，除此之外还需针对性检查分段推进、在途存读和重复提交。OhMyGame Canvas 不等于实际运行。

## 需要判断的边界

- 七线按 Issue 写权限；集成/发行由 INT 执行，World、存档、阶段和事实结算由 CORE 持唯一写权。QA 只记证据，不写生产事实；CI 排障不改世界规则。纯 C# 为规则来源，Python 是迁移和工具。
- 脚本/CI（0）优先；机械整理用轻量（1）；常规实现用胜任的普通编码档（2）；共享契约、跨域争议和最终裁决才用最强已授权模型（3），先有最小复现与反例。批准范围不明或额度用完，不自动升档、充值或启用额外付费。执行回执要区分计划和可核的实际模型；凭据缺失记未披露。
- 候选、已合并、独立验收不是一件事。交接含真实代码版本、影响、验证命令、未解决反例与恢复条件。没有必要不要向新任务塞完整聊天、旧样件或别线文件。见[当前项目索引](PROJECT_INDEX.md)及[保留与清理](REPOSITORY_HYGIENE.md)。
