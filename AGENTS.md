# MingMo agent entry

接手 V6 前先查[暂停与接续条件](docs/v6/README.md#暂停与接续)，再看[协作区](docs/v6/README.md)、[排期与待办](docs/v6/BOARD.md)和[核心设计](docs/v6/DESIGN.md)。V5 的[复跑](docs/V5_HANDOFF.md)和[未收口项](docs/V5_ROADMAP.md)继续作为验证依据。

按任务查一份短技能，运行 `python -B tools/v5_skills.py "任务关键词"`。查看全部入口加 `--list`。

「崇祯／明末」是开发代号。正式世界是 Unity 共用的纯 C#；Python 只用于旧版复跑、迁移和工具。仅 `World` 提交事实；AI 只能提出意图。

1. 核对 HEAD、[Issue #9](https://github.com/elliotten99/MingMo_Croe/issues/9) 和现有 PR；从固定基线进入独立 worktree。已有同任务 PR 则继续它。
2. 开工校验任务卡：`python -B tools/agent_policy.py check-task CARD.json`。交接时加 `--check-diff`，另以 `check-receipt RECEIPT.json` 核结果和实际模型声明。格式通过不等于权限、额度或验收已签。
3. 查命令用 `python -B tools/core_check.py core --plan`，实跑去掉 `--plan`。未跑不报通过。CI、Unity Editor、真实 Player 和第一关分别核验；保留仍被迁移检查使用的 `pr7-day33.json`。

共享契约先协调唯一所有者；不直接改 main、不强推、不公开私有证据；不自动换更贵模型或用付费 API。只打开任务相关资料：`python -B tools/agent_policy.py catalog`、[协作与格式](docs/CONTRIBUTING.md)、[工程范围](docs/CORE_SCOPE.md)、[证据](docs/STATUS.md)。
