# 并行开发与交接

先读[当前工程基线](STATUS.md)、[工程约束](CORE_SCOPE.md)及 [Issue #9](https://github.com/elliotten99/MingMo_Croe/issues/9)，核对任务基线 SHA、唯一负责人及可写路径。当前七线为集成与政体、共享 World、自然人口、经济财政、地方制度、史料数据、独立验收。由实际 Issue 分配模型及负责人，必要时明示备选；不为每个领域再起一套服务。

```sh
git fetch origin
git worktree add -b agent/T042-scope ../mingmo-T042 origin/main
cd ../mingmo-T042
git status --short --branch
git rev-parse HEAD
```

无法共享 Git 元数据时用独立克隆＋任务分支；不共用一个 checkout。已有同任务 PR 时沿该分支继续，不重启一份副本。按 [README](../README.md) 验启动和相关测试后再推分支开 PR；仅文档改动则核链接、引用和变更范围，并注明未跑模拟回归。

交接：任务、状态、基线 SHA、分支/提交/PR、改了哪些路径、契约影响、实际验收命令和结果、未跑项、阻塞和下一步。不报告没有推送的提交为远端成果。不把私有文件、未确认设计和凭据写进 Issue/PR。

集成人按依赖收 PR；边界改动先声明兼容性，再通知消费者。涉及时间、回执或存档，要评估分段推进、在途存读和重复提交。至少换一位评审者看关键改动。仓库规则和 CI 可用性以实际状态为准，不把文字约定当成强制保护。

纯 C# 是正式规则来源。Python 保留用于旧版复跑、资料导出和回归。涉及 Unity 时分别报告 Editor 构建与真实 Player 运行，并绑定核心身份和存档对照；OhMyGame 的设计／Canvas 回执不是试玩验收。
