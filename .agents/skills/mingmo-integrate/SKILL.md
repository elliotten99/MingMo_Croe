---
name: mingmo-integrate
description: Use when MingMo 并行提交附带补丁、共享文件冲突、接口接线或重复合入。
---

# 并行成果合入

在干净的集成工作树先记下基点。按提交、共享接线、测试的顺序预演。

`python -B tools/v5_intake.py --commit REV ../hooks.patch ../tests.patch`

- `ready` 可进入人工合入，`present` 已存在。预演不写工作树。遇 `dirty` 保留本地修改，遇 `conflict` 由接口负责人逐处核对，确认同一资源、时序与读写权限。前项冲突解决后重查后项。
- 只合入审过的内容。改 Core 后执行 `python -B tools/core_identity.py --write`。按最终差异运行 `python -B tools/v5_select.py --since BASE --run --out ../private`，共享状态另验跨日与读档。
