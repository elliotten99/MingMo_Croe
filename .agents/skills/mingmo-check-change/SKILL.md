---
name: mingmo-check-change
description: Use when MingMo 改动后需要选测、重跑失败项、校验旧回执或复用面板原始样本。
---

# 按改动复验

- 在源码根目录执行 `python -B tools/v5_select.py --since BASE --run --out ../private --keep-going`。导出包将 `--since BASE` 换成改动路径。复用同一私有目录，失败后修复再执行原命令。担心缓存错误时对原档位加 `--only 步骤 --no-cache`。
- 用 `python -B tools/v5_workflow.py v5 --list-groups` 查组。末项可换成 `--only relay GrainMandateChecks --plan`，实跑将 `--plan` 换成 `--out ../private`。
- 只改审计器可重读同一组全域原样本。例 `python -B tools/v5_panel.py --whole --cases normal --days 210 --cache-dir ../raw --out ../review --cached-only`。缺匹配前缀先核输入，要重采再去掉最后一项。
- 用 `python -B tools/v5_receipts.py 回执路径` 核验。历史完整性不保证符合当前代码。分列实跑、复用、失败、未跑与复用项原耗时。子集通过仅限所选范围。
